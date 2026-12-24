using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows.Controls;

namespace Luma;

public static partial class AppsPage
{
    private const string SettingsForApp = "ms-settings:appsfeatures-app?";
    private static bool FamilySyntax(string name) => name.Length<=64 &&
        Regex.IsMatch(name,@"\A[A-Za-z0-9][A-Za-z0-9.\-]{2,49}_[a-z0-9]{13}\z",RegexOptions.CultureInvariant);
    private static bool IsAppSettings(string uri) => uri.StartsWith(SettingsForApp,StringComparison.Ordinal) &&
        FamilySyntax(uri[SettingsForApp.Length..]);
    private static string? AppSettings(Package app)
    {
        if(!FamilySyntax(app.Family) || !app.Family.StartsWith(app.Name+"_",StringComparison.Ordinal))return null;
        var parts=app.Full.Split('_');
        if(parts.Length!=5 || parts[0]!=app.Name || app.Name+"_"+parts[4]!=app.Family || parts[1]!=app.Version) return null;
        return SettingsForApp+app.Family;
    }

    // A deliberately smaller set than the uninstaller's catalog. Do not launch arbitrary
    // desktop commands, package helpers, remote assistance tools or automation runtimes.
    private static readonly string[] Launchable =
    [
        "Microsoft.WindowsCalculator","Microsoft.WindowsNotepad","Microsoft.Paint","Microsoft.WindowsAlarms",
        "Microsoft.BingWeather","Microsoft.BingNews","Microsoft.Todos","Microsoft.MicrosoftSolitaireCollection",
        "Microsoft.WindowsSoundRecorder","Microsoft.WindowsFeedbackHub","Microsoft.ZuneVideo"
    ];

    private static bool AllowStart(Package p)
    {
        if(!p.Eligible || p.Status!="Ok" || p.Signature!="Store" || !Launchable.Contains(p.Name) ||
            p.Family!=p.Name+"_8wekyb3d8bbwe" || AppSettings(p)==null ||
            !p.StartId.StartsWith(p.Family+"!",StringComparison.Ordinal))return false;
        var appId=p.StartId[(p.Family.Length+1)..];
        return Regex.IsMatch(appId,@"\A[A-Za-z][a-zA-Z0-9.]{0,63}\z") &&
            Regex.IsMatch(p.Version,@"\A[0-9]{1,5}(\.[0-9]{1,5}){3}\z") &&
            p.Full.Split('_')[2] is "x86" or "x64" or "arm64" or "arm" or "neutral" &&
            p.Full.Split('_')[3]=="";
    }

    private const string ActivationCheck = Prelude + """
        $matchesFound = @(Get-AppxPackage -PackageTypeFilter Main -Name $env:LUMA_APP_NAME)
        if ($matchesFound.Count -ne 1) { throw 'Missing or ambiguous package.' }
        $item = $matchesFound[0]
        if ($item.Name -cne $env:LUMA_APP_NAME -or $item.PackageFullName -cne $env:LUMA_APP_FULL -or
            $item.PackageFamilyName -cne $env:LUMA_APP_FAMILY -or !(Test-OptionalApp $item)) {
            throw 'Package changed.'
        }
        $prefix = $item.PackageFamilyName + '!'
        $ids = @(Get-StartApps | Where-Object { ([string]$_.AppID).StartsWith($prefix,[StringComparison]::OrdinalIgnoreCase) })
        if ($ids.Count -ne 1 -or $ids[0].AppID -cne $env:LUMA_APP_ID) { throw 'Start entry changed.' }
        $manifest = Get-AppxPackageManifest -Package $item.PackageFullName
        $apps = @($manifest.Package.Applications.Application)
        if ($apps.Count -ne 1 -or ($prefix + $apps[0].Id) -cne $env:LUMA_APP_ID) { throw 'Ambiguous manifest.' }
        'Eligible'
        """;

    [ComImport,Guid("2E941141-7F97-4756-BA1D-9DECDE894A3D"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IApplicationActivationManager
    {
        [PreserveSig]
        int ActivateApplication([MarshalAs(UnmanagedType.LPWStr)] string appUserModelId,
            [MarshalAs(UnmanagedType.LPWStr)] string? arguments,uint options,out uint pid);
    }

    private static Button OpenButton(Package app,bool demo,bool ro,TextBlock notice)
    {
        string T(string en,string romanian)=>ro?romanian:en;
        string caption=T("Open app","Deschide aplicația");
        var button=Command(caption);
        button.Click+=async (_,_)=>{
            if(demo){notice.Text=T("Simulation only. No app was opened.","Simulare. Nicio aplicație nu a fost deschisă.");return;}
            if(!button.IsEnabled||!AllowStart(app)||!button.IsLoaded)return;
            button.IsEnabled=false;
            Caption(button,T("Verifying…","Se verifică…"));
            try
            {
                if(await Execute(false,null,opening:app)!="Eligible")throw new InvalidOperationException();
                if(!button.IsLoaded||!button.IsVisible||IsBusy)return;
                var cls=Type.GetTypeFromCLSID(new Guid("45BA127D-10A8-46EA-8AB7-56EA9078943C"),true)!;
                var manager=(IApplicationActivationManager)Activator.CreateInstance(cls)!;
                try
                {
                    int result=manager.ActivateApplication(app.StartId,null,0,out uint pid);
                    if(result<0||pid==0)throw new InvalidOperationException();
                    notice.Text="";
                }
                finally { Marshal.FinalReleaseComObject(manager); }
            }
            catch
            {
                notice.Text=T("Windows could not verify or open a unique app. Rescan or use Start.",
                    "Windows nu a putut verifica și deschide o aplicație unică. Repetă scanarea sau folosește meniul Start.");
            }
            finally { button.IsEnabled=true;Caption(button,caption); }
        };
        return button;
    }
}
