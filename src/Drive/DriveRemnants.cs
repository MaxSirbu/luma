using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Microsoft.Win32;

namespace Luma;

internal static partial class DriveService
{
    private const string PersonalId = "{018D5C66-4533-4307-9B53-224DE2ED1FE6}";
    private const string Namespaces = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Desktop\NameSpace";
    private const string PersonalClass = @"Software\Classes\CLSID\" + PersonalId;
    private const string IsPinned = "System.IsPinnedToNameSpaceTree";
    private const string SavedPin = "PersonalExplorerPin";

    internal enum PinState { Unknown, Absent, Unsupported, Pinned, Unpinned, HiddenByLuma, Conflict }
    internal sealed record PinCheck(PinState Status, string? Fingerprint = null);

    private static object? Raw(RegistryKey? key, string name) =>
        key?.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);

    internal static PinCheck ClassifyPin(bool exists, object? label, object? caption,
        object? flag, object? backup, string target)
    {
        if (!exists) return new(backup == null ? PinState.Absent : PinState.Conflict);
        static bool Personal(object? name) => name is "OneDrive" or "OneDrive - Personal";
        if (!Personal(label) || !Personal(caption) || flag is not (0 or 1))
            return new(backup == null ? PinState.Unsupported : PinState.Conflict);
        // The backup records the only original value we change (DWORD 1) and
        // binds it to this registration. No path or account names are saved.
        string fingerprint = "1:" + Fingerprint(["A" + label, "B" + caption, "C" + target]);
        if (backup != null)
            return backup is string value && value == fingerprint && flag is 0
                ? new(PinState.HiddenByLuma, fingerprint) : new(PinState.Conflict);
        return flag is 1 ? new(PinState.Pinned, fingerprint) : new(PinState.Unpinned, fingerprint);
    }

    private static PinCheck ReadPin(RegistryKey? cls, RegistryKey? backup)
    {
        using var link = Registry.CurrentUser.OpenSubKey(Namespaces + "\\" + PersonalId);
        using var bag = cls?.OpenSubKey(@"Instance\InitPropertyBag");
        var flag = Raw(cls, IsPinned);
        if (flag is int && cls!.GetValueKind(IsPinned) != RegistryValueKind.DWord) flag = null;
        var saved = Raw(backup, SavedPin);
        if (saved != null && backup!.GetValueKind(SavedPin) != RegistryValueKind.String) saved = false;
        return ClassifyPin(link != null || cls != null, Raw(link, ""), Raw(cls, ""), flag,
            saved, Raw(bag, "TargetFolderPath") as string ?? "");
    }

    // Only the existing named DWORD in the current user's personal class is
    // touched. Never create a class override, edit HKCR, or delete a class.
    private static bool ChangePin(Snapshot current, bool restore)
    {
        using var cls = Registry.CurrentUser.OpenSubKey(PersonalClass, true);
        if (cls == null) return false;
        using var backup = Registry.CurrentUser.CreateSubKey(Saved);
        var pin = ReadPin(cls, backup);
        if (pin.Status != current.Icon || pin.Fingerprint == null || pin.Fingerprint != current.PinFingerprint ||
            pin.Status != (restore ? PinState.HiddenByLuma : PinState.Pinned)) return false;
        if (!restore)
        {
            if (backup.GetValueNames().Contains(SavedPin, CI)) return false;
            backup.SetValue(SavedPin, pin.Fingerprint, RegistryValueKind.String);
            backup.Flush();
        }
        var immediatelyBefore = ReadPin(cls, null);
        if (!Equals(Raw(backup, SavedPin), pin.Fingerprint) ||
            !Equals(Raw(cls, IsPinned), restore ? 0 : 1) ||
            immediatelyBefore.Fingerprint != pin.Fingerprint ||
            immediatelyBefore.Status != (restore ? PinState.Unpinned : PinState.Pinned))
        {
            if (!restore && Equals(Raw(backup, SavedPin), pin.Fingerprint)) backup.DeleteValue(SavedPin, false);
            return false;
        }
        cls.SetValue(IsPinned, restore ? 1 : 0, RegistryValueKind.DWord);
        cls.Flush();
        if (!restore) return ReadPin(cls, backup).Status == PinState.HiddenByLuma;
        if (ReadPin(cls, null).Fingerprint != pin.Fingerprint || !Equals(Raw(backup, SavedPin), pin.Fingerprint))
            return false;
        backup.DeleteValue(SavedPin, true);
        return ReadPin(cls, backup).Status == PinState.Pinned;
    }

    // Diagnostic counts only. A name match never authorizes a task or link edit.
    private static Snapshot TaskCounts(Snapshot state)
    {
        try
        {
            var type = Type.GetTypeFromProgID("Schedule.Service");
            if (type == null) return state;
            dynamic service = Activator.CreateInstance(type)!;
            service.Connect();
            dynamic jobs = service.GetFolder(@"\").GetTasks(1);
            int count = 0, updates = 0, reports = 0;
            foreach (dynamic job in jobs)
            {
                string name = job.Name;
                if (!name.StartsWith("OneDrive ", StringComparison.OrdinalIgnoreCase)) continue;
                count++;
                if (name.StartsWith("OneDrive Standalone Update Task", StringComparison.OrdinalIgnoreCase)) updates++;
                if (name.StartsWith("OneDrive Reporting Task", StringComparison.OrdinalIgnoreCase)) reports++;
            }
            return state with { Tasks = count, UpdateTasks = updates, ReportingTasks = reports };
        }
        catch { return state; }
    }

    private static Snapshot SurveyRemnants(Snapshot state, RegistryKey? saved)
    {
        state = TaskCounts(state);
        try
        {
            using var ns = Registry.CurrentUser.OpenSubKey(Namespaces);
            int count = 0;
            foreach (var name in ns?.GetSubKeyNames() ?? [])
            {
                using var link = ns!.OpenSubKey(name);
                if (Raw(link, "") is string label && OneDriveFolder(label)) count++;
            }
            using var cls = Registry.CurrentUser.OpenSubKey(PersonalClass);
            var pin = ReadPin(cls, saved);
            state = state with { ExplorerLinks = count, Icon = pin.Status, PinFingerprint = pin.Fingerprint };
        }
        catch { /* Unknown means no Explorer operation is available. */ }
        try
        {
            var local = Locations(false).Single();
            state = state with { Settings = Inspect(Path.Combine(local, "settings"), false) != null,
                Logs = Inspect(Path.Combine(local, "logs"), false) != null };
        }
        catch { /* Read-only diagnostic, independent of the folder safety check. */ }
        try
        {
            var programs = Folder(Environment.SpecialFolder.Programs);
            var links = Path.Combine(Folder(Environment.SpecialFolder.UserProfile), "Links");
            var shortcuts = new[] { Path.Combine(programs, "Microsoft OneDrive.lnk"),
                Path.Combine(programs, "OneDrive.lnk"), Path.Combine(links, "OneDrive.lnk") };
            state = state with { Shortcuts = shortcuts.Count(path => Inspect(path, false) is { Directory:false }) };
        }
        catch { /* Never resolve the targets or open these shortcuts. */ }
        return state;
    }

    private static bool Running(string name)
    {
        var processes = Process.GetProcessesByName(name);
        foreach (var process in processes) process.Dispose();
        return processes.Length > 0;
    }
}
