using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace Luma;

internal static class DeviceInventory
{
    internal sealed record Processor(string Model, int Cores, int Threads, int MaxMHz, int L2, int L3);
    internal sealed record Module(ulong Bytes, string Manufacturer, int Smbios, int Configured, int FormFactor);
    internal sealed record Display(string Model, string Driver, int Width, int Height, int Hz);
    internal sealed record Adapter(string Model, ulong? Key, ulong? Dedicated, ulong? Shared, Display? Details);
    internal sealed record Platform(string System, string Version, string Architecture, string Manufacturer,
        string Model, string Board, string BoardMaker, string Bios, string BiosMaker, string Date,
        int Firmware, string TpmSpec, bool? TpmEnabled, bool? TpmActivated);
    internal sealed record Hardware(Processor[] Processors, Adapter[] Adapters, Module[] Modules,
        int Slots, Platform Platform, bool Incomplete);
    private static readonly SemaphoreSlim Limit = new(1, 1);

    internal static string Clean(object? raw, int max = 100)
    {
        string result = Convert.ToString(raw, CultureInfo.InvariantCulture)?.Trim() ?? "";
        if (result.Length > max || result.Any(c => char.IsControl(c) ||
            CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.Format)) return "";
        return result.ToLowerInvariant().TrimEnd('.') switch
        {
            "to be filled by o.e.m" or "default string" or "system manufacturer" or
            "system product name" or "unknown" or "not specified" or "none" or "n/a" => "",
            _ => result
        };
    }

    internal static string BiosDate(string raw)
    {
        if (raw.Length >= 8 && DateTime.TryParseExact(raw[..8], "yyyyMMdd", CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var day) && day.Year >= 1980)
            return day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return "";
    }

    internal static string Spec(string raw)
    {
        string version = raw.Split(',')[0].Trim();
        return version.Length is > 0 and <= 8 && version.All(c => char.IsAsciiDigit(c) || c == '.') ? version : "";
    }

    internal static string RamType(int code) => code switch
    {
        18 => "DDR", 19 => "DDR2", 24 => "DDR3", 26 => "DDR4", 27 => "LPDDR",
        28 => "LPDDR2", 29 => "LPDDR3", 30 => "LPDDR4", 34 => "DDR5", 35 => "LPDDR5",
        _ => ""
    };
    internal static string Form(int code) => code switch
    {
        8 => "DIMM", 12 => "SO-DIMM", 21 => "BGA", 22 => "FPBGA", _ => ""
    };

    internal static int Slots(IEnumerable<int> reported, int occupied)
    {
        int[] values = reported.ToArray();
        if (values.Length == 0 || values.Any(x => x <= 0 || x > 1024)) return 0;
        long sum = values.Sum(x => (long)x);
        return sum >= occupied && sum <= 1024 ? (int)sum : 0;
    }

    internal static Adapter[] Merge(Adapter[] hardware, Display[] drivers)
    {
        if (hardware.Length == 0)
            return drivers.Select(x => new Adapter(x.Model, null, null, null, x)).ToArray();
        // Avoid guessing which driver belongs to identical devices or linking on array order.
        return hardware.Select(a =>
        {
            bool Same(string model) => string.Equals(model, a.Model, StringComparison.OrdinalIgnoreCase);
            var matches = drivers.Where(d => Same(d.Model)).ToArray();
            return matches.Length == 1 && hardware.Count(h => Same(h.Model)) == 1 && a.Model != ""
                ? a with { Details = matches[0] } : a;
        }).ToArray();
    }

    private sealed class Fields : Dictionary<string, object?>
    {
        public string Text(string key) => Clean(this.GetValueOrDefault(key));
        public int Int(string key) => int.TryParse(Text(key), NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? n : 0;
        public ulong Bytes(string key) => ulong.TryParse(Text(key), NumberStyles.None, CultureInfo.InvariantCulture, out ulong n)
            && n < 1UL << 54 ? n : 0;
        public bool? Flag(string key) => this.GetValueOrDefault(key) is bool b ? b : null;
    }

    private static void Release(object? value)
    {
        if (value != null && Marshal.IsComObject(value)) Marshal.ReleaseComObject(value);
    }

    // Query only explicit fields. There is no SELECT *, command line or remote machine option.
    private static Fields[] Read(object? connection, string type, string properties, CancellationToken token)
    {
        if (connection == null) return [];
        object? set = null;
        try
        {
            token.ThrowIfCancellationRequested();
            string[] keys = properties.Split(',');
            set = ((dynamic)connection).ExecQuery("SELECT " + properties + " FROM " + type, "WQL", 0x30);
            var output = new List<Fields>();
            foreach (object record in (dynamic)set)
            {
                object? fields = null;
                try
                {
                    token.ThrowIfCancellationRequested();
                    if (output.Count >= 256) break;
                    fields = ((dynamic)record).Properties_;
                    var row = new Fields();
                    foreach (var key in keys)
                    {
                        object? prop = null;
                        try
                        {
                            prop = ((dynamic)fields).Item(key);
                            row[key] = ((dynamic)prop).Value;
                        }
                        catch { row[key] = null; }
                        finally { Release(prop); }
                    }
                    output.Add(row);
                }
                finally { Release(fields); Release(record); }
            }
            return output.ToArray();
        }
        catch (OperationCanceledException) { throw; }
        catch { return []; }
        finally { Release(set); }
    }

    private static object? Connect(object? locator, string space)
    {
        try { return locator == null ? null : ((dynamic)locator).ConnectServer(".", space); }
        catch { return null; }
    }

    [DllImport("kernel32.dll")] private static extern bool GetFirmwareType(out int type);

    internal static Hardware? Probe(CancellationToken token)
    {
        if (!Limit.Wait(0, token)) return null;
        object? locator = null, wmi = null, tpm = null;
        try
        {
            token.ThrowIfCancellationRequested();
            var cards = Dxgi();
            try
            {
                var type = Type.GetTypeFromProgID("WbemScripting.SWbemLocator");
                if (type != null) locator = Activator.CreateInstance(type);
                wmi = Connect(locator, @"root\cimv2");
            }
            catch { /* Graphics information can still be displayed without WMI. */ }
            Fields[] Query(string name, string fields) => Read(wmi, name, fields, token);
            Fields One(string name, string fields) => Query(name, fields).FirstOrDefault() ?? new();
            var cpu = Query("Win32_Processor", "Name,NumberOfCores,NumberOfLogicalProcessors,MaxClockSpeed,L2CacheSize,L3CacheSize")
                .Select(x => new Processor(x.Text("Name"), x.Int("NumberOfCores"), x.Int("NumberOfLogicalProcessors"),
                    x.Int("MaxClockSpeed"), x.Int("L2CacheSize"), x.Int("L3CacheSize"))).ToArray();
            var video = Query("Win32_VideoController", "Name,DriverVersion,CurrentHorizontalResolution,CurrentVerticalResolution,CurrentRefreshRate")
                .Select(x => new Display(x.Text("Name"), x.Text("DriverVersion"), x.Int("CurrentHorizontalResolution"),
                    x.Int("CurrentVerticalResolution"), x.Int("CurrentRefreshRate"))).ToArray();
            var adapters = Merge(cards, video);
            var ram = Query("Win32_PhysicalMemory", "Capacity,Manufacturer,SMBIOSMemoryType,ConfiguredClockSpeed,FormFactor")
                .Select(x => new Module(x.Bytes("Capacity"), x.Text("Manufacturer"), x.Int("SMBIOSMemoryType"),
                    x.Int("ConfiguredClockSpeed"), x.Int("FormFactor"))).ToArray();
            var slots = Slots(Query("Win32_PhysicalMemoryArray", "MemoryDevices,Use")
                .Where(x => x.Int("Use") == 3).Select(x => x.Int("MemoryDevices")), ram.Length);
            var os = One("Win32_OperatingSystem", "Caption,Version,OSArchitecture");
            var computer = One("Win32_ComputerSystem", "Manufacturer,Model");
            var board = One("Win32_BaseBoard", "Manufacturer,Product");
            var bios = One("Win32_BIOS", "Manufacturer,SMBIOSBIOSVersion,ReleaseDate");
            token.ThrowIfCancellationRequested();
            tpm = Connect(locator, @"root\cimv2\Security\MicrosoftTpm");
            var security = Read(tpm, "Win32_Tpm", "SpecVersion,IsEnabled_InitialValue,IsActivated_InitialValue", token)
                .FirstOrDefault() ?? new Fields();
            var platform = new Platform(os.Text("Caption"), os.Text("Version"), os.Text("OSArchitecture"),
                computer.Text("Manufacturer"), computer.Text("Model"), board.Text("Product"), board.Text("Manufacturer"),
                bios.Text("SMBIOSBIOSVersion"), bios.Text("Manufacturer"), BiosDate(bios.Text("ReleaseDate")),
                GetFirmwareType(out int firmware) ? firmware : 0, Spec(security.Text("SpecVersion")),
                security.Flag("IsEnabled_InitialValue"), security.Flag("IsActivated_InitialValue"));
            return new(cpu, adapters, ram, slots, platform, cpu.Length == 0 || ram.Length == 0 ||
                adapters.Length == 0 || platform.System.Length == 0);
        }
        finally
        {
            try { Release(tpm); Release(wmi); Release(locator); }
            finally { Limit.Release(); }
        }
    }

    // Preserve the documented COM vtable order for the inherited DXGI methods.
    // Only EnumAdapters1 and GetDesc1 are invoked. No D3D device is created.
    [ComImport, Guid("770AAE78-F26F-4DBA-A829-253C83D1B387"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface Factory
    {
        void SetPrivateData();
        void SetPrivateDataInterface();
        void GetPrivateData();
        void GetParent();
        void EnumAdapters();
        void MakeWindowAssociation();
        void GetWindowAssociation();
        void CreateSwapChain();
        void CreateSoftwareAdapter();
        [PreserveSig] int EnumAdapters1(uint index, [MarshalAs(UnmanagedType.Interface)] out GraphicsCard? adapter);
    }
    [ComImport, Guid("29038F61-3839-4626-91FD-086879011A05"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface GraphicsCard
    {
        void SetPrivateData();
        void SetPrivateDataInterface();
        void GetPrivateData();
        void GetParent();
        void EnumOutputs();
        void GetDesc();
        void CheckInterfaceSupport();
        [PreserveSig] int GetDesc1(out AdapterInfo info);
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct AdapterInfo
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Name;
        public uint VendorId, DeviceId, Subsystem, Revision;
        public nuint DedicatedVideo, DedicatedSystem, Shared;
        public ulong Key;
        public uint Flags;
    }

    [DllImport("dxgi.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int CreateDXGIFactory1(ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out Factory? factory);

    private static Adapter[] Dxgi()
    {
        Factory? factory = null;
        var adapters = new List<Adapter>();
        try
        {
            var iid = typeof(Factory).GUID;
            if (CreateDXGIFactory1(ref iid, out factory) < 0 || factory == null) return [];
            for (uint i = 0; i < 32; i++)
            {
                GraphicsCard? card = null;
                try
                {
                    if (factory.EnumAdapters1(i, out card) < 0 || card == null) break;
                    if (card.GetDesc1(out var info) < 0 || (info.Flags & 2) != 0) continue;
                    adapters.Add(new(Clean(info.Name, 128), info.Key, (ulong)info.DedicatedVideo, (ulong)info.Shared, null));
                }
                finally { Release(card); }
            }
            return adapters.ToArray();
        }
        catch { return []; }
        finally { Release(factory); }
    }
}
