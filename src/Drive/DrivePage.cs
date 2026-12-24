using System;
using System.ComponentModel;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using static Luma.DriveService;

namespace Luma;

public static partial class DrivePage
{
    public static bool IsBusy { get; private set; }
    public static FrameworkElement Build(bool ro, bool demo, Action<string> log) =>
        new Page(ro, demo, log).Content();

    internal static void WriteNewReport(string file, string message)
    {
        if (!Absolute(file) || !string.Equals(Path.GetExtension(file), ".txt", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException();
        using var stream = File.Open(file, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        using var writer = new StreamWriter(stream, new UTF8Encoding(true));
        writer.Write(message);
    }

    private static Snapshot Example(bool blocked) => new()
    {
        Setup = new Target(@"C:\Program Files\Microsoft OneDrive\25.001.0101.0001\OneDriveSetup.exe", true),
        Registered = true, Binary = true, Roots = 1, Running = blocked,
        Tasks = 2, ExplorerLinks = blocked ? 1 : 0, Settings = true, Logs = true,
        ReportingTasks = 1, UpdateTasks = 1, Shortcuts = 1, VersionRecord = true, MachineBinary = true,
        SidRoots = blocked ? 1 : 0, ExistingRoots = 1, LocalFiles = 110, Checked = 130,
        Icon = blocked ? PinState.Pinned : PinState.Absent,
        Linked = blocked, Online = blocked ? 6 : 0, Redirected = blocked ? "Desktop, Documents" : ""
    };

    private sealed class Page(bool ro, bool demo, Action<string> log)
    {
        private readonly StackPanel root = new();
        private readonly StackPanel results = new();
        private readonly StackPanel controls = new();
        private readonly StackPanel confirmation = new();
        private readonly StackPanel report = new();
        private readonly DriveAudit audit = new(ro);
        private readonly List<DriveAudit.Attempt> attempts = new();
        private DriveAudit.Reading? first, latest;
        private readonly WrapPanel actions = new();
        private readonly TextBlock feedback = Text("", 13, Accent);
        private CancellationTokenSource? checking;
        private string L(string en, string romanian) => ro ? romanian : en;
        private const string Accent = "#69E3C0", Amber = "#FFC584", Sub = "#ADBDCE", White = "#F0F4FA";
        private static Brush Color(string hex) => (Brush)new BrushConverter().ConvertFromString(hex)!;
        private static TextBlock Text(string text, double size = 13, string color = Sub, bool bold = false) =>
            new() { Text = text, Foreground = Color(color), FontSize = size,
                FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
                TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        private static Border Card(UIElement content, string fill = "#191F27", string stroke = "#2A333F") =>
            new() { Child = content, CornerRadius = new CornerRadius(13), Padding = new Thickness(20,17,20,17),
                Background = Color(fill), BorderBrush = Color(stroke), BorderThickness = new Thickness(1),
                Margin = new Thickness(0,0,0,14) };
        private static Button Button(string label, Action action, bool main = false)
        {
            var b = new Button { Content = label, Margin = new Thickness(0,0,8,0) };
            if (main) { b.Background = Color(Accent); b.Foreground = Color("#101419"); }
            AutomationProperties.SetName(b, label);
            b.Click += (_, _) => action();
            return b;
        }

        public FrameworkElement Content()
        {
            var banner = new DockPanel();
            var icon = Text("\uE753", 29, Accent);
            icon.FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
            icon.Margin = new Thickness(0,0,17,0);
            DockPanel.SetDock(icon, Dock.Left);
            banner.Children.Add(icon);
            var lead = new StackPanel();
            lead.Children.Add(Text(L("Remove the OneDrive sync client", "Dezinstalează clientul de sincronizare OneDrive"), 19, White, true));
            var intro = Text(L("Check the current Windows profile before using Microsoft’s uninstaller. Luma never deletes your synced folders or cloud files.",
                "Verifică profilul Windows curent înainte de a folosi programul de dezinstalare Microsoft. Luma nu șterge folderele sincronizate sau fișierele din cloud."));
            intro.Margin = new Thickness(0,5,0,0);
            lead.Children.Add(intro);
            banner.Children.Add(lead);
            var top = new StackPanel();
            top.Children.Add(banner);
            actions.Margin = new Thickness(0,16,0,0);
            top.Children.Add(actions);
            AutomationProperties.SetLiveSetting(feedback, AutomationLiveSetting.Polite);
            top.Children.Add(feedback);
            root.Children.Add(Card(top, "#17242A", "#28433F"));
            root.Children.Add(results);
            root.Children.Add(report);
            root.Children.Add(controls);
            root.Children.Add(confirmation);
            var guide = new StackPanel();
            guide.Children.Add(Text(L("Before you uninstall", "Înainte de dezinstalare"), 16, White, true));
            void Step(string n, string message)
            {
                var line = new DockPanel { Margin = new Thickness(0,11,0,0) };
                var num = Text(n, 13, Accent, true);
                num.Width = 32; num.VerticalAlignment = VerticalAlignment.Top;
                DockPanel.SetDock(num, Dock.Left); line.Children.Add(num);
                line.Children.Add(Text(message)); guide.Children.Add(line);
            }
            Step("01", L("Wait for sync to finish. In Explorer, choose “Always keep on this device” for the files you need. Verify a separate copy outside OneDrive, including any shared libraries.",
                "Așteaptă finalizarea sincronizării. În Explorer, alege „Păstrați întotdeauna pe acest dispozitiv” pentru fișierele necesare. Verifică o copie separată în afara OneDrive, inclusiv pentru bibliotecile partajate."));
            Step("02", L("In OneDrive settings, open Sync and backup → Manage backup. Stop folder backup and review where Windows will keep each copy. Verify Desktop, Documents and Pictures open outside OneDrive.",
                "În setările OneDrive, deschide Sincronizare și backup → Gestionați backupul. Oprește backupul folderelor și verifică unde va rămâne fiecare copie. Confirmă că Desktop, Documente și Imagini se deschid în afara OneDrive."));
            Step("03", L("In Account, unlink this PC for every account. Quit OneDrive, then scan again. Files left online will require access through the web.",
                "În Cont, deconectează acest PC pentru fiecare cont. Închide OneDrive și verifică din nou. Fișierele rămase doar online vor fi accesibile prin browser."));
            root.Children.Add(Card(guide));
            root.Children.Add(Text(L("Checks use local metadata only. A scan cannot prove that every file has synced or that every cloud folder is visible. Other profiles, company policies, scheduled tasks, system components, logs and account credentials are left to Windows and the Microsoft uninstaller.",
                "Verificarea folosește metadate locale. Nu poate confirma că toate fișierele s-au sincronizat sau că toate folderele din cloud sunt vizibile. Alte profiluri, politicile organizației, activitățile programate, componentele de sistem, jurnalele și acreditările sunt gestionate de Windows și programul de dezinstalare Microsoft."), 12));
            root.Unloaded += (_, _) => checking?.Cancel();
            Ready();
            if (demo) Show(Example(true));
            return root;
        }

        private void Ready()
        {
            actions.Children.Clear();
            if (demo)
            {
                actions.Children.Add(Button(L("Linked account", "Cont conectat"), () => Show(Example(true))));
                actions.Children.Add(Button(L("Ready to remove", "Pregătit pentru dezinstalare"), () => Show(Example(false))));
                actions.Children.Add(Button(L("Client removed", "Client eliminat"), () => Show(new Snapshot
                    { Startup = @"""C:\Program Files\Microsoft OneDrive\OneDrive.exe"" /background", StartupPresent = true,
                        Tasks = 0, ExplorerLinks = 1, Settings = true, Logs = true, Shortcuts = 0,
                        ExistingRoots = 1, Roots = 1, LocalFiles = 110, Checked = 130,
                        Icon = PinState.Pinned, PinFingerprint = "synthetic" })));
                return;
            }
            actions.Children.Add(Button(L("Check this PC", "Verifică acest PC"), Check, true));
        }

        private void Message(string text, bool warn = false)
        {
            feedback.Text = text;
            feedback.Margin = new Thickness(0, text.Length > 0 ? 14 : 0, 0, 0);
            feedback.Foreground = Color(warn ? Amber : Accent);
        }

        private void Clear()
        {
            results.Children.Clear();
            report.Children.Clear();
            confirmation.Children.Clear();
            controls.Children.Clear();
        }

        private async void Check()
        {
            if (demo || checking != null) return;
            Clear();
            using var cts = checking = new CancellationTokenSource();
            actions.Children.Clear();
            actions.Children.Add(Button(L("Cancel scan", "Anulează verificarea"), cts.Cancel));
            Message(L("Checking installation and file attributes…", "Se verifică instalarea și atributele fișierelor…"));
            try
            {
                var progress = new Progress<int>(n =>
                {
                    if (checking == cts && !cts.IsCancellationRequested)
                        Message(L($"Checking metadata  ·  {n:N0} entries", $"Verificare metadate  ·  {n:N0} elemente"));
                });
                var state = await Task.Run(() => Scan(cts.Token, progress));
                cts.Token.ThrowIfCancellationRequested();
                Message("");
                Show(state);
            }
            catch (OperationCanceledException) { Message(L("Scan canceled.", "Verificare anulată.")); }
            catch { Message(L("The check could not be completed. No changes were made.", "Verificarea nu s-a putut încheia. Nu s-a modificat nimic."), true); }
            finally { checking = null; Ready(); }
        }

        private void Show(Snapshot s)
        {
            Clear();
            var reading = new DriveAudit.Reading(demo ? DateTimeOffset.UnixEpoch : DateTimeOffset.UtcNow, s);
            if (first == null) first = reading;
            else latest = reading;
            var panel = new StackPanel();
            panel.Children.Add(Text(audit.Status(s), 16, s.CanRemove || s.ClientAbsent ? Accent : Amber, true));
            void Row(StackPanel parent, DriveAudit.Fact fact)
            {
                var line = new DockPanel { Margin = new Thickness(0,10,0,0) };
                var key = Text(fact.Label, 13, Sub);
                key.Width = 166; key.VerticalAlignment = VerticalAlignment.Top;
                DockPanel.SetDock(key, Dock.Left);
                line.Children.Add(key); line.Children.Add(Text(fact.Value, 13, fact.Warning ? Amber : White));
                parent.Children.Add(line);
            }
            foreach (var fact in audit.Main(s)) Row(panel, fact);
            if (s.Setup != null && s.CanRemove)
                Row(panel, new DriveAudit.Fact(L("Command", "Comandă"), $"\"{s.Setup.File}\" {s.Setup.Arguments}"));
            var details = new StackPanel { Visibility = Visibility.Collapsed };
            foreach (var fact in audit.Details(s)) Row(details, fact);
            var links = new WrapPanel { Margin = new Thickness(0,14,0,0) };
            var toggle = Button(L("Inspect integrations", "Vezi integrările"), () =>
                details.Visibility = details.IsVisible || details.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible);
            links.Children.Add(toggle);
            links.Children.Add(Button(L("Preview report", "Previzualizează raportul"), Preview));
            if (!demo) links.Children.Add(Button(L("Save report", "Salvează raportul"), Save));
            panel.Children.Add(links);
            panel.Children.Add(details);
            results.Children.Add(Card(panel));
            var guidance = audit.Advice(s).ToArray();
            if (guidance.Length > 0)
            {
                var guide = new StackPanel();
                guide.Children.Add(Text(L("What to check next", "Ce trebuie să verifici"), 15, White, true));
                foreach (var note in guidance)
                {
                    var message = Text("•   " + note);
                    message.Margin = new Thickness(0,8,0,0);
                    guide.Children.Add(message);
                }
                results.Children.Add(Card(guide));
            }
            var group = new WrapPanel { Margin = new Thickness(0,0,0,8) };
            foreach (var op in Enum.GetValues<Operation>())
            {
                if (!Valid(s, op)) continue;
                var button = Button(audit.Name(op), () => Confirm(s, op));
                button.Margin = new Thickness(0,0,8,6);
                group.Children.Add(button);
            }
            if (group.Children.Count > 0) controls.Children.Add(group);
        }

        private void Preview()
        {
            if (first == null) return;
            report.Children.Clear();
            var content = new StackPanel();
            content.Children.Add(Text(L("Bilingual report", "Raport bilingv"), 16, White, true));
            var intro = Text(L("Includes the first and latest check since opening this page. Save a copy before leaving. Review the contents before sharing.",
                "Include prima și ultima verificare de la deschiderea paginii. Salvează o copie înainte de a pleca. Verifică datele înainte de distribuire."));
            intro.Margin = new Thickness(0,5,0,12);
            content.Children.Add(intro);
            var preview = Text(audit.Report(first, latest, attempts, demo), 13, White);
            var scroll = new ScrollViewer { Content = preview, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, MaxHeight = 320 };
            content.Children.Add(scroll);
            var row = new WrapPanel { Margin = new Thickness(0,14,0,0) };
            row.Children.Add(Button(L("Close preview", "Închide previzualizarea"), () => report.Children.Clear()));
            if (!demo) row.Children.Add(Button(L("Save report", "Salvează raportul"), Save));
            content.Children.Add(row);
            report.Children.Add(Card(content));
            report.BringIntoView();
        }

        private void Save()
        {
            if (demo || first == null || checking != null || IsBusy) return;
            try
            {
                var dialog = new Microsoft.Win32.SaveFileDialog
                {
                    Title = L("Save a new bilingual report", "Salvează un raport bilingv nou"),
                    AddExtension = true, DefaultExt = ".txt", OverwritePrompt = false,
                    Filter = L("Text report (*.txt)|*.txt", "Raport text (*.txt)|*.txt"),
                    FileName = "Luma-OneDrive-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + ".txt"
                };
                if (dialog.ShowDialog(Window.GetWindow(root)) != true) return;
                WriteNewReport(dialog.FileName, audit.Report(first, latest, attempts, false));
                Message(L("Bilingual report saved.", "Raport bilingv salvat."));
            }
            catch
            {
                Message(L("Unable to save. Choose a new .txt filename in a writable folder.",
                    "Nu s-a putut salva. Alege un nume .txt nou într-un folder cu drept de scriere."), true);
            }
            root.BringIntoView(new Rect(0,0,1,1));
        }

        private void Confirm(Snapshot s, Operation op)
        {
            confirmation.Children.Clear();
            var box = new StackPanel();
            box.Children.Add(Text(audit.Name(op), 16, Amber, true));
            var note = Text(op switch
            {
                Operation.Uninstall => L("Sync stops. Reinstall OneDrive and sign in to restore it. This action cannot be undone from History.", "Sincronizarea se va opri. Pentru a o relua, reinstalează OneDrive și conectează-te. Istoricul nu poate anula dezinstalarea."),
                Operation.Clean => L("Back up and remove only the current user’s OneDrive Run value. You can restore it here after reinstalling the client.", "Salvează și elimină doar valoarea OneDrive din Run pentru utilizatorul curent. O poți restaura aici după reinstalarea clientului."),
                Operation.Unpin => L("Luma saves the current pin and changes only the existing personal OneDrive pin for this profile. The folder and registration stay intact. Explorer may still show the item under Show all folders. Sign out to refresh.",
                    "Luma salvează fixarea curentă și schimbă doar fixarea OneDrive personală din acest profil. Folderul și înregistrarea rămân intacte. Explorer poate afișa în continuare elementul dacă este activă afișarea tuturor folderelor. Reconectează-te pentru actualizare."),
                Operation.Repin => L("Restore the original personal OneDrive pin. This does not reinstall OneDrive. Sign out to refresh Explorer.",
                    "Restaurează fixarea personală OneDrive inițială. OneDrive nu se reinstalează. Reconectează-te pentru a actualiza Explorer."),
                Operation.Discard => L("Delete only the conflicting copy saved by Luma. The current OneDrive entries stay unchanged. The discarded copy cannot be recovered.",
                    "Șterge doar copia aflată în conflict, salvată de Luma. Intrările OneDrive actuale rămân neschimbate. Copia ștearsă nu poate fi recuperată."),
                _ => L("Restore the saved OneDrive command at sign-in. A missing client will not be reinstalled.", "Restaurează comanda OneDrive la conectare. Clientul lipsă nu va fi reinstalat.")
            });
            note.Margin = new Thickness(0,6,0,12);
            box.Children.Add(note);
            if (op == Operation.Uninstall && s.Setup?.Machine == true && s.OtherAccounts > 0)
            {
                var others = Text(audit.OtherAccounts(s), 13, Amber);
                others.Margin = new Thickness(0,0,0,12);
                box.Children.Add(others);
            }
            var check = new CheckBox { Content = Text(op == Operation.Discard
                ? L("I no longer need the saved copy.", "Nu mai am nevoie de copia salvată.")
                : op is Operation.Unpin or Operation.Repin
                ? L("I reviewed the Explorer pin change.", "Am verificat modificarea fixării în Explorer.")
                : op != Operation.Uninstall
                ? L("I reviewed this startup change.", "Am verificat modificarea de pornire.")
                : s.Setup!.Machine
                ? L("I have permission to remove it for everyone. All users have unlinked their accounts and verified separate backups.",
                    "Am permisiunea să dezinstalez pentru toți. Fiecare utilizator și-a deconectat conturile și a verificat copii separate.")
                : L("I unlinked every account and verified my independent backup.", "Am deconectat toate conturile și am verificat copia separată."), 13, White) };
            box.Children.Add(check);
            var row = new WrapPanel { Margin = new Thickness(0,16,0,0) };
            var execute = Button(demo ? L("Demo only", "Doar demo") : L("Confirm now", "Confirmă acum"), () =>
            {
                if (!demo && check.IsChecked == true && !IsBusy) Run(s, op);
            });
            execute.IsEnabled = false;
            check.Checked += (_, _) => execute.IsEnabled = !demo;
            check.Unchecked += (_, _) => execute.IsEnabled = false;
            row.Children.Add(Button(L("Cancel", "Anulează"), () => confirmation.Children.Clear()));
            row.Children.Add(execute); box.Children.Add(row);
            confirmation.Children.Add(Card(box, "#27231F", "#594433"));
            box.BringIntoView();
        }

        private async void Run(Snapshot s, Operation op)
        {
            if (demo || IsBusy || !Valid(s, op)) return;
            IsBusy = true;
            Clear();
            actions.Children.Clear();
            Message(L("Rechecking and applying. Keep Luma open…", "Se repetă verificarea și se aplică schimbarea. Lasă Luma deschisă…"));
            root.BringIntoView(new Rect(0,0,1,1));
            string note;
            try
            {
                log("OneDrive  ·  " + audit.Name(op) + L("  ·  Requested", "  ·  Solicitat"));
                var result = await Task.Run(() => Apply(s, op));
                attempts.Add(new(op, result.Status, result.Exit));
                note = audit.ResultText(result.Status);
                if (result.Exit is int code) note += L($"  ·  Exit code {code}", $"  ·  Cod de ieșire {code}");
                Message(note, result.Status != Outcome.Done);
                if (result.State != null) Show(result.State);
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
            {
                attempts.Add(new(op, Outcome.Canceled, null));
                note = audit.ResultText(Outcome.Canceled);
                Message(note, true);
            }
            catch
            {
                attempts.Add(new(op, Outcome.Unverified, null));
                note = L("Could not verify the result. Scan again before retrying.", "Rezultatul nu a putut fi verificat. Repetă verificarea înainte de a încerca din nou.");
                Message(note, true);
            }
            finally { IsBusy = false; Ready(); }
            log("OneDrive  ·  " + audit.Name(op) + "  ·  " + note);
        }
    }
}
