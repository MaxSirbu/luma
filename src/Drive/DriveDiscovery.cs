using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.Threading;
using Microsoft.Win32;

namespace Luma;

internal static partial class DriveService
{
    internal enum InstallIssue { None, NoRegistration, InvalidCommand, Multiple, Signature, MissingSetup, MissingClient, Unreadable }
    internal sealed record Registration(bool Machine, string Command, string[] Locations);

    internal static (Target? Setup, InstallIssue Issue) Resolve(IEnumerable<Registration> registrations,
        bool userClient, bool machineClient, Func<Target, InstallIssue> verify)
    {
        Target? chosen = null;
        if (userClient && machineClient) return (null, InstallIssue.Multiple);
        foreach (var row in registrations)
        {
            var setup = Parse(row.Command, row.Machine, row.Locations);
            if (setup == null) return (null, InstallIssue.InvalidCommand);
            if (chosen != null && (!CI.Equals(chosen.File, setup.File) || chosen.Machine != setup.Machine))
                return (null, InstallIssue.Multiple);
            chosen ??= setup;
        }
        if (chosen == null)
            return (null, userClient || machineClient ? InstallIssue.NoRegistration : InstallIssue.None);
        if (chosen.Machine ? !machineClient : !userClient)
            return (null, userClient || machineClient ? InstallIssue.Multiple : InstallIssue.MissingClient);
        var issue = verify(chosen);
        return (issue == InstallIssue.None ? chosen : null, issue);
    }

    private static InstallIssue CheckTarget(Target setup)
    {
        try
        {
            var home = Locations(setup.Machine).Single(folder => InRoot(setup.File, folder));
            if (Inspect(Path.Combine(home, "OneDrive.exe"), false) is not { Directory:false })
                return InstallIssue.MissingClient;
            using var file = Verify(setup.File, "OneDriveSetup.exe");
            return InstallIssue.None;
        }
        catch (FileNotFoundException) { return InstallIssue.MissingSetup; }
        catch (InvalidDataException) { return InstallIssue.Signature; }
        catch { return InstallIssue.Unreadable; }
    }

    private static Snapshot Installed()
    {
        var rows = new List<Registration>();
        bool version = false, machineStart = false, setupStart = false;
        try
        {
            foreach (var machine in new[] { false, true })
            foreach (var view in new[] { RegistryView.Registry32, RegistryView.Registry64 })
            {
                using var hive = RegistryKey.OpenBaseKey(machine ? RegistryHive.LocalMachine : RegistryHive.CurrentUser, view);
                using var product = hive.OpenSubKey(@"Software\Microsoft\OneDrive");
                version |= !string.IsNullOrWhiteSpace(product?.GetValue("Version") as string);
                using var start = hive.OpenSubKey(Run);
                var names = start?.GetValueNames() ?? [];
                machineStart |= machine && names.Contains("OneDrive", CI);
                setupStart |= names.Contains("OneDriveSetup", CI);
                using var list = hive.OpenSubKey(Uninstall);
                foreach (var id in new[] { "OneDriveSetup.exe", "Microsoft OneDrive", "OneDrive" })
                {
                    using var key = list?.OpenSubKey(id);
                    if (key == null) continue;
                    // Unusual key names require both canonical ARP metadata fields.
                    // Even then, the path, scope, publisher and fixed arguments are checked.
                    bool known = id == "OneDriveSetup.exe" ||
                        (CI.Equals(key.GetValue("DisplayName") as string, "Microsoft OneDrive") &&
                         CI.Equals(key.GetValue("Publisher") as string, "Microsoft Corporation"));
                    var command = known ? key.GetValue("UninstallString") as string : null;
                    rows.Add(new Registration(machine, command ?? "", Locations(machine)));
                }
            }
            bool HasClient(string home)
            {
                var client = Inspect(Path.Combine(home, "OneDrive.exe"), false);
                if (client is { Directory:true }) throw new IOException();
                return client != null;
            }
            var user = Locations(false);
            var machineHomes = Locations(true);
            if (user.Length != 1 || machineHomes.Length == 0) throw new IOException();
            bool personal = HasClient(user.Single());
            int shared = machineHomes.Count(HasClient);
            var (setup, issue) = Resolve(rows, personal, shared > 0, CheckTarget);
            return new Snapshot
            {
                Setup = shared > 1 ? null : setup, Issue = shared > 1 ? InstallIssue.Multiple : issue,
                Registered = rows.Count > 0, UserBinary = personal, MachineBinary = shared > 0,
                Binary = personal || shared > 0, VersionRecord = version, MachineStartup = machineStart,
                SetupStartup = setupStart
            };
        }
        catch { return new Snapshot { Issue = InstallIssue.Unreadable, Registered = rows.Count > 0 }; }
    }

    public static Snapshot Scan(CancellationToken token, IProgress<int>? progress = null)
    {
        token.ThrowIfCancellationRequested();
        using var identity = WindowsIdentity.GetCurrent();
        var sid = identity.User?.Value ?? throw new InvalidOperationException();
        bool elevated = new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        using var run = Registry.CurrentUser.OpenSubKey(Run);
        using var saved = Registry.CurrentUser.OpenSubKey(Saved);
        using var policy = Registry.LocalMachine.OpenSubKey(Policy);
        var locations = Locations(true).Concat(Locations(false)).ToArray();
        var baseline = Installed() with
        {
            Elevated = elevated, SyncBlocked = policy?.GetValue("DisableFileSyncNGSC") is 1,
            Startup = RunValue(run, locations), Backup = RunValue(saved, locations),
            StartupPresent = run?.GetValueNames().Contains("OneDrive", CI) == true,
            BackupPresent = saved?.GetValueNames().Contains("OneDrive", CI) == true
        };
        token.ThrowIfCancellationRequested();
        var state = SurveyRemnants(baseline, saved);
        state = new FolderSurvey().Survey(state, sid, token, progress);
        // Check for process starts near the end of the scan, including the
        // second scan immediately before a confirmed action.
        return state with { Running = Running("OneDrive"), SetupRunning = Running("OneDriveSetup") };
    }
}
