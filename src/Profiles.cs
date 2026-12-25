using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Microsoft.Win32;

namespace Luma;

record SavedProfile(Guid Key, string Title, DateTimeOffset Written, Profile Data);

/// Profile names are only labels. A name or imported property never becomes a path,
/// a registry address, or an executable command.
sealed class ProfileLibrary
{
    readonly string? file;
    public IReadOnlyList<SavedProfile> Items { get; private set; }=Array.Empty<SavedProfile>();
    public bool ReadError {get; private set;}
    public ProfileLibrary(string? path)
    {
        file=path;
        if(path is null || !File.Exists(path))return;
        try
        {
            var items=Files.Load<List<SavedProfile>>(path);
            if(items.Count>100 || items.Any(p=>p==null||!Valid(p.Title)||p.Data?.Version!=1||p.Data.Settings==null||p.Data.Settings.Count is <1 or >10000
                ||p.Key==Guid.Empty)|| items.Select(p=>p.Key).Distinct().Count()!=items.Count ||
                items.Select(p=>p.Title).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=items.Count)
                throw new InvalidDataException();
            Items=items;
        }
        catch{ReadError=true;}
    }
    public static bool Valid(string? s)=>s is {Length:>0 and <=60} && s.Trim()==s && !s.Any(c=>char.IsControl(c)||char.GetUnicodeCategory(c)==System.Globalization.UnicodeCategory.Format);
    public bool Taken(string s,Guid? except=null)=>Items.Any(x=>x.Key!=except && x.Title.Equals(s,StringComparison.OrdinalIgnoreCase));
    public void Save(string name,Profile data,Guid? replace=null)
    {
        if(!Valid(name)||Taken(name,replace)||data.Version!=1||data.Settings.Count==0||replace.HasValue&&!Items.Any(i=>i.Key==replace))
            throw new InvalidDataException();
        var entry=new SavedProfile(replace??Guid.NewGuid(),name,DateTimeOffset.Now,new(1,new(data.Settings)));
        Write(Items.Where(p=>p.Key!=replace).Prepend(entry).ToList());
    }
    public void Remove(Guid key) => Write(Items.Where(p=>p.Key!=key).ToList());
    void Write(List<SavedProfile> next)
    {
        if(ReadError || next.Count>100)throw new InvalidDataException();
        if(file!=null)Files.Save(file,next);
        Items=next;
    }
}
partial class Shell
{
    readonly ProfileLibrary library;
    bool ReplacePlan()=>engine.Pending.Count==0||Ask(L("Replace your pending changes?","Înlocuiești modificările în așteptare?"));
    string ListNames(IEnumerable<string> ids) => string.Join("\n",ids.Select(id=>"•  "+(engine.Index.TryGetValue(id,out var item)?item.Title(ro):id)));
    void SaveLocal(Profile profile,SavedProfile? original=null)
    {
        if(profile.Settings.Count==0){Tell(L("No explicit on/off values to save.","Nu există valori explicite de salvat."));return;}
        if(library.ReadError || original==null&&library.Items.Count>=100)
        { Tell(L("The library is unreadable or full. Export to JSON to keep this selection.","Biblioteca nu poate fi citită sau este plină. Exportă selecția în JSON."));return; }
        var title=GetName(original==null?L("Save profile","Salvează profilul"):L("Rename profile","Redenumește profilul"),original?.Title,
            s=>!ProfileLibrary.Valid(s)?L("Enter a valid name.","Introdu un nume valid."):
               library.Taken(s,original?.Key)?L("This name is already used.","Acest nume este deja folosit."):null);
        if(title==null)return;
        try
        {
            library.Save(title,profile,original?.Key);
            if(page=="Profiles")Go("Profiles",true,true);
            else Tell(L("Profile saved in Profiles.","Profilul a fost salvat în Profiluri."));
        }
        catch{Tell(L("Profile could not be saved.","Profilul nu a putut fi salvat."));}
    }
    void ExportJson(Profile data)
    {
        if(demo)return;
        if(data.Settings.Count==0){Tell(L("No explicit on/off values.","Nicio valoare explicită."));return;}
        var dlg=new SaveFileDialog{FileName="Luma-profile.json",Filter="JSON (*.json)|*.json",DefaultExt=".json"};
        if(dlg.ShowDialog(this)!=true)return;
        try
        {
            var folder=Path.GetFullPath(Files.Root).TrimEnd('\\')+"\\";
            if(Path.GetFullPath(dlg.FileName).StartsWith(folder,StringComparison.OrdinalIgnoreCase) ||
               !Path.GetExtension(dlg.FileName).Equals(".json",StringComparison.OrdinalIgnoreCase))
            {Tell(L("Choose a .json file outside Luma’s data folder.","Alege un fișier .json în afara folderului de date Luma."));return;}
            Files.Save(dlg.FileName,data);
        }catch{Tell(L("Export failed.","Exportul a eșuat."));}
    }
    void LoadPlan(Profile profile, string title)
    {
        if(engine.Elevated){Tell(L("Run as a standard user.","Deschide ca utilizator standard."));return;}
        engine.Refresh();
        PlanAnalysis plan;
        try{plan=engine.Analyze(profile);}
        catch{Tell(L("Invalid or incompatible profile. No changes staged.","Profil nevalid sau incompatibil. Nu s-a pregătit nicio modificare."));return;}
        var header=T($"{plan.Changes.Count}  "+L("changes","modificări")+"     /     "+plan.Matching.Count+"  "+L("already match","deja conforme"),15,Mint,true,13);
        var body=V(header);
        if(plan.Unavailable.Count+plan.Unknown.Count>0)
        {
            var ids=plan.Unavailable.Concat(plan.Unknown).Take(25);
            body.Children.Add(Notice(L("Skipped because unavailable or unknown","Omise deoarece sunt indisponibile sau necunoscute")+"  ·  "+
                (plan.Unavailable.Count+plan.Unknown.Count)+"\n"+ListNames(ids),true));
        }
        if(plan.Changes.Count==0)
        {
            body.Children.Add(T(L("No differences to stage. Your current plan is unchanged.","Nu există diferențe de pregătit. Planul curent rămâne neschimbat."),14,Muted));
            Modal(title,body);return;
        }
        if(engine.Pending.Count>0)body.Children.Add(Notice(L("Continuing will replace your pending plan.","Continuarea înlocuiește planul în așteptare."),true));
        body.Children.Add(T(L("Select what to include. No settings are applied at this step.","Selectează ce dorești să incluzi. Acest pas nu aplică nicio setare."),13,Muted,false,12));
        var selected=new Dictionary<string,bool>(plan.Changes);
        var boxes=new List<CheckBox>();
        var error=T("",13,Amber);
        body.Children.Add(Space(H(Btn(L("All","Toate"),()=>boxes.ForEach(b=>b.IsChecked=true)),Space(Btn(L("None","Niciuna"),()=>boxes.ForEach(b=>b.IsChecked=false)),8)),0,0,0,12));
        foreach(var (id,flag) in plan.Changes)
        {
            var t=engine.Index[id];
            var text=V(T(t.Title(ro),14,Txt,true,4),T(t.Info(ro),13,Muted,false,5),
                T(State(t,engine.Current[id])+"   →   "+State(t,t.Target(flag))+"     /     "+Risk(t)+"     /     "+WhenEffective(t),12,t.Risk>0?Amber:Mint));
            var box=new CheckBox{IsChecked=true,VerticalAlignment=VerticalAlignment.Center};
            AutomationProperties.SetName(box,t.Title(ro));
            box.Checked+=(_,_)=>{selected[id]=flag;error.Text="";};
            box.Unchecked+=(_,_)=>selected.Remove(id);
            boxes.Add(box);
            body.Children.Add(Box(Row(text,null,Space(box,2,0,13)),pad:13,radius:9,bottom:6));
        }
        body.Children.Insert(1,error);
        if(!Modal(title,body,L("Review selection","Verifică selecția"),valid:()=>{
            if(selected.Count>0)return true;
            error.Text=L("Select at least one setting.","Alege cel puțin o setare.");
            boxes.First().Focus();return false;
        },width:685))return;
        try
        {
            engine.Import(new(1,selected));
            Go("Review");
        }
        catch{Tell(L("This selection is unavailable.","Selecția este indisponibilă."));}
    }
    FrameworkElement Profiles()
    {
        var panel=V(Intro(L("Compare a profile with this account, choose differences, then review the final plan.","Compară un profil cu acest cont, alege diferențele și verifică planul final.")));
        void Add(string key,string title,string desc,string icon,string color)
        {
            var items=Catalog.All.Where(t=>t.Profiles.Split(',',StringSplitOptions.TrimEntries).Contains(key)).ToDictionary(t=>t.Id,t=>true);
            if(items.Count==0)return;
            int changes=items.Count(pair=>engine.Current[pair.Key] is Value v && engine.Index[pair.Key].Matches(v)!=pair.Value);
            var left=Space(IconBox(icon,color,"#24303B",22),0,0,16);
            var inspect=Btn(L("Compare","Compară")+"  ·  "+changes,()=>LoadPlan(new(1,items),title));
            panel.Children.Add(Box(Row(V(T(title,17,Txt,true,5),T(desc,14,Muted)),Space(inspect,20),left)));
        }
        Add("Balanced",L("Balanced","Echilibrat"),L("Show extensions and folder conflicts, and limit promotions.","Arată extensiile și conflictele de foldere și limitează promovările."),"\uE9D9",Mint);
        Add("Gaming",L("Gaming","Jocuri"),L("Game Mode, background capture, transparency, mouse, keyboard shortcuts and call volume.","Modul Joc, capturile în fundal, transparența, mouse-ul, scurtăturile tastaturii și volumul la apeluri."),"\uE7FC",Purple);
        Add("Privacy",NameOf("Privacy"),L("Limit personalized suggestions and recorded activity.","Limitează sugestiile personalizate și activitatea înregistrată."),"\uE72E",Blue);
        Add("Minimal",L("Minimal","Minimalist"),L("Simplify Start, the taskbar and File Explorer.","Simplifică meniul Start, bara de activități și Explorer."),"\uE790",Amber);
        panel.Children.Add(Section(L("My profiles","Profilurile mele")));
        if(library.ReadError)panel.Children.Add(Notice(L("Profile library could not be read. Existing data was left intact.","Biblioteca de profiluri nu a putut fi citită. Datele au fost păstrate."),true));
        var actions=new WrapPanel();
        void ActionButton(Button b){actions.Children.Add(Space(b,0,0,8,6));}
        ActionButton(Primary(L("Save current values","Salvează valorile curente"),()=>{engine.Refresh();SaveLocal(engine.Export(false));}));
        if(engine.Pending.Count>0&&engine.UndoOf=="")
            ActionButton(Btn(L("Save pending only","Salvează doar planul"),()=>SaveLocal(engine.PendingProfile())));
        var export=Btn(L("Export JSON","Exportă JSON"),()=>{engine.Refresh();ExportJson(engine.Export());});
        var import=Btn(L("Import JSON","Importă JSON"),()=>{
            if(demo)return;
            var dlg=new OpenFileDialog{Filter="JSON (*.json)|*.json"};
            if(dlg.ShowDialog(this)==true)try{LoadPlan(Files.Load<Profile>(dlg.FileName),L("Imported profile","Profil importat"));}
            catch{Tell(L("Cannot read this profile. Use a Luma JSON file with unique fields.","Nu pot citi profilul. Folosește un fișier JSON Luma cu câmpuri unice."));}
        });
        export.IsEnabled=import.IsEnabled=!demo;
        ActionButton(export);ActionButton(import);
        panel.Children.Add(Box(V(T(L("Save explicit On and Off values in your local library. JSON export includes pending choices. Defaults, custom values and unavailable settings are skipped.",
            "Salvează valorile explicite Activ și Inactiv în biblioteca locală. Exportul JSON include alegerile în așteptare. Valorile implicite, personalizate și indisponibile sunt omise."),14,Muted,false,14),actions)));
        foreach(var saved in library.Items)
        {
            var extra=H(Btn(L("Compare","Compară"),()=>LoadPlan(saved.Data,saved.Title)),
                IconBtn("\uE70F",L("Rename","Redenumește"),()=>SaveLocal(saved.Data,saved)),
                IconBtn("\uE74E",L("Export profile","Exportă profilul"),()=>ExportJson(saved.Data)),
                IconBtn("\uE74D",L("Remove profile","Elimină profilul"),()=>{
                    if(!Ask(L("Remove this saved profile? Windows settings will stay unchanged.","Elimini profilul salvat? Setările Windows rămân neschimbate.")+"\n\n"+saved.Title))return;
                    try{library.Remove(saved.Key);Go("Profiles",true,true);}catch{Tell(L("Could not remove profile.","Profilul nu a putut fi eliminat."));}
                }));
            extra.Children[2].IsEnabled=!demo;
            panel.Children.Add(Box(Row(V(T(saved.Title,16,Txt,true,4),T(saved.Written.LocalDateTime.ToString("g")+"    ·    "+saved.Data.Settings.Count+L(" settings"," setări"),13,Muted)),extra)));
        }
        return panel;
    }
}
