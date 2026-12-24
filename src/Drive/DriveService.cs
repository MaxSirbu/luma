using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace Luma;

internal static partial class DriveService
{
    internal sealed record Target(string File, bool Machine)
    {
        public string Arguments => Machine ? "/allusers /uninstall" : "/uninstall";
    }

    internal sealed record Snapshot
    {
        public Target? Setup { get; init; }
        public bool Registered { get; init; }
        public bool Binary { get; init; }
        public bool Running { get; init; }
        public bool Elevated { get; init; }
        public bool Linked { get; init; }
        public int Roots { get; init; }
        public int Online { get; init; }
        public bool Incomplete { get; init; }
        public string Redirected { get; init; } = "";
        public string? Startup { get; init; }
        public string? Backup { get; init; }
        public bool BackupPresent { get; init; }
        public bool StartupPresent { get; init; }
        public bool SyncBlocked { get; init; }
        public int? Tasks { get; init; }
        public int? ExplorerLinks { get; init; }
        public bool? Settings { get; init; }
        public bool? Logs { get; init; }
        public int? Shortcuts { get; init; }
        public int? UpdateTasks { get; init; }
        public int? ReportingTasks { get; init; }
        public bool MachineStartup { get; init; }
        public bool SetupStartup { get; init; }
        public bool VersionRecord { get; init; }
        public bool UserBinary { get; init; }
        public bool MachineBinary { get; init; }
        public InstallIssue Issue { get; init; }
        public PinState Icon { get; init; }
        public string? PinFingerprint { get; init; }
        public int SidRoots { get; init; }
        public int OtherAccounts { get; init; }
        public int Libraries { get; init; }
        public int ExistingRoots { get; init; }
        public int LocalFiles { get; init; }
        public int Checked { get; init; }
        public bool PathOnly { get; init; }
        public SurveyIssue FolderIssue { get; init; }
        public string RootFingerprint { get; init; } = "";
        public bool SetupRunning { get; init; }

        public bool ClientAbsent => !Registered && !Binary && !Running && !SetupRunning && Issue == InstallIssue.None;
        public bool Cleared => !Running && !SetupRunning && !Linked && SidRoots == 0 && Online == 0 &&
            !Incomplete && FolderIssue == SurveyIssue.None && Redirected.Length == 0;
        public bool CanRemove => Registered && Binary && Setup != null && Cleared && !Elevated &&
            Issue == InstallIssue.None && UserBinary != MachineBinary && MachineBinary == Setup.Machine;
        public bool CanClean => ClientAbsent && Cleared && Startup != null && StartupPresent && !BackupPresent && !Elevated;
        public bool CanUnpin => ClientAbsent && Cleared && !Elevated && Icon == PinState.Pinned && PinFingerprint != null;
        public bool CanRepin => !Elevated && !SetupRunning && Icon == PinState.HiddenByLuma && PinFingerprint != null;
        public bool StartupConflict => StartupPresent && BackupPresent;
        public bool CanDiscard => !Elevated && !SetupRunning && (StartupConflict || Icon == PinState.Conflict);
        public bool CanRestore => !StartupPresent && Backup != null && !Elevated && !SetupRunning && Binary;
    }

    private const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Saved = @"Software\Luma\OneDriveRecovery";
    private const string Uninstall = @"Software\Microsoft\Windows\CurrentVersion\Uninstall";
    private const string Profile = @"Software\Microsoft\OneDrive\Accounts";
    private const string Shell = @"Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders";
    private const string Policy = @"Software\Policies\Microsoft\Windows\OneDrive";
    private static readonly StringComparer CI = StringComparer.OrdinalIgnoreCase;

    private static string Folder(Environment.SpecialFolder folder) =>
        Environment.GetFolderPath(folder, Environment.SpecialFolderOption.DoNotVerify);

    private static string[] Locations(bool machine) =>
        (machine ? new[] { Folder(Environment.SpecialFolder.ProgramFiles),
                            Folder(Environment.SpecialFolder.ProgramFilesX86) }
                 : new[] { Folder(Environment.SpecialFolder.LocalApplicationData) })
        .Where(Absolute).Select(p => Path.Combine(p, machine ? "Microsoft OneDrive" : @"Microsoft\OneDrive"))
        .Distinct(CI).ToArray();

    internal static bool Absolute(string path) =>
        path.Length >= 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] == '\\'
        && !path[2..].Any(c => c is ':' or '*' or '?' or '"' or '/' or '<' or '>' or '|' || char.IsControl(c))
        && path[3..].Split('\\').All(p => !p.EndsWith('.') && !p.EndsWith(' '));

    internal static bool InRoot(string path, string root) =>
        CI.Equals(path, root) || path.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase);

    internal static Target? Parse(string raw, bool machine, IEnumerable<string> locations)
    {
        // Only extract a target from the registration. Never evaluate its command.
        if (raw.Length > 4096 || raw.Any(c => char.IsControl(c) && c != '\t')) return null;
        var match = Regex.Match(raw.Trim(), """^(?:"([^"]+)"|([^"]+?))\s+(/[a-z]+(?:\s+/[a-z]+)?)$""",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking, TimeSpan.FromMilliseconds(250));
        if (!match.Success) return null;
        var file = match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Value;
        var flags = match.Groups[3].Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (!Absolute(file) || !CI.Equals(Path.GetFileName(file), "OneDriveSetup.exe")
            || !CI.Equals(Path.GetFullPath(file), file)
            || flags.Length != (machine ? 2 : 1) || !flags.Contains("/uninstall", CI)
            || (machine && !flags.Contains("/allusers", CI))) return null;
        var dir = Path.GetDirectoryName(file)!;
        if (!locations.Contains(dir, CI) && !(locations.Contains(Path.GetDirectoryName(dir), CI) &&
            Regex.IsMatch(Path.GetFileName(dir), @"^\d{1,5}(\.\d{1,5}){3}(_\d{1,4})?$")))
            return null;
        return new(file, machine);
    }

    internal static string? ValidStartup(string? raw, IEnumerable<string> locations)
    {
        if (raw == null) return null;
        foreach (var home in locations)
        {
            var app = "\"" + Path.Combine(home, "OneDrive.exe") + "\"";
            if (CI.Equals(raw, app) || CI.Equals(raw, app + " /background")) return raw;
        }
        return null;
    }

    private static string? RunValue(RegistryKey? key, IEnumerable<string> locations)
    {
        if (key?.GetValue("OneDrive", null, RegistryValueOptions.DoNotExpandEnvironmentNames)
            is not string raw || key.GetValueKind("OneDrive") != RegistryValueKind.String) return null;
        return ValidStartup(raw, locations);
    }

    // Check every ancestor before touching a deeper path. Do not follow junctions
    // or directory symlinks. Cloud placeholders use a distinct family of tags.
    private static DriveNative.Entry? Inspect(string path, bool allowCloud)
    {
        if (!Absolute(path) || path.Length <= 3 || new DriveInfo(path[..3]).DriveType != DriveType.Fixed)
            throw new UnsupportedVolumeException();
        var current = path[..3];
        DriveNative.Entry? result = null;
        foreach (var part in path[3..].Split('\\', StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, part);
            var found = DriveNative.Find(current).ToArray();
            if (found.Length == 0) return null;
            result = found.Single();
            if (result.Value.Reparse && !(allowCloud && result.Value.Cloud)) throw new UnsafeLinkException();
            if (result.Value.Online)
            {
                if (allowCloud) return result;
                throw new IOException();
            }
        }
        return result;
    }

    private static FileStream Verify(string file, string originalName)
    {
        if (Inspect(file, false) is not { Directory:false }) throw new FileNotFoundException();
        var locked = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read);
        try
        {
            if (!DriveNative.IsMicrosoftFile(file, locked, originalName)) throw new InvalidDataException();
            return locked;
        }
        catch { locked.Dispose(); throw; }
    }

    private static readonly SemaphoreSlim Gate = new(1, 1);
    internal enum Operation { Uninstall, Clean, Restore, Unpin, Repin, Discard }

    internal static bool Valid(Snapshot current, Operation op) => op switch
    {
        Operation.Uninstall => current.CanRemove,
        Operation.Clean => current.CanClean,
        Operation.Restore => current.CanRestore,
        Operation.Unpin => current.CanUnpin,
        Operation.Repin => current.CanRepin,
        Operation.Discard => current.CanDiscard,
        _ => false
    };

    internal static bool Verified(Snapshot before, Snapshot after, Operation op) => op switch
    {
        Operation.Uninstall => after.ClientAbsent,
        Operation.Clean => !after.StartupPresent && after.BackupPresent && after.Backup == before.Startup && before.Startup != null,
        Operation.Restore => after.StartupPresent && !after.BackupPresent && after.Startup == before.Backup && before.Backup != null,
        Operation.Unpin => after.Icon == PinState.HiddenByLuma,
        Operation.Repin => after.Icon == PinState.Pinned,
        Operation.Discard => !after.StartupConflict && after.Icon is not (PinState.Conflict or PinState.Unknown),
        _ => false
    };

    // Removes only the conflicting values Luma saved itself. The live OneDrive entries stay as they are.
    private static bool DiscardBackup(Snapshot current)
    {
        using var saved = Registry.CurrentUser.OpenSubKey(Saved, true);
        if (saved == null) return false;
        if (current.StartupConflict) saved.DeleteValue("OneDrive", false);
        if (current.Icon == PinState.Conflict) saved.DeleteValue(SavedPin, false);
        saved.Flush();
        return true;
    }

    private static bool SwapStartup(Snapshot current, bool restore)
    {
        var locations = Locations(true).Concat(Locations(false)).ToArray();
        using var from = Registry.CurrentUser.OpenSubKey(restore ? Saved : Run, true);
        using var to = Registry.CurrentUser.CreateSubKey(restore ? Run : Saved);
        var expected = restore ? current.Backup : current.Startup;
        if (expected == null || from == null || RunValue(from, locations) != expected
            || to.GetValueNames().Contains("OneDrive", CI)) return false;
        // Restore only after the signed sync client is back in the exact location.
        using var client = restore ? Verify(expected.Split('"')[1], "OneDrive.exe") : null;
        if (RunValue(from, locations) != expected || to.GetValueNames().Contains("OneDrive", CI)) return false;
        to.SetValue("OneDrive", expected, RegistryValueKind.String);
        to.Flush();
        if (RunValue(to, locations) != expected || RunValue(from, locations) != expected)
        {
            // The source changed meanwhile. Withdraw the copy written above.
            if (Equals(Raw(to, "OneDrive"), expected)) to.DeleteValue("OneDrive", false);
            return false;
        }
        from.DeleteValue("OneDrive", true);
        return !from.GetValueNames().Contains("OneDrive", CI) && RunValue(to, locations) == expected;
    }

    internal enum Outcome { Changed, Busy, Done, Pending, Unverified, Canceled }
    internal sealed record Result(Outcome Status, Snapshot? State = null, int? Exit = null);

    private static Process Launch(Target target)
    {
        using var locked = Verify(target.File, "OneDriveSetup.exe");
        var start = new ProcessStartInfo(target.File, target.Arguments)
        {
            UseShellExecute = target.Machine,
            WorkingDirectory = Environment.SystemDirectory
        };
        if (target.Machine) start.Verb = "runas";
        return Process.Start(start) ?? throw new InvalidOperationException();
    }

    // This entry point is only reached after the page's explicit local confirmation.
    public static async Task<Result> Apply(Snapshot before, Operation op)
    {
        if (!Gate.Wait(0)) return new(Outcome.Busy);
        try
        {
            var fresh = Scan(CancellationToken.None);
            if (fresh != before || !Valid(fresh, op)) return new(Outcome.Changed, fresh);
            if (op != Operation.Uninstall)
            {
                var ok = op == Operation.Discard ? DiscardBackup(fresh)
                    : op is Operation.Unpin or Operation.Repin
                    ? ChangePin(fresh, op == Operation.Repin)
                    : SwapStartup(fresh, op == Operation.Restore);
                var checkedState = Scan(CancellationToken.None);
                return new(ok && Verified(fresh, checkedState, op) ? Outcome.Done : Outcome.Unverified, checkedState);
            }
            using var process = Launch(fresh.Setup!);
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
            try { await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) { return new(Outcome.Pending); }
            await Task.Delay(1500).ConfigureAwait(false);
            var after = Scan(CancellationToken.None);
            // Setup can finish its cleanup in a child process shortly after exiting.
            var settle = Stopwatch.StartNew();
            while (process.ExitCode == 0 && !Verified(fresh, after, op) && settle.Elapsed < TimeSpan.FromSeconds(30))
            {
                await Task.Delay(3000).ConfigureAwait(false);
                after = Scan(CancellationToken.None);
            }
            var removed = process.ExitCode == 0 && Verified(fresh, after, op);
            return new(removed ? Outcome.Done : Outcome.Unverified, after, process.ExitCode);
        }
        finally { Gate.Release(); }
    }
}
