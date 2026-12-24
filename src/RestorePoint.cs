using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace Luma;

/// Asks Windows for a restore point through one elevated helper. The script is an in-code constant without
/// parameters. It uses only .NET and WMI types, so an elevated process never loads a module from a user folder.
static class RestorePoint
{
    internal const string Script=
        "$ErrorActionPreference='Stop';"+
        "try{"+
        "$c=[wmiclass]'\\\\.\\root\\default:SystemRestore';"+
        "$b=0;foreach($p in $c.GetInstances()){if($p.SequenceNumber -gt $b){$b=$p.SequenceNumber}};"+
        // 12 = MODIFY_SETTINGS, 100 = BEGIN_SYSTEM_CHANGE
        "$r=$c.CreateRestorePoint('Luma',12,100).ReturnValue;"+
        "if($r -eq 1058){exit 21};if($r -ne 0){exit 22};"+
        // Windows reports success without a new point when it made one in the last 24 hours. Check the list.
        "for($i=0;$i -lt 15;$i++){"+
        "$n=0;$w=$null;foreach($p in $c.GetInstances()){if($p.SequenceNumber -gt $n){$n=$p.SequenceNumber;$w=$p.CreationTime}};"+
        "if($n -gt $b){exit 10};"+
        "if($n -gt 0 -and ([DateTime]::Now-[Management.ManagementDateTimeConverter]::ToDateTime($w)).TotalHours -lt 25){if($i -ge 3){exit 11}};"+
        "[Threading.Thread]::Sleep(1000)};"+
        "exit 23"+
        "}catch{exit 24}";
    internal static string Arguments=>"-NoLogo -NoProfile -NonInteractive -WindowStyle Hidden -Command \""+Script+"\"";
    internal static string Decode(int code)=>code switch{10=>"Created",11=>"Recent",21=>"Disabled",_=>"Failed"};
    public static bool Usable(string state)=>state is "Created" or "Recent";
    /// System Protection state. Windows keeps 1 here while it is on. The value is 0 or absent while it is off,
    /// and a request would only fail after an administrator prompt.
    public static bool Available()
    {
        try{return Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion\SystemRestore","RPSessionInterval",null) is int n&&n>0;}
        catch{return false;}
    }
    public static async Task<string> Create()
    {
        if(!Available())return "Disabled";
        try
        {
            string folder=Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0");
            // The administrator prompt blocks its caller. Keep the window responsive.
            using var p=await Task.Run(()=>Process.Start(new ProcessStartInfo(Path.Combine(folder,"powershell.exe"),Arguments){
                UseShellExecute=true,Verb="runas",WorkingDirectory=Environment.SystemDirectory,WindowStyle=ProcessWindowStyle.Hidden}));
            if(p==null)return "Failed";
            await p.WaitForExitAsync();
            return Decode(p.ExitCode);
        }
        catch(Win32Exception e) when(e.NativeErrorCode==1223){return "Canceled";}
        catch{return "Failed";}
    }
}
