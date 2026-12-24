using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace Luma;

internal static partial class DriveService
{
    [Flags]
    internal enum SurveyIssue { None = 0, Source = 1, Path = 2, Link = 4, Access = 8, Limit = 16, Missing = 32, Folder = 64 }
    internal const int MaxEntries = 250_000;
    private const int MaxSources = 512;

    internal static bool OwnSyncRoot(string name, string sid) =>
        name.StartsWith("OneDrive!" + sid + "!", StringComparison.OrdinalIgnoreCase) && sid.Length > 0;

    // Another Windows account on this PC with a registered OneDrive folder. Only the count is ever shown.
    internal static string? OtherSyncAccount(string name, string sid)
    {
        var parts = name.Split('!');
        return parts.Length >= 3 && CI.Equals(parts[0], "OneDrive") && sid.Length > 0 && !CI.Equals(parts[1], sid)
            && parts[1].StartsWith("S-1-", StringComparison.OrdinalIgnoreCase) ? parts[1] : null;
    }

    internal static bool AccountEvidence(string? email, string? cid) =>
        !string.IsNullOrWhiteSpace(email) || !string.IsNullOrWhiteSpace(cid);

    internal static bool OneDriveFolder(string name) => CI.Equals(name, "OneDrive")
        || name.StartsWith("OneDrive - ", StringComparison.OrdinalIgnoreCase);

    internal static bool SafeRoot(string path, string profile) =>
        Absolute(path) && !path.Contains('%') && path.TrimEnd('\\').Length > 3 &&
        !InRoot(profile, path.TrimEnd('\\'));

    internal static string Fingerprint(IEnumerable<string> roots)
    {
        var canonical = string.Join("\0", roots.OrderBy(x => x, CI).Select(x => x.ToUpperInvariant()));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }

    internal sealed class Inventory
    {
        public int LocalFiles, Existing, Online, Scanned;
        public SurveyIssue Issues;

        // An online directory counts as a single warning. Do not enumerate its
        // children. Inspect again immediately before entering each subdirectory.
        public void Walk(string root, bool required, Func<string, DriveNative.Entry?> inspect,
            Func<string, IEnumerable<DriveNative.Entry>> children, CancellationToken token,
            IProgress<int>? progress = null, int limit = MaxEntries)
        {
            var queue = new Stack<string>();
            queue.Push(root);
            while (queue.TryPop(out var path))
            {
                token.ThrowIfCancellationRequested();
                var current = inspect(path);
                if (current == null)
                {
                    if (required || !CI.Equals(root, path)) Issues |= SurveyIssue.Missing;
                    continue;
                }
                if (current is { Reparse:true, Cloud:false }) { Issues |= SurveyIssue.Link; continue; }
                if (current.Value.Online) { Online++; continue; }
                if (!current.Value.Directory) { Issues |= SurveyIssue.Path; continue; }
                if (CI.Equals(root, path)) Existing++;
                foreach (var item in children(path))
                {
                    token.ThrowIfCancellationRequested();
                    if (Scanned >= limit) { Issues |= SurveyIssue.Limit; return; }
                    Scanned++;
                    if (Scanned % 1024 == 0) progress?.Report(Scanned);
                    if (item.Online) { Online++; continue; }
                    if (item.Reparse && !item.Cloud) { Issues |= SurveyIssue.Link; continue; }
                    if (!item.Directory) { LocalFiles++; continue; }
                    if (string.IsNullOrEmpty(item.Name) || item.Name is "." or ".." ||
                        item.Name.IndexOfAny(['\\', '/', ':', '*', '?']) >= 0)
                    { Issues |= SurveyIssue.Path; continue; }
                    queue.Push(Path.Combine(path, item.Name));
                }
            }
        }
    }

    private sealed class FolderSurvey
    {
        private readonly HashSet<string> roots = new(CI), requiredRoots = new(CI),
            redirects = new(CI), libraries = new(CI);
        private readonly Inventory inventory = new();
        private readonly string home = Folder(Environment.SpecialFolder.UserProfile);
        private bool linked, pathOnly;
        private int sidRoots;
        private readonly HashSet<string> others = new(CI);

        private void Add(string? path, bool required = false, bool library = false)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                if (required) inventory.Issues |= SurveyIssue.Source;
                return;
            }
            if (roots.Count >= MaxSources) { inventory.Issues |= SurveyIssue.Limit; return; }
            if (!SafeRoot(path, home)) { inventory.Issues |= SurveyIssue.Path; return; }
            string normalized = Path.GetFullPath(path).TrimEnd('\\');
            if (!SafeRoot(normalized, home)) { inventory.Issues |= SurveyIssue.Path; return; }
            roots.Add(normalized);
            if (required) requiredRoots.Add(normalized);
            if (library) libraries.Add(normalized);
        }

        private void Known(string label, string? path)
        {
            if (string.IsNullOrEmpty(path)) return;
            if (!Absolute(path) || path.Contains('%')) { inventory.Issues |= SurveyIssue.Folder; return; }
            var clean = Path.GetFullPath(path).TrimEnd('\\');
            if (roots.Any(root => InRoot(clean, root)) || clean.Split('\\').Any(OneDriveFolder))
                redirects.Add(label);
            else if (Inspect(clean, true) is { Cloud:true } or { Online:true }) redirects.Add(label);
        }

        private void DefaultLocations()
        {
            if (Inspect(home, false) is not { Directory:true }) throw new IOException();
            foreach (var f in DriveNative.Find(Path.Combine(home, "OneDrive*"), false))
                if (f.Directory && OneDriveFolder(f.Name)) Add(Path.Combine(home, f.Name));
            foreach (var name in new[] { "OneDrive", "OneDriveConsumer", "OneDriveCommercial" })
                Add(Environment.GetEnvironmentVariable(name));
        }

        private void SyncRoots(string sid)
        {
            using var manager = Registry.LocalMachine.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\SyncRootManager");
            foreach (var id in manager?.GetSubKeyNames() ?? [])
            {
                if (OtherSyncAccount(id, sid) is string other)
                {
                    try
                    {
                        using var mounts = manager!.OpenSubKey(id + @"\UserSyncRoots");
                        if (!string.IsNullOrWhiteSpace(mounts?.GetValue(other) as string)) others.Add(other);
                    }
                    catch { others.Add(other); /* Unreadable: still worth a warning. */ }
                    continue;
                }
                if (!OwnSyncRoot(id, sid)) continue;
                using var paths = manager!.OpenSubKey(id + @"\UserSyncRoots");
                var path = paths?.GetValue(sid) as string;
                if (string.IsNullOrWhiteSpace(path)) continue; // Empty provider registration is not a mount.
                sidRoots++;
                Add(path, true);
            }
        }

        private void Accounts()
        {
            using var accounts = Registry.CurrentUser.OpenSubKey(Profile);
            foreach (var name in accounts?.GetSubKeyNames() ?? [])
            {
                using var key = accounts!.OpenSubKey(name);
                if (key == null) { inventory.Issues |= SurveyIssue.Source; continue; }
                var path = key.GetValue("UserFolder") as string;
                var evidence = AccountEvidence(key.GetValue("UserEmail") as string, key.GetValue("cid")?.ToString());
                linked |= evidence;
                pathOnly |= !evidence && !string.IsNullOrWhiteSpace(path);
                Add(path, evidence);
                using var mounts = key.OpenSubKey("ScopeIdToMountPointPathCache");
                foreach (var value in mounts?.GetValueNames() ?? [])
                    Add(mounts!.GetValue(value) as string, evidence, true);
            }
            // Older integrations, including library-specific mount points.
            using var providers = Registry.CurrentUser.OpenSubKey(@"Software\SyncEngines\Providers\OneDrive");
            Add(providers?.GetValue("MountPoint") as string, library:true);
            foreach (var name in providers?.GetSubKeyNames() ?? [])
            {
                using var key = providers!.OpenSubKey(name);
                Add(key?.GetValue("MountPoint") as string, library:true);
            }
        }

        private void Folders()
        {
            using var key = Registry.CurrentUser.OpenSubKey(Shell);
            foreach (var (id, label, special) in new[]
            {
                ("Desktop", "Desktop", Environment.SpecialFolder.DesktopDirectory),
                ("Personal", "Documents", Environment.SpecialFolder.MyDocuments),
                ("My Pictures", "Pictures", Environment.SpecialFolder.MyPictures),
                ("My Music", "Music", Environment.SpecialFolder.MyMusic),
                ("My Video", "Videos", Environment.SpecialFolder.MyVideos)
            })
            {
                var path = Folder(special);
                if (string.IsNullOrEmpty(path)) inventory.Issues |= SurveyIssue.Folder;
                Known(label, path);
                Known(label, key?.GetValue(id) as string);
            }
            Known("Downloads", key?.GetValue("{374DE290-123F-4565-9164-39C4925E467B}") as string);
        }

        public Snapshot Survey(Snapshot initial, string sid, CancellationToken token, IProgress<int>? progress)
        {
            void Read(Action read, SurveyIssue onFailure)
            {
                token.ThrowIfCancellationRequested();
                try { read(); }
                catch (OperationCanceledException) { throw; }
                catch (UnsafeLinkException) { inventory.Issues |= SurveyIssue.Link; }
                catch (UnsupportedVolumeException) { inventory.Issues |= SurveyIssue.Path; }
                catch { inventory.Issues |= onFailure; }
            }
            Read(DefaultLocations, SurveyIssue.Source);
            Read(() => SyncRoots(sid), SurveyIssue.Source);
            Read(Accounts, SurveyIssue.Source);
            Read(Folders, SurveyIssue.Folder);
            foreach (var root in roots.OrderBy(p => p.Length).ThenBy(p => p, CI))
            {
                if (inventory.Issues.HasFlag(SurveyIssue.Limit)) break;
                if (roots.Any(p => !CI.Equals(root, p) && InRoot(root, p))) continue;
                Read(() => inventory.Walk(root, requiredRoots.Contains(root), path => Inspect(path, true),
                    path => DriveNative.Find(Path.Combine(path, "*"), false), token, progress), SurveyIssue.Access);
            }
            return initial with { Linked = linked, PathOnly = pathOnly, SidRoots = sidRoots, OtherAccounts = others.Count,
                Incomplete = inventory.Issues != SurveyIssue.None, FolderIssue = inventory.Issues,
                LocalFiles = inventory.LocalFiles, Checked = inventory.Scanned, Online = inventory.Online,
                Roots = roots.Count, RootFingerprint = Fingerprint(roots), ExistingRoots = inventory.Existing,
                Libraries = libraries.Count, Redirected = string.Join(", ", redirects.OrderBy(s => s, CI)) };
        }
    }

    private sealed class UnsafeLinkException : IOException { }
    private sealed class UnsupportedVolumeException : IOException { }
}
