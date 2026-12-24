using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace Luma;

record SavedValue(string Id,string Address,Value Data);
/// The value of every readable setting at one moment, plus the changes that were about to be made.
/// Key matches the history entry of the same operation. Point is the outcome of the Windows restore point.
record Backup(int Version,string Key,DateTimeOffset Time,string Reason,List<Change> Changes,List<SavedValue> State,string Point="");

/// One file per backup in %LocalAppData%\Luma11\Backups. Luma never deletes a backup on its own.
sealed class BackupLibrary
{
    internal const int Shown=1000;
    readonly string? folder;
    readonly List<Backup> items=new();
    public IReadOnlyList<Backup> Items=>items;
    public int Unreadable{get;private set;}
    public int Older{get;private set;}
#if QA
    internal bool FailInTest;
#endif
    public BackupLibrary(string? path,Action<Backup> validate)
    {
        folder=path;
        if(folder==null||!Directory.Exists(folder))return;
        try
        {
            var files=Directory.GetFiles(folder,"*.json").OrderDescending(StringComparer.Ordinal).ToArray();
            Older=Math.Max(0,files.Length-Shown);
            foreach(var f in files.Take(Shown))
            {
                try
                {
                    var b=Files.Load<Backup>(f);
                    validate(b);
                    if(Path.GetFileName(f)!=FileName(b)||items.Any(x=>x.Key==b.Key))throw new InvalidDataException();
                    items.Add(b);
                }
                catch{Unreadable++;}
            }
        }
        catch{Unreadable++;}
    }
    internal static string FileName(Backup b)=>b.Time.UtcTicks.ToString("D19")+"-"+b.Key+".json";
    public void Add(Backup b)
    {
#if QA
        if(FailInTest)throw new IOException();
#endif
        if(folder!=null)Files.Save(Path.Combine(folder,FileName(b)),b);
        items.Insert(0,b);
    }
    public void Remove(Backup b)
    {
        if(!items.Contains(b))throw new InvalidOperationException();
        if(folder!=null)File.Delete(Path.Combine(folder,FileName(b)));
        items.Remove(b);
    }
}

partial class Shell
{
    /// From this many settings on, one plan counts as a large change.
    internal const int LargePlan=5;
    bool? pointChoice;
    bool Sensitive=>engine.Pending.Keys.Any(id=>engine.Index[id].Risk>0);
    bool PointAvailable=>demo||RestorePoint.Available();
    bool PointSuggested=>PointAvailable&&prefs.RestorePoints switch{
        "Always"=>true,"Never"=>false,
        _=>engine.UndoOf==""&&(engine.Pending.Count>=LargePlan||Sensitive)};
    bool PointWanted=>pointChoice??PointSuggested;

    FrameworkElement SafetyCard()
    {
        var reason=!PointAvailable?L("System Protection is off, so Windows cannot create one. You can turn it on from Backups.","Protecția sistemului este oprită, deci Windows nu îl poate crea. O poți activa din Copii de siguranță."):
            prefs.RestorePoints=="Always"?L("Always on in Backups.","Activat permanent în Copii de siguranță."):
            Sensitive?L("Suggested because the plan includes a sensitive setting.","Recomandat, deoarece planul include o setare sensibilă."):
            engine.Pending.Count>=LargePlan&&engine.UndoOf==""?L("Suggested because many settings change at once.","Recomandat, deoarece se schimbă multe setări deodată."):
            engine.UndoOf!=""?L("Optional for a restore.","Opțional pentru o restaurare."):
            L("Optional for a small change.","Opțional pentru o modificare mică.");
        var choice=Choices(new[]{("no",L("Skip","Fără")),("yes",L("Create","Creează"))},PointWanted?"yes":"no",key=>{pointChoice=key=="yes";Go("Review",true,true);});
        choice.IsEnabled=PointAvailable;
        AutomationProperties.SetName(choice,L("Windows restore point","Punct de restaurare Windows"));
        return Box(V(
            Row(V(T(L("Settings backup","Copie a setărilor"),14,Txt,true,4),T(L("Saved automatically before the first write. Find it in Backups.","Se salvează automat înainte de prima scriere. O găsești în Copii de siguranță."),13,Muted)),T(L("Automatic","Automat"),13,Mint,true)),
            Space(Row(V(T(L("Windows restore point","Punct de restaurare Windows"),14,Txt,true,4),T(reason+(PointAvailable?" "+L("Asks for administrator permission and can take a minute.","Cere drepturi de administrator și poate dura un minut."):""),13,PointAvailable?Muted:Amber)),Space(choice,16)),0,14)),pad:15);
    }
    string PointText(string state)=>state switch{
        "Created"=>L("Restore point created","Punct de restaurare creat"),
        "Recent"=>L("Windows kept its restore point from the last 24 hours","Windows a păstrat punctul de restaurare din ultimele 24 de ore"),
        "Disabled"=>L("System Protection is off, so Windows cannot create restore points. Turn it on in Backups → Windows restore points.","Protecția sistemului este oprită, deci Windows nu poate crea puncte de restaurare. O poți activa din Copii de siguranță → Puncte de restaurare Windows."),
        "Canceled"=>L("The administrator request was canceled.","Cererea pentru drepturi de administrator a fost anulată."),
        "Failed"=>L("Windows did not create a restore point.","Windows nu a creat punctul de restaurare."),
        _=>""};
    /// Null means the user stopped the whole operation.
    async Task<string?> PreparePoint()
    {
        busyAdjustment=true;layout.IsEnabled=false;Cursor=System.Windows.Input.Cursors.Wait;
        string state;
        try{state=demo?"Created":await RestorePoint.Create();}
        finally{busyAdjustment=false;layout.IsEnabled=true;Cursor=null;}
        if(RestorePoint.Usable(state)){Log(PointText(state)+(demo?"  /  Demo":""));return state;}
        return Ask(PointText(state)+"\n\n"+L("Continue without a restore point?","Continui fără punct de restaurare?"))?state:null;
    }
    async Task ApplyPlan(string effects)
    {
        if(busyAdjustment||runningTool||AppsPage.IsBusy||DrivePage.IsBusy||engine.Pending.Count==0)return;
        var warnings=engine.Pending.Keys.Where(id=>engine.Index[id].Risk>0).ToList();
        var extra=warnings.Count==0?"":"\n\n"+L("Read the trade-offs before continuing","Verifică efectele înainte de continuare")+"\n"+ListNames(warnings);
        if(!Ask((demo?L("Simulate this plan?","Simulezi acest plan?"):L("Write the reviewed settings to your Windows account now?","Aplici acum setările verificate în contul tău Windows?"))+extra))return;
        string point="";
        if(PointWanted)
        {
            if(await PreparePoint() is not string made)return;
            point=made;
        }
        var state=engine.Commit(point);
        var issue=engine.LastProblem is string failed?"\n\n"+engine.Index[failed].Title(ro):"";
        var saved=state is "Blocked" or "Conflict"?"":"\n\n"+L("A backup from before the change is in Backups.","Copia dinaintea modificării este în Copii de siguranță.")+(RestorePoint.Usable(point)?"\n"+PointText(point)+".":"");
        Tell(Outcome(state)+(state=="Unfinalized"?"\n\n"+Outcome(engine.LastOutcome):"")+issue+saved+(state=="Applied"?"\n\n"+L("To see all changes","Pentru a vedea toate modificările")+"\n"+effects:""));
        if(engine.Pending.Count==0)pointChoice=null;
        Go(engine.Pending.Count>0?"Review":"History");
    }
    void PreviewBackup(Backup b,bool onlyChanged)
    {
        if(!ReplacePlan())return;
        try
        {
            var report=engine.InspectBackup(b,onlyChanged);
            var warning=report.Conflicts.Count==0?"":L("Skipped because unavailable","Omise deoarece sunt indisponibile")+"\n"+ListNames(report.Conflicts);
            if(report.Changes.Count==0)
            {
                Tell(L("Your settings already match this backup.","Setările corespund deja acestei copii.")+(warning==""?"":"\n\n"+warning));
                return;
            }
            engine.PreviewBackup(b,onlyChanged);
            pointChoice=null;
            if(warning!="")Tell(warning);
            Go("Review");
        }
        catch{Tell(L("This backup cannot be restored in the current session.","Copia nu poate fi restaurată în sesiunea curentă."));}
    }
    async Task CreatePointNow()
    {
        if(busyAdjustment||runningTool||AppsPage.IsBusy||DrivePage.IsBusy||operationallyBlocked)return;
        if(!Ask(L("Create a Windows restore point now? Windows asks for administrator permission. Restore points cover system files and settings, not personal files.","Creezi acum un punct de restaurare Windows? Se cer drepturi de administrator. Punctele de restaurare acoperă fișierele și setările de sistem, nu fișierele personale.")))return;
        busyAdjustment=true;layout.IsEnabled=false;Cursor=System.Windows.Input.Cursors.Wait;
        string state;
        try{state=demo?"Created":await RestorePoint.Create();}
        finally{busyAdjustment=false;layout.IsEnabled=true;Cursor=null;}
        Log(PointText(state));Tell(PointText(state));Go(page,true,true);
    }
    string BackupReason(Backup b)=>b.Reason switch{
        "Manual"=>L("Created by you","Creată de tine"),
        "Restore"=>L("Before a restore","Înaintea unei restaurări"),
        _=>L("Before applying settings","Înainte de aplicarea setărilor")};
    string SettingCount(int n)=>ro?(n==1?"1 setare":n+(n%100 is 0 or >=20?" de setări":" setări")):n==1?"1 setting":n+" settings";
    FrameworkElement BackupsPage()
    {
        var vault=engine.Backups;
        var body=V(Intro(L("Luma saves your settings before every change. Restore opens Review first, so nothing changes without your approval.","Luma salvează setările înainte de fiecare modificare. Restaurarea deschide întâi pagina Verifică, deci nimic nu se schimbă fără acordul tău.")));
        var actions=new WrapPanel{Margin=new Thickness(0,14,0,0)};
        void Action(Button b){b.Margin=new Thickness(0,0,8,8);actions.Children.Add(b);}
        var create=Primary(L("Back up settings now","Salvează setările acum"),()=>{
            try{engine.Refresh();engine.SaveBackup("Manual",Guid.NewGuid().ToString("N"),[]);Go(page,true,true);}
            catch{Tell(L("The backup could not be saved.","Copia nu a putut fi salvată."));}
        });
        create.IsEnabled=!operationallyBlocked;Action(create);
        var point=Btn(L("Create restore point","Creează punct de restaurare"),()=>_=CreatePointNow());
        point.IsEnabled=!operationallyBlocked&&!runningTool&&PointAvailable;Action(point);
        var native=Btn(L("Windows restore points  ↗","Puncte de restaurare Windows  ↗"),()=>Launch("SystemPropertiesProtection.exe"));
        native.IsEnabled=!demo;Action(native);
        var policy=Choices(new[]{("Auto",L("Large or sensitive changes","Modificări multe sau sensibile")),("Always",L("Every change","Orice modificare")),("Never",L("Never","Niciodată"))},prefs.RestorePoints,key=>{
            prefs=prefs with{RestorePoints=key};pointChoice=null;SavePrefs();Go(page,true,true);});
        body.Children.Add(Box(V(T(L("Two levels of protection","Două niveluri de protecție"),16,Txt,true,6),
            T(L("A settings backup holds every value Luma manages in your account. A Windows restore point also covers system files and is restored from Windows.","Copia setărilor conține toate valorile gestionate de Luma în contul tău. Punctul de restaurare Windows acoperă și fișierele de sistem și se restaurează din Windows."),13,Muted),actions,
            Space(T(L("Create a restore point before","Creează un punct de restaurare înainte de"),13,Muted,true),0,8,0,8),policy,
            T(L($"Large means {LargePlan} or more settings. Sensitive settings are marked with a risk note. Service changes also count.",$"Multe înseamnă cel puțin {LargePlan} setări. Cele sensibile sunt marcate cu o notă de risc. Contează și modificările serviciilor."),12,Sub))));
        if(!PointAvailable)body.Children.Add(Notice(L("System Protection is off, so Windows cannot create restore points. Settings backups still work. To turn it on, open Windows restore points, select the Windows drive, choose Configure, then refresh this page.","Protecția sistemului este oprită, deci Windows nu poate crea puncte de restaurare. Copiile setărilor funcționează în continuare. Pentru a o activa, deschide Puncte de restaurare Windows, selectează unitatea Windows, alege Configurare, apoi actualizează pagina."),true));
        if(vault.Unreadable>0)body.Children.Add(Notice(L("Some backups could not be read. Their files were left untouched.","Unele copii nu au putut fi citite. Fișierele au rămas neatinse."),true));
        body.Children.Add(Section(L("Saved backups","Copii salvate")+"  ·  "+vault.Items.Count));
        if(vault.Items.Count==0)body.Children.Add(Notice(L("No backups yet. The first one appears after you apply a change.","Nu există încă nicio copie. Prima apare după ce aplici o modificare.")));
        int count=int.TryParse(filter,out int more)?more:40;
        foreach(var b in vault.Items.Take(count))body.Children.Add(BackupCard(b));
        if(count<vault.Items.Count)body.Children.Add(Btn(L("Show more","Arată mai multe"),()=>{filter=(count+50).ToString();Go(page,true,true);}));
        else if(vault.Older>0)body.Children.Add(Intro(L("Older backups stay in the Luma11 data folder: ","Copiile mai vechi rămân în folderul de date Luma11: ")+vault.Older));
        var system=changes.Items.Where(x=>x.Result=="Applied").Take(12).ToArray();
        if(system.Length>0)
        {
            body.Children.Add(Section(L("Services and power plan","Servicii și plan de alimentare")));
            foreach(var x in system)
            {
                bool service=x.Id.StartsWith("Service/");
                string Shown(string v)=>service?ModeName(v):Guid.TryParse(v,out var id)?PlanName(id):v;
                body.Children.Add(Box(Row(V(T(service?x.Id[8..]:L("Power plan","Plan de alimentare"),14,Txt,true,5),
                    T(x.At.LocalDateTime.ToString("g")+"    ·    "+Shown(x.Before)+"   →   "+Shown(x.After),13,Muted)),
                    Btn(L("Open page","Deschide pagina"),()=>Go(service?"Services":"Performance"))),pad:14,bottom:7));
            }
        }
        return body;
    }
    string PlanName(Guid id)=>id==PowerSettings.Balanced?L("Balanced","Echilibrat"):id==PowerSettings.Efficiency?L("Power saver","Economisire energie"):
        id==PowerSettings.Performance?L("High performance","Performanță înaltă"):L("Custom plan","Plan personalizat");
    FrameworkElement BackupCard(Backup b)
    {
        var when=b.Time.LocalDateTime;
        var title=when.ToString("d")+"   "+when.ToString("T");
        var outcome=engine.Entries.FirstOrDefault(e=>e.Key==b.Key);
        var names=b.Changes.Select(c=>engine.Index.TryGetValue(c.Id,out var t)?t.Title(ro):c.Id).ToArray();
        var info=V(T(title,15,Txt,true,5),
            T(BackupReason(b)+"    ·    "+(b.Changes.Count==0?L("All settings saved: ","Toate setările salvate: ")+b.State.Count:SettingCount(b.Changes.Count)+L(" changed",b.Changes.Count==1?" schimbată":" schimbate")),13,Blue,false,4));
        if(names.Length>0)info.Children.Add(T(string.Join("  ·  ",names.Take(3))+(names.Length>3?"  ·  +"+(names.Length-3):""),13,Muted));
        if(outcome!=null&&outcome.Status!="Applied")info.Children.Add(Space(T(Outcome(outcome.Status),12,Amber),0,5));
        if(RestorePoint.Usable(b.Point))info.Children.Add(Space(T(PointText(b.Point),12,Mint),0,5));
        var details=V();
        var buttons=H();
        var restore=Btn(L("Restore","Restaurează"),()=>PreviewBackup(b,false),Soft,Mint);
        restore.ToolTip=L("Return all settings to their values at this moment","Readuce toate setările la valorile din acel moment");
        AutomationProperties.SetName(restore,L("Restore","Restaurează")+" "+title);
        restore.IsEnabled=!operationallyBlocked;buttons.Children.Add(restore);
        if(b.Changes.Count>0)buttons.Children.Add(IconBtn("\uE70D",L("Show changed settings","Arată setările schimbate")+" "+title,()=>{
            if(details.Children.Count>0){details.Children.Clear();return;}
            var only=Btn(L("Restore only these","Restaurează doar aceste setări"),()=>PreviewBackup(b,true));
            only.IsEnabled=!operationallyBlocked;only.HorizontalAlignment=HorizontalAlignment.Left;
            details.Children.Add(Space(only,0,12,0,10));
            foreach(var c in b.Changes)details.Children.Add(Diff(c,false));
        }));
        buttons.Children.Add(IconBtn("\uE74D",L("Delete backup","Șterge copia")+" "+title,()=>{
            if(!Ask(L("Delete this backup? This cannot be undone. Windows settings stay unchanged.","Ștergi această copie? Acțiunea nu poate fi anulată. Setările Windows rămân neschimbate.")+"\n\n"+title))return;
            try{engine.Backups.Remove(b);Go(page,true,true);}catch{Tell(L("The backup could not be deleted.","Copia nu a putut fi ștearsă."));}
        }));
        return Box(V(Row(info,buttons),details),pad:15);
    }
}
