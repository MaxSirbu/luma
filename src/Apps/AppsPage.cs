using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace Luma;

public static partial class AppsPage
{
    private const string Ink = "#EEF3FA", Muted = "#AAB8CA", Mint = "#69E3C0", Base = "#101419", Warn = "#FFCC85";
    private static Brush ColorOf(string value)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(value));
        brush.Freeze();
        return brush;
    }

    private static TextBlock Label(string text, double size=13, string color=Ink, bool strong=false) => new()
    {
        Text = text, TextWrapping = TextWrapping.Wrap, FontSize = size,
        Foreground = ColorOf(color), FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal,
        VerticalAlignment = VerticalAlignment.Center
    };

    private static void Caption(Button button, string text)
    {
        var label = Label(text,13,Ink,true);
        label.SetBinding(TextBlock.ForegroundProperty, new System.Windows.Data.Binding("Foreground") { Source=button });
        button.Content=label;
        AutomationProperties.SetName(button,text);
    }

    private static Button Command(string title, Action? run=null, bool primary=false)
    {
        var b = new Button { Margin = new Thickness(0, 0, 8, 6), VerticalAlignment = VerticalAlignment.Center };
        Caption(b,title);
        if (primary) { b.Background = ColorOf(Mint); b.Foreground = ColorOf(Base); }
        if (run != null) b.Click += (_, _) => run();
        return b;
    }

    private static Border Panel(UIElement child) => new()
    {
        Background = ColorOf("#191F27"), BorderBrush = ColorOf("#2A333F"), BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(12), Padding = new Thickness(17, 14, 17, 14),
        Margin = new Thickness(0, 0, 0, 8), Child = child
    };

    private static TextBlock Hint(string text, string color=Muted)
    {
        var t = Label(text, 13, color);
        t.Margin = new Thickness(0, 4, 0, 0);
        if (text.Length == 0)
        {
            var style=new Style(typeof(TextBlock));
            var hide=new Trigger { Property=TextBlock.TextProperty, Value="" };
            hide.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Collapsed));
            style.Triggers.Add(hide);
            t.Style=style;
        }
        return t;
    }

    private static TextBox QueryBox(string label)
    {
        var query = new TextBox { MinWidth = 165, MaxLength=120, ToolTip = label, VerticalContentAlignment=VerticalAlignment.Center };
        AutomationProperties.SetName(query, label);
        return query;
    }

    private static DockPanel SearchLine(string text, TextBox search)
    {
        var row = new DockPanel { Margin = new Thickness(1, 6, 1, 12) };
        var caption = Label(text, 13, Muted, true);
        caption.Margin = new Thickness(0,0,12,0);
        row.Children.Add(caption);
        row.Children.Add(search);
        return row;
    }

    private static void Launch(bool demo, string uri, bool ro, TextBlock notice)
    {
        if (demo)
        {
            notice.Text = ro ? "Legăturile externe sunt inactive în simulare." : "External links are disabled in the simulation.";
            return;
        }
        try
        {
            if (uri is not ("ms-settings:appsfeatures" or "ms-settings:startupapps" or
                "ms-windows-store://downloadsandupdates" or "ms-windows-store://mylibrary" or
                "ms-windows-store://pdp/?ProductId=9NBLGGH4NNS1")
                && !IsAppSettings(uri) && !Options.Any(c => c.Store == uri))
                throw new InvalidOperationException();
            using var started = Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
        }
        catch { notice.Text = ro ? "Windows nu a putut deschide această pagină." : "Windows could not open this page."; }
    }

    private static bool Matches(string query, params string[] candidates) =>
        string.IsNullOrWhiteSpace(query) || candidates.Any(s => s.Contains(query.Trim(), StringComparison.OrdinalIgnoreCase));

    private static Border Row(string title, string info, string details, UIElement? action=null, CheckBox? check=null)
    {
        var line = new DockPanel();
        if (action != null)
        {
            DockPanel.SetDock(action, Dock.Right);
            if (action is FrameworkElement el) el.Margin = new Thickness(12, 0, 0, 0);
            line.Children.Add(action);
        }
        if (check != null)
        {
            check.VerticalAlignment = VerticalAlignment.Center;
            check.Margin = new Thickness(0, 0, 15, 0);
            AutomationProperties.SetName(check, title);
            line.Children.Add(check);
        }
        var body = new StackPanel();
        body.Children.Add(Label(title, 15, Ink, true));
        if (info.Length != 0) body.Children.Add(Hint(info));
        if (details.Length != 0)
        {
            var m = Hint(details, "#93A6BC");
            m.FontSize = 12;
            body.Children.Add(m);
        }
        line.Children.Add(body);
        return Panel(line);
    }

    public static FrameworkElement Build(bool ro, bool demo, Action<string> log)
    {
        string T(string en, string romanian) => ro ? romanian : en;
        var root = new StackPanel();
        var notice = Hint("", Warn);
        var count = Label("", 13, Mint, true);
        var search = QueryBox(T("Search names, packages and publishers", "Caută nume, pachete și editori"));
        var rows = new StackPanel();
        var selected = new HashSet<Package>();
        Snapshot data = new([], [], false, false);
        int tab = 0;
        var inventoryPane=new InventoryPane(ro,demo);
        bool loading = false;
        var refresh = Command(T("Rescan", "Rescanare"));
        var review = Command(T("Review", "Verifică"), primary:true);
        var clear = Command(T("Clear selection", "Șterge selecția"));
        var head = new StackPanel();
        var heading=Label("",17,Ink,true);
        var explanation=Hint("");
        head.Children.Add(heading);
        head.Children.Add(explanation);
        var actions = new WrapPanel { Margin = new Thickness(0, 14, 0, 0) };
        actions.Children.Add(review);
        actions.Children.Add(clear);
        actions.Children.Add(refresh);
        actions.Children.Add(Command(T("Windows apps settings", "Aplicații în Windows"),
            () => Launch(demo, "ms-settings:appsfeatures", ro, notice)));
        head.Children.Add(actions);
        head.Children.Add(notice);
        root.Children.Add(Panel(head));
        var tabs = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        var buttons = new[] { Command(T("Removable", "Dezinstalabile")), Command(T("Inventory", "Inventar")), Command(T("Find in Store", "Caută în Store")) };
        root.Children.Add(tabs);
        root.Children.Add(SearchLine(T("Search", "Caută"), search));
        count.Margin = new Thickness(0, 0, 0, 10);
        root.Children.Add(count);
        root.Children.Add(rows);

        void UpdateSelection()
        {
            Caption(review,T("Review", "Verifică") + "  ·  " + selected.Count);
            review.IsEnabled = !loading && selected.Count > 0;
            clear.IsEnabled = review.IsEnabled;
            refresh.IsEnabled = !loading;
            Caption(buttons[0],T("Removable","Dezinstalabile")+(selected.Count>0?"  ·  "+selected.Count:""));
        }
        void Render()
        {
            rows.Children.Clear();
            review.Visibility=clear.Visibility=tab==0?Visibility.Visible:Visibility.Collapsed;
            heading.Text=tab switch
            {
                0=>T("Remove optional apps","Elimină aplicații opționale"),
                1=>T("Installed apps","Aplicații instalate"),
                _=>T("Find apps in Microsoft Store","Caută aplicații în Microsoft Store")
            };
            explanation.Text=tab switch
            {
                0=>T("Choose individual apps for this account. Removing an app can erase its local data. Export important files first.",
                    "Alege aplicații individuale pentru acest cont. Dezinstalarea poate șterge datele locale ale aplicației. Exportă fișierele importante în prealabil."),
                1=>T("Inspect a registration and open its Windows settings. After making changes in Windows, rescan to refresh the list.",
                    "Verifică detaliile unei aplicații și deschide setările din Windows. După modificări, repetă scanarea pentru a actualiza lista."),
                _=>T("Open a Store search for an app from the removal catalog. Review the publisher before reinstalling.",
                    "Deschide o căutare în Store pentru o aplicație din catalog. Verifică editorul înainte de reinstalare.")
            };
            UpdateSelection();
            for (int n=0; n<buttons.Length; n++)
            {
                buttons[n].Foreground = ColorOf(n == tab ? Mint : Ink);
                buttons[n].Background = ColorOf(n == tab ? "#1B3935" : "#212A36");
            }
            if (loading) { count.Text = T("Reading installed apps…", "Se citesc aplicațiile instalate…"); return; }
            string q = search.Text;
            int shown = 0;
            if (tab == 0)
            {
                foreach (var app in data.Packages.Where(p => Ready(p, data.Packages)).OrderBy(p => Lookup(p)!.Title))
                {
                    var c = Lookup(app)!;
                    var description = c.Description(ro);
                    if (!Matches(q, c.Title, c.Name, description)) continue;
                    var check = new CheckBox { IsChecked = selected.Contains(app), ToolTip = c.Title };
                    check.Checked += (_, _) => { selected.Add(app); UpdateSelection(); };
                    check.Unchecked += (_, _) => { selected.Remove(app); UpdateSelection(); };
                    var card = Row(c.Title, description, c.Name+"    ·    "+app.Version+"    ·    Win11Debloat", check: check);
                    card.MouseLeftButtonUp += (_, e) => { if (!check.IsMouseOver && !e.Handled) check.IsChecked = check.IsChecked != true; };
                    rows.Children.Add(card);
                    shown++;
                }
                count.Text = $"{shown}   ·   " + T("Only verified identities from the removal catalog", "Doar pachete cu identitate verificată din catalogul de dezinstalare");
            }
            else if (tab == 1)
            {
                count.Text=T("Main packages for your account and registered desktop programs","Pachete principale pentru contul tău și programe desktop înregistrate");
                rows.Children.Add(inventoryPane.View(data,q));
                return;
            }
            else
            {
                count.Text = T("Check the publisher and availability. Reinstalling an app cannot recover unsynced data.",
                    "Verifică editorul și disponibilitatea. Reinstalarea unei aplicații nu recuperează datele nesincronizate.");
                var store = new WrapPanel();
                store.Children.Add(Command(T("Store library", "Bibliotecă Store"), () => Launch(demo, "ms-windows-store://mylibrary", ro, notice)));
                store.Children.Add(Command(T("Store updates", "Actualizări Store"), () => Launch(demo, "ms-windows-store://downloadsandupdates", ro, notice)));
                rows.Children.Add(store);
                foreach (var c in Options.OrderBy(x=>x.Title))
                {
                    if (!Matches(q, c.Title, c.Name)) continue;
                    string state = data.PackagesUnavailable ? T("Unknown", "Necunoscută")
                        : data.Packages.Any(x => Eq(x.Family, c.Family)) ? T("Installed", "Instalată") : T("Not detected", "Nedetectată");
                    rows.Children.Add(Row(c.Title, c.Description(ro), state + "   ·   " + c.Name + "   ·   Win11Debloat",
                        Command(T("Search Store", "Caută în Store"), () => Launch(demo, c.Store, ro, notice))));
                    shown++;
                }
            }
            if (shown == 0)
                rows.Children.Add(Panel(Label(T("No matching apps. Try another search or check the inventory.",
                    "Nicio aplicație corespunzătoare. Încearcă altă căutare sau verifică inventarul."), 13, Muted)));
        }
        async Task Reload(string previous="")
        {
            if (loading) return;
            loading = true;
            selected.Clear();
            Render();
            try
            {
                data = await Scan(demo);
                notice.Text = previous;
                if (data.PackagesUnavailable) notice.Text += T(" Windows could not read Appx packages. Removal is unavailable. Check Windows PowerShell and try again.",
                    " Windows nu a putut citi pachetele Appx. Dezinstalarea este indisponibilă. Verifică Windows PowerShell și încearcă din nou.");
                if (data.Incomplete) notice.Text += T(" Some desktop entries could not be read.", " Unele programe desktop nu au putut fi citite.");
            }
            catch { data = new([],[],true,true); notice.Text=T("Scan failed.", "Scanarea a eșuat."); }
            finally { loading = false; Render(); }
        }
        for (int n=0; n<buttons.Length; n++)
        {
            int page = n;
            buttons[n].Click += (_,_) => { tab=page; Render(); };
            tabs.Children.Add(buttons[n]);
        }
        search.TextChanged += (_,_) => { Render(); };
        clear.Click += (_,_) => { selected.Clear(); Render(); };
        refresh.Click += async (_,_) => await Reload();
        review.Click += async (_,_) =>
        {
            if (loading || selected.Count == 0 || selected.Any(x => !Ready(x, data.Packages))) return;
            string? summary = Review(root, selected.OrderBy(p=>Lookup(p)!.Title).ToArray(), ro, demo, log);
            if (summary != null) await Reload(summary);
        };
        _ = Reload();
        return root;
    }

    private static int inProgress;
    public static bool IsBusy => Volatile.Read(ref inProgress) != 0;
    private static string? Review(FrameworkElement owner, Package[] plan, bool ro, bool demo, Action<string> log)
    {
        string T(string en, string romanian) => ro ? romanian : en;
        string? summary = null;
        var dialog = new Window
        {
            Owner=Window.GetWindow(owner), Width=620, MinWidth=500, Height=580, MinHeight=400, Background=ColorOf(Base),
            Title=T("Review app removal", "Verifică dezinstalarea"), WindowStartupLocation=WindowStartupLocation.CenterOwner,
            ShowInTaskbar=false, FontFamily=new FontFamily("Segoe UI")
        };
        var layout = new DockPanel { Margin=new Thickness(22) };
        dialog.Content=layout;
        var header = new StackPanel { Margin = new Thickness(0,0,0,14) };
        header.Children.Add(Label(T("Remove from this account", "Elimină din acest cont") + $"   ·   {plan.Length}", 19, Ink, true));
        header.Children.Add(Hint(T("Close these apps and save your work. Local data and settings can be lost. There is no undo. Reinstallation depends on Store availability. Other accounts are unchanged.",
            "Închide aceste aplicații și salvează ce ai lucrat. Poți pierde datele și setările locale. Operația nu se poate anula. Reinstalarea depinde de disponibilitatea în Store. Celelalte conturi rămân neschimbate."), Warn));
        DockPanel.SetDock(header,Dock.Top);
        layout.Children.Add(header);
        var footer = new StackPanel { Margin = new Thickness(0,12,0,0) };
        var confirm = new CheckBox { Content=Label(T("I have backed up important data and accept the risk.", "Am salvat datele importante și accept riscul.")), Margin=new Thickness(0,0,0,10) };
        var note = Hint(demo ? T("Simulation only. No apps will be removed.", "Doar simulare. Nicio aplicație nu va fi eliminată.") : "", Mint);
        var commands = new WrapPanel { Margin=new Thickness(0,10,0,0) };
        var cancel = Command(T("Cancel","Renunță"));
        var remove = Command(demo ? T("Simulate","Simulează") : T("Uninstall","Dezinstalează"));
        remove.IsEnabled = false;
        remove.Foreground = ColorOf("#FFAB9C");
        commands.Children.Add(cancel);
        commands.Children.Add(remove);
        footer.Children.Add(confirm);
        footer.Children.Add(note);
        footer.Children.Add(commands);
        DockPanel.SetDock(footer, Dock.Bottom);
        layout.Children.Add(footer);
        var list = new StackPanel();
        var results = new List<TextBlock>();
        foreach (var p in plan)
        {
            var c = Lookup(p)!;
            var result = Label("",12,Mint,true);
            results.Add(result);
            list.Children.Add(Row(c.Title, c.Description(ro), p.Full, result));
        }
        var scroll = new ScrollViewer { Content=list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        layout.Children.Add(scroll);
        bool running=false, stop=false;
        confirm.Checked += (_,_) => remove.IsEnabled = true;
        confirm.Unchecked += (_,_) => remove.IsEnabled = false;
        cancel.Click += (_,_) => { if (running) { stop=true; cancel.IsEnabled=false; } else dialog.Close(); };
        dialog.Closing += (_,args) => { if (running) { stop=true; args.Cancel=true; } };
        remove.Click += async (_,_) =>
        {
            if (running || confirm.IsChecked != true || Interlocked.CompareExchange(ref inProgress,1,0) != 0) return;
            running=true;
            int succeeded=0;
            try
            {
                remove.IsEnabled = false;
                confirm.IsEnabled = false;
                Caption(cancel,T("Stop after this app", "Oprește după această aplicație"));
                foreach (var (p, i) in plan.Select((p,i)=>(p,i)))
                {
                    if (stop) break;
                    var c = Lookup(p)!;
                    note.Text=$"{i+1} / {plan.Length}    ·    {c.Title}";
                    results[i].BringIntoView();
                    try
                    {
                        if (!demo)
                        {
                            log(T("Removal requested · ", "Dezinstalare solicitată · ") + p.Full);
                            await Execute(demo,p);
                        }
                        results[i].Text = demo ? T("Simulated","Simulat") : T("Verified","Verificat");
                        succeeded++;
                    }
                    catch
                    {
                        results[i].Text=T("Unverified","Neverificat");
                        results[i].Foreground=ColorOf(Warn);
                        stop=true;
                    }
                    try { if (!demo) log(c.Title+" · "+results[i].Text); } catch { stop=true; }
                }
                summary = (demo ? T("Simulation · ","Simulare · ") : T("Verified removals · ","Dezinstalări verificate · ")) + $"{succeeded}/{plan.Length}";
                if (stop && succeeded < plan.Length)
                    summary += T(". Stopped. Check the refreshed inventory before retrying.", ". Operația s-a oprit. Verifică inventarul actualizat înainte să reîncerci.");
                note.Text=summary;
            }
            finally
            {
                running=false;
                Interlocked.Exchange(ref inProgress,0);
                Caption(cancel,T("Close","Închide"));
                cancel.IsEnabled=true;
                remove.Visibility=Visibility.Collapsed;
            }
        };
        dialog.ShowDialog();
        return summary;
    }
}
