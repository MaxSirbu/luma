#if QA
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Automation;
namespace Luma;
static partial class Quality
{
    sealed class ScriptedStore:IStore
    {
        public Simulation Memory=new();
        public Action<Tweak,Value>? OnWrite;
        public int Writes;
        public Value Read(Tweak t)=>Memory.Read(t);
        public void Write(Tweak t,Value v)
        {
            Memory.Write(t,v);Writes++;
            OnWrite?.Invoke(t,v);
        }
    }
    static void AdjustmentChecks()
    {
        var example=new ServiceItem("MapsBroker","Maps",null,"Stopped","Auto","","",true,true);
        Test(ServiceRules.Eligible(example),"optional service");
        foreach(var sample in new[]{
            example with{Name="RpcSs"},example with{Name="MapsBroker Foo"},
            example with{Name="MapsBroker\""},example with{Name="MapsBroker -x"},
            example with{RequiredBy="App"},example with{DependencyList=false},example with{RequiredBy=null},
            example with{State="Running"},example with{State="Pause Pending"},example with{DelayedAutoStart=null},
            example with{StartMode="System"}})
        {
            Test(!ServiceRules.Eligible(sample),"deny service operations");
            RequireFailure(()=>ServiceRules.Arguments(sample,"Disabled",false),"invalid target");
        }
        foreach(var name in ServiceRules.Optional)
        {
            var service=example with{Name=name};
            Test(ServiceRules.Arguments(service,"Manual",false)==$"config {name} start= demand","manual syntax");
            Test(ServiceRules.Arguments(service,"Disabled",false)==$"config {name} start= disabled","disabled syntax");
            var manual=service with{StartMode="Manual"};
            Test(ServiceRules.Arguments(manual,"Delayed",true)==$"config {name} start= delayed-auto","recover delay");
            RequireFailure(()=>ServiceRules.Arguments(manual,"Auto",false),"do not enable automatically");
            RequireFailure(()=>ServiceRules.Arguments(manual,"boot",false),"no boot arguments");
        }
        bool changed=false;
        string actual="Manual";
        Task<string?> Read()=>Task.FromResult<string?>(actual);
        Task<bool> Apply(){changed=true;actual="Disabled";return Task.FromResult(true);}
        string Run(AdjustmentLog log,string value="Manual")=>log.Execute("Service/Fax",value,"Disabled",Read,Apply).GetAwaiter().GetResult();
        var faulty=new AdjustmentLog(null,_=>throw new IOException());
        Test(Run(faulty)=="Blocked"&&!changed,"service backup required");
        var log=new AdjustmentLog(null);
        Test(Run(log,"Automatic")=="Conflict"&&!changed,"cannot replay stale plan");
        Test(Run(log)=="Applied"&&changed&&log.Recent("Service/Fax","Disabled")?.Before=="Manual","verified service change");
        Test(log.Recent("Service/Fax","Auto")==null,"foreign mode conflicts");
        Test(log.Execute("Service/Fax","Disabled","Manual",Read,()=>Task.FromResult(false)).Result=="Failed","canceled UAC");
        Test(log.Recent("Service/Fax","Disabled")?.Before=="Manual","recover prior after cancellation");
        actual="Manual";
        var inconsistent=new AdjustmentLog(null);
        var status=inconsistent.Execute("Power","Manual","Target",Read,()=>{actual="ThirdParty";return Task.FromResult(true);}).Result;
        Test(status=="Unverified"&&inconsistent.Recent("Power",actual)==null,"postcondition mismatch");
        actual="Manual";
        var interrupted=new AdjustmentLog(null,entries=>{if(entries[0].Result!="Prepared")throw new IOException();});
        Test(Run(interrupted)=="Unfinalized"&&interrupted.Recent("Service/Fax","Disabled")?.Result=="Prepared","interrupted result");
        actual="Manual";
        var settled=new AdjustmentLog(null);
        _=settled.Execute("Service/Fax","Manual","Disabled",Read,()=>{actual="Foreign";return Task.FromResult(true);}).Result;
        Test(settled.Unresolved.Count()==1,"unknown result listed");
        actual="Manual";
        Test(Run(settled)=="Applied"&&!settled.Unresolved.Any(),"later success settles the notice");
    }
    static void BackupChecks(string dir)
    {
        var usable=Catalog.All.Where(t=>t.Supports(26100)).ToArray();
        var one=usable.First(t=>t.Id=="extensions");var two=usable.First(t=>t.Id=="hidden");var three=usable.First(t=>t.Id!=one.Id&&t.Id!=two.Id);
        var storage=new ScriptedStore();
        var custom=two.On is int?Value.From(777):Value.From("custom");
        storage.Memory.Data[two.Id]=custom;
        var e=new Engine(storage);
        e.Backups.FailInTest=true;
        e.Stage(one,true);
        Test(e.Commit()=="Blocked"&&storage.Writes==0&&e.Entries.Count==0&&e.Pending.Count==1,"no backup, no write");
        e.Backups.FailInTest=false;
        e.Stage(two,true);
        Test(e.Commit("Created")=="Applied","change with backup");
        var b=e.Backups.Items.Single();
        Test(b.Changes.Count==2&&b.State.Count==usable.Length&&b.Reason=="Apply"&&b.Point=="Created"&&b.Key==e.Entries[0].Key,"backup content");
        Test(b.State.Single(s=>s.Id==one.Id).Data==Value.Missing&&b.State.Single(s=>s.Id==two.Id).Data==custom,"values from before the change");
        e.Stage(three,true);
        Test(e.Commit()=="Applied"&&e.Backups.Items.Count==2,"second change");
        Test(e.InspectBackup(b).Changes.Count==3&&e.InspectBackup(b,true).Changes.Count==2,"full and limited restore");
        e.PreviewBackup(b,true);
        RequireFailure(()=>e.Stage(three,false),"restore plan is not mixed");
        Test(e.Commit()=="Applied"&&storage.Read(one)==Value.Missing&&storage.Read(two)==custom&&storage.Read(three)==three.Target(true),"limited restore");
        Test(e.Backups.Items[0].Reason=="Restore","a restore is backed up");
        e.PreviewBackup(e.Backups.Items[0]);
        Test(e.Commit()=="Applied"&&storage.Read(one)==one.Target(true)&&storage.Read(two)==two.Target(true),"restore undone");
        e.PreviewBackup(b);
        Test(e.Commit()=="Applied"&&storage.Read(three)==Value.Missing&&storage.Read(two)==custom,"full restore");
        Test(e.InspectBackup(b).Changes.Count==0&&e.InspectBackup(b).Restored.Count==usable.Length,"backup matches");
        var refused=new Engine(new ScriptedStore(),testJournal:_=>throw new IOException());
        refused.Stage(one,true);
        Test(refused.Commit()=="Blocked"&&refused.Backups.Items.Count==0,"unused backup removed");
        // Files on disk
        string folder=Path.Combine(dir,"backups-"+Guid.NewGuid().ToString("N"));
        var disk=new BackupLibrary(folder,e.ValidateBackup);
        disk.Add(b);disk.Add(b with{Key=Guid.NewGuid().ToString("N"),Time=b.Time.AddSeconds(5),Reason="Manual",Changes=[]});
        var again=new BackupLibrary(folder,e.ValidateBackup);
        Test(again.Items.Count==2&&again.Unreadable==0&&again.Items[0].Reason=="Manual"&&again.Items[1].State.SequenceEqual(b.State)&&again.Items[1].Changes.SequenceEqual(b.Changes),"backups reopened, newest first");
        File.WriteAllText(Path.Combine(folder,"9999-broken.json"),"{");
        File.Copy(Path.Combine(folder,BackupLibrary.FileName(again.Items[1])),Path.Combine(folder,"0001-copy.json"));
        var partial=new BackupLibrary(folder,e.ValidateBackup);
        Test(partial.Items.Count==2&&partial.Unreadable==2&&Directory.GetFiles(folder).Length==4,"damaged files are reported and kept");
        partial.Remove(partial.Items[0]);
        Test(partial.Items.Count==1&&Directory.GetFiles(folder).Length==3,"only the chosen backup is deleted");
        RequireFailure(()=>partial.Remove(again.Items[0]),"foreign backup");
        RequireFailure(()=>e.InspectBackup(again.Items[1] with{Point=""}),"unlisted backup");
        foreach(var bad in new[]{b with{Version=2},b with{Key="..\\x"},b with{Reason="Other"},b with{State=[]},b with{State=[b.State[0],b.State[0]]},
            b with{State=b.State.Select(s=>s.Id==one.Id?s with{Data=new("Foreign","1")}:s).ToList()},
            b with{Changes=[b.Changes[0],b.Changes[0]]},b with{Changes=[b.Changes[0] with{Id="not-in-state"}]}})
            RequireFailure(()=>e.ValidateBackup(bad),"invalid backup");
        var moved=b with{Key=Guid.NewGuid().ToString("N"),State=b.State.Select(s=>s.Id==two.Id?s with{Address=@"HKCU\old\place"}:s).ToList()};
        e.Backups.Add(moved);
        Test(e.InspectBackup(moved).Conflicts.SequenceEqual([two.Id]),"moved setting skipped");
        Test(RestorePoint.Decode(10)=="Created"&&RestorePoint.Decode(11)=="Recent"&&RestorePoint.Decode(21)=="Disabled"&&RestorePoint.Decode(0)=="Failed"&&RestorePoint.Decode(1)=="Failed","restore point result");
        Test(!RestorePoint.Script.Contains('"')&&RestorePoint.Arguments.Length<8000,"restore point command");
    }
    static void FaultTests(string dir)
    {
        var one=Catalog.All.First(t=>t.Id=="extensions");
        var two=Catalog.All.First(t=>t.Id=="hidden");
        var storage=new ScriptedStore();
        var engine=new Engine(storage,testJournal:e=>throw new IOException("simulated full volume"));
        engine.Stage(one,true);
        Test(engine.Commit()=="Blocked" && storage.Writes==0 && engine.Entries.Count==0 && engine.Pending.Count==1,"mandatory prewrite backup");
        var journal=new List<Entry>();
        engine=new Engine(storage,testJournal:e=>{if(e.Status!="Prepared")throw new IOException("simulated failure finalizing");journal.Add(e);});
        engine.Stage(one,true);engine.Stage(two,true);
        Test(engine.Commit()=="Unfinalized"&&journal.Count==1&&journal[0].Status=="Prepared"&&engine.Entries.Single().Changes.Count==2,"recovery journal");
        Test(storage.Read(one)==one.Target(true),"applied before finalization failed");
        Test(engine.LastOutcome=="Applied","write result survives a history failure");
        var e2=new Engine(storage);
        e2.Entries.Add(journal[0]);
        storage.Memory.Data[one.Id]=one.Target(false);
        var analysis=e2.InspectRestore(journal[0]);
        Test(analysis.Conflicts.SequenceEqual(new[]{one.Id})&&analysis.Changes.Keys.SequenceEqual(new[]{two.Id}),"safe subset");
        RequireFailure(()=>e2.RestorePreview(journal[0],[one.Id]),"reject affected subset");
        e2.RestorePreview(journal[0],[two.Id]);
        Test(e2.Pending.Single().Key==two.Id&&e2.UndoOf==journal[0].Key,"selected preview");
        RequireFailure(()=>e2.Stage(one,true),"undo cannot mix a new target");
        Test(e2.Commit()=="Applied"&&storage.Read(one)==one.Target(false)&&storage.Read(two)==Value.Missing,"selective undo");
        var old=journal[0] with {Changes=[journal[0].Changes[0] with {Address=@"HKCU\obsolete\value"}]};
        e2.Entries.Add(old);
        Test(e2.InspectRestore(old).Conflicts.Count==1,"moved setting");
        RequireFailure(()=>e2.ValidateEntry(old with {Key="not-an-entry"}),"entry ID");
        RequireFailure(()=>e2.ValidateEntry(old with {Changes=[old.Changes[0],old.Changes[0]]}),"duplicate record");
        RequireFailure(()=>e2.ValidateEntry(journal[0] with {Changes=[journal[0].Changes[0] with {Before=new Value("Foreign","A")}]}),"wrong before kind");
        RequireFailure(()=>e2.ValidateEntry(journal[0] with {Changes=[journal[0].Changes[0] with {After=Value.From(999)}]}),"unrecognized target");
        storage=new();
        engine=new Engine(storage);
        storage.OnWrite=(t,v)=>{if(t==two&&v==two.Target(false))storage.Memory.Data[one.Id]=Value.From(42);};
        engine.Stage(one,true);engine.Stage(two,false);
        Test(engine.Commit()=="Partial"&&storage.Read(one)==Value.From(42)&&storage.Read(two)==Value.Missing&&engine.LastProblem==one.Id,"foreign writes preserved");
        storage=new();
        engine=new Engine(storage);
        storage.OnWrite=(t,v)=>{if(v!=Value.Missing)throw new IOException("after write");};
        engine.Stage(one,true);
        Test(engine.Commit()=="RolledBack" && storage.Read(one)==Value.Missing,"after-write failure");
        storage.OnWrite=null;
        engine.Stage(one,true);engine.Stage(two,true);
        storage.Memory.Data[one.Id]=one.Target(false);
        engine.Refresh();
        Test(engine.Conflicts().Single()==one.Id,"detect changed since staged");
        engine.Drop(engine.Conflicts());
        Test(engine.PendingProfile().Settings.Single().Key==two.Id,"conflict removed");
        Test(engine.Export(false).Settings.Count==1&&engine.Export().Settings.Count==2,"live vs prospective export");
        var plan=engine.Analyze(new(1,new(){[one.Id]=false,[two.Id]=true,["old-option"]=true}));
        Test(plan.Matching.Count==1 && plan.Changes.Count==1 && plan.Unknown.Single()=="old-option","profile preview groups");
        RequireFailure(()=>engine.Import(new(1,new(){[two.Id]=true,["old-option"]=true})),"reject unknown direct profile");
        Test(engine.Pending.Count==1,"failed import preserves plan");
        RequireFailure(()=>engine.Analyze(new(1,new(){[@"HKCU\Run"]=true})),"reject paths");
        RequireFailure(()=>engine.Analyze(new(0,new(){["a"]=true})),"old format");
        var path=Path.Combine(dir,"test-profile-"+Guid.NewGuid().ToString("N")+".json");
        var library=new ProfileLibrary(path);
        var p=engine.PendingProfile();
        library.Save("Seară",p);p.Settings.Clear();
        Test(library.Items.Single().Data.Settings.Count==1,"saved snapshot does not share references");
        var item=new ProfileLibrary(path).Items.Single();
        Test(item.Title=="Seară" && item.Data.Settings[two.Id],"library reopened");
        RequireFailure(()=>library.Save("seară",item.Data),"duplicate names");
        RequireFailure(()=>library.Save("x\u202Eabc",item.Data),"reject control markers");
        library.Save("Gaming 2",item.Data,item.Key);
        Test(new ProfileLibrary(path).Items.Single().Key==item.Key,"rename preserves id");
        library.Remove(item.Key);
        Test(new ProfileLibrary(path).Items.Count==0,"library removal");
        File.WriteAllText(path,"not valid");
        var broken=new ProfileLibrary(path);
        RequireFailure(()=>broken.Save("ABC",item.Data),"corruption not overwritten");
        Test(File.ReadAllText(path)=="not valid","existing file kept");
        foreach(var json in new[]{
            "{\"Version\":1,\"Settings\":{\"a\":true,\"a\":false}}",
            "{\"Version\":1,\"Version\":1,\"Settings\":{\"a\":true}}",
            "{\"Version\":1,\"Settings\":{\"a\":true},\"Command\":\"x\"}",
            "{\"Version\":1,\"Settings\":{\"a\":\"true\"}}"})
        {
            File.WriteAllText(path,json);
            RequireFailure(()=>Files.Load<Profile>(path),"strict JSON");
        }
    }
}
partial class Shell
{
    static IEnumerable<DependencyObject> Visuals(DependencyObject root)
    {
        yield return root;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
            foreach(var child in Visuals(VisualTreeHelper.GetChild(root,i)))yield return child;
    }
    internal void CheckCompact(string dir)
    {
        layout.Background=B(Bg);
        foreach(var p in pages.Keys.Where(id=>id!="Search"))
        {
            Go(p);
            var image=Quality.Render(layout,805,575);
            File.WriteAllBytes(Path.Combine(dir,"small-"+p+".png"),image);
            Quality.Test(compact&&rail.ActualWidth<80&&scroll.ViewportWidth>=720,"compact geometry "+p);
        }
    }
    internal void CheckInteractions()
    {
        if(!demo)throw new InvalidOperationException();
        void Layout()
        {
            layout.Measure(new Size(1120,760));
            layout.Arrange(new Rect(0,0,1120,760));layout.UpdateLayout();
        }
        void Click(string name)
        {
            Layout();
            var button=Visuals(layout).OfType<Button>().First(b=>b.IsEnabled&&
                (AutomationProperties.GetName(b)==name||b.Content as string==name));
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,button));Layout();
        }
        var initial=engine.Current["extensions"];
        Click(NameOf("Personalization"));
        Quality.Test(page=="Personalization","nav action");
        Click(L("Add to favorites","Adaugă la favorite"));
        Click(NameOf("Favorites"));
        Quality.Test(page=="Favorites"&&Favorite("extensions"),"saved favorites");
        Click(L("On","Activ"));
        Quality.Test(engine.Pending.ContainsKey("extensions")&&engine.Current["extensions"]==initial,"UI staging");
        review.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,review));Layout();
        Quality.Test(page=="Review","review action");
        ConfirmInTest=_=>false;
        Click(L("Simulate","Simulează"));
        Quality.Test(engine.Pending.Count==1&&engine.Entries.Count==0,"cancel action");
        ConfirmInTest=_=>true;
        Click(L("Simulate","Simulează"));
        Quality.Test(page=="History"&&engine.Entries.Count==1&&engine.Pending.Count==0,"simulation committed");
        Click(L("Preview restore","Verifică restaurarea"));
        Quality.Test(page=="Review"&&engine.Pending.Count==1&&engine.UndoOf!="","restore selected");
        Click(L("Simulate","Simulează"));
        Quality.Test(engine.Current["extensions"]==initial&&engine.Entries.Count==2,"restored in simulation");
        Quality.Test(MatchTerm("Confidențialitate","confidentialitate"),"accent-insensitive");
        search.Text="explorer";
        Layout();
        Quality.Test(page=="Search","search results");
        search.Clear();Layout();
        Quality.Test(page=="History","clear search");
        Click(NameOf("Settings"));bool current=ro;
        Click(ro?"English":"Română");
        Quality.Test(current!=ro&&page=="Settings","language change");
        Click(NameOf("Performance"));
        Click(L("View plans","Vezi planuri"));
        Click(L("Activate","Activează"));
        Quality.Test(demoPlan==PowerSettings.Efficiency,"power selection");
        Click(L("Restore","Restaurare"));
        Quality.Test(demoPlan==PowerSettings.Balanced,"power restore");
        Click(NameOf("Services"));
        Click("Manual");
        Quality.Test(demoServiceState["MapsBroker"]=="Manual","service selection");
        Click(L("Restore  ·  Automatic (delayed)","Restaurare  ·  Automat (întârziat)"));
        Quality.Test(demoServiceState["MapsBroker"]=="Delayed","service restore");
        // Backups and restore point choices
        Click(NameOf("Storage"));
        Quality.Test(page=="Storage","storage page");
        Click(L("Reload sample","Reîncarcă exemplul"));
        engine.Clear();
        var single=engine.Index.Values.First(t=>t.Risk==0&&engine.Current[t.Id]==Value.Missing);
        engine.Stage(single,true);Go("Review");
        Quality.Test(!PointWanted,"small change needs no restore point");
        Click(L("Create","Creează"));Quality.Test(PointWanted,"restore point chosen");
        Click(L("Skip","Fără"));Quality.Test(!PointWanted,"restore point skipped");
        engine.Clear();pointChoice=null;
        engine.Stage(engine.Index.Values.First(t=>t.Risk>0&&engine.Current[t.Id]==Value.Missing),true);
        Quality.Test(PointWanted,"sensitive change suggests a restore point");
        engine.Clear();
        foreach(var t in engine.Index.Values.Where(t=>t.Risk==0&&engine.Current[t.Id]==Value.Missing).Take(LargePlan))engine.Stage(t,true);
        Quality.Test(engine.Pending.Count==LargePlan&&PointWanted,"large change suggests a restore point");
        var saved=engine.Backups.Items.Count;
        Go("Review");Click(L("Simulate","Simulează"));
        Quality.Test(page=="History"&&engine.Backups.Items.Count==saved+1&&engine.Backups.Items[0].Point=="Created","backup listed");
        Click(NameOf("Backups"));
        Click(L("Never","Niciodată"));Quality.Test(prefs.RestorePoints=="Never","policy saved");
        engine.Stage(engine.Index.Values.First(t=>t.Risk>0&&engine.Current[t.Id]==Value.Missing),true);
        Quality.Test(!PointWanted,"policy respected");engine.Clear();
        Click(L("Large or sensitive changes","Modificări multe sau sensibile"));
        Click(L("Back up settings now","Salvează setările acum"));
        Quality.Test(engine.Backups.Items.Count==saved+2&&engine.Backups.Items[0].Reason=="Manual","manual backup");
        var target=engine.Backups.Items[1];string stamp=target.Time.LocalDateTime.ToString("d")+"   "+target.Time.LocalDateTime.ToString("T");
        Click(L("Show changed settings","Arată setările schimbate")+" "+stamp);
        Click(L("Restore only these","Restaurează doar aceste setări"));
        Quality.Test(page=="Review"&&engine.Pending.Count==LargePlan&&!PointWanted,"backup opens review");
        Click(L("Simulate","Simulează"));
        Quality.Test(target.Changes.All(c=>engine.Current[c.Id]==c.Before),"backup restored");
        Click(NameOf("Backups"));
        saved=engine.Backups.Items.Count;ConfirmInTest=_=>false;
        var first=engine.Backups.Items[0].Time.LocalDateTime;
        Click(L("Delete backup","Șterge copia")+" "+first.ToString("d")+"   "+first.ToString("T"));
        Quality.Test(engine.Backups.Items.Count==saved,"delete canceled");
        ConfirmInTest=_=>true;
        Click(L("Delete backup","Șterge copia")+" "+first.ToString("d")+"   "+first.ToString("T"));
        Quality.Test(engine.Backups.Items.Count==saved-1,"backup deleted");
        CheckDevicePages(Click);
        ConfirmInTest=null;
    }
}
#endif
