using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using static Luma.DriveService;

namespace Luma;

public static partial class DrivePage
{
    // Pure, synthetic checks. No Windows profile, signature, registry, process, or UI calls.
    public static int SelfTest()
    {
        var count = 0;
        void Check(bool condition, string label)
        {
            if (!condition) throw new InvalidOperationException("Drive test failed • " + label);
            count++;
        }
        const string machine = @"C:\Program Files\Microsoft OneDrive";
        const string user = @"C:\Users\Example\AppData\Local\Microsoft\OneDrive";
        const string setup = machine + @"\25.001.0101.0001\OneDriveSetup.exe";
        const string perUser = user + @"\25.001.0101.0001_2\OneDriveSetup.exe";
        var machineTarget = Parse($"\"{setup}\" /uninstall /allusers", true, [machine]);
        var userTarget = Parse($"{perUser} /UNINSTALL", false, [user]);
        Check(machineTarget == new Target(setup, true), "quoted machine registration");
        Check(machineTarget!.Arguments == "/allusers /uninstall", "fixed machine command");
        Check(userTarget == new Target(perUser, false), "per-user registration");
        Check(userTarget!.Arguments == "/uninstall", "fixed user command");
        Check(Parse(machine + @"\OneDriveSetup.exe /allusers /uninstall", true, [machine]) != null, "direct child");
        Check(Parse(setup + " /uninstall", true, [machine]) == null, "missing scope");
        Check(Parse(setup + " /allusers /uninstall", false, [user]) == null, "mixed scope");
        Check(Parse(perUser + " /uninstall /silent", false, [user]) == null, "unexpected switch");
        Check(Parse(perUser + " /uninstall & echo", false, [user]) == null, "unexpected tail");
        Check(Parse(perUser + " /uninstall", false, [machine]) == null, "foreign root");
        Check(Parse(user + @"\unknown\OneDriveSetup.exe /uninstall", false, [user]) == null, "unknown subdir");
        Check(Parse(user + @"\..\OneDrive\OneDriveSetup.exe /uninstall", false, [user]) == null, "dotdot");
        Check(Parse(user + @"\OneDrive.exe /uninstall", false, [user]) == null, "different executable");
        Check(!Absolute(@"\\network\share\OneDrive"), "network path");
        Check(!Absolute(@"\\?\C:\local"), "device path");
        Check(!Absolute(@"C:\user\folder:name"), "stream path");
        Check(!Absolute(@"C:\user\*\folder"), "wildcard path");
        Check(!Absolute(@"OneDrive\Documents"), "relative path");
        Check(InRoot(@"C:\ONEdrive\Documents", @"c:\OneDrive"), "case insensitive");
        Check(!InRoot(@"C:\OneDrive123\Documents", @"C:\OneDrive"), "boundary");
        Check(InRoot(@"C:\OneDrive", @"C:\OneDrive"), "root");
        Check(new DriveNative.Entry("a", 0x400000, 0).Online, "recall data");
        Check(new DriveNative.Entry("a", 0x40000, 0).Online, "recall open");
        Check(new DriveNative.Entry("a", 0x1000, 0).Online, "offline");
        Check(!new DriveNative.Entry("a", 0x80000, 0).Online, "pinned only");
        Check(new DriveNative.Entry("a", 0x410, 0x9000F01A).Cloud, "cloud family");
        Check(!new DriveNative.Entry("a", 0x410, 0xA0000003).Cloud, "junction");
        Check(!new DriveNative.Entry("a", 0x410, 0xA000000C).Cloud, "symlink");
        var ready = Example(false);
        Check(ready.CanRemove, "ready");
        Check(!Example(true).CanRemove, "linked example");
        Check(!(ready with { Running = true }).CanRemove, "process");
        Check(!(ready with { Linked = true }).CanRemove, "account");
        Check(!(ready with { Incomplete = true }).CanRemove, "unknown files");
        Check(!(ready with { Online = 1 }).CanRemove, "placeholder");
        Check(!(ready with { Redirected = "Pictures" }).CanRemove, "redirection");
        Check(!(ready with { Setup = null }).CanRemove, "untrusted setup");
        Check(!(ready with { Setup = userTarget, Elevated = true }).CanRemove, "no elevated user setup");
        Check(!(ready with { Registered = false }).CanRemove, "registration missing");
        Check(!new Snapshot().CanRemove, "absent");
        var command = $"\"{user}\\OneDrive.exe\" /background";
        Check(ValidStartup(command, [user]) == command, "known Run value");
        Check(ValidStartup(command + " /other", [user]) == null, "unknown startup switch");
        Check(ValidStartup(command, [machine]) == null, "wrong startup location");
        var leftover = new Snapshot { Startup = command, StartupPresent = true };
        Check(leftover.CanClean, "orphan");
        Check(!(leftover with { Binary = true }).CanClean, "client present");
        Check(!(leftover with { Registered = true }).CanClean, "registration present");
        Check(!(leftover with { BackupPresent = true }).CanClean, "backup collision");
        Check(!(leftover with { Elevated = true }).CanClean, "no elevated writes");
        Check(!(leftover with { Linked = true }).CanClean, "linked startup");
        Check(!(leftover with { Backup = command }).CanRestore, "startup collision");
        Check(!new Snapshot { Backup = command }.CanRestore, "no client to restore");
        Check(new Snapshot { Backup = command, Binary = true }.CanRestore, "recover Run value");
        Check(!(ready with { SetupRunning = true }).CanRemove, "setup active");
        Check(!(leftover with { SetupRunning = true }).CanClean, "setup active startup check");

        Check(DriveNative.ValidLayout(), "native x64 structures");
        Check(DriveNative.Publisher(new X500DistinguishedName("CN=OneDrive, O=Microsoft Corporation, C=US")), "organization");
        Check(!DriveNative.Publisher(new X500DistinguishedName("CN=Microsoft Corporation, O=Example")), "spoofed name");
        Check(!DriveNative.Publisher(new X500DistinguishedName("CN=Microsoft Corporation")), "publisher required");
        Check(Parse(perUser + " /uninstall\r\n", false, [user]) == null, "control character");
        Check(Parse(setup + " /allusers /allusers", true, [machine]) == null, "duplicate flag");
        Check(Parse(setup + " /uninstall /uninstall", true, [machine]) == null, "duplicate uninstall");
        var shared = new Registration(true, $"\"{setup}\" /uninstall /allusers", [machine]);
        var duplicate = new Registration(true, setup.ToLowerInvariant() + " /allusers /uninstall", [machine]);
        var personal = new Registration(false, perUser + " /uninstall", [user]);
        InstallIssue Skip(Target _) => throw new InvalidOperationException("unexpected verification");
        Check(Resolve([shared, duplicate], false, true, _ => InstallIssue.None).Setup == machineTarget, "same target, two views");
        Check(Resolve([personal], true, false, _ => InstallIssue.None).Setup == userTarget, "user registration");
        Check(Resolve([personal, shared], true, false, Skip).Issue == InstallIssue.Multiple, "conflicting scopes");
        Check(Resolve([personal], true, true, Skip).Issue == InstallIssue.Multiple, "conflicting clients");
        Check(Resolve([], false, false, Skip).Issue == InstallIssue.None, "no setup or client");
        Check(Resolve([], true, false, Skip).Issue == InstallIssue.NoRegistration, "orphan client");
        Check(Resolve([personal], false, false, Skip).Issue == InstallIssue.MissingClient, "orphan registration");
        Check(Resolve([personal with { Command = "broken" }], true, false, Skip).Issue == InstallIssue.InvalidCommand, "bad registration");
        foreach (var issue in new[] { InstallIssue.Unreadable, InstallIssue.MissingSetup, InstallIssue.Signature })
        {
            var observed = Resolve([shared], false, true, _ => issue);
            Check(observed.Setup == null && observed.Issue == issue, "blocked setup " + issue);
        }
        Check(!(ready with { Binary = false }).CanRemove, "missing binary");
        Check(!(ready with { UserBinary = true }).CanRemove, "competing binary");
        Check(!(ready with { MachineBinary = false, UserBinary = true }).CanRemove, "scope mismatch");
        Check(!(ready with { Elevated = true }).CanRemove, "block elevated process");
        const string sid = "S-1-5-21-1001";
        Check(OwnSyncRoot("OneDrive!" + sid + "!Business2", sid), "current user mount");
        Check(!OwnSyncRoot("OneDrive!" + sid + "1!Personal", sid), "different user mount");
        Check(!OwnSyncRoot("Other!" + sid + "!Personal", sid), "other provider");
        Check(!OwnSyncRoot("OneDrive!!Personal", ""), "missing sid");
        Check(AccountEvidence("example@example.org", null) && AccountEvidence(null, "abc"), "account metadata");
        Check(!AccountEvidence(" ", null), "stale path alone not evidence");
        Check((ready with { PathOnly = true }).CanRemove, "unlinked local files preserved");
        Check(!(ready with { SidRoots = 1 }).CanRemove, "registered sync root");
        Check(SafeRoot(@"C:\Example\OneDrive", @"C:\Example"), "valid sync root");
        Check(!SafeRoot(@"C:\Example", @"C:\Example"), "whole profile");
        Check(!SafeRoot(@"C:\", @"C:\Example"), "whole volume");
        Check(!SafeRoot(@"C:\Users", @"C:\Users\Example"), "profile ancestor");
        Check(!SafeRoot(@"C:\Users\%UNKNOWN%", @"C:\Users\Example"), "unexpanded root");
        Check(Fingerprint(["A", "B"]) == Fingerprint(["b", "a"]), "stable discovery");
        Check(Fingerprint(["A", "B"]) != Fingerprint(["AB"]), "distinct sources");
        foreach (var reason in Enum.GetValues<SurveyIssue>().Where(x => x != SurveyIssue.None))
            Check(!(ready with { FolderIssue = reason }).CanRemove, "survey " + reason);
        var folder = new DriveNative.Entry("folder", 0x10, 0);
        var item = new DriveNative.Entry("file", 0x20, 0);
        var online = new DriveNative.Entry("online", 0x400410, 0x9000001A);
        var junction = new DriveNative.Entry("link", 0x410, 0xA0000003);
        var local = new DriveNative.Entry("local", 0x410, 0x9000001A);
        var inventory = new Inventory();
        IEnumerable<DriveNative.Entry> Children(string path) => path switch
        {
            "root" => [item, online, junction, local], @"root\local" => [item],
            _ => throw new InvalidOperationException("unexpected descent")
        };
        inventory.Walk("root", true, _ => folder, Children, default);
        Check(inventory.Scanned == 5 && inventory.Online == 1 && inventory.LocalFiles == 2, "metadata counts");
        Check(inventory.Issues == SurveyIssue.Link, "link blocks action");
        inventory = new Inventory();
        inventory.Walk("root", false, _ => null, _ => throw new Exception(), default);
        Check(inventory.Issues == SurveyIssue.None && inventory.Existing == 0, "stale optional path");
        inventory.Walk("root", true, _ => null, _ => throw new Exception(), default);
        Check(inventory.Issues == SurveyIssue.Missing, "missing active root");
        inventory = new Inventory();
        inventory.Walk("root", true, _ => online, _ => throw new Exception(), default);
        Check(inventory.Online == 1 && inventory.Scanned == 0, "no online enumeration");
        inventory = new Inventory();
        inventory.Walk("root", true, _ => folder, Children, default, limit:1);
        Check(inventory.Scanned == 1 && inventory.Issues == SurveyIssue.Limit, "bounded scan");
        inventory = new Inventory();
        inventory.Walk("root", true, p => p == "root" ? folder : junction, _ => [local], default);
        Check(inventory.Issues == SurveyIssue.Link && inventory.Scanned == 1, "directory changed to link");
        try { inventory.Walk("root", true, _ => folder, Children, new CancellationToken(true)); Check(false, "cancel"); }
        catch (OperationCanceledException) { Check(true, "cancel"); }

        const string title = "OneDrive - Personal";
        var pin = ClassifyPin(true, title, "OneDrive", 1, null, "location");
        Check(pin.Status == PinState.Pinned && pin.Fingerprint != null, "personal pin");
        var hidden = ClassifyPin(true, title, "OneDrive", 0, pin.Fingerprint, "location");
        Check(hidden.Status == PinState.HiddenByLuma, "pin undo marker");
        Check(ClassifyPin(true, title, "OneDrive", 0, null, "location").Status == PinState.Unpinned, "preexisting hidden");
        Check(ClassifyPin(true, title, "OneDrive", 0, pin.Fingerprint, "changed").Status == PinState.Conflict, "changed class");
        Check(ClassifyPin(false, null, null, null, null, "").Status == PinState.Absent, "no class");
        Check(ClassifyPin(true, "OneDrive - Work", title, 1, null, "").Status == PinState.Unsupported, "company entry");
        Check(ClassifyPin(true, title, title, "1", null, "").Status == PinState.Unsupported, "wrong pin kind");
        Check(ClassifyPin(true, title, title, 2, null, "").Status == PinState.Unsupported, "nonstandard pin");
        var orphan = new Snapshot { Icon = pin.Status, PinFingerprint = pin.Fingerprint };
        var unpinned = orphan with { Icon = hidden.Status };
        Check(orphan.CanUnpin && !orphan.CanRepin, "orphan pin action");
        Check(unpinned.CanRepin && !unpinned.CanUnpin, "restore action");
        Check(!(orphan with { Incomplete = true }).CanUnpin, "incomplete");
        Check(!(orphan with { Binary = true }).CanUnpin, "no active install changes");
        Check(!(orphan with { Linked = true }).CanUnpin, "linked");
        Check(!(orphan with { Issue = InstallIssue.Unreadable }).ClientAbsent, "unknown is not absent");
        Check(Verified(ready, orphan, Operation.Uninstall) && !Verified(ready, ready, Operation.Uninstall), "post uninstall");
        Check(Verified(orphan, unpinned, Operation.Unpin) && Verified(unpinned, orphan, Operation.Repin), "pin readback");
        var backed = new Snapshot { Backup = command, BackupPresent = true };
        Check(Verified(leftover, backed, Operation.Clean) && Verified(backed, leftover, Operation.Restore), "startup round trip");
        Check(!Verified(leftover, backed with { Backup = "altered" }, Operation.Clean), "startup mismatch");
        var conflict = leftover with { Backup = command, BackupPresent = true, Icon = PinState.Absent };
        Check(conflict.CanDiscard && !conflict.CanClean && !conflict.CanRestore, "conflict has a way out");
        Check(!leftover.CanDiscard && !backed.CanDiscard && !unpinned.CanDiscard, "keep usable backups");
        Check(!(conflict with { Elevated = true }).CanDiscard, "no elevated discard");
        Check(Verified(conflict, leftover with { Icon = PinState.Absent }, Operation.Discard) && !Verified(conflict, conflict, Operation.Discard), "discard readback");
        Check((leftover with { Icon = PinState.Absent }).CanClean, "cleanup available after discard");
        Check((orphan with { Icon = PinState.Conflict }).CanDiscard, "pin conflict has a way out");
        Check(OtherSyncAccount("OneDrive!S-1-5-21-2002!Personal", sid) == "S-1-5-21-2002", "other account");
        Check(OtherSyncAccount("OneDrive!" + sid + "!Personal", sid) == null && OtherSyncAccount("Dropbox!S-1-5-21-2002!Personal", sid) == null, "not another account");
        foreach (bool ro in new[] { false, true })
        {
            var blocked = new DriveAudit(ro).Advice(ready with { Incomplete = true, FolderIssue = SurveyIssue.Limit }).ToArray();
            Check(blocked.Any(x => x.Contains("→")), "blocked state explains the alternative");
            Check(new DriveAudit(ro).Advice(ready with { OtherAccounts = 2 }).Any(x => x.Contains("·  2")), "other accounts warning");
        }

        const string secret = "SyntheticSecret";
        var sample = ready with { Setup = new Target(secret, true), Redirected = "Documents, " + secret,
            Startup = secret, Backup = secret, RootFingerprint = secret, PinFingerprint = secret };
        var start = new DriveAudit.Reading(DateTimeOffset.UnixEpoch, sample);
        var end = new DriveAudit.Reading(DateTimeOffset.UnixEpoch.AddMinutes(1), orphan);
        foreach (bool ro in new[] { false, true })
        {
            var audit = new DriveAudit(ro);
            var report = audit.Report(start, end, [new(Operation.Uninstall, Outcome.Done, 0)], true);
            Check(!report.Contains(secret, StringComparison.Ordinal), "redaction");
            Check(report.Contains("First check") && report.Contains("Prima verificare") && report.Contains("DEMO"), "bilingual");
            Check(report.Contains("Latest check") && report.Contains("Ultima verificare") && report.Contains("Exit code 0"), "before and after");
            Check(report.StartsWith(ro ? "Luma  /  Verificare" : "Luma  /  OneDrive", StringComparison.Ordinal), "preferred language");
            Check(!audit.Report(start, null, [], false).Contains("Latest check"), "no invented rescan");
        }
        return count;
    }
}
