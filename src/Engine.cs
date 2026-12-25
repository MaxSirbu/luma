using Microsoft.Win32;
using System.IO;
using System.Text.Json;
using System.Globalization;
using System.Security.Principal;
using System.Text.Json.Serialization;

namespace Luma;

public record Tweak(string Id,string Category,string GroupEn,string GroupRo,string TitleEn,string TitleRo,string DescriptionEn,string DescriptionRo,string Path,string Name,object On,object Off,string Effect,int Risk,string Source,int MinBuild=22000,int MaxBuild=int.MaxValue,string Profiles="")
{
    public bool Supports(int build) => build >= MinBuild && build <= MaxBuild;
    public string Address => @"HKCU\" + Path + "\\" + Name;
    public string Title(bool ro) => ro ? TitleRo : TitleEn;
    public string Group(bool ro) => ro ? GroupRo : GroupEn;
    public string Info(bool ro) => ro ? DescriptionRo : DescriptionEn;
    public Value Target(bool on) => Value.From(on ? On : Off);
    public bool? Matches(Value v) => v == Target(true) ? true : v == Target(false) ? false : null;
}

public sealed record Value(string Kind, string Data)
{
    public static readonly Value Missing = new("Missing","");
    public static Value From(object o) => o switch {
        int d => new("DWord",d.ToString(CultureInfo.InvariantCulture)),
        string s => new("String",s),
        _ => throw new InvalidDataException()
    };
    public object Raw() => Kind switch {
        "DWord" => int.Parse(Data,CultureInfo.InvariantCulture),
        "String" when Data.Length<=8192 && !Data.Contains('\0') => Data,
        _ => throw new InvalidDataException()
    };
    public string Label(bool ro) => Kind == "Missing" ? (ro?"Implicit (valoare absentă)":"Default (unset)") :
        Kind == "String" ? $"\"{Data}\"" : Data;
}

interface IStore
{
    Value Read(Tweak tweak);
    void Write(Tweak tweak, Value value);
}
sealed class UserRegistry : IStore
{
    public Value Read(Tweak t)
    {
        using var key = Registry.CurrentUser.OpenSubKey(t.Path);
        if (key is null) return Value.Missing;
        var data = key.GetValue(t.Name,null,RegistryValueOptions.DoNotExpandEnvironmentNames);
        if(data == null)
        {
            // GetValue can return the default for unsupported kinds or a failed read.
            if(key.GetValueNames().Contains(t.Name,StringComparer.OrdinalIgnoreCase))throw new InvalidDataException();
            return Value.Missing;
        }
        var value=Value.From(data);
        if(key!.GetValueKind(t.Name).ToString()!=value.Kind || value.Kind!=t.Target(true).Kind) throw new InvalidDataException();
        _=value.Raw();
        return value;
    }
    public void Write(Tweak t,Value v)
    {
        if(v == Value.Missing)
        {
            using var k=Registry.CurrentUser.OpenSubKey(t.Path,true);
            k?.DeleteValue(t.Name,false);
            if(k!=null)LiveInput.Refresh(t);
        }
        else
        {
            using var k=Registry.CurrentUser.CreateSubKey(t.Path,true);
            k.SetValue(t.Name,v.Raw(),v.Kind=="DWord"?RegistryValueKind.DWord:RegistryValueKind.String);
            LiveInput.Refresh(t);
        }
    }
}
sealed class Simulation : IStore
{
    public Dictionary<string,Value> Data=new();
    public string? FailOnce;
    public Value Read(Tweak t)=>Data.GetValueOrDefault(t.Id,Value.Missing);
    public void Write(Tweak t,Value v)
    {
        if(t.Id==FailOnce){ FailOnce=null; throw new IOException(); }
        Data[t.Id]=v;
    }
}

record Change(string Id,Value Before,Value After,string? Address=null);
record Entry(DateTimeOffset Time, List<Change> Changes, string Status, string Note="", string Key="", string UndoOf="");
record Prefs(bool Ro=false, bool Live=true,bool RememberPosition=true,bool HideUnavailable=false,bool Details=false,string Landing="Home",string[]? Favorites=null,string RestorePoints="Auto");
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
record Profile(int Version, Dictionary<string,bool> Settings);
static class Files
{
    internal static string Root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Luma11");
    public static readonly JsonSerializerOptions Format=new(){WriteIndented=true};
    public static T Load<T>(string path)
    {
        using var file=File.OpenRead(path);
        if(file.Length>2_000_000) throw new InvalidDataException();
        using var doc=JsonDocument.Parse(file,new JsonDocumentOptions{MaxDepth=12});
        CheckUnique(doc.RootElement);
        return doc.RootElement.Deserialize<T>() ?? throw new InvalidDataException();
    }
    static void CheckUnique(JsonElement node)
    {
        if(node.ValueKind==JsonValueKind.Object)
        {
            var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var prop in node.EnumerateObject())
            {
                if(!names.Add(prop.Name))throw new InvalidDataException("Repeated property");
                CheckUnique(prop.Value);
            }
        }
        else if(node.ValueKind==JsonValueKind.Array)foreach(var child in node.EnumerateArray())CheckUnique(child);
    }
    public static void Save<T>(string path,T obj)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            using(var fs=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            { JsonSerializer.Serialize(fs,obj,Format); if(fs.Length>2_000_000)throw new InvalidDataException(); fs.Flush(true); }
            File.Move(tmp,path,true);
        }
        finally{ if(File.Exists(tmp)) File.Delete(tmp); }
    }
}
sealed class Engine
{
    public readonly Dictionary<string,Tweak> Index;
    public readonly int Build;
    public readonly bool Demo;
    public readonly bool Elevated;
    public readonly IStore Store;
    public readonly List<Entry> Entries=new();
    public readonly Dictionary<string,Change> Pending=new();
    public readonly Dictionary<string,Value?> Current=new();
    public int Unreadable;
    public string UndoOf="";
    public readonly BackupLibrary Backups;
    readonly Action<Entry>? journal;
    public string? LastProblem{get;private set;}
    /// Result of the writes themselves, also when the history entry could not be finalized.
    public string LastOutcome{get;private set;}="";
    public Engine(IStore? fake=null,int build=26100,Action<Entry>? testJournal=null)
    {
        Index=Catalog.All.ToDictionary(x=>x.Id);
        if(Index.Values.Select(t=>t.Path+"\\"+t.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=Index.Count) throw new InvalidDataException("Duplicate setting");
        Demo=fake!=null;
        journal=Demo?testJournal:null;
        Store=fake??new UserRegistry();
        Build=Demo?build:Environment.OSVersion.Version.Build;
        if(!Demo)
        {
            using var identity=WindowsIdentity.GetCurrent();
            Elevated=new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
            string path=Path.Combine(Files.Root,"History");
            int events=0;
            try {
                if(Directory.Exists(path))
                    foreach(string p in Directory.EnumerateFiles(path,"*.json").OrderDescending().Take(5000))
                    {
                        try {
                            var e=Files.Load<Entry>(p);
                            ValidateEntry(e);
                            if(Path.GetFileName(p)!=FileName(e))throw new InvalidDataException();
                            // Notes must not push restorable backups out of the list.
                            if(e.Status=="Event"&&++events>1000)continue;
                            Entries.Add(e);
                        } catch { Unreadable++; }
                    }
            } catch { Unreadable++; }
        }
        Backups=new(Demo?null:Path.Combine(Files.Root,"Backups"),ValidateBackup);
        Refresh();
    }
    public void Refresh()
    {
        foreach(var t in Index.Values)
        {
            try{Current[t.Id]=t.Supports(Build)?Store.Read(t):null;}
            catch{Current[t.Id]=null;}
        }
    }
    public void Clear(){Pending.Clear();UndoOf="";}
    public void Stage(Tweak t,bool on)
    {
        if(UndoOf!="" || Current[t.Id] is not Value v || Elevated) throw new InvalidOperationException();
        if(v==t.Target(on)) Pending.Remove(t.Id);
        else Pending[t.Id]=new(t.Id,v,t.Target(on),t.Address);
    }
    public string[] Conflicts()=>Pending.Values.Where(c=>Current.GetValueOrDefault(c.Id)!=c.Before).Select(c=>c.Id).ToArray();
    public void Drop(IEnumerable<string> ids)
    {
        foreach(var id in ids.ToArray())Pending.Remove(id);
        if(Pending.Count==0)Clear();
    }
    public Profile PendingProfile()
    {
        if(UndoOf!=""||Pending.Count==0)throw new InvalidOperationException();
        return new(1,Pending.Values.ToDictionary(c=>c.Id,c=>Index[c.Id].Matches(c.After)??throw new InvalidDataException()));
    }
    public PlanAnalysis Analyze(Profile p)
    {
        if(p.Version!=1||p.Settings==null||p.Settings.Count is <1 or >10000 || p.Settings.Keys.Any(s=>!ValidId(s)))
            throw new InvalidDataException();
        var changes=new Dictionary<string,bool>();
        var matches=new Dictionary<string,bool>();
        var unknown=new List<string>();
        var unavailable=new List<string>();
        foreach(var (id,choice) in p.Settings)
        {
            if(!Index.TryGetValue(id,out var t))unknown.Add(id);
            else if(Current.GetValueOrDefault(id) is not Value v)unavailable.Add(id);
            else if(v==t.Target(choice))matches.Add(id,choice);
            else changes.Add(id,choice);
        }
        return new(changes,matches,unknown,unavailable);
    }
    static bool ValidId(string id)=>id.Length is >0 and <=100 && id.All(c=>char.IsAsciiLetterOrDigit(c)||c is '-' or '_' or '.');
    public void Import(Profile p)
    {
        var plan=Analyze(p);
        if(plan.Unknown.Count!=0 || plan.Unavailable.Count!=0 || Elevated)
            throw new InvalidDataException();
        Clear();
        foreach(var pair in p.Settings)Stage(Index[pair.Key],pair.Value);
    }
    public Profile Export(bool includePending=true)
    {
        var items=new Dictionary<string,bool>();
        foreach(var t in Index.Values)
        {
            var v=includePending?(Pending.GetValueOrDefault(t.Id)?.After??Current[t.Id]):Current[t.Id];
            if(v!=null && t.Matches(v) is bool b)items[t.Id]=b;
        }
        return new(1,items);
    }
    public void Record(string note)=>Persist(new(DateTimeOffset.Now,new(),"Event",note));
    internal static string FileName(Entry e)=>e.Time.UtcTicks+"-"+e.Key+".json";
    internal void ValidateEntry(Entry e)
    {
        if(e.Key==null || !Guid.TryParseExact(e.Key,"N",out _) || e.UndoOf==null ||
            (e.UndoOf!=""&&!Guid.TryParseExact(e.UndoOf,"N",out _)) ||
            e.Status is not ("Event" or "Prepared" or "Applied" or "RolledBack" or "Partial") ||
            e.Changes==null || e.Note is null or {Length:>65536} ||
            (e.Status=="Event")!=(e.Changes.Count==0) || e.Changes.Count>10000)
            throw new InvalidDataException();
        var seen=new HashSet<string>();
        foreach(var c in e.Changes)
        {
            if(c?.Id==null||!ValidId(c.Id)||!seen.Add(c.Id)||c.Before?.Data==null||c.After?.Data==null||c.Before==c.After)
                throw new InvalidDataException();
            if(!Index.TryGetValue(c.Id,out var t) || (c.Address!=null && c.Address!=t.Address))continue;
            Validate(t,c.Before);Validate(t,c.After);
            if(e.UndoOf==""&&t.Matches(c.After)==null)throw new InvalidDataException();
        }
    }
    void Persist(Entry e)
    {
        if(e.Key=="")e=e with { Key=Guid.NewGuid().ToString("N") };
        ValidateEntry(e);
        if(!Demo)Files.Save(Path.Combine(Files.Root,"History",FileName(e)),e);
        else journal?.Invoke(e);
        Entries.RemoveAll(x=>x.Key==e.Key);
        Entries.Insert(0,e);
    }
    public RestoreAnalysis InspectRestore(Entry e)
    {
        if(Elevated || !Entries.Contains(e) || e.Status is "Event" or "RolledBack")throw new InvalidDataException();
        ValidateEntry(e);
        Refresh();
        var changes=new Dictionary<string,Change>();
        var skipped=new List<string>();
        var restored=new List<string>();
        foreach(var c in e.Changes)
        {
            if(!Index.TryGetValue(c.Id,out var t)||(c.Address!=null&&c.Address!=t.Address)||Current.GetValueOrDefault(c.Id) is not Value v)
            {skipped.Add(c.Id);continue;}
            if(v==c.Before){restored.Add(c.Id);continue;}
            if(v!=c.After){skipped.Add(c.Id);continue;}
            Validate(t,c.Before);
            changes.Add(c.Id,new(c.Id,c.After,c.Before,t.Address));
        }
        return new(changes,skipped,restored);
    }
    public void RestorePreview(Entry e,IReadOnlyCollection<string>? accepted=null)
    {
        var analysis=InspectRestore(e);
        if(accepted==null && analysis.Conflicts.Count!=0)throw new InvalidOperationException();
        if(accepted!=null && (accepted.Count==0 || accepted.Any(id=>!analysis.Changes.ContainsKey(id))))throw new InvalidOperationException();
        var changes=analysis.Changes;
        Clear();
        if(changes.Count==0)return;
        UndoOf=e.Key;
        foreach(var p in changes)if(accepted==null||accepted.Contains(p.Key))Pending.Add(p.Key,p.Value);
    }
    internal Backup SaveBackup(string reason,string key,List<Change> planned,string point="")
    {
        if(Elevated)throw new InvalidOperationException();
        var state=new List<SavedValue>();
        foreach(var t in Index.Values.Where(t=>t.Supports(Build)))
        {
            // A value that cannot be read now cannot be restored later. Planned settings must be readable.
            try{state.Add(new(t.Id,t.Address,Store.Read(t)));}
            catch when(planned.All(c=>c.Id!=t.Id)){ }
        }
        var b=new Backup(1,key,DateTimeOffset.Now,reason,planned.ToList(),state,point);
        ValidateBackup(b);
        foreach(var c in planned)if(state.Single(s=>s.Id==c.Id).Data!=c.Before)throw new IOException();
        Backups.Add(b);
        return b;
    }
    internal void ValidateBackup(Backup b)
    {
        if(b.Version!=1||!Guid.TryParseExact(b.Key,"N",out _)||b.Reason is not ("Apply" or "Restore" or "Manual")||
            b.Point is null or {Length:>40}||b.Changes==null||b.State==null||b.State.Count is <1 or >10000||b.Changes.Count>b.State.Count)
            throw new InvalidDataException();
        var seen=new HashSet<string>();
        foreach(var s in b.State)
        {
            if(s?.Id==null||!ValidId(s.Id)||!seen.Add(s.Id)||s.Address==null||s.Data?.Kind==null||s.Data.Data==null)throw new InvalidDataException();
            if(Index.TryGetValue(s.Id,out var t)&&s.Address==t.Address)Validate(t,s.Data);
        }
        var changed=new HashSet<string>();
        foreach(var c in b.Changes)
            if(c?.Id==null||!seen.Contains(c.Id)||!changed.Add(c.Id)||c.Before?.Data==null||c.After?.Data==null)throw new InvalidDataException();
    }
    /// Compares a backup with Windows now. Later changes are part of the difference and are shown in Review.
    public RestoreAnalysis InspectBackup(Backup b,bool onlyChanged=false)
    {
        if(Elevated||!Backups.Items.Contains(b))throw new InvalidDataException();
        ValidateBackup(b);
        Refresh();
        var changes=new Dictionary<string,Change>();
        var skipped=new List<string>();
        var same=new List<string>();
        foreach(var s in b.State)
        {
            if(onlyChanged&&b.Changes.All(c=>c.Id!=s.Id))continue;
            if(!Index.TryGetValue(s.Id,out var t)||s.Address!=t.Address||Current.GetValueOrDefault(s.Id) is not Value now){skipped.Add(s.Id);continue;}
            if(now==s.Data)same.Add(s.Id);
            else changes.Add(s.Id,new(s.Id,now,s.Data,t.Address));
        }
        return new(changes,skipped,same);
    }
    public void PreviewBackup(Backup b,bool onlyChanged=false)
    {
        var changes=InspectBackup(b,onlyChanged).Changes;
        Clear();
        if(changes.Count==0)return;
        UndoOf=b.Key;
        foreach(var p in changes)Pending.Add(p.Key,p.Value);
    }
    static void Validate(Tweak t,Value v)
    {
        if(v==Value.Missing)return;
        if(v.Kind!=t.Target(true).Kind) throw new InvalidDataException();
        if(Value.From(v.Raw())!=v)throw new InvalidDataException();
    }
    public string Commit(string point="")
    {
        LastProblem=null;LastOutcome="";
        if(Elevated||Pending.Count==0)return "Blocked";
        var e=new Entry(DateTimeOffset.Now,Pending.Values.ToList(),"Prepared","",Guid.NewGuid().ToString("N"),UndoOf);
        var touched=new Stack<Change>();
        string status="Applied";
        Backup? saved=null;
        try
        {
            foreach(var c in e.Changes)
            {
                var t=Index[c.Id];
                Validate(t,c.After);
                if(UndoOf=="" && t.Matches(c.After)==null)throw new InvalidDataException();
                if(c.Address!=t.Address||!t.Supports(Build) || Store.Read(t)!=c.Before){LastProblem=c.Id;Refresh();return "Conflict";}
            }
            // Both records must exist before the first write.
            saved=SaveBackup(UndoOf==""?"Apply":"Restore",e.Key,e.Changes,point);
            Persist(e);
        }
        catch
        {
            if(saved!=null)try{Backups.Remove(saved);}catch{ }
            return "Blocked";
        }
        string? activeId=null;
        try
        {
            foreach(var c in e.Changes)
            {
                activeId=c.Id;
                var t=Index[c.Id];
                if(Store.Read(t)!=c.Before)throw new IOException();
                touched.Push(c);
                Store.Write(t,c.After);
                if(Store.Read(t)!=c.After)throw new IOException();
            }
            // A later setting or policy refresh may have changed an earlier write.
            foreach(var c in e.Changes)
            {
                activeId=c.Id;
                if(Store.Read(Index[c.Id])!=c.After)throw new IOException();
            }
        }
        catch
        {
            status="RolledBack";LastProblem=activeId;
            foreach(var c in touched)
            {
                try
                {
                    var t=Index[c.Id];
                    var current=Store.Read(t);
                    if(current==c.Before)continue;
                    if(current!=c.After)throw new IOException();
                    Store.Write(t,c.Before);
                    if(Store.Read(t)!=c.Before)throw new IOException();
                }
                catch{status="Partial";}
            }
        }
        LastOutcome=status;
        Clear(); Refresh();
        try{Persist(e with {Status=status,Note=LastProblem??""});}
        catch{return "Unfinalized";}
        return status;
    }
}
record PlanAnalysis(Dictionary<string,bool> Changes,Dictionary<string,bool> Matching,List<string> Unknown,List<string> Unavailable);
record RestoreAnalysis(Dictionary<string,Change> Changes,List<string> Conflicts,List<string> Restored);
