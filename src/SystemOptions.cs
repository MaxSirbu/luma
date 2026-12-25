using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Luma;

sealed record OptionChoice(string Value,string En,string Ro);
/// One setting outside the account registry. State is a short text: a number, "absent" or a named mode.
/// Command returns the elevated command for a value, or null when Luma must not write that value.
/// Direct is used for Windows interfaces that work without administrator permission.
sealed record SystemOption(string Id,string Page,string Group,string En,string Ro,string InfoEn,string InfoRo,string Address,string Source,
    OptionChoice[] Choices,Func<string?> Read,string Absent="",string? Advice=null,Func<string,bool>? Good=null,string Effect="Restart",
    Func<string,string?>? Command=null,Func<string,bool>? Direct=null,bool Caution=false,string Unit="")
{
    public string Title(bool ro)=>ro?Ro:En;
    public string Info(bool ro)=>ro?InfoRo:InfoEn;
    public string Effective(string state)=>state=="absent"&&Absent!=""?Absent:state;
    public bool IsGood(string state)=>Good?.Invoke(Effective(state))??(Advice!=null&&Effective(state)==Advice);
    public bool CanWrite(string value)=>Direct!=null?SystemOptions.IsNumber(value):Command?.Invoke(value)!=null;
    public string Label(string state,bool ro)
    {
        var choice=Choices.FirstOrDefault(c=>c.Value==Effective(state));
        string text=choice!=null?(ro?choice.Ro:choice.En):SystemOptions.OtherLabel(state,ro)+(SystemOptions.IsNumber(state)?Unit:"");
        return state=="absent"&&choice!=null?text+(ro?" (implicit)":" (default)"):text;
    }
}

static partial class SystemOptions
{
    const string Session=@"SYSTEM\CurrentControlSet\Control\Session Manager";
    const string Crash=@"SYSTEM\CurrentControlSet\Control\CrashControl";
    const string Learn="https://learn.microsoft.com/en-us/";
    static readonly OptionChoice Off=new("0","Off","Inactiv"),On=new("1","On","Activ");
    internal static string Exe(string name)=>"\""+Path.Combine(Environment.SystemDirectory,name)+"\"";
    internal static bool IsNumber(string s)=>s.Length is 1 or 2 or 3&&s.All(char.IsAsciiDigit);
    internal static string OtherLabel(string state,bool ro)=>state switch{
        "absent"=>ro?"Nesetat":"Not set","none"=>ro?"Fără fișier de paginare":"No page file","custom"=>ro?"Personalizat":"Custom",
        _=>state.Contains('\\')?(ro?"Dimensiune fixă":"Fixed size"):state};

    static string? ReadNumber(string path,string name)
    {
        using var key=Registry.LocalMachine.OpenSubKey(path);
        var raw=key?.GetValue(name);
        if(raw==null)return key!=null&&key.GetValueNames().Contains(name,StringComparer.OrdinalIgnoreCase)?null:"absent";
        return raw is int n&&n is >=0 and <1000?n.ToString():null;
    }
    static string? NumberCommand(string path,string name,string value)=>
        value=="absent"?$"{Exe("reg.exe")} delete \"HKLM\\{path}\" /v {name} /f":
        IsNumber(value)?$"{Exe("reg.exe")} add \"HKLM\\{path}\" /v {name} /t REG_DWORD /d {value} /f":null;
    static SystemOption Number(string id,string group,string en,string ro,string info,string details,string path,string name,string source,
        OptionChoice[] choices,string absent,string? advice,Func<string,bool>? good=null,string effect="Restart",bool caution=false)=>
        new("System/"+id,"Protect",group,en,ro,info,details,@"HKLM\"+path+"  →  "+name,source,choices,()=>ReadNumber(path,name),absent,advice,good,effect,
            v=>NumberCommand(path,name,v),null,caution);

    // Page file. "?:\pagefile.sys" is the form Windows stores for "Automatically manage paging file size".
    const string Automatic=@"?:\pagefile.sys";
    [GeneratedRegex(@"^[A-Za-z]:\\pagefile\.sys \d{1,6} \d{1,6}(\|[A-Za-z]:\\pagefile\.sys \d{1,6} \d{1,6}){0,2}$")]
    private static partial Regex FixedPages();
    internal static string DecodePages(string[]? files)
    {
        var list=(files??[]).Select(f=>f.Trim()).Where(f=>f!="").ToArray();
        if(list.Length==0)return "none";
        if(list.Any(f=>f.StartsWith("?:",StringComparison.Ordinal)))return "auto";
        var text=string.Join("|",list.Select(f=>f.Contains(' ')?f:f+" 0 0"));
        return text.Length<=80&&FixedPages().IsMatch(text)?text:"custom";
    }
    internal static string? PageCommand(string value)
    {
        string? data=value=="auto"?Automatic:value.Length<=80&&FixedPages().IsMatch(value)?value.Replace("|",@"\0"):null;
        return data==null?null:$"{Exe("reg.exe")} add \"HKLM\\{Session}\\Memory Management\" /v PagingFiles /t REG_MULTI_SZ /d \"{data}\" /f";
    }
    static string? ReadPages()
    {
        using var key=Registry.LocalMachine.OpenSubKey(Session+@"\Memory Management");
        return key==null?null:DecodePages(key.GetValue("PagingFiles") as string[]);
    }
    // 0 0 lets Windows choose the size on that drive, which grows on demand like the automatic mode.
    static bool PagesGood(string v)=>v=="auto"||v.Split('|').Any(x=>x.EndsWith(" 0 0",StringComparison.Ordinal));

    // System Protection. The registry value read by RestorePoint.Available() follows a moment later.
    internal static string ProtectionCommand=>Exe(@"WindowsPowerShell\v1.0\powershell.exe")+" -NoLogo -NoProfile -NonInteractive -WindowStyle Hidden -Command \""+
        "$d=[Environment]::GetEnvironmentVariable('SystemDrive')+'\\';"+
        "$r=([wmiclass]'\\\\.\\root\\default:SystemRestore').Enable($d).ReturnValue;"+
        "for($i=0;$i -lt 30;$i++){if([Microsoft.Win32.Registry]::GetValue('HKEY_LOCAL_MACHINE\\SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion\\SystemRestore','RPSessionInterval',0) -gt 0){exit 0};[Threading.Thread]::Sleep(500)};exit 1\"";

    /// Fixed list. Values that depend on the active power plan or on a sound device are created on demand.
    internal static readonly SystemOption[] All=
    [
        new("System/Protection","Protect","Recovery","System Protection for the Windows drive","Protecția sistemului pentru unitatea Windows",
            "Lets Windows make restore points, which can undo a bad driver, update or setting. Uses part of the drive. Turn it off from Windows, because that deletes existing points.",
            "Permite crearea punctelor de restaurare, care pot anula un driver, o actualizare sau o setare problematică. Ocupă o parte din unitate. Oprirea se face din Windows, deoarece șterge punctele existente.",
            "SystemRestore.Enable",Learn+"windows/win32/sr/enable-systemrestore",[Off,On],()=>RestorePoint.Available()?"1":"0",Advice:"1",Effect:"Immediate",
            Command:v=>v=="1"?ProtectionCommand:null),
        Number("RegistryBackup","Recovery","Periodic registry backup","Copie periodică a registrului",
            "Since Windows 10 1803 the RegBack folder stays empty. This turns the built-in backup on again, for repair from the recovery environment. Restore points remain the first choice.",
            "De la Windows 10 1803, folderul RegBack rămâne gol. Opțiunea repornește copia integrată, utilă la reparații din mediul de recuperare. Punctele de restaurare rămân prima alegere.",
            Session+@"\Configuration Manager","EnablePeriodicBackup",Learn+"troubleshoot/windows-client/installing-updates-features-roles/system-registry-no-backed-up-regback-folder",[Off,On],"0","1"),
        Number("FastStartup","Startup and memory","Fast Startup","Pornire rapidă",
            "With it on, Shut down saves the kernel and drivers and loads the same state next time. Microsoft notes that some updates then wait for a restart. With it off every start is clean, but a little slower.",
            "Când este activă, Închidere salvează nucleul și driverele și reia aceeași stare la următoarea pornire. Microsoft precizează că unele actualizări așteaptă atunci o repornire. Fără ea, fiecare pornire este curată, dar puțin mai lentă.",
            Session+@"\Power","HiberbootEnabled",Learn+"troubleshoot/windows-client/setup-upgrade-and-drivers/updates-not-install-with-fast-startup",[Off,On],"1","0"),
        new("System/PageFile","Protect","Startup and memory","Page file","Fișier de paginare",
            "When memory runs out, a missing or small page file makes apps close and can prevent a crash report. Automatic lets Windows grow it when needed.",
            "Când memoria se termină, lipsa fișierului de paginare sau unul prea mic închide aplicațiile și poate împiedica salvarea raportului de eroare. Modul automat îl mărește la nevoie.",
            @"HKLM\"+Session+@"\Memory Management  →  PagingFiles",Learn+"troubleshoot/windows-client/performance/introduction-to-the-page-file",
            [new("auto","Automatic","Automat")],ReadPages,Advice:"auto",Good:PagesGood,Command:PageCommand),
        Number("CrashDump","Crash evidence","Crash report file","Fișier cu raportul erorii",
            "Windows writes a memory dump at a blue screen. Without it the driver at fault usually cannot be found. Automatic is the Windows default.",
            "La un ecran albastru, Windows salvează memoria într-un fișier. Fără el, driverul vinovat este greu de aflat. Automat este varianta implicită Windows.",
            Crash,"CrashDumpEnabled",Learn+"troubleshoot/windows-client/performance/configure-system-failure-and-recovery-options",
            [new("7","Automatic","Automat"),new("3","Small (minidump)","Mic (minidump)"),new("2","Kernel","Nucleu"),new("1","Complete","Complet"),new("0","None","Fără")],"0","7",v=>v!="0"),
        Number("AutoReboot","Crash evidence","Restart after a blue screen","Repornire după ecranul albastru",
            "Turn off while you investigate crashes, so the stop code stays on screen. The PC then waits until you restart it, so leave it on for an unattended PC.",
            "Dezactivează cât timp cauți cauza, pentru ca acel cod de eroare să rămână pe ecran. PC-ul așteaptă apoi să îl repornești, deci păstrează opțiunea activă pe un PC nesupravegheat.",
            Crash,"AutoReboot",Learn+"troubleshoot/windows-client/performance/configure-system-failure-and-recovery-options",[Off,On],"1",null),
        Number("EarlyUpdates","Updates and drivers","Get optional updates early","Actualizări opționale mai devreme",
            "This is “Get the latest updates as soon as they're available” in Windows Update. Off waits for the regular monthly release. Security updates are not affected.",
            "Este opțiunea „Obțineți cele mai recente actualizări imediat ce sunt disponibile” din Windows Update. Inactiv așteaptă versiunea lunară obișnuită. Actualizările de securitate nu sunt afectate.",
            @"SOFTWARE\Microsoft\WindowsUpdate\UX\Settings","IsContinuousInnovationOptedIn","https://winhance.net/docs/features/optimizations/update.html",[Off,On],"",null,null,"Immediate"),
        Number("DriverUpdates","Updates and drivers","Keep Windows Update from replacing drivers","Windows Update nu înlocuiește driverele",
            "Use only if an automatic driver update caused problems. You then install drivers and their security fixes yourself, and new devices may need a manual driver. Settings shows that an organization policy is active.",
            "Folosește doar dacă un driver actualizat automat a creat probleme. Instalezi apoi singur driverele și remedierile lor de securitate, iar un dispozitiv nou poate cere un driver manual. În Setări apare că este activă o politică a organizației.",
            @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate","ExcludeWUDriversInQualityUpdate",Learn+"windows/client-management/mdm/policy-csp-update#excludewudriversinqualityupdate",[Off,On],"0",null,null,"Immediate",true)
    ];

    static readonly Guid UsbGroup=new("2a737441-1930-4402-8d77-b2bebba308a3"),UsbSuspend=new("48e6b7a6-50f5-4782-a5d4-53bb8f07e226"),
        PcieGroup=new("501a4d13-42af-4429-9fd1-a8218c268e20"),PcieState=new("ee12f906-d277-404b-b6da-e5fa1a576df5");
    internal static SystemOption Usb(Guid plan)=>new("Power/Usb/"+plan,"Devices","Connection","USB power saving while plugged in","Economisire USB la priză",
        "Windows can suspend idle USB devices. Turn off if a mouse, keyboard, receiver or headset disconnects or wakes slowly. Applies to the active power plan on mains power, so battery life is unchanged.",
        "Windows poate suspenda dispozitivele USB inactive. Dezactivează dacă mouse-ul, tastatura, receptorul sau căștile se deconectează ori răspund cu întârziere după o pauză. Se aplică planului activ, la priză, deci autonomia bateriei rămâne aceeași.",
        "powercfg  →  USB selective suspend (AC)",Learn+"windows-hardware/drivers/usbcon/usb-selective-suspend",[Off,On],()=>PowerSettings.ReadAc(plan,UsbGroup,UsbSuspend),
        Advice:"0",Effect:"Immediate",Direct:v=>v is "0" or "1"&&PowerSettings.WriteAc(plan,UsbGroup,UsbSuspend,uint.Parse(v)));
    internal static SystemOption Pcie(Guid plan)=>new("Power/Pcie/"+plan,"Protect","Startup and memory","PCI Express power saving while plugged in","Economisire PCI Express la priză",
        "Try Off only if the PC freezes when idle or an SSD, graphics or network card disappears for a moment. Idle power use rises slightly. Applies to the active power plan on mains power.",
        "Încearcă Inactiv doar dacă PC-ul se blochează în repaus sau un SSD, o placă video ori de rețea dispare pentru o clipă. Consumul în repaus crește puțin. Se aplică planului activ, la priză.",
        "powercfg  →  Link State Power Management (AC)",Learn+"windows-hardware/customize/power-settings/pci-express-settings-link-state-power-management",
        [Off,new("1","Moderate","Moderat"),new("2","Maximum","Maxim")],()=>PowerSettings.ReadAc(plan,PcieGroup,PcieState),
        Effect:"Immediate",Direct:v=>v is "0" or "1" or "2"&&PowerSettings.WriteAc(plan,PcieGroup,PcieState,uint.Parse(v)));
}

/// Runs in-code commands behind a single administrator prompt. Values were validated by the option that built them.
static class Elevated
{
    internal static string Arguments(IEnumerable<string> commands)=>"/d /c \""+string.Join(" & ",commands)+"\"";
    internal static async Task<bool> Run(IReadOnlyCollection<string> commands)
    {
        if(commands.Count==0)return false;
        // The administrator prompt blocks its caller. Keep the window responsive.
        using var p=await Task.Run(()=>Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"cmd.exe"),Arguments(commands)){
            UseShellExecute=true,Verb="runas",WorkingDirectory=Environment.SystemDirectory,WindowStyle=ProcessWindowStyle.Hidden}));
        if(p==null)return false;
        await p.WaitForExitAsync();
        // One exit code cannot describe several commands. The caller reads every value again.
        return commands.Count>1||p.ExitCode==0;
    }
}
