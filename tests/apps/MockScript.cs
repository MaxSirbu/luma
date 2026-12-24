using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Linq;
using Luma;

public static class MockScript {
    const string FakeMock = """
        $global:demoP = [pscustomobject]@{
            Name='Fakename'; PackageFamilyName='fake_id'; PackageFullName='fake_full'; Version='1.2.3.4';
            NonRemovable=$false; IsFramework=$false; IsResourcePackage=$false; IsDevelopmentMode=$false;
            IsBundle=$false; IsPartiallyStaged=$false; Status='Ok'; SignatureKind='Store'
        }
        if ($env:fake -eq 'protected') { $global:demoP.NonRemovable=$true }
        if ($env:fake -eq 'changed') { $global:demoP.PackageFullName='updated' }
        if ($env:fake -eq 'renamed') { $global:demoP.Name='unplanned' }
        if ($env:fake -eq 'unsigned') { $global:demoP.SignatureKind='None' }
        if ($env:fake -eq 'unhealthy') { $global:demoP.Status='Modified' }
        if ($env:fake -eq 'installed') { $global:demoP.PackageFamilyName='Microsoft.DesktopAppInstaller_8wekyb3d8bbwe' }
        if ($env:fake -eq 'empty') { $global:demoP=$null }
        function Get-MockMenu { }
        function Get-DummyPackages($Name,$PackageTypeFilter) {
            if ($null -ne $global:demoP) { $global:demoP }
            if ($env:fake -eq 'many') { $global:demoP }
        }
        function Test-DummyDrop($Package) {
            if ($Package -ne 'fake_full' -or $env:fake -ne 'ok') { throw 'WRONG DROP' }
            $global:demoP=$null
        }
        function Get-DummyManifest($Package) { [xml]'<App><StartupTask TaskId="demo"/></App>' }

        """;
    public static void Run()
    {
        string folder=Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0");
        foreach(var (file,mode,expects) in new [] {
               ("InventoryScript","ok","\"Eligible\":true"),
               ("InventoryScript","empty","[]"),
               ("InventoryScript","protected","\"Eligible\":false"),
               ("StartupScript","ok","\"Task\":\"demo\""),
               ("LocatorScript","installed","\"Package\":\"fake_full\""),
               ("LocatorScript","empty","App Installer unavailable."),
               ("LocatorScript","ok","App Installer identity mismatch."),
               ("RemovalScript","ok","Verified"),
               ("RemovalScript","renamed","Preflight failed"),
               ("RemovalScript","unsigned","Preflight failed"),
               ("RemovalScript","unhealthy","Preflight failed"),
               ("RemovalScript","changed","Preflight failed"),
               ("RemovalScript","empty","Identity changed"),
               ("RemovalScript","protected","Preflight failed"),
               ("RemovalScript","many","Identity changed")})
        {
            string raw=(string)typeof(AppsPage).GetField(file, BindingFlags.Static|BindingFlags.NonPublic)!.GetRawConstantValue()!;
            string fake=FakeMock+Regex.Replace(raw,"(?m)^Import-Module [^\\n]*","")
                  .Replace("Get-StartApps","Get-MockMenu").Replace("Get-AppxPackageManifest","Get-DummyManifest").Replace("Get-AppxPackage","Get-DummyPackages")
                  .Replace("Remove-AppxPackage","Test-DummyDrop");
            if (fake.Contains("Appx",StringComparison.OrdinalIgnoreCase)|| fake.Contains("Import-Module")) throw new Exception("Production command detected");
            var start=new ProcessStartInfo(Path.Combine(folder,"powershell.exe")) {
                UseShellExecute=false, CreateNoWindow=true, WorkingDirectory=folder, RedirectStandardOutput=true,
                RedirectStandardError=true, StandardOutputEncoding=Encoding.UTF8
            };
            start.Environment["PSModulePath"]=Path.Combine(folder,"Modules");
            start.Environment["LUMA_SELECTED_FULL"]="fake_full";
            start.Environment["LUMA_SELECTED_FAMILY"]="fake_id";
            start.Environment["LUMA_SELECTED_NAME"]="Fakename";
            start.Environment["fake"]=mode;
            foreach(string arg in new[]{"-NoLogo","-NoProfile","-NonInteractive","-Command",fake}) start.ArgumentList.Add(arg);
            using var proc=Process.Start(start)!;
            string actual=proc.StandardOutput.ReadToEnd()+proc.StandardError.ReadToEnd();
            proc.WaitForExit();
            if (!actual.Contains(expects) || actual.Contains("WRONG DROP") || proc.ExitCode!=((file=="RemovalScript" && mode!="ok" || file=="LocatorScript" && mode!="installed")?1:0))
                throw new Exception($"{file} {mode}: {actual}");
            Console.WriteLine($"{file} {mode} OK");
        }
    }
}
