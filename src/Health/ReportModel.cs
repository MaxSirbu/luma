using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Luma;

/// <summary>Read-only, on-demand review of selected Windows event metadata and local health indicators.</summary>
public static partial class StabilityPage
{
    private enum Channel { System, Application }
    private enum Condition { Complete, Empty, Denied, Unavailable, TimedOut, Limited, Incomplete }
    private enum Signal { None, Present, Unknown }
    private enum Group
    {
        FileSystem, Transfer, Reset, Detached, Hardware, Stop, Shutdown,
        Service, Updates, Crash, Hang, Runtime
    }
    private enum Source
    {
        Ntfs, Disk, StorAhci, StorNvme, StorPort, StorVsc, Intel, IntelAc, IntelVd, IntelAvc,
        Whea, KernelPower, EventLog, SystemError, ServiceControl, UpdateClient, AppError, AppHang, DotNet
    }

    // Never carry a variable provider name, username, path or event payload into a report.
    private readonly record struct Mark(Group Group, Source Source, int Id, int Level, DateTimeOffset At);
    private sealed record Feed(Condition State, Mark[] Items, DateTimeOffset? Oldest = null)
    {
        internal bool HasCoverage => State == Condition.Complete || Items.Length > 0;
    }
    private sealed record Capacity(long Available, long Total)
    {
        internal double Percent => 100d * Available / Total;
    }
    private sealed record Disks(Condition State, int Healthy = 0, int Warning = 0, int Unhealthy = 0, int Unknown = 0)
    {
        internal int Total => Healthy + Warning + Unhealthy + Unknown;
    }
    private sealed record Data(DateTimeOffset At, int Days, Feed SystemLog, Feed Apps,
        Capacity? Space, Disks Devices, Signal Update, Signal FileQueue, bool Sample = false)
    {
        internal DateTimeOffset From => At.AddDays(-Days);
        internal bool HasCoverage => SystemLog.HasCoverage || Apps.HasCoverage;
        internal int Count => SystemLog.Items.Length + Apps.Items.Length;
        internal bool StorageRisk => Devices.Warning + Devices.Unhealthy > 0 ||
            SystemLog.Items.Any(e => e.Group == Group.FileSystem || e.Source == Source.Disk && e.Id == 7);
        internal Signal Restart => Merge(Update, FileQueue);
    }
    private readonly record struct Bin(DateTimeOffset Start, DateTimeOffset End, int System, int Apps)
    {
        internal int Total => System + Apps;
    }
    private static Signal Merge(Signal first, Signal second) =>
        first == Signal.Present || second == Signal.Present ? Signal.Present :
        first == Signal.None && second == Signal.None ? Signal.None : Signal.Unknown;

    private static Source? Provider(string? value) => value?.ToUpperInvariant() switch
    {
        "MICROSOFT-WINDOWS-KERNEL-POWER" => Source.KernelPower,
        "EVENTLOG" => Source.EventLog,
        "MICROSOFT-WINDOWS-WER-SYSTEMERRORREPORTING" => Source.SystemError,
        "MICROSOFT-WINDOWS-WHEA-LOGGER" => Source.Whea,
        "DISK" => Source.Disk,
        "NTFS" or "MICROSOFT-WINDOWS-NTFS" => Source.Ntfs,
        "STORAHCI" => Source.StorAhci,
        "STORNVME" => Source.StorNvme,
        "STORPORT" or "MICROSOFT-WINDOWS-STORPORT" => Source.StorPort,
        "STORVSC" => Source.StorVsc,
        "IASTORA" => Source.Intel,
        "IASTORAC" => Source.IntelAc,
        "IASTORVD" => Source.IntelVd,
        "IASTORAVC" => Source.IntelAvc,
        "SERVICE CONTROL MANAGER" => Source.ServiceControl,
        "MICROSOFT-WINDOWS-WINDOWSUPDATECLIENT" => Source.UpdateClient,
        "APPLICATION ERROR" => Source.AppError,
        "APPLICATION HANG" => Source.AppHang,
        ".NET RUNTIME" => Source.DotNet,
        _ => null
    };

    private static string ProviderLabel(Source source) => source switch
    {
        Source.KernelPower => "Kernel-Power", Source.EventLog => "EventLog",
        Source.SystemError => "WER-SystemErrorReporting", Source.Whea => "WHEA-Logger",
        Source.Disk => "disk", Source.Ntfs => "NTFS", Source.StorAhci => "storahci",
        Source.StorNvme => "stornvme", Source.StorPort => "StorPort", Source.StorVsc => "storvsc",
        Source.Intel => "iaStorA", Source.IntelAc => "iaStorAC", Source.IntelVd => "iaStorVD",
        Source.IntelAvc => "iaStorAVC", Source.ServiceControl => "Service Control Manager",
        Source.UpdateClient => "WindowsUpdateClient", Source.AppError => "Application Error",
        Source.AppHang => "Application Hang", Source.DotNet => ".NET Runtime",
        _ => throw new ArgumentOutOfRangeException(nameof(source))
    };

    private static Mark? Match(Channel channel, string? provider, int id, int level, DateTimeOffset at,
        DateTimeOffset from, DateTimeOffset until)
    {
        if (level is < 1 or > 3 || at < from || at > until || id is < 1 or > 65535 ||
            Provider(provider) is not Source source) return null;

        Group? group = (channel, source, id) switch
        {
            (Channel.System, Source.KernelPower, 41) or (Channel.System, Source.EventLog, 6008) => Group.Shutdown,
            (Channel.System, Source.SystemError, 1001) => Group.Stop,
            (Channel.System, Source.Whea, _) => Group.Hardware,
            (Channel.System, Source.Disk, 7 or 51 or 153) => Group.Transfer,
            (Channel.System, Source.Disk, 157) => Group.Detached,
            (Channel.System, Source.Ntfs, 55 or 98) => Group.FileSystem,
            (Channel.System, Source.StorAhci or Source.StorNvme or Source.StorPort or Source.StorVsc
                or Source.Intel or Source.IntelAc or Source.IntelVd or Source.IntelAvc, 129) => Group.Reset,
            (Channel.System, Source.ServiceControl, 7031 or 7034) => Group.Service,
            (Channel.System, Source.UpdateClient, 20) => Group.Updates,
            (Channel.Application, Source.AppError, 1000) => Group.Crash,
            (Channel.Application, Source.AppHang, 1002) => Group.Hang,
            (Channel.Application, Source.DotNet, 1026) => Group.Runtime,
            _ => null
        };
        return group is Group kind ? new Mark(kind, source, id, level, at) : null;
    }

    private static IEnumerable<Mark> Events(Data report) => report.SystemLog.Items.Concat(report.Apps.Items);

    private static Bin[] Timeline(Data report)
    {
        int count = report.Days == 1 ? 24 : report.Days;
        var size = TimeSpan.FromHours(report.Days == 1 ? 1 : 24);
        var from = report.From;
        var system = new int[count];
        var apps = new int[count];
        void Tally(Feed stream, int[] totals)
        {
            foreach (Mark hit in stream.Items)
            {
                if (hit.At < from || hit.At > report.At) continue;
                int index = (int)((hit.At - from).Ticks / size.Ticks);
                totals[Math.Min(count - 1, index)]++;
            }
        }
        Tally(report.SystemLog, system);
        Tally(report.Apps, apps);
        return Enumerable.Range(0, count).Select(i =>
            new Bin(from + i * size, from + (i + 1) * size, system[i], apps[i])).ToArray();
    }

    private static string RangeName(int days, bool ro) => days switch
    {
        1 => "24 h", 7 => ro ? "7 zile" : "7 days", 30 => ro ? "30 de zile" : "30 days",
        _ => throw new ArgumentOutOfRangeException(nameof(days))
    };
    private static string ReadName(Condition state, bool ro) => state switch
    {
        Condition.Complete => ro ? "Citit" : "Read",
        Condition.Empty => ro ? "Fără date" : "No data",
        Condition.Denied => ro ? "Acces refuzat" : "Access denied",
        Condition.TimedOut => ro ? "Timp expirat" : "Timed out",
        Condition.Limited => ro ? "Limită atinsă" : "Limit reached",
        Condition.Incomplete => ro ? "Citire parțială" : "Partial read",
        _ => ro ? "Indisponibil" : "Unavailable"
    };
    private static string FlagName(Signal flag, bool ro) => flag switch
    {
        Signal.None => ro ? "Niciun semnal" : "No flag",
        Signal.Present => ro ? "Semnal prezent" : "Flag present",
        _ => ro ? "Necunoscut" : "Unknown"
    };
    private static string Label(Group kind, bool ro) => (kind, ro) switch
    {
        (Group.Shutdown, _) => ro ? "Oprire neașteptată" : "Unexpected shutdown",
        (Group.Stop, _) => ro ? "Eroare de oprire Windows" : "Windows stop error",
        (Group.Hardware, _) => ro ? "Raport hardware WHEA" : "WHEA hardware report",
        (Group.Transfer, _) => ro ? "Acces la disc" : "Disk I/O",
        (Group.Detached, _) => ro ? "Disc deconectat brusc" : "Unexpected disk removal",
        (Group.Reset, _) => ro ? "Resetarea controlerului de stocare" : "Storage controller reset",
        (Group.FileSystem, _) => ro ? "Avertizare NTFS" : "NTFS volume alert",
        (Group.Service, _) => ro ? "Serviciu oprit neașteptat" : "Unexpected service exit",
        (Group.Updates, _) => ro ? "Instalare nereușită a unei actualizări" : "Update installation failure",
        (Group.Crash, _) => ro ? "Închidere neașteptată a unei aplicații" : "Application crash",
        (Group.Hang, _) => ro ? "Aplicație fără răspuns" : "Application hang",
        (Group.Runtime, _) => ro ? "Eroare de execuție .NET" : ".NET runtime error",
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    // Export is assembled solely from constant labels, aggregate counts and flags.
    // Never stringify the full report, even in demo mode.
    private static string Redacted(Data data, bool ro)
    {
        string L(string en, string romanian) => ro ? romanian : en;
        var text = new StringBuilder();
        text.AppendLine(L("Luma  /  Stability summary", "Luma  /  Rezumat de stabilitate"));
        if (data.Sample) text.AppendLine(L("Simulated data", "Date simulate"));
        text.AppendLine(L("Review window    ", "Interval analizat    ") + RangeName(data.Days, ro));
        text.AppendLine(L("Counts reflect selected records. A single incident can produce several records.",
            "Numerele reprezintă înregistrări selectate. Un incident poate genera mai multe înregistrări."));
        text.AppendLine();
        void ChannelSummary(string name, Feed stream)
        {
            text.Append(name + "    " + ReadName(stream.State, ro));
            if (stream.HasCoverage)
            {
                text.Append("    " + stream.Items.Length.ToString(CultureInfo.InvariantCulture));
                if (stream.Oldest == null || stream.Oldest > data.From)
                    text.Append(L("    History may be shorter", "    Istoricul poate fi mai scurt"));
            }
            text.AppendLine();
        }
        ChannelSummary("System", data.SystemLog);
        ChannelSummary("Application", data.Apps);
        foreach (var row in Events(data).GroupBy(e => e.Group).OrderBy(g => g.Key))
            text.AppendLine(Label(row.Key, ro) + "    " + row.Count().ToString(CultureInfo.InvariantCulture));
        text.AppendLine();
        text.AppendLine("Windows Update    " + FlagName(data.Update, ro));
        text.AppendLine(L("Queued file operations    ", "Operațiuni în așteptare    ") + FlagName(data.FileQueue, ro));
        text.AppendLine(L("Storage provider    ", "Furnizor de stocare    ") + ReadName(data.Devices.State, ro));
        if (data.Devices.State == Condition.Complete)
        {
            var d = data.Devices;
            text.AppendLine(L("Healthy", "În stare bună") + "    " + d.Healthy.ToString(CultureInfo.InvariantCulture));
            text.AppendLine(L("Warning", "Avertizare") + "    " + d.Warning.ToString(CultureInfo.InvariantCulture));
            text.AppendLine(L("Unhealthy", "Stare deficitară") + "    " + d.Unhealthy.ToString(CultureInfo.InvariantCulture));
            text.AppendLine(L("Unknown", "Necunoscut") + "    " + d.Unknown.ToString(CultureInfo.InvariantCulture));
        }
        text.AppendLine();
        text.AppendLine(L("These checks cover a selection of Windows signals. Consult local logs for details.",
            "Verificările acoperă o selecție de semnale Windows. Consultă jurnalele locale pentru detalii."));
        return text.ToString();
    }
}
