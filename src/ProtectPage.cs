using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Microsoft.Win32;

namespace Luma;

sealed record ProblemDevice(string? Name,int Code);
sealed record Checkup(ProblemDevice[]? Devices,string Verifier,bool? Recovery)
{
    const string Script="""
        $ErrorActionPreference='Stop'
        [Console]::OutputEncoding=[Text.UTF8Encoding]::new($false)
        $items=Get-CimInstance -ClassName Win32_PnPEntity -Filter 'ConfigManagerErrorCode<>0' | Select-Object Name,@{Name='Code';Expression={[int]$_.ConfigManagerErrorCode}}
        ConvertTo-Json -InputObject @($items) -Compress
        """;
    internal static async Task<Checkup> Read()
    {
        ProblemDevice[]? devices=null;
        try{devices=JsonSerializer.Deserialize<ProblemDevice[]>(await LocalSystem.Query(Script));}catch{ }
        return new(devices,Drivers(),RecoveryState());
    }
    /// Driver Verifier makes Windows stop on purpose when a driver misbehaves. It is sometimes left on after a repair attempt.
    static string Drivers()
    {
        try{using var key=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management");return key?.GetValue("VerifyDrivers") as string??"";}
        catch{return "";}
    }
    static bool? RecoveryState()
    {
        try
        {
            using var file=File.OpenRead(Path.Combine(Environment.SystemDirectory,@"Recovery\ReAgent.xml"));
            if(file.Length>100_000)return null;
            var state=System.Xml.Linq.XDocument.Load(file).Descendants("InstallState").FirstOrDefault()?.Attribute("state")?.Value;
            return state==null?null:state=="1";
        }
        catch{return null;}
    }
}
partial class Shell
{
    readonly Dictionary<string,string> demoOptions=new(){["System/Protection"]="0",["System/FastStartup"]="1",["System/PageFile"]=@"C:\pagefile.sys 800 800",["System/CrashDump"]="0",["System/AutoReboot"]="1",
        ["Device/PointerSpeed"]="14",["Audio/Volume/demo-in"]="40",["Audio/Volume/demo-out"]="60",["Audio/Mute/demo-in"]="1",["Audio/Mute/demo-out"]="0",["Audio/Effects/demo-in"]="0",["Audio/Effects/demo-out"]="0",
        ["Audio/Exclusive/demo-in"]="1",["Audio/Exclusive/demo-out"]="1"};
    Checkup? checkup;
    Task? checkupLoad;
    string? StateOf(SystemOption o)
    {
        if(demo)return demoOptions.TryGetValue(o.Id,out var v)?v:o.Id.StartsWith("Power/")?"1":"absent";
        try{return o.Read();}catch{return null;}
    }
    async Task<bool> WriteOptions(IReadOnlyCollection<(SystemOption Option,string Value)> plan)
    {
        if(plan.Any(p=>!p.Option.CanWrite(p.Value)))return false;
        if(demo){foreach(var (o,v) in plan)demoOptions[o.Id]=v;return true;}
        if(plan.Any(p=>p.Option.Direct!=null))return plan.Count==1&&plan.First().Option.Direct!(plan.First().Value);
        return await Elevated.Run(plan.Select(p=>p.Option.Command!(p.Value)!).ToList());
    }
    string EffectNote(string effect)=>effect switch{
        "Restart"=>L("Restart Windows to use the new value.","Repornește Windows pentru a folosi noua valoare."),
        "App"=>L("Reopen apps that already use the device.","Redeschide aplicațiile care folosesc deja dispozitivul."),_=>""};
    async Task ChangeOption(SystemOption o,string before,string after)
    {
        if(!o.CanWrite(after))return;
        var prompt=o.Info(ro)+"\n\n"+o.Label(before,ro)+"   →   "+o.Label(after,ro)+"\n"+o.Address+
            (o.Direct==null?"\n\n"+L("Applies to all users after administrator approval.","Se aplică tuturor utilizatorilor după aprobarea administratorului.")+
                (o.Id.StartsWith("System/")&&prefs.RestorePoints!="Never"&&PointAvailable?" "+L("Windows creates a restore point first, with its own approval.","Windows creează întâi un punct de restaurare, cu aprobare separată."):""):"")+
            (EffectNote(o.Effect) is {Length:>0} note?"\n\n"+note:"");
        await ChangeNow(o.Title(ro),o.Id,before,after,prompt,()=>Task.FromResult(StateOf(o)),()=>WriteOptions([(o,after)]),EffectNote(o.Effect));
    }
    /// Recommended values that differ from the current ones and need one administrator approval together.
    List<(SystemOption Option,string Before,string After)> Improvements()=>SystemOptions.All.Where(o=>o.Advice!=null)
        .Select(o=>(o,StateOf(o))).Where(x=>x.Item2 is string s&&!x.o.IsGood(s)&&x.o.CanWrite(x.o.Advice!)).Select(x=>(x.o,x.Item2!,x.o.Advice!)).ToList();
    async Task ApplyImprovements()
    {
        if(busyAdjustment||runningTool||AppsPage.IsBusy||DrivePage.IsBusy)return;
        if(operationallyBlocked){Tell(L("Open Luma on Windows 11 as a standard user.","Deschide Luma fără drepturi de administrator pe Windows 11."));return;}
        var plan=Improvements();
        if(plan.Count==0){Go(page,true,true);return;}
        if(!Ask((demo?L("Simulation","Simulare")+"\n\n":"")+L("Apply these recommended settings?","Aplici aceste setări recomandate?")+"\n\n"+
            string.Join("\n",plan.Select(p=>"•  "+p.Option.Title(ro)+":  "+p.Option.Label(p.Before,ro)+"  →  "+p.Option.Label(p.After,ro)))+"\n\n"+
            L("They apply to all users after administrator approval. Each one can be restored on this page.","Se aplică tuturor utilizatorilor după aprobarea administratorului. Fiecare poate fi restaurată de pe această pagină.")))return;
        if(prefs.RestorePoints!="Never"&&PointAvailable&&await PreparePoint()==null)return;
        busyAdjustment=true;layout.IsEnabled=false;Cursor=System.Windows.Input.Cursors.Wait;
        string[] states;
        try{states=await changes.ExecuteAll(plan.Select(p=>(p.Option.Id,p.Before,p.After)).ToList(),
            id=>Task.FromResult(StateOf(plan.First(p=>p.Option.Id==id).Option)),()=>WriteOptions(plan.Select(p=>(p.Option,p.After)).ToList()));}
        finally{busyAdjustment=false;layout.IsEnabled=true;Cursor=null;}
        var lines=plan.Select((p,i)=>p.Option.Title(ro)+"    /    "+AdjustmentOutcome(states[i])).ToArray();
        Log(string.Join("\n",lines));
        Tell(string.Join("\n",lines)+(plan.Where((p,i)=>states[i]=="Applied"&&p.Option.Effect=="Restart").Any()?"\n\n"+EffectNote("Restart"):""));
        Go(page,true,true);
    }
    FrameworkElement OptionCard(SystemOption o)
    {
        var state=StateOf(o);
        bool active=state!=null&&!operationallyBlocked&&!runningTool&&!changes.ReadError;
        var actions=H();
        if(state!=null)
        {
            var previous=changes.Recent(o.Id,state);
            if(previous!=null&&o.Effective(previous.Before)!=o.Effective(state)&&o.CanWrite(previous.Before))
            {
                var undo=Btn(L("Restore","Restaurare")+"  ·  "+o.Label(previous.Before,ro),()=>_=ChangeOption(o,state,previous.Before),Soft,Mint);
                AutomationProperties.SetName(undo,o.Title(ro)+": "+L("Restore","Restaurare"));
                undo.IsEnabled=active;actions.Children.Add(undo);
            }
            // A driver or Windows component may support only one direction, for example System Protection.
            var offered=o.Choices.Where(c=>c.Value!=o.Effective(state)&&o.CanWrite(c.Value)&&(o.Id!="System/CrashDump"||c.Value is "7" or "3")&&
                (previous==null||c.Value!=o.Effective(previous.Before))).ToArray();
            foreach(var c in offered)
            {
                bool best=c.Value==o.Advice&&!o.IsGood(state);
                var b=Btn(ro?c.Ro:c.En,()=>_=ChangeOption(o,state,c.Value),best?Mint:"#222B35",best?Bg:Txt,12);
                AutomationProperties.SetName(b,o.Title(ro)+": "+(ro?c.Ro:c.En));
                b.IsEnabled=active;actions.Children.Add(Space(b,6));
            }
        }
        var caption=new WrapPanel{Margin=new Thickness(0,11,0,0)};
        caption.Children.Add(Badge(state==null?L("Unavailable","Indisponibil"):L("Now: ","Acum: ")+o.Label(state,ro),state==null?Amber:Blue,"#233041"));
        if(state!=null)
        {
            bool good=o.IsGood(state);
            var (text,color)=o.Advice==null?(L("Optional","Opțional"),Sub):good?(L("Recommended value","Valoare recomandată"),Mint):(L("Can be improved","Se poate îmbunătăți"),Amber);
            caption.Children.Add(Space(T(text,12,color,o.Advice!=null),14));
        }
        if(o.Caution)caption.Children.Add(Space(T(L("Caution","Atenție"),12,Amber),14));
        if(o.Direct==null)caption.Children.Add(Space(T(L("Administrator","Administrator"),12,Sub),14));
        if(o.Effect=="Restart")caption.Children.Add(Space(T(L("Restart Windows","Repornește Windows"),12,Sub),14));
        var summary=V(T(o.Title(ro),15,Txt,true,5),T(o.Info(ro),13,Muted),caption);
        var details=V(Space(Row(T(o.Address,13,Muted),Btn(L("Source  ↗","Sursă  ↗"),()=>Open(o.Source))),0,14));
        bool shown=prefs.Details!=expanded.Contains(o.Id);
        details.Visibility=shown?Visibility.Visible:Visibility.Collapsed;
        Button more=null!;
        more=IconBtn(shown?"\uE70E":"\uE70D",L("Technical details and source","Detalii tehnice și sursă"),()=>{
            if(!expanded.Remove(o.Id))expanded.Add(o.Id);
            shown=!shown;details.Visibility=shown?Visibility.Visible:Visibility.Collapsed;more.Content=I(shown?"\uE70E":"\uE70D",16);
        });
        actions.Children.Add(Space(more,5));
        return Box(V(Row(summary,Space(actions,16)),details),pad:17);
    }
    (string Name,string Before,string After,string Page) Describe(Adjustment x)
    {
        if(x.Id.StartsWith("Service/"))return (x.Id[8..],ModeName(x.Before),ModeName(x.After),"Services");
        if(x.Id=="Power")
        {
            string Plan(string v)=>Guid.TryParse(v,out var id)?PlanName(id):v;
            return (L("Power plan","Plan de alimentare"),Plan(x.Before),Plan(x.After),"Performance");
        }
        var parts=x.Id.Split('/',3);
        SystemOption? o=parts.Length==3&&parts[0]=="Power"&&Guid.TryParse(parts[2],out var plan)?parts[1]=="Usb"?SystemOptions.Usb(plan):SystemOptions.Pcie(plan):
            x.Id==LiveInput.PointerSpeed.Id?LiveInput.PointerSpeed:AudioDevices.Named(x.Id)??SystemOptions.All.FirstOrDefault(a=>a.Id==x.Id);
        return o==null?(x.Id,x.Before,x.After,"History"):(o.Title(ro),o.Label(x.Before,ro),o.Label(x.After,ro),o.Page);
    }
    Guid ActivePlan()=>demo?demoPlan:PowerSettings.Current();
    string DeviceProblem(int code)=>code switch{
        22=>L("Turned off in Device Manager","Oprit din Manager dispozitive"),28=>L("No driver installed","Fără driver instalat"),
        10 or 31 or 37 or 39 or 43=>L("The driver could not start it","Driverul nu l-a putut porni"),14=>L("Waits for a restart","Așteaptă repornirea"),
        45=>L("Not connected","Nu este conectat"),52=>L("Driver signature not accepted","Semnătura driverului nu este acceptată"),_=>L("Reported problem","Problemă raportată")};
    FrameworkElement CheckupPanel()
    {
        var box=V();
        void Line(string title,string text,bool good,UIElement? action=null)=>box.Children.Add(Box(Row(V(T(title,14,Txt,true,4),T(text,13,good?Muted:Amber)),action==null?null:Space(action,16),
            Space(IconBox(good?"\uE73E":"\uE7BA",good?Mint:Amber,good?Soft:"#3B3024",15),0,0,14)),pad:14,bottom:8));
        void Render(Checkup c)
        {
            box.Children.Clear();
            var manager=Btn(L("Device Manager  ↗","Manager dispozitive  ↗"),()=>Launch("mmc.exe","devmgmt.msc"));manager.IsEnabled=!demo;
            var broken=c.Devices?.Where(d=>d.Code is not (22 or 45)).ToArray();
            if(broken==null)Line(L("Device drivers","Drivere"),L("Windows did not return the device list.","Windows nu a returnat lista dispozitivelor."),false,manager);
            else if(broken.Length==0)Line(L("Device drivers","Drivere"),L("No connected device reports a driver problem.","Niciun dispozitiv conectat nu raportează o problemă de driver."),true);
            else Line(L("Devices with a problem: ","Dispozitive cu probleme: ")+broken.Length,string.Join("\n",broken.Take(8).Select(d=>
                (DeviceInventory.Clean(d.Name) is {Length:>0} name?name:L("Unknown device","Dispozitiv necunoscut"))+"   ·   "+DeviceProblem(d.Code)+"  ("+d.Code+")")),false,manager);
            if(c.Verifier!="")
            {
                var stop=Btn(L("Turn off…","Oprește…"),()=>_=RunTool(new(L("Turn off Driver Verifier","Oprește Driver Verifier"),L("Removes the driver test configuration. Takes effect after a restart.","Elimină configurația de testare a driverelor. Are efect după repornire."),"verifier.exe","/reset",true)));
                stop.IsEnabled=!demo&&!runningTool;
                Line("Driver Verifier",L("Driver testing is on. It causes blue screens on purpose and slows the PC. Turn it off unless you are testing a driver.","Testarea driverelor este activă. Provoacă intenționat ecrane albastre și încetinește PC-ul. Oprește-o dacă nu testezi un driver."),false,stop);
            }
            else Line("Driver Verifier",L("Off, as it should be in daily use.","Oprit, așa cum trebuie în utilizarea obișnuită."),true);
            if(c.Recovery==true)Line(L("Recovery environment","Mediul de recuperare"),L("Available if Windows can no longer start.","Disponibil dacă Windows nu mai poate porni."),true);
            else Line(L("Recovery environment","Mediul de recuperare"),c.Recovery==false?
                L("Off. Windows could not repair itself if it no longer starts.","Oprit. Windows nu s-ar putea repara dacă nu mai pornește."):
                L("Its state needs administrator permission. Check it from System health.","Starea lui necesită drepturi de administrator. Verific-o din Starea sistemului."),c.Recovery==null,Btn(NameOf("Health"),()=>Go("Health")));
        }
        if(demo)Render(new([new("Example USB Audio",10)],"",true));
        else if(checkup!=null)Render(checkup);
        else
        {
            box.Children.Add(Intro(L("Checking devices and drivers…","Se verifică dispozitivele și driverele…")));
            async Task Load(){var c=await Checkup.Read();checkup=c;Render(c);}
            checkupLoad=Load();
        }
        return box;
    }
    FrameworkElement ProtectPage()
    {
        var body=V(Intro(L("Settings that prevent crashes or make them easier to repair. Each one has a source and can be restored here. Tricks that only claim more speed are left out.","Setări care previn erorile sau le fac mai ușor de reparat. Fiecare are o sursă și poate fi restaurată de aici. Trucurile care doar promit viteză nu sunt incluse.")));
        var plan=Improvements();
        int rated=SystemOptions.All.Count(o=>o.Advice!=null);
        var apply=Primary(L("Apply recommended","Aplică recomandările")+(plan.Count>0?"  ·  "+plan.Count:""),()=>_=ApplyImprovements());
        apply.IsEnabled=plan.Count>0&&!operationallyBlocked&&!runningTool&&!changes.ReadError;
        AutomationProperties.SetName(apply,L("Apply recommended","Aplică recomandările"));
        body.Children.Add(Box(Row(V(T($"{rated-plan.Count} / {rated}  "+L("recommended settings are in place","setări recomandate sunt active"),16,Txt,true,5),
            T(plan.Count==0?L("Nothing to change. Optional settings are only for specific problems.","Nu este nimic de schimbat. Setările opționale sunt doar pentru probleme concrete."):
                string.Join("  ·  ",plan.Select(p=>p.Option.Title(ro))),13,Muted)),Space(apply,18)),edge:plan.Count>0?"#3A7366":Line));
        body.Children.Add(Section(L("Quick check","Verificare rapidă")));
        body.Children.Add(CheckupPanel());
        var rows=SystemOptions.All.ToList();
        try{rows.Add(SystemOptions.Pcie(ActivePlan()));}catch{ }
        foreach(var group in rows.GroupBy(o=>o.Group))
        {
            body.Children.Add(Section(ro?group.Key switch{"Recovery"=>"Recuperare","Startup and memory"=>"Pornire și memorie","Crash evidence"=>"Dovezi despre erori","Updates and drivers"=>"Actualizări și drivere",_=>group.Key}:group.Key));
            foreach(var o in group)body.Children.Add(OptionCard(o));
        }
        var links=new WrapPanel();
        void Link(string text,Action act){var b=Btn(text,act);b.Margin=new Thickness(0,0,8,8);links.Children.Add(b);}
        Link(NameOf("Stability"),()=>Go("Stability"));Link(NameOf("Health"),()=>Go("Health"));Link(NameOf("Backups"),()=>Go("Backups"));
        body.Children.Add(Section(L("Find the cause","Găsește cauza")));body.Children.Add(links);
        return body;
    }
}
