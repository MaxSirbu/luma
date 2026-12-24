using Microsoft.Win32;
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Threading.Tasks;

namespace Luma;

public static partial class AppsPage
{
    private enum Origin { Run, Run32, Folder, Manifest }
    private sealed record Registration(string Name, Origin Source, bool User, string Identifier = "");
    private sealed record ManifestItem(string App, string Task);
    private sealed record ManifestReport(ManifestItem[] Items, bool Incomplete);
    private sealed record StartupSnapshot(Registration[] Entries, bool Incomplete);
    private static bool OriginMatches(Registration item,int group)=>group switch
    {
        0=>true, 1=>item.Source is Origin.Run or Origin.Run32,
        2=>item.Source==Origin.Folder, 3=>item.Source==Origin.Manifest, _=>false
    };

    private static string OriginPath(Registration x)=>x.Source switch
    {
        Origin.Run32=>@"HKLM\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run",
        Origin.Run=>(x.User?"HKCU":"HKLM")+@"\SOFTWARE\Microsoft\Windows\CurrentVersion\Run",
        Origin.Folder=>x.User?@"%APPDATA%\Microsoft\Windows\Start Menu\Programs\Startup":
            @"%ProgramData%\Microsoft\Windows\Start Menu\Programs\Startup",
        _=>"AppxManifest.xml  ·  StartupTask"
    };
    private const string StartupScript = Prelude + """
        $partial = $false
        $items = @(foreach ($p in (Get-AppxPackage -PackageTypeFilter Main)) {
            try {
                $manifest = Get-AppxPackageManifest -Package $p.PackageFullName
                foreach ($task in $manifest.SelectNodes("//*[local-name()='StartupTask']")) {
                    [pscustomobject]@{ App=[string]$p.Name; Task=[string]$task.TaskId }
                }
            } catch { $partial = $true }
        })
        ConvertTo-Json -InputObject ([pscustomobject]@{ Items=$items; Incomplete=$partial }) -Depth 4 -Compress
        """;

    private static Task<StartupSnapshot> StartupScan(bool demo)
    {
        if (demo) return Task.FromResult(new StartupSnapshot([
            new("OneDrive", Origin.Run, true),
            new("Contoso Audio", Origin.Run32, false),
            new("Fabrikam Notes.lnk", Origin.Folder, true),
            new("SecurityHealth", Origin.Run, false),
            new("MSTeams", Origin.Manifest, true,"TeamsStartupTask")
        ], false));
        return Task.Run(async () =>
        {
            var items = new List<Registration>();
            bool incomplete=false;
            foreach (var (hive,view) in RegViews())
            {
                try
                {
                    using var root=RegistryKey.OpenBaseKey(hive,view);
                    using var run=root.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
                    if (run == null) continue;
                    foreach (string name in run.GetValueNames())
                    {
                        if (string.IsNullOrWhiteSpace(name)) continue;
                        items.Add(new(name, view == RegistryView.Registry32 ? Origin.Run32 : Origin.Run, hive == RegistryHive.CurrentUser));
                    }
                }
                catch { incomplete=true; }
            }
            foreach (var location in new[] { Environment.SpecialFolder.Startup, Environment.SpecialFolder.CommonStartup })
            {
                try
                {
                    string path = Environment.GetFolderPath(location, Environment.SpecialFolderOption.DoNotVerify);
                    if (path.Length == 0 || path.StartsWith(@"\\", StringComparison.Ordinal))
                    {
                        incomplete=true;
                        continue;
                    }
                    foreach (var file in Directory.EnumerateFiles(path))
                    {
                        var name = Path.GetFileName(file);
                        if (!Eq(name, "desktop.ini")) items.Add(new(name, Origin.Folder, location == Environment.SpecialFolder.Startup));
                    }
                }
                catch (DirectoryNotFoundException) { }
                catch { incomplete=true; }
            }
            try
            {
                string json = await Execute(demo,null,true);
                var report = JsonSerializer.Deserialize<ManifestReport>(json) ?? throw new InvalidDataException();
                incomplete |= report.Incomplete;
                foreach (var item in report.Items)
                    items.Add(new(item.App, Origin.Manifest, true, item.Task));
            }
            catch { incomplete=true; }
            return new StartupSnapshot(items.ToArray(),incomplete);
        });
    }

    private static string SourceName(Registration item, bool ro)
    {
        string scope=item.User ? (ro ? "Contul tău" : "Your account") : (ro ? "Toate conturile" : "All accounts");
        return scope+"    ·    "+(item.Source switch
        {
            Origin.Run => item.User ? @"HKCU\…\Run" : @"HKLM\…\Run",
            Origin.Run32 => @"HKLM\…\Run  (32-bit)",
            Origin.Manifest => "Appx / MSIX    ·    " + item.Identifier,
            _ => item.User ? "shell:startup" : "shell:common startup"
        });
    }

    private static string Explain(Registration item, bool ro)
    {
        string T(string en, string romanian) => ro ? romanian : en;
        return item.Name.ToLowerInvariant() switch
        {
            "securityhealth" => T("Windows Security typically uses this name for its notification icon. Keep security notifications available.",
                "Securitate Windows folosește de regulă acest nume pentru pictograma de notificări. Păstrează notificările de securitate active."),
            "onedrive" or "microsoft.onedrivesync" => T("OneDrive normally starts file synchronization at sign-in. Pausing automatic startup can delay uploads and backups until you open it.",
                "OneDrive pornește de regulă sincronizarea la conectare. Oprirea lansării automate poate întârzia încărcarea fișierelor și copiile de rezervă până când deschizi aplicația."),
            "msteams" or "microsoftteams" or "com.squirrel.teams.teams" or "discord" or "slack" or "5319275a.whatsappdesktop" =>
                T("Chat clients can show incoming messages and call alerts at sign-in. If you disable automatic startup, open the app to receive alerts.",
                "Aplicațiile de chat pot afișa mesaje și apeluri după conectare. Dacă dezactivezi lansarea automată, deschide aplicația pentru a primi alerte."),
            "spotify" or "spotifyab.spotifymusic" or "steam" or "epicgameslauncher" =>
                T("This launcher may check for updates or prepare your library at sign-in. You can usually open it when needed.",
                "Această aplicație poate verifica actualizările sau pregăti biblioteca după conectare. De obicei, o poți deschide când ai nevoie."),
            "dropbox" or "googledrivefs" or "google drive" or "icloud" =>
                T("Cloud file synchronization may wait until the app is opened. Check that uploads have finished before changing this setting.",
                "Sincronizarea în cloud poate aștepta deschiderea aplicației. Verifică dacă încărcările s-au încheiat înainte de a modifica setarea."),
            "microsoft.powertoys" or "powertoys" or "sharex" or "sharex.lnk" =>
                T("Keyboard shortcuts or desktop tools may be unavailable until you open the app.",
                "Comenzile rapide sau instrumentele pentru desktop pot fi indisponibile până când deschizi aplicația."),
            "microsoft.yourphone" or "microsoftwindows.crossdevice" =>
                T("Phone notifications and cross-device features may start later if the app only launches manually.",
                "Notificările telefonului și funcțiile între dispozitive pot porni mai târziu dacă deschizi aplicația manual."),
            _ => item.Source switch
            {
                Origin.Folder => T("Windows can launch this file or shortcut at sign-in. Check its target in the indicated Startup folder before changing anything.",
                    "Windows poate deschide acest fișier sau această comandă rapidă la conectare. Verifică destinația în folderul indicat înainte de a schimba ceva."),
                Origin.Manifest => T("This packaged app declares a startup task. It may be optional, inactive or controlled by policy. Check its state in Windows.",
                    "Pachetul declară o sarcină de pornire. Poate fi opțională, inactivă sau controlată de o politică. Verifică starea în Windows."),
                _ => T("A desktop program registered this name to start at sign-in. Check the publisher and purpose in Task Manager before disabling it.",
                    "Un program desktop a înregistrat acest nume pentru lansare la conectare. Verifică editorul și rolul în Managerul de activități înainte de a dezactiva intrarea.")
            }
        };
    }

    public static FrameworkElement BuildStartup(bool ro, bool demo, Action<string> log)
    {
        string T(string en,string romanian) => ro ? romanian : en;
        var root=new StackPanel();
        var intro=new StackPanel();
        intro.Children.Add(Label(T("What can start at sign-in", "Ce poate porni la conectare"), 17, Ink,true));
        intro.Children.Add(Hint(T("This list includes inactive registrations. Use Windows to check the actual state and switch apps on or off. A name alone does not verify the publisher.",
            "Lista include și înregistrări inactive. Verifică în Windows starea actuală și activează sau dezactivează aplicațiile de acolo. Numele singur nu confirmă identitatea editorului.")));
        var notice=Hint("",Warn);
        var bar=new WrapPanel { Margin=new Thickness(0,14,0,0) };
        bar.Children.Add(Command(T("Manage startup in Windows", "Gestionează pornirea în Windows"),
            ()=>Launch(demo,"ms-settings:startupapps",ro,notice),true));
        var refresh=Command(T("Rescan","Rescanare"));
        bar.Children.Add(refresh);
        intro.Children.Add(bar);
        intro.Children.Add(Hint(T("For startup impact, press Ctrl + Shift + Esc and open Startup apps in Task Manager.",
            "Pentru impactul asupra pornirii, apasă Ctrl + Shift + Esc și deschide Aplicații de pornire în Managerul de activități.")));
        intro.Children.Add(notice);
        root.Children.Add(Panel(intro));
        var search=QueryBox(T("Search startup registrations","Caută înregistrări de pornire"));
        root.Children.Add(SearchLine(T("Search","Caută"),search));
        var scope=new WrapPanel();
        var any=Command(T("Any account","Orice cont"));
        var current=Command(T("Your account","Contul tău"));
        var machine=Command(T("All accounts","Toate conturile"));
        var filters=new[] {any,current,machine};
        foreach (var b in filters) scope.Children.Add(b);
        root.Children.Add(scope);
        var sources=new WrapPanel();
        var types=new[] { Command(T("All sources","Toate sursele")), Command(T("Registry","Registru")),
            Command(T("Startup folders","Foldere de pornire")),Command(T("Packaged apps","Aplicații împachetate")) };
        foreach(var b in types) sources.Children.Add(b);
        root.Children.Add(sources);
        var totals=Label("",13,Mint,true);
        totals.Margin=new Thickness(0,6,0,10);
        root.Children.Add(totals);
        var rows=new StackPanel();
        root.Children.Add(rows);
        var snapshot=new StartupSnapshot([],false);
        bool loading=false;
        int filter=0, origin=0, capacity=30;
        void Render()
        {
            rows.Children.Clear();
            for (int i=0;i<filters.Length;i++)
            {
                filters[i].Foreground=ColorOf(i == filter ? Mint : Ink);
                filters[i].Background=ColorOf(i == filter ? "#1B3935" : "#212A36");
            }
            for (int i=0;i<types.Length;i++)
            {
                types[i].Foreground=ColorOf(i == origin ? Mint : Ink);
                types[i].Background=ColorOf(i == origin ? "#1B3935" : "#212A36");
            }
            if (loading) { totals.Text=T("Reading startup locations…","Se citesc locațiile de pornire…"); return; }
            var items=snapshot.Entries
                .Where(x=>(filter==0 || x.User==(filter==1)) && OriginMatches(x,origin) &&
                    Matches(search.Text,x.Name,SourceName(x,ro),OriginPath(x),Explain(x,ro)))
                .OrderBy(x=>x.Name).ToList();
            totals.Text=$"{items.Count}  ·  " + T("Startup registrations","Înregistrări de pornire");
            if (items.Count==0) rows.Children.Add(Panel(Label(T("No matching registrations.","Nicio înregistrare corespunzătoare."),13,Muted)));
            foreach (var x in items.Take(capacity))
            {
                var card=Row(x.Name,Explain(x,ro),SourceName(x,ro));
                card.ToolTip=OriginPath(x);
                rows.Children.Add(card);
            }
            if (items.Count>capacity) rows.Children.Add(Command(T("Show more","Afișează mai multe"),()=>{ capacity+=30; Render(); }));
        }
        async Task Reload()
        {
            if (loading) return;
            refresh.IsEnabled=false;
            loading=true;
            capacity=30;
            Render();
            try
            {
                snapshot=await StartupScan(demo);
                notice.Text=snapshot.Incomplete ? T("Some startup locations or manifests could not be read.",
                    "Unele locații de pornire sau manifeste nu au putut fi citite.") : "";
            }
            catch { snapshot=new([],true); notice.Text=T("Scan failed.","Scanarea a eșuat."); }
            finally { refresh.IsEnabled=true; loading=false; Render(); }
        }
        for (int i=0;i<filters.Length;i++)
        {
            int n=i;
            filters[n].Click+=(_,_)=>{ filter=n; capacity=30; Render(); };
        }
        for(int i=0;i<types.Length;i++)
        {
            int group=i;
            types[group].Click+=(_,_)=>{origin=group;capacity=30;Render();};
        }
        search.TextChanged+=(_,_)=>{ capacity=30; Render(); };
        refresh.Click+=async (_,_)=>await Reload();
        _=Reload();
        return root;
    }
}

