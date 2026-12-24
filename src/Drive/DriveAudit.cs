using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using static Luma.DriveService;

namespace Luma;

// Only explicit, typed fields cross the export boundary. Never serialize the
// private snapshot, registry strings, paths, filenames, exceptions or hashes.
internal sealed class DriveAudit(bool ro)
{
    internal sealed record Reading(DateTimeOffset Time, Snapshot State);
    internal sealed record Attempt(Operation Action, Outcome Status, int? Exit);
    internal sealed record Fact(string Label, string Value, bool Warning = false);
    private string L(string en, string romanian) => ro ? romanian : en;
    private string Yes(bool? value) => value == true ? L("Yes","Da") :
        value == false ? L("No","Nu") : L("Unknown","Necunoscut");
    private string Count(int? value) => value?.ToString(CultureInfo.InvariantCulture) ?? "—";

    internal string Name(Operation op) => op switch
    {
        Operation.Uninstall => L("Uninstall OneDrive", "Dezinstalează OneDrive"),
        Operation.Clean => L("Remove stale startup entry", "Elimină intrarea de pornire rămasă"),
        Operation.Restore => L("Restore startup entry", "Restaurează intrarea de pornire"),
        Operation.Unpin => L("Hide leftover Explorer icon", "Ascunde pictograma rămasă în Explorer"),
        Operation.Repin => L("Restore Explorer pin", "Restaurează fixarea în Explorer"),
        Operation.Discard => L("Discard the saved backup", "Renunță la copia salvată"),
        _ => "—"
    };

    internal string ResultText(Outcome result) => result switch
    {
        Outcome.Changed => L("The state changed. Review the new scan.", "Starea s-a schimbat. Verifică rezultatele noi."),
        Outcome.Busy => L("Another operation is in progress.", "Altă operațiune este în curs."),
        Outcome.Pending => L("The installer is still running. Wait for it to finish, then rescan.", "Programul de dezinstalare încă rulează. Verifică după finalizare."),
        Outcome.Done => L("Completed and checked.", "Operațiune finalizată și verificată."),
        Outcome.Canceled => L("Windows approval canceled.", "Aprobarea Windows a fost anulată."),
        _ => L("Result not confirmed. Check again after signing in.", "Rezultat neconfirmat. Verifică după reconectare.")
    };

    private string Folders(Snapshot s)
    {
        if (s.Redirected.Length == 0) return s.Incomplete ? L("Unconfirmed", "Neconfirmate") : L("None detected", "Niciunul detectat");
        var names = s.Redirected.Split(", ", StringSplitOptions.RemoveEmptyEntries).Select(x => x switch
        {
            "Desktop" => "Desktop", "Documents" => L("Documents", "Documente"), "Pictures" => L("Pictures", "Imagini"),
            "Downloads" => L("Downloads", "Descărcări"), "Videos" => L("Videos", "Videoclipuri"),
            "Music" => L("Music", "Muzică"), _ => L("Other", "Altul")
        });
        return string.Join(", ", names.Distinct());
    }

    internal string Status(Snapshot s) => s.ClientAbsent
        ? L("No desktop client detected", "Nu s-a detectat clientul desktop")
        : s.CanRemove ? L("Ready for review", "Pregătit pentru verificarea finală")
        : L("Removal on hold", "Dezinstalare blocată");

    private string InstallState(Snapshot s) => s.Issue switch
    {
        InstallIssue.NoRegistration => L("Client found without a registration", "Client prezent fără înregistrare"),
        InstallIssue.InvalidCommand => L("Unsupported uninstall command", "Comandă de dezinstalare incompatibilă"),
        InstallIssue.Multiple => L("Conflicting installations", "Instalări în conflict"),
        InstallIssue.Signature => L("Publisher or file identity unverified", "Editor sau identitate de fișier neconfirmată"),
        InstallIssue.MissingSetup => L("Registered installer missing", "Programul de dezinstalare înregistrat lipsește"),
        InstallIssue.MissingClient => L("Registration without a matching client", "Înregistrare fără client corespunzător"),
        InstallIssue.Unreadable => L("Cannot inspect the installation", "Instalarea nu poate fi verificată"),
        _ => s.Setup == null ? L("No supported registration", "Fără înregistrare compatibilă")
            : s.Setup.Machine ? L("Verified  ·  All users  ·  Windows approval required", "Verificat  ·  Toți utilizatorii  ·  Necesită aprobare Windows")
            : L("Verified  ·  Current user only", "Verificat  ·  Doar utilizatorul curent")
    };

    internal string OtherAccounts(Snapshot s) => L($"Other Windows accounts with registered OneDrive folders  ·  {s.OtherAccounts}. Removal affects them too, and their online-only files will not open without OneDrive.",
        $"Alte conturi Windows cu foldere OneDrive înregistrate  ·  {s.OtherAccounts}. Dezinstalarea le afectează și pe ele, iar fișierele lor disponibile doar online nu se vor deschide fără OneDrive.");

    internal IEnumerable<string> Advice(Snapshot s)
    {
        if (s.Online > 0) yield return L("Download online items before unlinking. In Explorer, select “Always keep on this device”. Wait for sync and verify a separate copy.",
            "Descarcă elementele online înainte de deconectare. În Explorer, alege „Păstrați întotdeauna pe acest dispozitiv”. Așteaptă sincronizarea și verifică o copie separată.");
        if (s.Redirected.Length > 0) yield return L($"Review folder backup for {Folders(s)}. Verify the destination of each copy before stopping backup.",
            $"Verifică backupul pentru {Folders(s)}. Confirmă destinația fiecărei copii înainte de a opri backupul.");
        if (s.Linked || s.SidRoots > 0) yield return L("Account or sync registration detected. After checking your files, unlink each account. If you already did, sign out of Windows and recheck after signing in.",
            "Există date de cont sau de sincronizare. După verificarea fișierelor, deconectează fiecare cont. Dacă ai făcut deja asta, închide sesiunea Windows și verifică după reconectare.");
        if (s.Running) yield return L("Quit OneDrive from the notification area when sync finishes. Other sessions may still be using it.",
            "Închide OneDrive din zona de notificări după sincronizare. Alte sesiuni pot folosi încă aplicația.");
        if (s.SetupRunning) yield return L("Wait for Microsoft setup to finish and run the check again.", "Așteaptă finalizarea instalării Microsoft și repetă verificarea.");
        if (s.FolderIssue.HasFlag(SurveyIssue.Link)) yield return L("A link or junction made the scan incomplete. Inspect its target independently. Luma does not follow it.",
            "O legătură sau o joncțiune a întrerupt verificarea. Verifică separat destinația. Luma nu urmează legătura.");
        if (s.FolderIssue.HasFlag(SurveyIssue.Limit)) yield return L("The metadata limit was reached. Check large libraries independently. This scan covers up to 250,000 entries and 512 roots.",
            "S-a atins limita de metadate. Verifică separat bibliotecile mari. Limita este de 250.000 de elemente și 512 rădăcini.");
        if ((s.FolderIssue & (SurveyIssue.Path | SurveyIssue.Missing | SurveyIssue.Folder)) != 0)
            yield return L("A folder is missing or outside supported local fixed drives. Check Windows folder locations, connected volumes and library mounts.",
                "Lipsește un folder sau locația sa nu se află pe o unitate fixă acceptată. Verifică locațiile folderelor Windows, volumele și bibliotecile montate.");
        if ((s.FolderIssue & (SurveyIssue.Access | SurveyIssue.Source)) != 0)
            yield return L("A folder or sync registration was unreadable. Check access from your own Windows account, then retry.",
                "Un folder sau o înregistrare nu a putut fi citită. Verifică accesul din propriul cont Windows, apoi încearcă din nou.");
        if (s.Issue != InstallIssue.None) yield return L("After protecting your files, review Microsoft OneDrive under Settings → Apps → Installed apps. Repair or reinstall from Microsoft if registration is broken.",
            "După protejarea datelor, verifică Microsoft OneDrive în Setări → Aplicații → Aplicații instalate. Repară sau reinstalează de la Microsoft dacă înregistrarea este deteriorată.");
        if (s.PathOnly || (s.ExistingRoots > 0 && !s.Linked && s.SidRoots == 0))
            yield return L("Review the folders left on disk. Local files may be the only copies. Keep them until you verify a separate backup.",
                "Verifică folderele rămase pe disc. Fișierele locale pot fi singurele copii. Păstrează-le până verifici o copie de rezervă separată.");
        if (s.Icon == PinState.Conflict || s.StartupConflict)
            yield return L("A saved backup conflicts with the current entry, usually after reinstalling OneDrive. Luma will not overwrite the entry. Discard the backup if the current entry is the one you want.",
                "Copia salvată intră în conflict cu intrarea actuală, de obicei după reinstalarea OneDrive. Luma nu va suprascrie intrarea. Renunță la copie dacă vrei să păstrezi intrarea actuală.");
        if (s.Setup?.Machine == true && s.OtherAccounts > 0)
            yield return OtherAccounts(s);
        if (s.Registered && s.Online > 0 && !s.Linked && s.SidRoots == 0)
            yield return L("No account is linked, so online items cannot be downloaded now. Sign in to OneDrive with the same account first.",
                "Niciun cont nu este conectat, deci elementele online nu pot fi descărcate acum. Conectează-te mai întâi în OneDrive cu același cont.");
        if (s.Registered && s.Redirected.Length > 0 && !s.Linked && s.SidRoots == 0)
            yield return L("The account is unlinked but Windows still uses these folder locations. Verify your files, then use the folder's Properties → Location → Restore Default.",
                "Contul este deconectat, dar Windows folosește în continuare aceste locații. Verifică fișierele, apoi folosește Proprietăți → Locație → Restabilire valori implicite pentru folder.");
        if (s.Registered && s.Issue == InstallIssue.None && (s.Incomplete || s.Redirected.Length > 0 || s.Online > 0))
            yield return L("Luma keeps removal blocked while this check is unresolved. Once your files are verified, you can uninstall from Settings → Apps → Installed apps.",
                "Luma păstrează dezinstalarea blocată cât timp verificarea este neclară. După verificarea fișierelor, poți dezinstala din Setări → Aplicații → Aplicații instalate.");
        if (s.ClientAbsent && (s.Tasks > 0 || s.ExplorerLinks > 0 || s.Shortcuts > 0))
            yield return L("Some integrations remain. Sign out and check again. Task and shortcut counts are clues only. Luma never deletes them.",
                "Au rămas integrări. Închide sesiunea și verifică din nou. Numărul de activități și scurtături este orientativ. Luma nu le șterge.");
    }

    internal IEnumerable<Fact> Main(Snapshot s)
    {
        yield return new(L("Microsoft installer", "Instalator Microsoft"), InstallState(s), s.Issue != InstallIssue.None);
        yield return new(L("Account evidence", "Date de cont"), L($"Identity  ·  {Yes(s.Linked)}      Sync registrations  ·  {s.SidRoots}",
            $"Identitate  ·  {Yes(s.Linked)}      Înregistrări de sincronizare  ·  {s.SidRoots}"), s.Linked || s.SidRoots > 0);
        yield return new(L("Running", "În execuție"), $"OneDrive  ·  {Yes(s.Running)}      OneDriveSetup  ·  {Yes(s.SetupRunning)}", s.Running || s.SetupRunning);
        yield return new(L("Redirected folders", "Foldere redirecționate"), Folders(s), s.Redirected.Length > 0 || s.Incomplete);
        yield return new(L("Metadata check", "Metadate verificate"), L($"{s.Checked} entries  ·  {s.LocalFiles} files without offline flags",
            $"{s.Checked} elemente  ·  {s.LocalFiles} fișiere fără marcaj offline") + (s.Incomplete ? L("  ·  Incomplete", "  ·  Verificare incompletă") : ""), s.Incomplete);
        yield return new(L("Online or partial", "Online sau incomplete"), s.Online > 0 ? L($"At least {s.Online} items", $"Cel puțin {s.Online} elemente")
            : s.Incomplete ? L("Unknown", "Necunoscut") : L("None detected", "Niciunul detectat"), s.Online > 0 || s.Incomplete);
    }

    internal IEnumerable<Fact> Details(Snapshot s)
    {
        yield return new(L("Installation records", "Înregistrări instalare"), L($"Uninstall  ·  {Yes(s.Registered)}      Version  ·  {Yes(s.VersionRecord)}", $"Dezinstalare  ·  {Yes(s.Registered)}      Versiune  ·  {Yes(s.VersionRecord)}"));
        yield return new("OneDrive.exe", s.Issue == InstallIssue.Unreadable ? L("Unknown", "Necunoscut") :
            L($"User  ·  {Yes(s.UserBinary)}      Machine  ·  {Yes(s.MachineBinary)}", $"Utilizator  ·  {Yes(s.UserBinary)}      Sistem  ·  {Yes(s.MachineBinary)}"));
        yield return new(L("Folder sources", "Surse foldere"), L($"Paths  ·  {s.Roots}      Inspected roots  ·  {s.ExistingRoots}      Library paths  ·  {s.Libraries}",
            $"Căi  ·  {s.Roots}      Rădăcini verificate  ·  {s.ExistingRoots}      Căi biblioteci  ·  {s.Libraries}"));
        yield return new(L("Startup entries", "Pornire automată"), L($"User  ·  {Yes(s.StartupPresent)}      Machine  ·  {Yes(s.MachineStartup)}      Setup  ·  {Yes(s.SetupStartup)}",
            $"Utilizator  ·  {Yes(s.StartupPresent)}      Sistem  ·  {Yes(s.MachineStartup)}      Instalator  ·  {Yes(s.SetupStartup)}"));
        yield return new(L("Saved Run entry", "Intrare Run salvată"), Yes(s.BackupPresent));
        yield return new(L("Scheduled tasks", "Activități programate"), L($"Total  ·  {Count(s.Tasks)}      Update  ·  {Count(s.UpdateTasks)}      Reporting  ·  {Count(s.ReportingTasks)}",
            $"Total  ·  {Count(s.Tasks)}      Actualizare  ·  {Count(s.UpdateTasks)}      Raportare  ·  {Count(s.ReportingTasks)}"));
        yield return new(L("Links", "Legături"), L($"Explorer  ·  {Count(s.ExplorerLinks)}      Shortcuts  ·  {Count(s.Shortcuts)}", $"Explorer  ·  {Count(s.ExplorerLinks)}      Scurtături  ·  {Count(s.Shortcuts)}"));
        yield return new(L("Personal Explorer pin", "Fixare în Explorer"), s.Icon switch
        {
            PinState.Absent => L("Absent", "Absentă"), PinState.Pinned => L("Pinned", "Fixată"),
            PinState.HiddenByLuma => L("Hidden by Luma", "Ascunsă de Luma"),
            PinState.Unpinned => L("Unpinned", "Nefixată"), PinState.Conflict => L("Backup conflict", "Conflict de backup"),
            PinState.Unsupported => L("Unsupported registration", "Înregistrare incompatibilă"), _ => L("Unknown", "Necunoscută")
        });
        yield return new(L("Local app folders", "Date locale"), L($"Settings  ·  {Yes(s.Settings)}      Logs  ·  {Yes(s.Logs)}", $"Setări  ·  {Yes(s.Settings)}      Jurnale  ·  {Yes(s.Logs)}"));
        yield return new(L("Policy blocks sync", "Politica blochează sincronizarea"), Yes(s.SyncBlocked));
    }

    internal string Report(Reading first, Reading? last, IReadOnlyList<Attempt> actions, bool demo)
    {
        var output = new StringBuilder();
        Section(output, first, last, actions, demo);
        output.AppendLine().AppendLine("------------------------------------------------").AppendLine();
        new DriveAudit(!ro).Section(output, first, last, actions, demo);
        return output.ToString();
    }

    private void Section(StringBuilder output, Reading first, Reading? last, IReadOnlyList<Attempt> actions, bool demo)
    {
        output.AppendLine(L("Luma  /  OneDrive audit", "Luma  /  Verificare OneDrive"));
        if (demo) output.AppendLine(L("DEMO  /  Fictional data", "DEMO  /  Date fictive"));
        output.AppendLine(L("Current Windows profile and shared client. No personal paths, emails or filenames included.",
            "Profilul Windows curent și clientul comun. Căile personale, adresele de e-mail și numele fișierelor au fost omise."));
        void Scan(string title, Reading reading)
        {
            output.AppendLine().AppendLine(title + "  ·  " + reading.Time.UtcDateTime.ToString("u", CultureInfo.InvariantCulture))
                .AppendLine(Status(reading.State));
            foreach (var fact in Main(reading.State).Concat(Details(reading.State)))
                output.AppendLine((fact.Warning ? "! " : "  ") + fact.Label + "  —  " + fact.Value);
        }
        Scan(L("First check", "Prima verificare"), first);
        if (last != null) Scan(L("Latest check", "Ultima verificare"), last);
        if (actions.Count > 0)
        {
            output.AppendLine().AppendLine(L("Actions requested in this view", "Acțiuni solicitate în această pagină"));
            foreach (var action in actions)
                output.AppendLine("  " + Name(action.Action) + "  —  " + ResultText(action.Status)
                    + (action.Exit is int code ? L($" Exit code {code}", $" Cod de ieșire {code}") : ""));
        }
        output.AppendLine();
        foreach (var message in Advice((last ?? first).State)) output.AppendLine("• " + message);
        output.AppendLine(L("Local attributes cannot confirm sync completion or recoverability. Other users and cloud-only libraries may be outside this check. A dash indicates unavailable data.",
            "Atributele locale nu confirmă sincronizarea sau recuperarea datelor. Alte profiluri și biblioteci din cloud pot rămâne neverificate. O liniuță indică date indisponibile."));
    }
}
