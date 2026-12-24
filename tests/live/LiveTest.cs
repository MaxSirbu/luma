// REAL system operations. Runs only inside the disposable QEMU guest: the guard below stops it everywhere else.
using System.Collections;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using Luma;
using Microsoft.Win32;
static class LiveTest
{
    const BindingFlags Any=BindingFlags.Static|BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
    static void Say(string s)=>Console.WriteLine(s);
    static async Task<object?> Call(Type t,string name,params object?[] args)
    {
        var r=t.GetMethod(name,Any)!.Invoke(null,args);
        if(r is not Task task)return r;
        await task;return task.GetType().GetProperty("Result")?.GetValue(task);
    }
    static object? Get(object o,string p)=>o.GetType().GetProperty(p,Any)!.GetValue(o);
    [STAThread]
    static int Main(string[] a)
    {
        Console.OutputEncoding=Encoding.UTF8;
        using(var bios=Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS"))
            if(bios?.GetValue("SystemProductName") as string!="Luma-Isolated-QA"||Environment.MachineName!="LUMA-TEST-VM"){Say("REFUSED: not the lab VM");return 99;}
        try{Task.Run(()=>Run(a[0])).GetAwaiter().GetResult();Say("OK "+a[0]);return 0;}
        catch(Exception e){Say("FAIL "+a[0]+" "+e);return 1;}
    }
    static async Task Run(string what)
    {
        if(what=="tweaks")
        {
            var e=new Engine();Say($"build {e.Build} elevated {e.Elevated} unreadable {e.Unreadable}");
            var usable=e.Index.Values.Where(t=>t.Supports(e.Build)).ToArray();
            int ok=0;var bad=new List<string>();
            foreach(var t in usable)
            {
                if(e.Current[t.Id] is not Value before){bad.Add(t.Id+":unavailable");continue;}
                bool good=true;
                foreach(bool on in new[]{true,false})
                {
                    e.Refresh();e.Stage(t,on);
                    if(e.Pending.Count==0)continue;
                    var s=e.Commit();
                    if(s!="Applied"||e.Store.Read(t)!=t.Target(on)){bad.Add($"{t.Id}:{on}:{s}");good=false;}
                    if(s!="Applied")continue;
                    e.RestorePreview(e.Entries.First());s=e.Commit();
                    if(s!="Applied"||e.Store.Read(t)!=before){bad.Add($"{t.Id}:undo:{s}");good=false;}
                }
                if(good)ok++;
            }
            Say($"catalog {e.Index.Count}, supported {usable.Length}, real apply+undo ok {ok}, problems: {string.Join(", ",bad)}");
            e.Refresh();foreach(var t in usable.Where(t=>t.Profiles.Contains("Privacy")))e.Stage(t,true);
            int n=e.Pending.Count;Say($"privacy profile {n} changes: {e.Commit()}");
            var again=new Engine();Say($"history reloaded {again.Entries.Count}, unreadable {again.Unreadable}");
            again.RestorePreview(again.Entries.First());Say("profile undo after restart: "+again.Commit());
            if(bad.Any(b=>!b.EndsWith(":unavailable")))throw new Exception("tweak failures");
        }
        else if(what=="backup")
        {
            var e=new Engine();var plan=e.Index.Values.Where(t=>t.Supports(e.Build)&&e.Current[t.Id]!=null&&e.Current[t.Id]!=t.Target(true)).Take(7).ToArray();
            var before=e.Current.Where(p=>p.Value!=null).ToDictionary(p=>p.Key,p=>p.Value);
            foreach(var t in plan)e.Stage(t,true);
            Say("apply: "+e.Commit());
            var again=new Engine();var b=again.Backups.Items[0];
            Say($"after restart: {again.Backups.Items.Count} backups, {again.Backups.Unreadable} unreadable, {b.Changes.Count} changes, {b.State.Count} values, {b.Time:O}");
            var extra=again.Index.Values.First(t=>t.Supports(e.Build)&&again.Current[t.Id]!=null&&again.Current[t.Id]!=t.Target(false)&&plan.All(p=>p.Id!=t.Id));
            again.Stage(extra,false);Say("later change: "+again.Commit());
            again.PreviewBackup(b);Say($"restore of {again.Pending.Count} values: "+again.Commit());
            again.Refresh();var wrong=before.Where(p=>again.Current[p.Key]!=p.Value).Select(p=>p.Key).ToArray();
            Say("different from the original state: "+wrong.Length+" "+string.Join(" ",wrong));
            Say("file "+new FileInfo(Directory.GetFiles(Path.Combine(Files.Root,"Backups")).Last()).Length+" bytes");
            if(wrong.Length>0||b.Changes.Count!=7||again.Backups.Unreadable>0)throw new Exception("backup");
        }
        else if(what=="point")Say("restore point: "+await RestorePoint.Create());
        else if(what=="service")
        {
            // Same path as the Services page: elevated sc.exe, then back to the first mode.
            async Task<ServiceItem> Now()=>(await LocalSystem.ReadServices()).Single(x=>x.Name=="MapsBroker");
            var s=await Now();string first=s.Mode;Say("MapsBroker "+first);
            Say("to Disabled: "+await ServiceRules.SetMode(s,"Disabled",false)+", now "+(s=await Now()).Mode);
            if(s.Mode!="Disabled")throw new Exception("service");
            Say("back: "+await ServiceRules.SetMode(s,first,true)+", now "+(s=await Now()).Mode);
            if(s.Mode!=first)throw new Exception("service restore");
        }
        else if(what=="read")
        {
            var clock=Stopwatch.StartNew();
            var parts=new (string,Func<Task<string>>)[]{
                ("services",async()=>{var s=await LocalSystem.ReadServices();return s.Length+" rows, eligible: "+string.Join(" ",s.Where(ServiceRules.Eligible).Select(x=>x.Name+"="+x.Mode))+"; names: "+string.Join(" ",s.Where(x=>x.Name.ToLower() is "mpssvc" or "netprofm").Select(x=>x.Name));}),
                ("power",()=>{var p=PowerSettings.Read();return Task.FromResult(p.Plans.Length+" plans: "+string.Join("; ",p.Plans.Select(x=>x.Name)));}),
                ("apps",async()=>{var s=(await Call(typeof(AppsPage),"Scan",false))!;return $"packages {((Array)Get(s,"Packages")!).Length} programs {((Array)Get(s,"Programs")!).Length} unavailable {Get(s,"PackagesUnavailable")} incomplete {Get(s,"Incomplete")}";}),
                ("startup",async()=>{var s=(await Call(typeof(AppsPage),"StartupScan",false))!;return ((Array)Get(s,"Entries")!).Length+" entries";}),
                ("storage",async()=>{var s=(await Call(typeof(StoragePage),"Scan",CancellationToken.None))!;return ((ICollection)Get(s,"Volumes")!).Count+" volumes";}),
                ("indicators",async()=>(await Call(typeof(StabilityPage),"ReadIndicators",CancellationToken.None))!.ToString()!),
                ("device",()=>{var t=typeof(Shell).Assembly.GetTypes().First(x=>x.GetMethod("Probe",Any)!=null);return Task.FromResult(t.GetMethod("Probe",Any)!.Invoke(null,[CancellationToken.None])?.ToString()??"null");}),
                ("winget",async()=>{try{return (string)(await Call(typeof(AppsPage),"WinGetPath",false,CancellationToken.None))!;}catch(Exception e){return "blocked: "+e.GetType().Name;}}),
            };
            var bad=0;
            foreach(var line in await Task.WhenAll(parts.Select(async p=>{try{return p.Item1+": "+await p.Item2();}catch(Exception e){Interlocked.Increment(ref bad);return p.Item1+": FAILED "+(e.InnerException??e);}})))Say(line);
            Say(clock.ElapsedMilliseconds+" ms");if(bad>0)throw new Exception(bad+" readers failed");
        }
        else if(what=="power")
        {
            var s=PowerSettings.Read();var next=s.Plans.FirstOrDefault(p=>p.Id!=s.Selected);
            if(next==null){Say("only one plan exists in this guest, switching not testable");return;}
            Say("switch "+PowerSettings.Apply(s.Selected,next.Id)+" -> "+(PowerSettings.Current()==next.Id));
            Say("restore "+PowerSettings.Apply(next.Id,s.Selected)+" -> "+(PowerSettings.Current()==s.Selected));
        }
        else if(what=="appx")
        {
            var t=typeof(AppsPage);var s=(await Call(t,"Scan",false))!;var all=(Array)Get(s,"Packages")!;
            var ready=all.Cast<object>().Where(p=>(bool)t.GetMethod("Ready",Any)!.Invoke(null,[p,all])!).ToArray();
            Say(ready.Length+" removable: "+string.Join(" ",ready.Select(p=>Get(p,"Name"))));
            if(ready.Length==0)return;
            var pick=ready.First();var args=t.GetMethod("Execute",Any)!.GetParameters().Select((p,i)=>i==0?false:i==1?pick:p.HasDefaultValue&&p.DefaultValue!=null?p.DefaultValue:p.ParameterType.IsValueType?Activator.CreateInstance(p.ParameterType):null).ToArray();
            Say("remove "+Get(pick,"Name")+": "+await Call(t,"Execute",args));
            var after=(Array)Get((await Call(t,"Scan",false))!,"Packages")!;
            if(after.Cast<object>().Any(p=>Equals(Get(p,"Name"),Get(pick,"Name"))))throw new Exception("still installed");
            Say($"verified absent, others kept: {all.Length} -> {after.Length}");
        }
        else if(what=="report")
        {
            var t=typeof(AppsPage);string dir=Path.Combine(Path.GetTempPath(),"luma-report"),real=Path.Combine(dir,"real"),link=Path.Combine(dir,"link");
            Directory.CreateDirectory(real);
            var mk=Process.Start(new ProcessStartInfo("cmd.exe",$"/c mklink /J \"{link}\" \"{real}\""){UseShellExecute=false})!;mk.WaitForExit();
            bool Ok(string p)=>(bool)t.GetMethod("LocalJson",Any)!.Invoke(null,[p,false])!;
            Say($"plain folder {Ok(Path.Combine(real,"a.json"))}, junction {Ok(Path.Combine(link,"a.json"))}");
            if(!Ok(Path.Combine(real,"a.json"))||Ok(Path.Combine(link,"a.json")))throw new Exception("location rule");
        }
        else if(what=="console")
        {
            foreach(var (file,args,expected) in new[]{("where.exe","nothing-here-zz",1),("where.exe","cmd.exe",0),("Dism.exe","/Online /Bad",-1)})
            {
                var p=Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"cmd.exe"),Shell.ConsoleArguments(file,args)){UseShellExecute=false,RedirectStandardInput=true,RedirectStandardOutput=true})!;
                bool early=p.WaitForExit(2500);
                p.StandardInput.WriteLine();var text=await p.StandardOutput.ReadToEndAsync();p.WaitForExit();
                using var direct=Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,file),args){UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true})!;
                await direct.StandardOutput.ReadToEndAsync();direct.WaitForExit();
                Say($"{file} {args}: exit {p.ExitCode}, direct {direct.ExitCode}, stayed open {!early}, output {text.Length} chars");
                if(early||p.ExitCode!=direct.ExitCode||text.Length<20||expected>=0&&p.ExitCode!=expected)throw new Exception("console wrapper");
            }
        }
        else if(what=="onedrive")
        {
            var s=DriveService.Scan(CancellationToken.None);
            Say($"registered {s.Registered} binary {s.Binary} running {s.Running} linked {s.Linked} issue {s.Issue} folder {s.FolderIssue} redirected '{s.Redirected}' others {s.OtherAccounts} canRemove {s.CanRemove} scope {(s.Setup==null?"-":s.Setup.Machine?"machine":"user")}");
            // Backup conflict, built from Luma's own key and a Run value in this throwaway profile.
            string cmd="\""+Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)+"\\Microsoft\\OneDrive\\OneDrive.exe\" /background";
            using(var run=Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))using(var saved=Registry.CurrentUser.CreateSubKey(@"Software\Luma\OneDriveRecovery"))
            {run.SetValue("OneDrive",cmd);saved.SetValue("OneDrive",cmd);}
            s=DriveService.Scan(CancellationToken.None);Say($"conflict {s.StartupConflict} discard offered {s.CanDiscard}");
            var r=await DriveService.Apply(s,DriveService.Operation.Discard);
            Say($"discard {r.Status}, run entry kept {r.State!.StartupPresent}, backup left {r.State.BackupPresent}");
            if(r.Status!=DriveService.Outcome.Done||!r.State.StartupPresent||r.State.BackupPresent)throw new Exception("discard");
            s=r.State;
            foreach(var p in Process.GetProcessesByName("OneDrive"))p.Kill();
            await Task.Delay(1500);s=DriveService.Scan(CancellationToken.None);
            if(s.CanRemove&&!s.Setup!.Machine){var u=await DriveService.Apply(s,DriveService.Operation.Uninstall);Say($"real uninstall {u.Status} exit {u.Exit}, client absent {u.State?.ClientAbsent}");s=u.State??s;if(u.Status!=DriveService.Outcome.Done)throw new Exception("uninstall");}
            if(s.CanClean){var c=await DriveService.Apply(s,DriveService.Operation.Clean);Say("clean stale startup "+c.Status);if(c.Status!=DriveService.Outcome.Done)throw new Exception("clean");}
            else Say("clean not offered");
        }
        else throw new ArgumentException(what);
    }
}
