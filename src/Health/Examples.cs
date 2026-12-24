using System;
using System.Linq;

namespace Luma;

public static partial class StabilityPage
{
    private static Data Example(int days)
    {
        var at = new DateTimeOffset(2026, 11, 28, 18, 30, 0, TimeSpan.FromHours(2));
        var from = at.AddDays(-days);
        var system = new[]
        {
            Match(Channel.System, "Microsoft-Windows-Kernel-Power", 41, 1, at.AddHours(-29), from, at),
            Match(Channel.System, "EventLog", 6008, 2, at.AddHours(-29).AddSeconds(8), from, at),
            Match(Channel.System, "Microsoft-Windows-WHEA-Logger", 17, 3, at.AddHours(-8), from, at),
            Match(Channel.System, "disk", 153, 3, at.AddHours(-82), from, at),
            Match(Channel.System, "disk", 153, 3, at.AddHours(-83), from, at),
            Match(Channel.System, "Microsoft-Windows-WER-SystemErrorReporting", 1001, 2, at.AddDays(-16), from, at)
        };
        var apps = new[]
        {
            Match(Channel.Application, "Application Error", 1000, 2, at.AddHours(-2), from, at),
            Match(Channel.Application, "Application Error", 1000, 2, at.AddHours(-14), from, at),
            Match(Channel.Application, "Application Hang", 1002, 2, at.AddHours(-141), from, at),
            Match(Channel.Application, "Application Hang", 1002, 2, at.AddHours(-83), from, at),
            Match(Channel.Application, ".NET Runtime", 1026, 2, at.AddDays(-15), from, at)
        };
        return new(at, days,
            new(Condition.Complete, system.OfType<Mark>().ToArray(), at.AddDays(-40)),
            new(Condition.Complete, apps.OfType<Mark>().ToArray(), at.AddDays(-21)),
            new(84L << 30, 480L << 30), new(Condition.Complete, Healthy: 1, Unknown: 1),
            Signal.None, Signal.Present, true);
    }

    /// <summary>Pure fixture checks, with no logging, probes, file access or registry calls.</summary>
    public static int SelfTest()
    {
        int checks = 0;
        void Assert(bool pass, string label)
        {
            if (!pass) throw new InvalidOperationException("Stability test failed: " + label);
            checks++;
        }

        Data d = Example(7);
        Assert(d.Count == 9 && d.SystemLog.Items.Length == 5 && d.Apps.Items.Length == 4, "sample count");
        Assert(d.SystemLog.Items.Count(x => x.Group == Group.Shutdown) == 2, "related records");
        Assert(Example(1).Count == 3 && Example(30).Count == 11, "range");
        Mark? Find(string? name, int id, int level = 2, Channel ch = Channel.System, DateTimeOffset? when = null) =>
            Match(ch, name, id, level, when ?? d.At, d.From, d.At);
        Assert(Find("Microsoft-Windows-Kernel-Power", 41)?.Group == Group.Shutdown, "power");
        Assert(Find("Windows Error Reporting", 1001, ch:Channel.Application) == null, "ordinary app reports");
        Assert(Find("Microsoft-Windows-WER-SystemErrorReporting", 1001)?.Group == Group.Stop, "bugcheck");
        Assert(Find("Application Error", 1000) == null, "wrong channel");
        Assert(Find("Application Hang", 1002, ch:Channel.Application)?.Group == Group.Hang, "hang");
        Assert(Find("DISK", 157)?.Group == Group.Detached, "surprise removal");
        Assert(Find("NTFS", 98, 4) == null && Find("NTFS", 98, 2)?.Group == Group.FileSystem, "info excluded");
        Assert(Find("Disk", 41) == null && Find("Other", 153) == null, "unrelated provider");
        Assert(Find(null, 20) == null && Find("disk", 7, 0) == null, "missing metadata");
        Assert(Find("Service Control Manager", 7031)?.Group == Group.Service, "SCM");
        Assert(Find("Microsoft-Windows-WindowsUpdateClient", 20)?.Group == Group.Updates, "update");
        Assert(Find("stornvme", 129)?.Group == Group.Reset, "controller reset");
        Assert(Find("disk", 7, when: d.At.AddTicks(1)) == null, "future");
        Assert(Find("disk", 7, when: d.From.AddTicks(-1)) == null, "old");
        Assert(Find("disk", 7, when: d.From) != null, "first tick");
        Assert(Find("disk", 7, when: d.At.ToUniversalTime()) != null, "UTC");
        var edge = d with { Apps = new(Condition.Empty, []), SystemLog = new(Condition.Complete,
            [new(Group.Hardware, Source.Whea, 17, 3, d.From), new(Group.Shutdown, Source.KernelPower, 41, 1, d.At)]) };
        Assert(Timeline(edge)[0].Total == 1 && Timeline(edge)[^1].Total == 1, "edge bins");
        foreach (int days in new[] { 1, 7, 30 })
        {
            var sample = Example(days);
            var bins = Timeline(sample);
            Assert(bins.Length == (days == 1 ? 24 : days), "bin count");
            Assert(bins.Sum(b => b.Total) == sample.Count, "bin conservation");
            Assert(bins[0].Start == sample.From && bins[^1].End == sample.At, "time bounds");
            Assert(RecentEvents(days).Contains("timediff(@SystemTime)"), "query");
        }
        Assert(RecentEvents(30).Contains("2592180000"), "millisecond overflow");
        Assert(QueueSignal(2, 0, 0) == Signal.None, "missing marker");
        Assert(QueueSignal(0, 7, 4) == Signal.None, "empty marker");
        Assert(QueueSignal(0, 7, 24) == Signal.Present, "rename marker");
        Assert(QueueSignal(5, 0, 0) == Signal.Unknown && QueueSignal(0, 1, 4) == Signal.Unknown, "failed marker");
        Assert(Merge(Signal.None, Signal.Unknown) == Signal.Unknown &&
            Merge(Signal.Present, Signal.Unknown) == Signal.Present, "partial restart flags");
        var mixed = DecodeIndicators("U1\r\nBEGIN\r\nD0\r\nD1\r\nD2\r\nD5\r\nD333\r\nEND", Condition.Complete);
        Assert(mixed.Disks == new Disks(Condition.Complete,1,1,1,2) && mixed.Update == Signal.Present, "disk values");
        Assert(DecodeIndicators("U0\nBEGIN\nEND", Condition.Complete).Disks.State == Condition.Empty, "no disks");
        Assert(DecodeIndicators("U?\nDENIED", Condition.Complete).Disks.State == Condition.Denied, "denied");
        Assert(DecodeIndicators("U0\nBEGIN\nD0", Condition.Complete).Disks.State == Condition.Unavailable, "partial");
        Assert(DecodeIndicators("U1\nBEGIN\nD0\nEND", Condition.TimedOut).Disks.State == Condition.TimedOut, "timeout");
        Assert(DecodeIndicators("U?\nBEGIN\nsecret\nEND", Condition.Complete).Disks.State == Condition.Unavailable, "unexpected data");
        Assert(!(d with { SystemLog = new(Condition.Denied, []), Apps = new(Condition.Empty, []) }).HasCoverage, "unavailable");
        Assert(new Feed(Condition.Complete, []).HasCoverage, "zero matches");
        foreach (bool ro in new[] { false, true })
        {
            string text = Redacted(d,ro);
            Assert(text == Redacted(d with { Space = new(123456789, 987654321) },ro), "redacted size");
            Assert(!text.Contains("2026") && !text.Contains("Kernel-Power") && !text.Contains("1000")
                    && !text.Contains('\\') && !text.Contains("18:30"), "redacted metadata");
            Assert(text.Contains(Label(Group.Crash,ro)), "localized summary");
            foreach (var group in Enum.GetValues<Group>())
                Assert(Label(group,ro).Length > 3 && Advice(group,ro).Length > 20, "issue text");
            foreach (var source in Enum.GetValues<Source>())
                Assert(!string.IsNullOrWhiteSpace(ProviderLabel(source)), "provider");
        }
        return checks;
    }
}
