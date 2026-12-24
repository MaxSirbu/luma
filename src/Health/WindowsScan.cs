using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace Luma;

public static partial class StabilityPage
{
    private const int EventLimit = 20000;
    private static readonly TimeSpan LogBudget = TimeSpan.FromSeconds(12);

    private static async Task<Data> Inspect(int days, CancellationToken cancel)
    {
        // Only reached by an explicit click from the live page.
        if (days is not (1 or 7 or 30)) throw new ArgumentOutOfRangeException(nameof(days));
        cancel.ThrowIfCancellationRequested();
        var at = DateTimeOffset.Now;
        var system = Task.Run(() => ReadChannel(Channel.System, at, days, cancel), cancel);
        var apps = Task.Run(() => ReadChannel(Channel.Application, at, days, cancel), cancel);
        var devices = Task.Run(() => ReadIndicators(cancel), cancel);
        var remaining = Task.Run(() => (ReadSystemVolume(), ReadFileQueue()), cancel);

        await Task.WhenAll(system, apps, devices, remaining).ConfigureAwait(false);
        cancel.ThrowIfCancellationRequested();
        var (disks, update) = await devices.ConfigureAwait(false);
        var (capacity, pendingFiles) = await remaining.ConfigureAwait(false);
        return new Data(at, days, await system.ConfigureAwait(false), await apps.ConfigureAwait(false),
            capacity, disks, update, pendingFiles);
    }

    private static string RecentEvents(int days)
    {
        if (days is not (1 or 7 or 30)) throw new ArgumentOutOfRangeException(nameof(days));
        // Widen the native time filter slightly for work-queue delays. The exact, common
        // snapshot boundaries are applied to each record in Match.
        long milliseconds = (long)TimeSpan.FromDays(days).TotalMilliseconds + 180000L;
        return "*[System[(Level=1 or Level=2 or Level=3) and TimeCreated[timediff(@SystemTime) <= " +
            milliseconds.ToString(CultureInfo.InvariantCulture) + "]]]";
    }

    private static Feed ReadChannel(Channel channel, DateTimeOffset at, int days, CancellationToken cancel)
    {
        string name = channel == Channel.System ? "System" : "Application";
        var items = new List<Mark>();
        DateTimeOffset? oldest = null;
        var elapsed = Stopwatch.StartNew();
        Feed Result(Condition state) => new(state, items.ToArray(), oldest);
        static DateTimeOffset? GetTime(DateTime? value) =>
            value.HasValue ? new DateTimeOffset(value.Value) : null;

        try
        {
            cancel.ThrowIfCancellationRequested();
            // Distinguish an empty channel or truncated retention from a successful query with no matches.
            using (var firstReader = new EventLogReader(new EventLogQuery(name, PathType.LogName)
                { ReverseDirection = false, TolerateQueryErrors = false }) { BatchSize = 1 })
            {
                using var oldestRecord = firstReader.ReadEvent(TimeSpan.FromSeconds(3));
                if (oldestRecord == null)
                    return Result(elapsed.Elapsed.TotalSeconds >= 3 ? Condition.TimedOut : Condition.Empty);
                oldest = GetTime(oldestRecord.TimeCreated);
            }

            var query = new EventLogQuery(name, PathType.LogName, RecentEvents(days))
                { ReverseDirection = true, TolerateQueryErrors = false };
            using var reader = new EventLogReader(query) { BatchSize = 96 };
            var from = at.AddDays(-days);
            bool incomplete = false;
            for (int seen = 0; ; seen++)
            {
                cancel.ThrowIfCancellationRequested();
                if (elapsed.Elapsed >= LogBudget) return Result(Condition.TimedOut);
                var before = elapsed.Elapsed;
                using var record = reader.ReadEvent(TimeSpan.FromSeconds(3));
                if (record == null)
                {
                    if (elapsed.Elapsed - before >= TimeSpan.FromSeconds(3)) return Result(Condition.TimedOut);
                    return Result(incomplete ? Condition.Incomplete : Condition.Complete);
                }
                if (seen == EventLimit) return Result(Condition.Limited);
                try
                {
                    if (GetTime(record.TimeCreated) is not DateTimeOffset when ||
                        record.ProviderName is not string provider || record.Level is not byte level)
                    { incomplete = true; continue; }
                    if (Match(channel, provider, record.Id, level, when, from, at) is Mark mark)
                        items.Add(mark);
                }
                catch (EventLogException) { incomplete = true; }
                catch (ArgumentException) { incomplete = true; }
            }
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { throw; }
        catch (UnauthorizedAccessException) { return Result(Condition.Denied); }
        catch (System.Security.SecurityException) { return Result(Condition.Denied); }
        catch (TimeoutException) { return Result(Condition.TimedOut); }
        catch { return Result(items.Count == 0 ? Condition.Unavailable : Condition.Incomplete); }
    }

    private static Capacity? ReadSystemVolume()
    {
        try
        {
            var drive = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory)!);
            long total = drive.TotalSize;
            long free = drive.AvailableFreeSpace;
            return total > 0 && free >= 0 && free <= total ? new(free, total) : null;
        }
        catch { return null; }
    }

    [DllImport("advapi32.dll", EntryPoint = "RegQueryValueExW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int QueryValueSize(SafeRegistryHandle key, string name, IntPtr reserved, out uint type,
        IntPtr data, ref uint length);

    private static Signal ReadFileQueue()
    {
        // Ask for type and size only. Pending rename operations can contain private file paths.
        try
        {
            using var hive = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var key = hive.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager", writable: false);
            if (key == null) return Signal.Unknown;
            uint length = 0;
            int result = QueryValueSize(key.Handle, "PendingFileRenameOperations", IntPtr.Zero, out uint type,
                IntPtr.Zero, ref length);
            return QueueSignal(result, type, length);
        }
        catch { return Signal.Unknown; }
    }

    private static Signal QueueSignal(int result, uint type, uint bytes) => result switch
    {
        2 => Signal.None, // ERROR_FILE_NOT_FOUND
        0 when type == 7 && bytes % 2 == 0 => bytes > 4 ? Signal.Present : Signal.None,
        _ => Signal.Unknown
    };

    // A fixed, non-interactive local query. Output contains only WUA status, numeric disk
    // health classes and framing markers. No supplied input, remote hosts or device identifiers.
    private const string IndicatorQuery = """
        $ErrorActionPreference = 'Stop'
        $ProgressPreference = 'SilentlyContinue'
        $WarningPreference = 'SilentlyContinue'
        try {
            $update = New-Object -ComObject Microsoft.Update.SystemInfo
            $flag = $update.RebootRequired
            if ($flag -is [bool]) {
                if ($flag) { 'U1' } else { 'U0' }
            } else { 'U?' }
        } catch { 'U?' }
        try {
            $disks = @(Get-CimInstance -Namespace root/Microsoft/Windows/Storage -ClassName MSFT_PhysicalDisk -Property HealthStatus -OperationTimeoutSec 8)
            'BEGIN'
            foreach ($drive in $disks) {
                if ($null -eq $drive.HealthStatus) { 'D5' } else { 'D' + [string][int]$drive.HealthStatus }
            }
            'END'
        } catch {
            if ($_.CategoryInfo.Category -eq 'PermissionDenied' -or $_.Exception.HResult -eq -2147024891) { 'DENIED' }
            else { 'ERROR' }
        }
        """;

    private static (Disks Disks, Signal Update) DecodeIndicators(string output, Condition failure)
    {
        var parts = output.Split(['\n', '\r'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        Signal update = parts.FirstOrDefault() switch
        {
            "U0" => Signal.None, "U1" => Signal.Present, _ => Signal.Unknown
        };
        if (failure != Condition.Complete) return (new Disks(failure), update);
        if (parts.Length == 2 && parts[1] == "DENIED") return (new Disks(Condition.Denied), update);
        if (parts.Length < 3 || parts[0] is not ("U1" or "U0" or "U?") ||
            parts[1] != "BEGIN" || parts[^1] != "END") return (new Disks(Condition.Unavailable), update);
        if (parts.Length == 3) return (new Disks(Condition.Empty), update);
        int healthy = 0, warning = 0, unhealthy = 0, unknown = 0;
        foreach (string part in parts.AsSpan(2, parts.Length - 3))
        {
            if (part[0] != 'D' || !ushort.TryParse(part.AsSpan(1), NumberStyles.None,
                CultureInfo.InvariantCulture, out ushort code))
                return (new Disks(Condition.Unavailable), update);
            switch (code)
            {
                case 0: healthy++; break;
                case 1: warning++; break;
                case 2: unhealthy++; break;
                default: unknown++; break;
            }
        }
        return (new Disks(Condition.Complete, healthy, warning, unhealthy, unknown), update);
    }

    private static async Task<(Disks Disks, Signal Update)> ReadIndicators(CancellationToken cancel)
    {
        try
        {
            string folder = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0");
            var info = new ProcessStartInfo(Path.Combine(folder, "powershell.exe"))
            {
                CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true,
                RedirectStandardError = true, WorkingDirectory = Environment.SystemDirectory
            };
            info.Environment["PSModulePath"] = Path.Combine(folder, "Modules");
            foreach (string arg in new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-Command", IndicatorQuery })
                info.ArgumentList.Add(arg);
            cancel.ThrowIfCancellationRequested();
            using var child = Process.Start(info) ?? throw new IOException();
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            deadline.CancelAfter(TimeSpan.FromSeconds(14));
            var response = child.StandardOutput.ReadToEndAsync();
            var drain = child.StandardError.ReadToEndAsync();
            try
            {
                await child.WaitForExitAsync(deadline.Token).ConfigureAwait(false);
                await Task.WhenAll(response, drain).WaitAsync(deadline.Token).ConfigureAwait(false);
                return DecodeIndicators(await response.ConfigureAwait(false),
                    child.ExitCode == 0 ? Condition.Complete : Condition.Unavailable);
            }
            catch (OperationCanceledException)
            {
                if (cancel.IsCancellationRequested) throw;
                return DecodeIndicators(response.IsCompletedSuccessfully ? response.Result : "", Condition.TimedOut);
            }
            finally
            {
                // Only our own read-only helper is stopped. Never target a process by name.
                try { if (!child.HasExited) child.Kill(); } catch { }
            }
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { throw; }
        catch (UnauthorizedAccessException) { return (new Disks(Condition.Denied), Signal.Unknown); }
        catch { return (new Disks(Condition.Unavailable), Signal.Unknown); }
    }
}
