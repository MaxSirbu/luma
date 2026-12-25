using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;

namespace Luma;
sealed record ServiceItem(string Name,string DisplayName,string? Description,string State,string StartMode,string? Needs,string? RequiredBy=null,bool DependencyList=false,bool? DelayedAutoStart=null)
{
    public string Mode=>StartMode=="Auto"&&DelayedAutoStart==true?"Delayed":StartMode;
}
static class LocalSystem
{
    public static async Task<ServiceItem[]> ReadServices()
    {
        const string script="""
            $ErrorActionPreference='Stop'
            [Console]::OutputEncoding=[Text.UTF8Encoding]::new($false)
            $dep=@{}
            $users=@{}
            Get-Service -ErrorAction SilentlyContinue | ForEach-Object {
              try {
                $service = $_
                $needed = @($service.ServicesDependedOn | ForEach-Object { $_.Name })
                $using = @($service.DependentServices | ForEach-Object { $_.Name })
                $dep[$service.Name] = $needed -join ', '
                $users[$service.Name] = $using -join ', '
              } catch {}
            }
            $items=Get-CimInstance -ClassName Win32_Service | Select-Object Name,DisplayName,Description,State,StartMode,DelayedAutoStart,@{Name='Needs'; Expression={$dep[$_.Name]}},@{Name='RequiredBy'; Expression={$users[$_.Name]}},@{Name='DependencyList'; Expression={$users.ContainsKey($_.Name)}}
            ConvertTo-Json -InputObject @($items) -Compress
            """;
        return JsonSerializer.Deserialize<ServiceItem[]>(await Query(script))??throw new IOException();
    }
    /// Runs an in-code read-only query with the Windows modules only.
    internal static async Task<string> Query(string script)
    {
        var info=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\powershell.exe")){
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,
            StandardOutputEncoding=Encoding.UTF8,WorkingDirectory=Environment.SystemDirectory};
        info.Environment["PSModulePath"]=Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\Modules");
        foreach(var s in new[]{"-NoLogo","-NoProfile","-NonInteractive","-Command",script})info.ArgumentList.Add(s);
        using var p=Process.Start(info)??throw new IOException();
        var read=p.StandardOutput.ReadToEndAsync();var err=p.StandardError.ReadToEndAsync();
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(90));
        try{await p.WaitForExitAsync(timeout.Token);}
        catch{if(!p.HasExited)p.Kill();throw;}
        await err;
        if(p.ExitCode!=0)throw new IOException();
        return await read;
    }
}


static class ServiceRules
{
    // Exact names only. A running, dependent, or unrecognized service cannot be changed here.
    internal static readonly HashSet<string> Optional=new(StringComparer.Ordinal){
        "MapsBroker","Fax","WMPNetworkSvc","RetailDemo","XblAuthManager","XblGameSave","XboxNetApiSvc","XboxGipSvc"
    };
    internal static bool Eligible(ServiceItem s) =>
        Optional.Contains(s.Name) && s.State=="Stopped" && s.DependencyList && s.RequiredBy==""
        && s.StartMode is "Auto" or "Manual" or "Disabled" && (s.StartMode!="Auto"||s.DelayedAutoStart.HasValue);
    internal static string[] Targets(ServiceItem s,bool restoring)
    {
        if(!Eligible(s))return [];
        return (restoring,s.Mode) switch{
            (false,"Auto" or "Delayed")=>["Manual","Disabled"],
            (false,"Manual")=>["Disabled"],
            (true,"Disabled")=>["Manual","Auto","Delayed"],
            (true,"Manual")=>["Auto","Delayed"],
            _=>[]
        };
    }
    internal static string Arguments(ServiceItem item,string mode,bool restoring)
    {
        if(!Targets(item,restoring).Contains(mode))throw new InvalidOperationException();
        string arg=mode switch{
            "Manual"=>"demand","Disabled"=>"disabled","Delayed"=>"delayed-auto","Auto"=>"auto",_=>throw new InvalidOperationException()
        };
        return $"config {item.Name} start= {arg}";
    }
    internal static async Task<bool> SetMode(ServiceItem s,string mode,bool restoring)
    {
        var args=Arguments(s,mode,restoring);
        using var p=await Task.Run(()=>Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"sc.exe"),args){
            UseShellExecute=true,Verb="runas",WorkingDirectory=Environment.SystemDirectory,WindowStyle=ProcessWindowStyle.Hidden
        }));
        if(p==null)return false;
        await p.WaitForExitAsync();
        return p.ExitCode==0;
    }
}
partial class Shell
{
    string serviceQuery="",serviceFilter="";
    int serviceLimit=30;
    double? serviceOffset;
    Task? serviceLoad;
    readonly Dictionary<string,string> demoServiceState=new();
    ServiceItem[] DemoServices()
    {
        ServiceItem[] sample=[
            new("Audiosrv","Windows Audio","Manages audio for Windows-based programs.","Running","Auto","RpcSs","",true,false),
            new("Spooler","Print Spooler","Queues print jobs.","Stopped","Manual","RpcSs","",true,false),
            new("MapsBroker","Downloaded Maps Manager","Provides access to downloaded maps.","Stopped","Auto","RpcSs","",true,true),
            new("WSearch","Windows Search","Indexes local content.","Running","Auto","RpcSs","",true,true),
            new("XblGameSave","Xbox Live Game Save","Synchronizes game saves.","Stopped","Manual","XblAuthManager","",true),
            new("XblAuthManager","Xbox Live Auth Manager","Provides authentication for Xbox Live.","Stopped","Manual","","XblGameSave",true),
            new("RpcSs","Remote Procedure Call (RPC)","Manages communications between local processes.","Running","Auto","","Audiosrv, Spooler, MapsBroker, WSearch",true,false)
        ];
        return sample.Select(s=>demoServiceState.TryGetValue(s.Name,out var mode)?s with{StartMode=mode=="Delayed"?"Auto":mode,DelayedAutoStart=mode=="Delayed"}:s).ToArray();
    }
    string ModeName(string value)=>value switch{
        "Auto"=>L("Automatic","Automat"),"Delayed"=>L("Automatic (delayed)","Automat (întârziat)"),
        "Disabled"=>L("Disabled","Dezactivat"),"Manual"=>"Manual",_=>value};
    string ServiceAdvice(string name)=>name switch{
        "MapsBroker"=>L("Leave available for offline maps and apps that use downloaded map data.","Păstrează disponibil pentru hărți offline și aplicații ce folosesc hărți descărcate."),
        "Fax"=>L("Keep if you send or receive faxes with Windows Fax and Scan.","Păstrează dacă trimiți sau primești faxuri prin Windows."),
        "WMPNetworkSvc"=>L("Keep for media streaming from Windows Media Player to other devices.","Păstrează pentru redarea conținutului din Windows Media Player pe alte dispozitive."),
        "RetailDemo"=>L("Used for retail demonstration devices. Do not change on a managed display PC.","Folosit pe dispozitive de prezentare în magazine. Nu modifica un PC administrat de magazin."),
        "XblAuthManager"=>L("Required by games and apps using Xbox sign-in. Keep if you use Game Pass.","Necesar pentru autentificarea Xbox din jocuri și aplicații. Păstrează dacă folosești Game Pass."),
        "XblGameSave"=>L("Keep for Xbox cloud saves. Disabling it may interrupt save synchronization between devices.","Păstrează pentru salvările Xbox în cloud. Dezactivarea poate întrerupe sincronizarea între dispozitive."),
        "XboxNetApiSvc"=>L("Some Xbox multiplayer and network features depend on this service.","Unele funcții de rețea și jocurile Xbox în grup depind de acest serviciu."),
        "XboxGipSvc"=>L("Keep for connected Xbox accessories and controller management.","Păstrează pentru accesoriile Xbox și gestionarea controlerelor."),
        "RpcSs" or "DcomLaunch" or "RpcEptMapper" or "PlugPlay" or "EventLog" or "Schedule" or "Winmgmt" or "ProfSvc" or "Power" or "LSM"=>
            L("Core Windows function. Keep the system configuration. Other services may rely on it even if none are listed.","Funcție esențială Windows. Păstrează configurația sistemului. Pot exista și dependențe neafișate."),
        "Dhcp" or "Dnscache" or "NlaSvc" or "WlanSvc" or "Netman" or "netprofm" or "Netprofm" or "Wcmsvc" or "nsi"=>
            L("Preserve network connectivity. Changes can interrupt address assignment, wireless connections or name resolution.","Păstrează configurația de rețea. Modificările pot afecta adresele, conexiunile wireless sau rezoluția numelor."),
        "Audiosrv" or "AudioEndpointBuilder"=>L("Keep for audio playback, microphones and calls.","Păstrează pentru redarea audio, microfoane și apeluri."),
        "Spooler"=>L("Also used for virtual printers such as Microsoft Print to PDF.","Este folosit și pentru imprimante virtuale precum Microsoft Print to PDF."),
        "WSearch"=>L("Disabling indexing can slow searches in Explorer and Outlook. Review indexed folders in Windows instead.","Oprirea indexării poate încetini căutările în Explorer și Outlook. Verifică folderele indexate în Windows."),
        "SysMain"=>L("Windows manages preloading. Investigate measured disk activity before changing this service.","Windows gestionează preîncărcarea. Verifică activitatea măsurată a discului înainte de modificări."),
        "BITS" or "wuauserv" or "DoSvc" or "UsoSvc" or "WaaSMedicSvc" or "TrustedInstaller"=>
            L("Keep available for updates and component repair. A stopped on-demand service can be normal.","Păstrează disponibil pentru actualizări și reparații. Este normal ca un serviciu cu pornire la cerere să apară oprit."),
        "VSS" or "swprv" or "wbengine"=>L("Keep available for backup and volume snapshots.","Păstrează disponibil pentru copii de siguranță și instantanee ale volumelor."),
        "WinDefend" or "SecurityHealthService" or "wscsvc" or "BFE" or "mpssvc" or "MpsSvc" or "CryptSvc"=>
            L("Keep Windows protections and verification services enabled.","Păstrează active serviciile de protecție și verificare Windows."),
        "bthserv"=>L("Needed to discover and pair Bluetooth devices.","Necesar pentru detectarea și asocierea dispozitivelor Bluetooth."),
        _=>""
    };
    FrameworkElement ModeControls(ServiceItem item)
    {
        var key="Service/"+item.Name;
        var previous=changes.Recent(key,item.Mode);
        if(!ServiceRules.Eligible(item))
            return Space(T(L("Read-only. The service is active, has dependents or its state is incomplete.","Doar citire. Serviciul este activ, are dependențe inverse sau starea este incompletă."),12,Sub),0,9);
        var panel=new WrapPanel{Margin=new Thickness(0,9,0,0)};
        void Option(string mode,bool restore)
        {
            var label=restore?L("Restore","Restaurare")+"  ·  "+ModeName(mode):ModeName(mode);
            var btn=Btn(label,()=>_=ChangeService(item,mode,restore),restore?Soft:"#26303B",restore?Mint:Txt);
            btn.Margin=new Thickness(0,0,8,4);btn.IsEnabled=!operationallyBlocked&&!runningTool&&!changes.ReadError;
            panel.Children.Add(btn);
        }
        if(previous!=null&&ServiceRules.Targets(item,true).Contains(previous.Before))Option(previous.Before,true);
        else foreach(var mode in ServiceRules.Targets(item,false))Option(mode,false);
        if(panel.Children.Count==0)panel.Children.Add(T(L("No Luma change is available to restore.","Nu există o modificare Luma disponibilă pentru restaurare."),12,Sub));
        return panel;
    }
    async Task ChangeService(ServiceItem item,string mode,bool restore)
    {
        var key="Service/"+item.Name;
        if(!ServiceRules.Targets(item,restore).Contains(mode))return;
        if(restore&&changes.Recent(key,item.Mode)?.Before!=mode)return;
        bool checkBefore=true;
        async Task<string?> Read()
        {
            var rows=demo?DemoServices():await LocalSystem.ReadServices();
            var latest=rows.SingleOrDefault(x=>x.Name==item.Name);
            if(latest==null||(checkBefore&&!ServiceRules.Eligible(latest)))return null;
            return latest.Mode;
        }
        async Task<bool> Apply()
        {
            checkBefore=false;
            if(demo){demoServiceState[item.Name]=mode;return true;}
            return await ServiceRules.SetMode(item,mode,restore);
        }
        var info=ServiceAdvice(item.Name)+"\n\n"+(mode=="Disabled"?
            L("Disabled prevents on-demand starts. Apps may need this service even with no registered dependents.","Dezactivarea blochează pornirea la cerere. Pot exista aplicații care îl folosesc, chiar fără servicii dependente înregistrate."):
            L("The startup mode changes. Luma does not start or stop this service.","Se schimbă modul de pornire. Luma nu pornește și nu oprește serviciul."))+
            "\n\n"+L("Applies to all users after administrator approval. This is separate from Review.","Se aplică tuturor utilizatorilor după aprobarea administratorului. Operațiunea este separată de pagina Verifică.")+
            (prefs.RestorePoints!="Never"&&PointAvailable?" "+L("Windows creates a restore point first, with its own approval.","Windows creează întâi un punct de restaurare, cu aprobare separată."):"")+
            "\n\nsc.exe "+ServiceRules.Arguments(item,mode,restore);
        await ChangeNow(item.Name+"   /   "+ModeName(item.Mode)+"   →   "+ModeName(mode),key,item.Mode,mode,info,Read,Apply);
    }
    FrameworkElement Services()
    {
        var open=Btn(L("Open Services  ↗","Deschide Servicii  ↗"),()=>Launch("mmc.exe","services.msc"));
        open.IsEnabled=!demo;
        var field=new TextBox{Width=260,ToolTip=L("Filter services by name","Filtrează serviciile după nume")};
        field.Text=serviceQuery;
        AutomationProperties.SetName(field,field.ToolTip.ToString());
        var output=V(T(L("Reading local services…","Se citesc serviciile locale…"),14,Muted));
        var controls=V();
        var panel=V(Intro(L("Inspect the original descriptions supplied by Windows and vendors. Luma can change startup for a limited set of stopped services with no known dependents. No service is stopped automatically.","Consultă descrierile originale furnizate de Windows și de producători. Luma poate schimba pornirea unor servicii oprite, fără alte servicii dependente detectate. Nu oprește automat niciun serviciu.")),
            Space(Row(H(Space(I("\uE721"),0,0,10),field),open),0,0,0,12),controls,output);
        double? offset=serviceOffset;serviceOffset=null;
        async Task Load()
        {
            ServiceItem[] rows;
            try{
                rows=demo?DemoServices():await LocalSystem.ReadServices();
            }catch{
                output.Children.Clear();output.Children.Add(Notice(L("Service inventory unavailable. Open Services for the native view.","Inventarul nu este disponibil. Deschide consola Servicii."),true));return;
            }
            string status=serviceFilter;
            void Render()
            {
                controls.Children.Clear();
                controls.Children.Add(Choices(new[]{("",L("All","Toate")),("Running",L("Running","În execuție")),("Stopped",L("Stopped","Oprite")),("Disabled",L("Disabled","Dezactivate")),("Optional",L("Optional","Opționale")),("Known",L("With guidance","Cu recomandări"))},status,s=>{serviceFilter=status=s;serviceLimit=30;Render();}));
                var matches=rows.Where(x=>(status==""||x.State==status||x.StartMode==status||status=="Optional"&&ServiceRules.Optional.Contains(x.Name)||status=="Known"&&ServiceAdvice(x.Name)!="")&&
                    MatchTerm(x.Name+" "+x.DisplayName+" "+x.Description+" "+ServiceAdvice(x.Name),field.Text.Trim())).OrderBy(x=>x.DisplayName).ToList();
                output.Children.Clear();
                output.Children.Add(Space(T($"{matches.Count} / {rows.Length}  "+L("services","servicii"),13,Muted),0,6,0,12));
                foreach(var item in matches.Take(serviceLimit))
                {
                    var running=item.State=="Running";
                    var mode=ModeName(item.Mode);
                    var state=item.State switch{"Running"=>L("Running","În execuție"),"Stopped"=>L("Stopped","Oprit"),_=>item.State};
                    var info=V(Row(T(item.DisplayName,15,Txt,true),Badge(state,running?Mint:Muted,running?Soft:"#28313E")),
                        T(item.Name+"    /    "+mode,12,Blue,false,7),
                        T(string.IsNullOrWhiteSpace(item.Description)?L("No publisher description. Verify dependencies before changing startup.","Fără descriere de la editor. Verifică dependențele înainte de modificare."):item.Description,13,Muted));
                    if(!string.IsNullOrWhiteSpace(item.Needs))info.Children.Add(Space(T(L("Requires  ","Necesită  ")+item.Needs,12,Sub),0,8));
                    if(!string.IsNullOrWhiteSpace(item.RequiredBy))info.Children.Add(Space(T(L("Used by  ","Folosit de  ")+item.RequiredBy,12,Sub),0,5));
                    var advice=ServiceAdvice(item.Name);
                    bool optional=ServiceRules.Optional.Contains(item.Name);
                    if(advice!="")info.Children.Add(Space(T(advice,13,optional?Blue:Muted),0,9));
                    if(optional)info.Children.Add(ModeControls(item));
                    output.Children.Add(Box(info,pad:15));
                }
                if(matches.Count>serviceLimit)output.Children.Add(Btn(L("Load more","Arată mai multe"),()=>{serviceLimit+=30;Render();}));
            }
            field.TextChanged+=(s,e)=>{serviceQuery=field.Text;serviceLimit=30;Render();};
            Render();
            // The list arrives after the page was scrolled, so apply the previous position again.
            if(offset is double y)_=Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded,()=>{if(page=="Services"&&panel.IsLoaded)scroll.ScrollToVerticalOffset(y);});
        }
        serviceLoad=Load();
        return panel;
    }
}
