using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace Luma;

public static partial class AppsPage
{
    private sealed record Choice(string Name, string Title, string En, string Ro, string PublisherId = "8wekyb3d8bbwe")
    {
        public string Family => Name + "_" + PublisherId;
        public string Store => "ms-windows-store://search/?query=" + Uri.EscapeDataString(Title);
        public string Description(bool ro) => ro ? Ro : Original[Name] + "\n" + En;
    }

    // The allowed set is compiled into the application. Exact identities, never searches.
    private static readonly Choice[] Options =
    [
        new("Microsoft.BingNews", "Microsoft News",
            "Removing this app leaves the Widgets feed in place.",
            "Afișează știri și trimite alerte. Fluxul de știri din Widgeturi rămâne disponibil."),
        new("Microsoft.BingWeather", "MSN Weather",
            "Write down favorite places before removing it.",
            "Afișează prognoze și locuri salvate. Notează localitățile favorite înainte de dezinstalare."),
        new("Microsoft.MicrosoftSolitaireCollection", "Microsoft Solitaire Collection",
            "Sync your progress first if you play.",
            "Include variante de Solitaire și provocări. Dacă te joci, sincronizează progresul înainte de dezinstalare."),
        new("Microsoft.WindowsFeedbackHub", "Feedback Hub",
            "The Win + F shortcut may stop working.",
            "Permite raportarea problemelor din Windows. Comanda Win + F poate înceta să funcționeze."),
        new("Clipchamp.Clipchamp", "Microsoft Clipchamp",
            "Export projects and keep copies of original media first. Local project assets can be lost.",
            "Editor video. Exportă proiectele și păstrează copii ale materialelor originale. Resursele locale se pot pierde.", "yxz26nhyzhsrt"),
        new("Microsoft.Todos", "Microsoft To Do",
            "Check that recent changes have synced and expect local reminders to stop.",
            "Gestionează liste, mementouri și activități. Verifică sincronizarea modificărilor recente. Mementourile locale vor înceta."),
        new("Microsoft.MicrosoftOfficeHub", "Microsoft 365 Copilot",
            "Removing the hub leaves separately installed Office programs in place.",
            "Oferă acces la fișiere, aplicații Microsoft 365 și funcții IA. Programele Office instalate separat rămân pe calculator."),
        new("Microsoft.WindowsAlarms", "Windows Clock",
            "Replace any important alarms before uninstalling.",
            "Rulează alarme, temporizatoare și sesiuni de concentrare. Configurează alarmele importante în altă aplicație înainte de dezinstalare."),
        new("Microsoft.WindowsSoundRecorder", "Windows Sound Recorder",
            "Export the recordings you want to keep.",
            "Înregistrează sunet de la microfon. Exportă înregistrările pe care vrei să le păstrezi."),
        new("Microsoft.PowerAutomateDesktop", "Power Automate",
            "Removing it can interrupt scheduled automations. Back up your flows first.",
            "Execută fluxuri de lucru pe calculator. Dezinstalarea poate întrerupe automatizările programate. Salvează fluxurile în prealabil."),
        new("MSTeams", "Microsoft Teams",
            "Keep this client if your school or employer relies on meetings or sign-in alerts.",
            "Chat, apeluri și întâlniri pentru serviciu, școală și conturi personale. Păstrează aplicația dacă ai nevoie de întâlniri sau notificări."),
        new("MicrosoftTeams", "Microsoft Teams (classic)",
            "Verify that the new Teams client works first. Reinstallation of the old app may be unavailable.",
            "Versiune veche pentru chat și apeluri personale. Verifică dacă noua aplicație Teams funcționează. Este posibil să nu poți reinstala versiunea veche."),
        new("MicrosoftCorporationII.QuickAssist", "Quick Assist",
            "Keep it if you rely on a trusted helper for remote support.",
            "Partajează ecranul și permite controlul la distanță pentru asistență. Păstreaz-o dacă primești astfel ajutor de la o persoană de încredere."),
        new("Microsoft.Windows.DevHome", "Dev Home",
            "Check whether you rely on linked widgets. The retired dashboard may be unavailable for reinstall.",
            "Panou de instrumente și configurare pentru dezvoltatori. Verifică dacă folosești widgeturile asociate. Aplicația retrasă poate lipsi din magazin."),
        new("SpotifyAB.SpotifyMusic", "Spotify",
            "Local downloads can be lost. Uninstalling the app leaves paid subscriptions active.",
            "Redă muzică și podcasturi. Se pot pierde descărcările locale. Dezinstalarea lasă abonamentele plătite active.", "zpdnekdrzrea0"),
        new("4DF9E0F8.Netflix", "Netflix",
            "Downloaded media can be lost. Uninstalling the app leaves paid subscriptions active.",
            "Redă filme și seriale. Se pot pierde descărcările. Dezinstalarea lasă abonamentele plătite active.", "mcm4njqhnhss8"),
        new("Microsoft.BingTranslator", "Microsoft Translator",
            "Save translations and check for another offline option first. Reinstall may be unavailable.",
            "Aplicație veche de traducere. Salvează traducerile și verifică alternativele fără internet. Este posibil să nu o mai poți reinstala."),
        new("Microsoft.SkypeApp", "Skype",
            "Export any remaining local data first. The retired client may be unavailable for reinstall.",
            "Clientul vechi de mesagerie și apeluri. Exportă datele locale. Este posibil să nu poți reinstala aplicația retrasă."),
        new("Microsoft.ZuneVideo", "Movies & TV",
            "Check another playback option before removing downloaded media.",
            "Redă fișiere video și filme cumpărate. Verifică opțiunile de redare înainte de a pierde accesul la descărcări."),
        new("Microsoft.BingFinance", "MSN Money",
            "Export your watchlist first. This older app may be unavailable for reinstall.",
            "Urmărește piețe și liste de instrumente financiare. Exportă lista în prealabil. Aplicația veche poate lipsi din magazin."),
        new("Microsoft.Getstarted", "Microsoft Tips",
            "Later Windows releases may no longer offer this app for download.",
            "Prezintă tutoriale Windows. În versiunile recente ale Windows, aplicația poate lipsi din magazin."),
        new("Microsoft.549981C3F5F10", "Cortana",
            "Removing this retired app may be permanent.",
            "Vechiul asistent vocal. Aplicația a fost retrasă și este posibil să nu o mai poți reinstala."),
        new("Microsoft.WindowsMaps", "Windows Maps",
            "Save favorite locations elsewhere. The retired app may be unavailable for reinstall.",
            "Aplicație veche pentru hărți și rute. Salvează în altă parte locurile favorite. Este posibil ca reinstalarea să nu fie disponibilă."),
        new("Microsoft.Microsoft3DViewer", "3D Viewer",
            "Choose another viewer before removing this older app. Reinstall may be unavailable.",
            "Afișează modele tridimensionale. Alege alt vizualizator înainte de eliminare. Este posibil să nu poți reinstala aplicația."),
        new("Microsoft.3DBuilder", "3D Builder",
            "Export projects. This legacy app may be unavailable for reinstall.",
            "Editează modele 3D pentru imprimare. Exportă proiectele. Este posibil să nu poți reinstala aplicația veche."),
        new("Microsoft.Print3D", "Print 3D",
            "Check your printing workflow first. This older utility may be unavailable for reinstall.",
            "Pregătește modele pentru imprimarea 3D. Verifică dacă mai ai nevoie de utilitar. Reinstalarea poate fi indisponibilă."),
        new("Microsoft.BingSports", "MSN Sports",
            "This discontinued app may be unavailable for reinstall.",
            "Afișează rezultate și știri sportive. Aplicația a fost retrasă și poate lipsi din magazin."),
        new("Microsoft.BingTravel", "MSN Travel",
            "Export any itineraries. Reinstall may be unavailable.",
            "Ghiduri vechi pentru călătorii. Exportă itinerarele salvate. Reinstalarea poate fi indisponibilă."),
        new("Microsoft.BingFoodAndDrink", "MSN Food & Drink",
            "Copy saved recipes first. Reinstall may be unavailable.",
            "Colecție veche de rețete. Copiază rețetele salvate înainte de dezinstalare. Reinstalarea poate fi indisponibilă."),
        new("Microsoft.BingHealthAndFitness", "MSN Health & Fitness",
            "Export any personal records first. Reinstall may be unavailable.",
            "Aplicație veche pentru urmărirea activității fizice. Exportă datele personale. Reinstalarea poate fi indisponibilă."),
        new("Microsoft.NetworkSpeedTest", "Network Speed Test",
            "Save past results first if you want to keep your connection history.",
            "Măsoară vitezele de transfer și latența. Salvează rezultatele anterioare dacă vrei să păstrezi istoricul."),
        new("Microsoft.Office.Sway", "Sway",
            "Make sure your presentations are available online first. Reinstalling the desktop app may be unavailable.",
            "Creează prezentări și rapoarte interactive. Verifică dacă proiectele sunt accesibile online. Este posibil să nu poți reinstala aplicația desktop."),
        new("AmazonVideo.PrimeVideo", "Prime Video",
            "Offline videos may be lost. Removing this app leaves your subscription active.",
            "Redă filme și seriale prin Amazon Prime Video. Descărcările locale se pot pierde. Abonamentul rămâne activ.", "pwbj9vvecjh7j"),
        new("king.com.CandyCrushSaga", "Candy Crush Saga",
            "Sync game progress first. Items saved only on this device can be lost.",
            "Joc de logică în care grupezi bomboane. Sincronizează progresul înainte de dezinstalare. Elementele stocate doar local se pot pierde.", "kgqvnymyfvs32"),
        new("king.com.CandyCrushSodaSaga", "Candy Crush Soda Saga",
            "Check that progress has synced. Local extras may be lost.",
            "Joc de logică în care grupezi bomboane în niveluri tematice. Verifică sincronizarea progresului. Bonusurile locale se pot pierde.", "kgqvnymyfvs32"),
        new("king.com.BubbleWitch3Saga", "Bubble Witch 3 Saga",
            "Sync your progress before removal. Items saved only on this device can be lost.",
            "Joc de logică în care potrivești bile colorate. Sincronizează progresul. Elementele stocate doar local se pot pierde.", "kgqvnymyfvs32")
    ];

    private sealed record Package(string Name, string Family, string Full, string Version, bool Eligible,
        string Publisher="", string Signature="", string Status="", string StartId="", string StartTitle="");
    private sealed record ProgramItem(string Title, string Version, string Publisher, bool User, int SizeKiB=0,
        string LastServiced="", string View="");
    private sealed record Snapshot(Package[] Packages, ProgramItem[] Programs, bool PackagesUnavailable, bool Incomplete);
    private static bool Eq(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    private static Choice? Lookup(Package p) => Options.FirstOrDefault(c => Eq(c.Name, p.Name) && Eq(c.Family, p.Family));

    private static bool Allowed(Package p)
    {
        if (!p.Eligible || p.Signature!="Store" || p.Status!="Ok" || Lookup(p) is not { } c || string.IsNullOrEmpty(p.Full) || p.Full.Length > 180)
            return false;
        var fields = p.Full.Split('_');
        return fields.Length == 5 && Eq(fields[0], c.Name) && Eq(fields[4], c.PublisherId) &&
            fields[1] == p.Version && Regex.IsMatch(fields[1], @"\A[0-9]{1,5}(\.[0-9]{1,5}){3}\z") &&
            fields[2] is "x86" or "x64" or "arm64" or "arm" or "neutral" && fields[3].Length == 0;
    }

    private static bool Ready(Package p, IEnumerable<Package> current)
    {
        var same = current.Where(x => Eq(p.Name, x.Name)).Take(2).ToArray();
        return same.Length == 1 && p == same[0] && Allowed(p);
    }

    private static ProgramItem[] Programs(out bool incomplete)
    {
        var result = new HashSet<ProgramItem>();
        incomplete = false;
        foreach (var (hive, view) in RegViews())
        {
            try
            {
                using var root = RegistryKey.OpenBaseKey(hive, view);
                using var list = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
                if (list is null) continue;
                foreach (var key in list.GetSubKeyNames())
                {
                    try
                    {
                        using var app = list.OpenSubKey(key);
                        if (app is null || app.GetValue("SystemComponent") is 1 || app.GetValue("ParentKeyName") != null) continue;
                        string Value(string field) => (app.GetValue(field, null, RegistryValueOptions.DoNotExpandEnvironmentNames)
                            as string ?? "").Trim();
                        var title = Value("DisplayName");
                        if (title.Length > 0)
                        {
                            int size=app.GetValue("EstimatedSize") is int n && n>0 ? n : 0;
                            var date=DateOnly.TryParseExact(Value("InstallDate"),"yyyyMMdd",System.Globalization.CultureInfo.InvariantCulture,
                                System.Globalization.DateTimeStyles.None,out var d)?d.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture):"";
                            result.Add(new(title,Value("DisplayVersion"),Value("Publisher"),hive==RegistryHive.CurrentUser,
                                size,date,view==RegistryView.Registry32?"32":view==RegistryView.Registry64?"64":""));
                        }
                    }
                    catch { incomplete = true; }
                }
            }
            catch { incomplete = true; }
        }
        return result.ToArray();
    }

    private static IEnumerable<(RegistryHive Hive, RegistryView View)> RegViews()
    {
        yield return (RegistryHive.CurrentUser, RegistryView.Default);
        yield return (RegistryHive.LocalMachine, RegistryView.Registry64);
        yield return (RegistryHive.LocalMachine, RegistryView.Registry32);
    }

    private const string Prelude = """
        $ErrorActionPreference = 'Stop'
        $ProgressPreference = 'SilentlyContinue'
        $WarningPreference = 'SilentlyContinue'
        [Console]::OutputEncoding = [System.Text.Encoding]::UTF8
        Import-Module ($PSHOME + '\Modules\Appx\Appx.psd1') -ErrorAction Stop
        function Test-OptionalApp($item) {
            return ($item.NonRemovable -eq $false -and $item.IsFramework -eq $false -and
                $item.IsResourcePackage -eq $false -and $item.IsDevelopmentMode -eq $false -and
                $item.IsBundle -eq $false -and $item.IsPartiallyStaged -eq $false -and
                [string]$item.Status -eq 'Ok' -and [string]$item.SignatureKind -eq 'Store')
        }

        """;
    private const string InventoryScript = Prelude + """
        $menu = @{}
        try {
            foreach ($row in @(Get-StartApps -ErrorAction Stop)) {
                $parts = ([string]$row.AppID).Split('!')
                if ($parts.Count -eq 2) {
                    if ($menu.ContainsKey($parts[0])) { $menu[$parts[0]] = $null }
                    else { $menu[$parts[0]] = $row }
                }
            }
        } catch { $menu = @{} }
        $items = @(Get-AppxPackage -PackageTypeFilter Main | ForEach-Object {
            $entry = $menu[[string]$_.PackageFamilyName]
            [pscustomobject]@{
                Name    = [string]$_.Name
                Family  = [string]$_.PackageFamilyName
                Full    = [string]$_.PackageFullName
                Version = [string]$_.Version
                Eligible = [bool](Test-OptionalApp $_)
                Publisher = [string]$_.Publisher
                Signature = [string]$_.SignatureKind
                Status = [string]$_.Status
                StartId = [string]$entry.AppID
                StartTitle = [string]$entry.Name
            }
        })
        ConvertTo-Json -InputObject $items -Compress
        """;

    private const string RemovalScript = Prelude + """
        $items = @(Get-AppxPackage -PackageTypeFilter Main -Name $env:LUMA_SELECTED_NAME)
        if ($items.Count -ne 1) { throw 'Identity changed.' }
        $item = $items[0]
        if (($item.Name -ne $env:LUMA_SELECTED_NAME) -or
            ($item.PackageFamilyName -ne $env:LUMA_SELECTED_FAMILY) -or
            ($item.PackageFullName -ne $env:LUMA_SELECTED_FULL) -or
            !(Test-OptionalApp $item)) { throw 'Preflight failed.' }
        Remove-AppxPackage -Package $item.PackageFullName -ErrorAction Stop
        $left = @(Get-AppxPackage -PackageTypeFilter Main -Name $env:LUMA_SELECTED_NAME)
        if ($left.Count -ne 0) { throw 'Still present.' }
        'Verified'
        """;

    // No commands or paths come from registry values, user queries or command-line arguments.
    private static async Task<string> Execute(bool demo, Package? target, bool startup = false, bool locateWinGet = false,Package? opening=null,CancellationToken cancel=default)
    {
        if (demo || !OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
            throw new InvalidOperationException();
        var home = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0");
        var start = new ProcessStartInfo(Path.Combine(home, "powershell.exe"))
        {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = home,
            RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8
        };
        start.Environment["PSModulePath"] = Path.Combine(home, "Modules");
        foreach (var arg in new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-Command",
            target != null ? RemovalScript : startup ? StartupScript : locateWinGet ? LocatorScript : opening!=null?ActivationCheck:InventoryScript })
            start.ArgumentList.Add(arg);
        if (target != null)
        {
            if (!Allowed(target)) throw new InvalidOperationException();
            start.Environment["LUMA_SELECTED_NAME"] = target.Name;
            start.Environment["LUMA_SELECTED_FULL"] = target.Full;
            start.Environment["LUMA_SELECTED_FAMILY"] = target.Family;
        }
        if(opening!=null)
        {
            if(target!=null || startup || locateWinGet || !AllowStart(opening))throw new InvalidOperationException();
            start.Environment["LUMA_APP_NAME"]=opening.Name;
            start.Environment["LUMA_APP_FULL"]=opening.Full;
            start.Environment["LUMA_APP_FAMILY"]=opening.Family;
            start.Environment["LUMA_APP_ID"]=opening.StartId;
        }
        using var process = Process.Start(start) ?? throw new InvalidOperationException();
        // A removal is never interrupted by the caller.
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(target == null ? cancel : CancellationToken.None);
        timeout.CancelAfter(TimeSpan.FromSeconds(target == null ? 75 : 180));
        var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
        var errors = process.StandardError.ReadToEndAsync(timeout.Token);
        try
        {
            await process.WaitForExitAsync(timeout.Token);
            var failure = await errors;
            var data = (await output).Trim().TrimStart('\uFEFF');
            if (process.ExitCode != 0 || !string.IsNullOrWhiteSpace(failure)) throw new InvalidOperationException();
            if (target != null && data != "Verified") throw new InvalidOperationException();
            return data;
        }
        catch (OperationCanceledException)
        {
            try { if (!process.HasExited) process.Kill(); } catch { /* The system can finish a removal asynchronously. */ }
            throw;
        }
    }

    private static Task<Snapshot> Scan(bool demo)
    {
        if (demo)
        {
            var apps = Options.Take(8).Select(Sample).Append(
                new("Microsoft.WindowsCalculator", "Microsoft.WindowsCalculator_8wekyb3d8bbwe",
                    "Microsoft.WindowsCalculator_1.2.3.4_x64__8wekyb3d8bbwe", "1.2.3.4", true, "CN=Microsoft Corporation",
                    "Store","Ok","Microsoft.WindowsCalculator_8wekyb3d8bbwe!App","Calculator")).ToArray();
            ProgramItem[] programs = [new("Contoso Studio", "2.0", "Contoso", true, 352421, "2025-04-17"),
                new("Fabrikam Audio", "10.2", "Fabrikam", false, 1512200,"2025-09-28","64")];
            return Task.FromResult(new Snapshot(apps, programs, false, false));
        }
        return Task.Run(async () =>
        {
            var programs = Programs(out bool incomplete);
            try
            {
                var packages = JsonSerializer.Deserialize<Package[]>(await Execute(demo, null)) ?? throw new InvalidDataException();
                return new Snapshot(packages, programs, false, incomplete);
            }
            catch { return new Snapshot([], programs, true, incomplete); }
        });
    }

    private static Package Sample(Choice c) =>
        new(c.Name, c.Family, c.Name + "_1.0.0.0_x64__" + c.PublisherId, "1.0.0.0", true,
            "CN="+(c.PublisherId=="8wekyb3d8bbwe"?"Microsoft Corporation":c.PublisherId),
            "Store","Ok",c.Family+"!App",c.Title);
}
