using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;

namespace Luma;

internal static class DeviceSamples
{
    internal const int Samples = 60;
    internal const int Seconds = 2;
    internal readonly record struct CpuTicks(ulong Idle, ulong Kernel, ulong User);
    internal readonly record struct Ram(ulong Total, ulong Available)
    {
        public ulong? Used => Total > 0 && Available <= Total ? Total - Available : null;
        public double? Load => Used * 100.0 / Total;
    }
    internal readonly record struct Link(string Key, NetworkInterfaceType Kind, long Speed, long Received, long Sent);
    internal readonly record struct Speed(NetworkInterfaceType Kind, long LinkBits, double? Download, double? Upload);
    internal sealed record Traffic(Speed[] Rows, double? Download, double? Upload);
    internal sealed record Frame(double? Cpu, Ram Memory, double? Gpu, Traffic? Network,
        IReadOnlyDictionary<ulong, double> PerGpu, bool GroupLimited);

    internal static double? CpuLoad(CpuTicks? previous, CpuTicks? current)
    {
        if (previous is not { } a || current is not { } b ||
            b.Kernel < a.Kernel || b.User < a.User || b.Idle < a.Idle) return null;
        double total = (double)(b.Kernel - a.Kernel) + (b.User - a.User);
        var idle = b.Idle - a.Idle;
        if (total <= 0 || idle > total) return null;
        // Kernel time already includes idle time.
        return (total - idle) * 100d / total;
    }

    internal static Traffic? Rates(Link[]? previous, Link[]? now, double seconds)
    {
        if (now == null) return null;
        var last = new Dictionary<string, Link>(StringComparer.Ordinal);
        if (previous != null) foreach (var link in previous) last[link.Key] = link;
        var rates = new List<Speed>();
        foreach (var link in now)
        {
            double? download = null, upload = null;
            if (seconds > 0 && seconds < Seconds * 4 && last.TryGetValue(link.Key, out var first) &&
                first.Kind == link.Kind && first.Received >= 0 && first.Sent >= 0 &&
                link.Received >= first.Received && link.Sent >= first.Sent)
            {
                download = (link.Received - first.Received) / seconds;
                upload = (link.Sent - first.Sent) / seconds;
            }
            rates.Add(new(link.Kind, link.Speed, download, upload));
        }
        // Never present a partial aggregate as the total for the machine.
        bool complete = rates.Count > 0 && rates.All(r => r.Download != null && r.Upload != null);
        return new(rates.ToArray(), complete ? rates.Sum(r => r.Download) : null,
            complete ? rates.Sum(r => r.Upload) : null);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Size, Load;
        public ulong Total, Available, PageTotal, PageFree, VirtualTotal, VirtualFree, Extended;
    }

    [DllImport("kernel32.dll")] private static extern bool GlobalMemoryStatusEx(ref MemoryStatus m);
    [DllImport("kernel32.dll")] private static extern bool GetSystemTimes(out ulong idle, out ulong kernel, out ulong user);
    [DllImport("kernel32.dll")] private static extern ushort GetActiveProcessorGroupCount();

    internal sealed class Sampler : IDisposable
    {
        private CpuTicks? previous;
        private Link[]? links;
        private long stamp;
        private readonly GpuCounters gpu = new();
        private readonly bool grouped = GetActiveProcessorGroupCount() > 1;

        public Frame Read()
        {
            var m = new MemoryStatus { Size = (uint)Marshal.SizeOf<MemoryStatus>() };
            var memory = GlobalMemoryStatusEx(ref m) ? new Ram(m.Total, m.Available) : default;
            CpuTicks? current = GetSystemTimes(out var idle, out var kernel, out var user) ? new(idle, kernel, user) : null;
            var now = Stopwatch.GetTimestamp();
            var seconds = stamp == 0 ? 0 : Stopwatch.GetElapsedTime(stamp, now).TotalSeconds;
            var load = seconds < Seconds * 4 ? CpuLoad(previous, current) : null;
            var adapters = ReadLinks();
            var net = Rates(links, adapters, seconds);
            var utilization = gpu.Read();
            var peak = utilization.Count > 0 && seconds < Seconds * 4 ? utilization.Values.Max() : (double?)null;
            previous = current;
            links = adapters;
            stamp = now;
            return new(load, memory, peak, net, utilization, grouped);
        }

        private static Link[]? ReadLinks()
        {
            try
            {
                var result = new List<Link>();
                foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (nic.OperationalStatus != OperationalStatus.Up ||
                        nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                        continue;
                    long speed = 0, rx = -1, tx = -1;
                    try { speed = nic.Speed; } catch { }
                    try
                    {
                        var stats = nic.GetIPStatistics();
                        rx = stats.BytesReceived;
                        tx = stats.BytesSent;
                    }
                    catch { /* Missing readings are shown as a gap. */ }
                    // The transient key only pairs adjacent readings. It never leaves the sampler.
                    result.Add(new(nic.Id, nic.NetworkInterfaceType, speed, rx, tx));
                }
                return result.ToArray();
            }
            catch { return null; }
        }

        public void Dispose() { links = null; gpu.Dispose(); }
    }

    // GPU Engine counters are per process. Aggregate by logical adapter,
    // physical node and engine, then use the busiest engine for that adapter.
    private static readonly Regex Instance = new(
        @"^pid_[0-9]+_luid_0x([a-f0-9]{1,8})_0x([a-f0-9]{1,8})_phys_([0-9]{1,6})_eng_([0-9]{1,6})_engtype_[A-Za-z0-9_ .-]+(?:#[0-9]+)?$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    internal sealed class EngineLoads
    {
        private readonly Dictionary<(ulong Card, uint Node, uint Engine), double> sums = new();

        internal void Include(string name, double value, uint status = 0)
        {
            if (status > 1 || !double.IsFinite(value) || value < 0 || value > 101 || name.Length > 256) return;
            var m = Instance.Match(name);
            if (!m.Success) return;
            ulong card = ((ulong)Convert.ToUInt32(m.Groups[1].Value, 16) << 32) | Convert.ToUInt32(m.Groups[2].Value, 16);
            var key = (card, uint.Parse(m.Groups[3].Value), uint.Parse(m.Groups[4].Value));
            sums[key] = Math.Min(100, value + sums.GetValueOrDefault(key));
        }

        internal Dictionary<ulong, double> Busiest()
        {
            var result = new Dictionary<ulong, double>();
            foreach (var (key, value) in sums)
                result[key.Card] = Math.Max(result.GetValueOrDefault(key.Card), value);
            return result;
        }
    }

    private sealed class PdhQuery : SafeHandleZeroOrMinusOneIsInvalid
    {
        public PdhQuery() : base(true) { }
        protected override bool ReleaseHandle() => PdhCloseQuery(handle) == 0;
    }

    [DllImport("pdh.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint PdhOpenQueryW(string? source, nuint data, out PdhQuery query);
    [DllImport("pdh.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint PdhCloseQuery(IntPtr query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint PdhAddEnglishCounterW(PdhQuery query, string path, nuint data, out IntPtr counter);
    [DllImport("pdh.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint PdhCollectQueryData(PdhQuery query);
    [DllImport("pdh.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint PdhGetFormattedCounterArrayW(IntPtr counter, uint format,
        ref uint bytes, out uint count, IntPtr values);

    [StructLayout(LayoutKind.Sequential)]
    internal struct CounterItem { public IntPtr Name; public uint Status; public double Value; }

    private sealed class GpuCounters : IDisposable
    {
        private PdhQuery? query;
        private IntPtr counter;
        private bool warmed;

        public GpuCounters()
        {
            try
            {
                if (PdhOpenQueryW(null, 0, out var q) != 0) { q?.Dispose(); return; }
                query = q;
                if (PdhAddEnglishCounterW(q, @"\GPU Engine(*)\Utilization Percentage", 0, out counter) != 0)
                    Dispose();
            }
            catch { Dispose(); }
        }

        internal Dictionary<ulong, double> Read()
        {
            if (query == null) return new();
            const uint more = 0x800007D2, format = 0x200; // PDH_MORE_DATA, PDH_FMT_DOUBLE
            IntPtr buffer = IntPtr.Zero;
            try
            {
                if (PdhCollectQueryData(query) != 0) { warmed = false; return new(); }
                if (!warmed) { warmed = true; return new(); }
                uint bytes = 0;
                if (PdhGetFormattedCounterArrayW(counter, format, ref bytes, out _, IntPtr.Zero) != more ||
                    bytes == 0 || bytes > 8 * 1024 * 1024) return new();
                int allocated = (int)bytes;
                buffer = Marshal.AllocHGlobal(allocated);
                if (PdhGetFormattedCounterArrayW(counter, format, ref bytes, out var count, buffer) != 0)
                    return new();
                int stride = Marshal.SizeOf<CounterItem>();
                if (count > Math.Min(32768, allocated / stride)) return new();
                var engines = new EngineLoads();
                for (int i = 0; i < count; i++)
                {
                    var item = Marshal.PtrToStructure<CounterItem>(buffer + i * stride);
                    long offset = item.Name.ToInt64() - buffer.ToInt64();
                    if (offset < 0 || offset >= allocated || item.Status > 1) continue;
                    int length = 0, max = (int)Math.Min(257, (allocated - offset) / 2);
                    while (length < max && Marshal.ReadInt16(item.Name, length * 2) != 0) length++;
                    if (length > 0 && length < max)
                        engines.Include(Marshal.PtrToStringUni(item.Name, length)!, item.Value, item.Status);
                }
                return engines.Busiest();
            }
            catch { Dispose(); return new(); }
            finally { if (buffer != IntPtr.Zero) Marshal.FreeHGlobal(buffer); }
        }

        public void Dispose() { query?.Dispose(); query = null; counter = IntPtr.Zero; }
    }
}
