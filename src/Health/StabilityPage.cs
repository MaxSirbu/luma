using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Microsoft.Win32;

namespace Luma;

public static partial class StabilityPage
{
    // Only the last user-requested report is retained in memory. Demo pages never use this field.
    private static Data? last;
    private static int activeScan;

    public static FrameworkElement Build(bool ro, bool demo, Action<string> log)
        => new View(ro, demo, log).Root;

    private sealed class View
    {
        private const string Text = "#F1F5FB", Muted = "#A7B4C5", Dark = "#101419", Panel = "#191F27",
            Line = "#2A333F", Mint = "#69E3C0", Blue = "#8EBDFE", Amber = "#F7C37D", Slate = "#28323E";
        private static readonly Dictionary<string, Brush> Palette = new();
        private static Brush Ink(string value)
        {
            if (Palette.TryGetValue(value, out var brush)) return brush;
            brush = (Brush)new BrushConverter().ConvertFromString(value)!;
            brush.Freeze();
            Palette[value] = brush;
            return brush;
        }
        internal StackPanel Root { get; } = new();
        private readonly bool ro, demo;
        private readonly Action<string> log;
        private Data? report;
        private CancellationTokenSource? running;
        private int days, filter;
        private bool preview;
        private readonly TextBlock message = T("", 13, Amber);
        private string L(string en, string romanian) => ro ? romanian : en;
        private string Stamp(DateTimeOffset date) => date.ToString(ro ? "dd.MM.yyyy  HH:mm" : "yyyy-MM-dd  HH:mm", CultureInfo.InvariantCulture);
        private string Short(DateTimeOffset date) => date.ToString(days == 1 ? "HH:mm" : ro ? "dd.MM" : "MM-dd", CultureInfo.InvariantCulture);

        internal View(bool ro, bool demo, Action<string> log)
        {
            this.ro = ro; this.demo = demo; this.log = log;
            report = demo ? Example(7) : last;
            days = report?.Days ?? 7;
            Root.Unloaded += (_, _) => running?.Cancel();
            Render();
        }

        private static StackPanel Stack(params UIElement[] elements)
        {
            var panel = new StackPanel();
            foreach (var item in elements) panel.Children.Add(item);
            return panel;
        }
        private static TextBlock T(string text, double size = 14, string color = Text, bool strong = false, double after = 0) =>
            new() { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = size, Foreground = Ink(color),
                FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal,
                Margin = new Thickness(0,0,0,after), VerticalAlignment = VerticalAlignment.Center };
        private static Border Box(UIElement element, string color = Panel, double padding = 16, double after = 10) =>
            new() { Child = element, Background = Ink(color), BorderBrush = Ink(Line),
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(13),
                Padding = new Thickness(padding), Margin = new Thickness(0,0,0,after) };
        private static DockPanel Row(UIElement fill, FrameworkElement right)
        {
            var row = new DockPanel();
            DockPanel.SetDock(right, Dock.Right);
            right.Margin = new Thickness(12,0,0,0);
            row.Children.Add(right); row.Children.Add(fill);
            return row;
        }
        private static WrapPanel Flow(params FrameworkElement[] children)
        {
            var p = new WrapPanel { Margin = new Thickness(0,0,-7,-7) };
            foreach (var c in children) { c.Margin = new Thickness(0,0,7,7); p.Children.Add(c); }
            return p;
        }
        private static Button Btn(string label, Action action, bool primary = false, bool active = true)
        {
            var b = new Button {Content = label, Foreground = Ink(primary ? Dark : Text),
                Background = Ink(primary ? Mint : Slate), VerticalAlignment = VerticalAlignment.Center,
                Padding = new Thickness(13,8,13,8), IsEnabled = active};
            b.Click += (_, e) => { e.Handled = true; action(); };
            return b;
        }
        private static FrameworkElement Heading(string text)
            => new Border { Child = T(text,17,Text,true), Margin = new Thickness(0,10,0,12) };
        private static UniformGrid Columns(params UIElement[] children)
        {
            var grid = new UniformGrid { Rows = 1, Columns = children.Length, Margin = new Thickness(-5,0,-5,0) };
            foreach (var c in children) grid.Children.Add(new Border { Child = c, Margin = new Thickness(5,0,5,0) });
            return grid;
        }
        private static FrameworkElement Metric(string title, string value, string detail, string color)
            => Box(Stack(T(title,13,Muted,false,5), T(value,21,color,true,5), T(detail,12,Muted)));
        private void Message(string text)
        {
            message.Text = text;
            message.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
        }
        private void Render()
        {
            Root.Children.Clear();
            bool busy = running != null;
            var actions = new List<FrameworkElement>();
            foreach (int duration in new[]{1,7,30})
                actions.Add(Btn(RangeName(duration,ro), () =>
                {
                    days = duration;
                    if (demo) report = Example(days);
                    preview = false; filter = 0;
                    Message(""); Render();
                }, duration == days, !busy));
            var scan = busy
                ? Btn(L("Cancel","Anulează"), () => running?.Cancel())
                : Btn(demo ? L("Load sample","Încarcă exemplul") : L("Scan locally","Scanează local"), () => _ = Start(), true);
            Root.Children.Add(Box(Stack(
                T(L("Review recent Windows events, storage health and restart indicators. This scan reads local data and makes no repairs.",
                    "Verifică evenimentele Windows recente, starea unităților și semnalele de repornire. Scanarea citește date locale fără a face reparații."),14,Muted,false,14),
                Row(Flow(actions.ToArray()),scan))));
            message.Margin = new Thickness(0,2,0,12);
            Message(message.Text);
            Root.Children.Add(message);

            if (busy)
            {
                Root.Children.Add(Box(T(L("Reading event logs and Windows status…", "Se citesc jurnalele și starea sistemului Windows…"),14,Mint)));
                return;
            }
            if (report == null || report.Days != days)
            {
                Root.Children.Add(Box(Stack(
                    T(L("What the scan reads","Ce citește scanarea"),16,Text,true,8),
                    T(L("• Selected critical events, errors and warnings from System and Application",
                        "• Evenimente critice, erori și avertismente selectate din System și Application"),14,Muted,false,7),
                    T(L("• Space available on the Windows volume and disk health from the Windows storage provider",
                        "• Spațiul disponibil pe volumul Windows și starea discurilor raportată de furnizorul de stocare"),14,Muted,false,7),
                    T(L("• The Windows Update restart flag and a marker for file operations queued for startup",
                        "• Semnalul de repornire din Windows Update și un indicator al operațiunilor programate la pornire"),14,Muted,false,15),
                    T(L("A local PowerShell query reads disk and update status. Results stay in memory until you clear them or close Luma. Export is optional.",
                        "O comandă locală PowerShell citește starea discurilor și a actualizărilor. Rezultatele rămân în memorie până le ștergi sau închizi Luma. Exportul este opțional."),13,Blue))));
                if (report != null)
                    Root.Children.Add(Flow(Btn(L("Return to last report","Înapoi la ultimul raport"), () =>
                        { days = report.Days; Render(); }), Btn(L("Clear report","Șterge raportul"), Clear)));
                Resources();
                return;
            }

            Data data = report;
            string stamp = (demo ? L("Example","Exemplu") : L("Scan","Scanare")) + "    " + Stamp(data.At) +
                "   UTC" + data.At.ToString("zzz",CultureInfo.InvariantCulture);
            Root.Children.Add(new Border { Margin = new Thickness(0,4,0,14), Child = Row(T(stamp,13,Muted),
                Flow(Btn(preview ? L("Hide preview","Ascunde previzualizarea") : L("Preview export","Vezi exportul"), () =>
                    { preview = !preview; Message(""); Render(); }), Btn(L("Clear","Șterge"),Clear))) });
            if (preview) Root.Children.Add(Preview(data));
            string partial = data.SystemLog.State == Condition.Complete && data.Apps.State == Condition.Complete ?
                L("Selected events","Evenimente selectate") : L("Partial coverage","Acoperire parțială");
            Root.Children.Add(Columns(
                Metric(L("Log records","Înregistrări"), data.HasCoverage ? data.Count.ToString() : "—", partial, Blue),
                Metric(L("Restart indicators","Indicii de repornire"), FlagName(data.Restart,ro),
                    L("Update and file queue","Actualizări și fișiere"), data.Restart == Signal.None ? Mint : Amber),
                Metric(L("Free on Windows volume","Liber pe volumul Windows"),
                    data.Space is Capacity c ? $"{c.Percent:F1}%" : "—",
                    data.Space is Capacity cap ? $"{cap.Available / 1073741824d:F1} / {cap.Total / 1073741824d:F1} GiB" : L("Unavailable","Indisponibil"),
                    data.Space?.Percent < 10 ? Amber : Text)));
            if (data.StorageRisk)
                Root.Children.Add(Box(T(L("Storage needs attention. Protect important files before considering repairs.",
                    "Stocarea necesită atenție. Protejează fișierele importante înainte de a lua în calcul reparații."),14,Amber,true),"#302921",13));
            Root.Children.Add(Activity(data));
            Root.Children.Add(Indicators(data));
            AddGroups(data);
            Resources();
        }

        private void Clear()
        {
            if (!demo) last = null;
            report = null; preview = false; filter = 0; Message(""); Render();
        }

        private async Task Start()
        {
            if (running != null) return;
            if (demo) { report = Example(days); preview = false; filter = 0; Message(""); Render(); return; }
            if (Interlocked.CompareExchange(ref activeScan,1,0) != 0)
            {
                Message(L("A prior scan is finishing. Try again shortly.","Scanarea anterioară se încheie. Încearcă din nou în curând."));
                return;
            }
            using var stop = new CancellationTokenSource();
            running = stop;
            try
            {
                preview = false; filter = 0; Message(""); Render();
                var next = await Inspect(days, stop.Token);
                stop.Token.ThrowIfCancellationRequested();
                last = report = next;
            }
            catch (OperationCanceledException)
            {
                Message(L("Scan cancelled. Any earlier report is unchanged.",
                    "Scanare anulată. Raportul anterior, dacă există, rămâne neschimbat."));
            }
            catch
            {
                Message(L("Could not finish the scan. Any earlier report is unchanged.",
                    "Scanarea nu a putut fi finalizată. Raportul anterior, dacă există, rămâne neschimbat."));
            }
            finally
            {
                Interlocked.Exchange(ref activeScan,0);
                running = null; Render();
            }
        }

        private FrameworkElement Activity(Data d)
        {
            var content = Stack(T(L("Event activity","Activitatea din jurnale"),16,Text,true,9));
            string Coverage(string channel, Feed feed)
            {
                string value = channel + "    " + (feed.HasCoverage ? feed.Items.Length + "    " : "");
                if (feed.State != Condition.Complete) value += ReadName(feed.State,ro);
                else value += L("matches","potriviri");
                if (feed.HasCoverage && (feed.Oldest == null || feed.Oldest > d.From))
                    value += feed.Oldest is DateTimeOffset start
                        ? L("    Oldest entry  ","    Prima înregistrare  ") + Stamp(Local(d,start))
                        : L("    Retention unknown","    Istoric disponibil necunoscut");
                return value;
            }
            content.Children.Add(T("●   " + Coverage("System",d.SystemLog),13,Mint,false,4));
            content.Children.Add(T("●   " + Coverage("Application",d.Apps),13,Blue,false,8));
            if (d.SystemLog.State != Condition.Complete || d.Apps.State != Condition.Complete)
                content.Children.Add(T(L("Coverage is incomplete. A missing log or a stopped read can hide events. Limits apply per log.",
                    "Acoperirea este parțială. Un jurnal lipsă sau o citire întreruptă poate ascunde evenimente. Limitele se aplică fiecărui jurnal."),13,Amber,false,7));
            if (d.HasCoverage && d.Count > 0)
            {
                var bins = Timeline(d);
                int max = bins.Max(b => b.Total);
                var graph = new UniformGrid { Rows = 1, Columns = bins.Length, Margin = new Thickness(-3,0,-3,6) };
                foreach (var bin in bins)
                {
                    string interval = Short(Local(d,bin.Start)) + " – " + Short(Local(d,bin.End));
                    string title = interval + "    System  " + bin.System + "    Application  " + bin.Apps;
                    var chart = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom };
                    var amount = T(bin.Total > 0 ? bin.Total.ToString() : "", 11, Muted, false, 3);
                    amount.TextAlignment = TextAlignment.Center;
                    amount.TextWrapping = TextWrapping.NoWrap;
                    amount.TextTrimming = TextTrimming.CharacterEllipsis;
                    chart.Children.Add(amount);
                    void Bar(int count, string color)
                    {
                        if (count == 0) return;
                        chart.Children.Add(new Border { Background = Ink(color), Height = Math.Max(2, 58.0 * count / max),
                            CornerRadius = new CornerRadius(2), MaxWidth = 62, Margin = new Thickness(0,1,0,0) });
                    }
                    Bar(bin.Apps,Blue);
                    Bar(bin.System,Mint);
                    if (bin.Total == 0) BarBlank(chart);
                    var box = new Border { Child = chart, Height = 87, Margin = new Thickness(3,0,3,0),
                        Background = Brushes.Transparent, ToolTip = title };
                    AutomationProperties.SetName(box,title);
                    graph.Children.Add(box);
                }
                content.Children.Add(graph);
                content.Children.Add(Row(T(Stamp(Local(d,d.From)),12,Muted), T(Stamp(Local(d,d.At)),12,Muted)));
                content.Children.Add(new Border { Margin = new Thickness(0,8,0,0), Child = T(
                    (d.Days == 1 ? L("Hourly intervals.","Intervale de o oră.") : L("Rolling 24-hour intervals.","Intervale de 24 de ore.")) + " " +
                    L("One incident can generate several records. Hover over a bar to see the counts.",
                      "Un incident poate genera mai multe înregistrări. Ține cursorul pe o bară pentru detalii."),13,Muted) });
            }
            else
                content.Children.Add(T(d.HasCoverage
                    ? L("No selected events in the records read. Other issues may still exist.",
                        "Nu s-au găsit evenimentele selectate în datele citite. Pot exista alte probleme.")
                    : L("No usable event history. Check access to local logs in Event Viewer.",
                        "Nu există un istoric utilizabil. Verifică accesul la jurnale în Vizualizator evenimente."),14,Muted));
            return Box(content);
        }
        private static void BarBlank(StackPanel p) =>
            p.Children.Add(new Border { Background = Ink("#455362"), Height = 2, MaxWidth = 62 });
        private static DateTimeOffset Local(Data data, DateTimeOffset when) =>
            data.Sample ? when.ToOffset(data.At.Offset) : when.ToLocalTime();

        private FrameworkElement Indicators(Data d)
        {
            var drive = d.Devices;
            var disks = Stack(T(L("Physical disks","Discuri fizice"),15,Text,true,7));
            if (drive.State == Condition.Complete)
            {
                void Count(int count, string label, string color)
                {
                    if (count > 0) disks.Children.Add(T(count + "   " + label,13,color,true,5));
                }
                Count(drive.Unhealthy,L("Unhealthy","Stare deficitară"),Amber);
                Count(drive.Warning,L("Warning","Avertizare"),Amber);
                Count(drive.Healthy,L("Healthy","În stare bună"),Mint);
                Count(drive.Unknown,L("Unknown","Stare necunoscută"),Muted);
                disks.Children.Add(T(L("Windows reports a general status. Some controllers hide disks or faults. A healthy result cannot predict failure.",
                    "Windows raportează o stare generală. Unele controlere ascund discuri sau defecte. Un rezultat bun nu garantează funcționarea viitoare."),13,Muted));
            }
            else disks.Children.Add(T(ReadName(drive.State,ro) + ". " +
                L("Check the drive manufacturer's diagnostic utility for more detail.",
                    "Consultă utilitarul de diagnosticare al producătorului pentru detalii."),13,Amber));
            if (d.Space?.Percent < 10)
                disks.Children.Add(T(L("Less than 10% available. Review storage before installing large updates.",
                    "Mai puțin de 10% disponibil. Verifică spațiul înainte de actualizări mari."),13,Amber));
            var flags = Stack(T(L("Restart checks","Verificări pentru repornire"),15,Text,true,7),
                T("Windows Update    /    " + FlagName(d.Update,ro), 13,d.Update == Signal.None ? Muted : Amber,false,5),
                T(L("File queue","Operațiuni cu fișiere") + "    /    " + FlagName(d.FileQueue,ro),13,d.FileQueue == Signal.None ? Muted : Amber,false,8),
                T(d.Update == Signal.Present
                    ? L("Windows Update requests a restart. Save your work and check the timing in Settings.",
                        "Windows Update solicită repornirea. Salvează lucrul și verifică momentul ales în Setări.")
                    : d.FileQueue == Signal.Present
                    ? L("File changes may be waiting for startup. An old marker can persist. Check the related installer before restarting.",
                        "Unele fișiere pot aștepta pornirea. Un indicator vechi poate persista. Verifică programul de instalare înainte de repornire.")
                    : L("These two checks cover only some restart requests. Also review messages from installed apps.",
                        "Aceste două verificări acoperă doar unele cereri de repornire. Verifică și mesajele aplicațiilor instalate."),13,Muted));
            return Columns(Box(disks),Box(flags));
        }

        private void AddGroups(Data data)
        {
            if (data.Count == 0) return;
            Root.Children.Add(Heading(L("Signals to review","Semnale de verificat")));
            var area = Stack();
            var controls = new WrapPanel { Margin = new Thickness(0,0,0,5) };
            void Update()
            {
                controls.Children.Clear();
                area.Children.Clear();
                var names = new[]{L("All","Toate"),"System","Application"};
                for (int i = 0; i < names.Length; i++)
                {
                    int n = i;
                    var b = Btn(names[i], () => { filter = n; Update(); }, i == filter);
                    b.Margin = new Thickness(0,0,7,7);
                    controls.Children.Add(b);
                }
                IEnumerable<Mark> rows = filter == 1 ? data.SystemLog.Items : filter == 2 ? data.Apps.Items : Events(data);
                foreach (var group in rows.GroupBy(e => e.Group).OrderBy(g => g.Min(e => e.Level)).ThenByDescending(g => g.Max(e => e.At)))
                {
                    var parts = group.GroupBy(e => (e.Source,e.Id)).OrderByDescending(g => g.Count());
                    string ids = string.Join("   ·   ", parts.Select(g => ProviderLabel(g.Key.Source) + "  " + g.Key.Id + "  × " + g.Count()));
                    string severity = group.Min(e => e.Level) switch { 1 => L("Critical","Critic"), 2 => L("Error","Eroare"), _ => L("Warning","Avertizare") };
                    var row = Row(T(Label(group.Key,ro),15,Text,true),T(group.Count() + "    /    " + severity,12,Amber,true));
                    string first = Stamp(Local(data,group.Min(e => e.At)));
                    string recent = Stamp(Local(data,group.Max(e => e.At)));
                    string times = (first == recent ? L("Recorded   ","Înregistrat   ") + first :
                        L("First   ","Primul   ") + first + L("     Last   ","     Ultimul   ") + recent);
                    area.Children.Add(Box(Stack(row,
                        new Border { Margin = new Thickness(0,6,0,5), Child = T(ids,13,Blue) },
                        T(times,12,Muted,false,9), T(Advice(group.Key,ro),13,Muted))));
                }
                if (area.Children.Count == 0)
                {
                    var stream = filter == 1 ? data.SystemLog : data.Apps;
                    area.Children.Add(Box(T(stream.HasCoverage
                        ? L("No matches in the records read.","Nicio potrivire în înregistrările citite.")
                        : ReadName(stream.State,ro),13,Muted)));
                }
            }
            Update();
            Root.Children.Add(controls);
            Root.Children.Add(T(L("Each group shows the record count and the highest level logged by Windows.",
                "Fiecare grup arată numărul de înregistrări și nivelul maxim de severitate raportat de Windows."),13,Muted,false,10));
            Root.Children.Add(area);
        }

        private FrameworkElement Preview(Data data)
        {
            string value = Redacted(data,ro);
            void Save()
            {
                if (demo || data.Sample) return;
                try
                {
                    var dialog = new SaveFileDialog { Title = L("Save a new report","Salvează un raport nou"),
                        Filter = L("Text report (*.txt)|*.txt","Raport text (*.txt)|*.txt"), AddExtension = true,
                        DefaultExt = ".txt", FileName = "Luma-Stability.txt", OverwritePrompt = false };
                    if (dialog.ShowDialog(Window.GetWindow(Root)) != true) return;
                    var path = Path.GetFullPath(dialog.FileName);
                    if (!path.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) || path.AsSpan(2).Contains(':'))
                        throw new IOException();
                    var bytes = new UTF8Encoding(true).GetPreamble().Concat(Encoding.UTF8.GetBytes(value)).ToArray();
                    using (var stream = new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                        stream.Write(bytes);
                    Message(L("Summary saved.","Rezumat salvat."));
                    try { log(L("Saved a redacted stability summary.","Rezumat de stabilitate salvat fără date de identificare.")); }
                    catch { Message(L("Saved. Could not add the history entry.","Salvat. Nu s-a putut adăuga intrarea în istoric.")); }
                }
                catch
                {
                    Message(L("Unable to save. Choose a new .txt file in a writable folder. Existing files are kept.",
                        "Nu s-a putut salva. Alege un fișier .txt nou într-un folder cu acces la scriere. Fișierele existente se păstrează."));
                }
            }
            return Box(Stack(
                T(L("Export preview","Previzualizare export"),16,Text,true,6),
                T(L("Only the lines below are saved. No event messages, exact times, paths, names, device IDs or volume sizes.",
                    "Se salvează doar rândurile de mai jos, fără mesaje brute, ore exacte, căi, nume, identificatori sau dimensiuni de volume."),13,Muted,false,10),
                new TextBox { Text = value, IsReadOnly = true, TextWrapping = TextWrapping.Wrap,
                    BorderThickness = new Thickness(0), FontSize = 13, Margin = new Thickness(0,0,0,10) },
                Flow(Btn(L("Save new .txt file","Salvează fișier .txt nou"), Save, true, !demo),
                    Btn(L("Close preview","Închide previzualizarea"), () => { preview = false; Render(); }))));
        }

        private void Resources()
        {
            Root.Children.Add(Heading(L("Investigate in Windows","Investighează în Windows")));
            Button Open(string label, string target, string args = "") =>
                Btn(label + "  ↗", () =>
                {
                    if (demo) return;
                    try
                    {
                        var file = target.StartsWith("ms-settings:", StringComparison.Ordinal)
                            ? target : Path.Combine(Environment.SystemDirectory,target);
                        Process.Start(new ProcessStartInfo(file,args)
                            { UseShellExecute = true, WorkingDirectory = Environment.SystemDirectory });
                    }
                    catch
                    {
                        Message(L("Windows could not open this tool.","Windows nu a putut deschide instrumentul."));
                    }
                }, false, !demo);
            Root.Children.Add(Flow(
                Open(L("Event Viewer","Vizualizator evenimente"), "mmc.exe","eventvwr.msc"),
                Open(L("Reliability history","Istoric fiabilitate"), "perfmon.exe","/rel"),
                Open(L("Update history","Istoric actualizări"),"ms-settings:windowsupdate-history"),
                Open(L("Storage","Stocare"),"ms-settings:storagesense")));
            Root.Children.Add(new Border { Margin = new Thickness(0,12,0,10), Child = T(
                L("In Event Viewer, open Windows Logs and select System or Application. Match the source, event ID and recorded time. Keep full log messages private.",
                    "În Vizualizator evenimente, deschide jurnalele Windows și alege System sau Application. Compară sursa, ID-ul și ora înregistrării. Păstrează private mesajele complete."),13,Muted) });
        }
    }
}
