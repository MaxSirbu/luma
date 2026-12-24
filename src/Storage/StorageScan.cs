using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace Luma;

public static partial class StoragePage
{
    private enum Area { Temp, Graphics, Thumbnails }
    private enum Coverage { Complete, Absent, Limited, Unavailable }
    private enum Route { Bin, Cleanup, Recommendations, Sense, Storage, Optimize, Apps }
    private sealed record Bin(long Bytes, long Count);
    private sealed record Volume(char Letter, string Key, long Size, long Free, long Available, bool Windows, Bin? Recycle)
    {
        public string Name => Letter + ":";
        public bool Low => Available * 10d < Size;
        public long Used => Size - Free;
        public double Fraction => Used / (double)Size;
    }
    private sealed record Snapshot(DateTimeOffset At, Volume[] Volumes, int Skipped, char? Profile, Stats[] Areas);
    private sealed class Stats(Area area)
    {
        public Area Area { get; } = area;
        public Coverage State { get; set; }
        public int Files, Ignored;
        public long Bytes, Day, Week, Month;
        public long Older(int days) => days switch { 1 => Day, 7 => Week, 30 => Month, _ => throw new ArgumentOutOfRangeException(nameof(days)) };

        public void Include(long bytes, long writeTime, long now)
        {
            if (bytes < 0 || Bytes > long.MaxValue - bytes) { Ignored++; State = Coverage.Limited; return; }
            Files++;
            Bytes += bytes;
            if (writeTime < 1 || writeTime > now) return;
            long elapsed = now - writeTime;
            if (elapsed >= TimeSpan.TicksPerDay) Day += bytes;
            if (elapsed >= 7L * TimeSpan.TicksPerDay) Week += bytes;
            if (elapsed >= 30L * TimeSpan.TicksPerDay) Month += bytes;
        }
    }

    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    private struct BinInfo { public uint Size; public long Bytes, Items; }

    [DllImport("shell32.dll", ExactSpelling=true, CharSet=CharSet.Unicode)]
    private static extern int SHQueryRecycleBinW(string root, ref BinInfo info);

    [DllImport("kernel32.dll")] private static extern uint GetLogicalDrives();
    [DllImport("kernel32.dll", ExactSpelling=true, CharSet=CharSet.Unicode)]
    private static extern uint QueryDosDeviceW(string name, StringBuilder path, int capacity);
    [DllImport("kernel32.dll", ExactSpelling=true, CharSet=CharSet.Unicode)]
    private static extern uint GetDriveTypeW(string root);
    [DllImport("kernel32.dll", ExactSpelling=true, CharSet=CharSet.Unicode)]
    private static extern bool GetVolumeNameForVolumeMountPointW(string root, StringBuilder name, int length);
    [DllImport("kernel32.dll", ExactSpelling=true, CharSet=CharSet.Unicode, SetLastError=true)]
    private static extern SafeFileHandle CreateFileW(string path, uint access, uint share, IntPtr security,
        uint disposition, uint flags, IntPtr template);
    [DllImport("kernel32.dll", ExactSpelling=true, CharSet=CharSet.Unicode)]
    private static extern uint GetFinalPathNameByHandleW(SafeFileHandle file, StringBuilder buffer, uint size, uint flags);
    [DllImport("kernel32.dll", SetLastError=true)]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle file, int kind, [Out] byte[] buffer, int length);

    private static bool FixedDevice(string name)
    {
        const string prefix = @"\Device\HarddiskVolume";
        return name.Length > prefix.Length && name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
            name.Skip(prefix.Length).All(char.IsAsciiDigit);
    }
    private static bool IsKey(string key) => key.Length == 49 &&
        key.StartsWith(@"\\?\Volume{",StringComparison.OrdinalIgnoreCase) && key.EndsWith(@"}\",StringComparison.Ordinal) &&
        Guid.TryParseExact(key.AsSpan(11,36),"D",out _);

    private static string? LocalVolume(char drive)
    {
        if (drive is < 'A' or > 'Z') return null;
        var device = new StringBuilder(2048);
        string root = drive + @":\";
        if (QueryDosDeviceW(drive + ":", device, device.Capacity) == 0 || !FixedDevice(device.ToString()) ||
            GetDriveTypeW(root) != 3) return null;
        var path = new StringBuilder(64);
        if (!GetVolumeNameForVolumeMountPointW(root,path,path.Capacity)) return null;
        string key = path.ToString();
        return IsKey(key) ? key : null;
    }

    private static Bin? QueryBin(char letter)
    {
        try
        {
            var data = new BinInfo { Size = (uint)Marshal.SizeOf<BinInfo>() };
            int result = SHQueryRecycleBinW(letter + @":\",ref data);
            return BinResult(result, data);
        }
        catch { return null; }
    }
    private static Bin? BinResult(int status, BinInfo result) =>
        status == 0 && result.Bytes >= 0 && result.Items >= 0 ? new(result.Bytes,result.Items) : null;

    private static Snapshot Scan(CancellationToken cancel)
    {
        var at = DateTimeOffset.Now;
        var clock = Stopwatch.StartNew();
        var volumes = new List<Volume>();
        var mask = GetLogicalDrives();
        if (mask == 0) throw new IOException();
        int skipped = 0;
        char system = char.ToUpperInvariant(Environment.SystemDirectory[0]);
        foreach (char letter in Enumerable.Range(0,26).Select(i=>(char)('A'+i)).OrderByDescending(c=>c == system))
        {
            cancel.ThrowIfCancellationRequested();
            if ((mask & (1U << (letter - 'A'))) == 0) continue;
            try
            {
                if (clock.Elapsed.TotalSeconds > 12 || LocalVolume(letter) is not string key ||
                    volumes.Any(x=>string.Equals(x.Key,key,StringComparison.OrdinalIgnoreCase))) { skipped++; continue; }
                var drive = new DriveInfo(letter + @":\");
                long total = drive.TotalSize, free = drive.TotalFreeSpace, available = drive.AvailableFreeSpace;
                if (total <= 0 || free < 0 || free > total || available < 0 || available > total)
                    { skipped++; continue; }
                var bin = QueryBin(letter);
                if (LocalVolume(letter) != key) { skipped++; continue; }
                volumes.Add(new(letter,key,total,free,available,letter == system,bin));
            }
            catch { skipped++; }
        }

        cancel.ThrowIfCancellationRequested();
        var areas = Enum.GetValues<Area>().Select(a => new Stats(a){ State=Coverage.Unavailable }).ToArray();
        char? profile = null;
        try
        {
            const Environment.SpecialFolderOption option = Environment.SpecialFolderOption.DoNotVerify;
            string basePath = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile,option);
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData,option);
            string? suffix = LocalSuffix(basePath, local);
            var volume = suffix == null ? null : volumes.SingleOrDefault(v=>v.Letter == char.ToUpperInvariant(local[0]));
            if (suffix != null && volume != null)
            {
                profile = volume.Letter;
                foreach (var stats in areas)
                {
                    cancel.ThrowIfCancellationRequested();
                    ScanArea(volume, suffix, stats, at.ToFileTime(), cancel);
                }
            }
        }
        catch (OperationCanceledException) { throw; }
        catch { /* Folder metadata is optional. Keep the independently collected volume data. */ }
        return new(at,volumes.ToArray(),skipped,profile,areas);
    }

    private const uint DirectoryBit = 0x10;
    // Reparse point, offline, recall on open, pinned/unpinned and recall on data access.
    private const uint Exclude = 0x400 | 0x1000 | 0x40000 | 0x80000 | 0x100000 | 0x400000;
    private static bool SafePart(string part) => part.Length is > 0 and <= 255 &&
        !part.StartsWith("OneDrive",StringComparison.OrdinalIgnoreCase) &&
        !part.EndsWith('.') && !part.EndsWith(' ') && part.IndexOfAny(['\\','/',':','\0']) < 0;

    private static string? LocalSuffix(string profile, string local)
    {
        if (profile.Length < 4 || !char.IsAsciiLetter(profile[0]) || profile[1] != ':' || profile[2] != '\\' ||
            !local.Equals(profile + @"\AppData\Local",StringComparison.OrdinalIgnoreCase)) return null;
        string relative = local[3..];
        return relative.Split('\\').All(SafePart) ? relative : null;
    }
    private static string Relative(Area area) => area switch
    {
        Area.Temp => "Temp", Area.Graphics => "D3DSCache", Area.Thumbnails => @"Microsoft\Windows\Explorer",
        _ => throw new ArgumentOutOfRangeException(nameof(area))
    };
    private static bool TargetFile(Area area, string name) => area != Area.Thumbnails ||
        (name.StartsWith("thumbcache_",StringComparison.OrdinalIgnoreCase) && name.EndsWith(".db",StringComparison.OrdinalIgnoreCase));

    // OPEN_EXISTING + OPEN_REPARSE_POINT + BACKUP_SEMANTICS permits opening directory
    // handles directly. A link is rejected instead of being followed. All ancestors are
    // checked before the leaf. Directory listings come from the validated handle itself.
    private static SafeFileHandle OpenDirectory(string path, bool list)
    {
        var handle = CreateFileW(path, list ? 0x81U : 0x80U, 7, IntPtr.Zero, 3, 0x02200000U, IntPtr.Zero);
        if (handle.IsInvalid)
        {
            int error = Marshal.GetLastWin32Error();
            handle.Dispose();
            if (error == 2 || error == 3) throw new DirectoryNotFoundException();
            throw new IOException();
        }
        try
        {
            byte[] tag = new byte[8];
            if (!GetFileInformationByHandleEx(handle,9,tag,tag.Length) ||
                (BinaryPrimitives.ReadUInt32LittleEndian(tag) & (DirectoryBit | Exclude)) != DirectoryBit)
                throw new IOException();
            var finalName = new StringBuilder(path.Length + 64);
            uint size = GetFinalPathNameByHandleW(handle, finalName, (uint)finalName.Capacity, 1);
            if (size == 0 || size >= finalName.Capacity || !path.Equals(finalName.ToString(),StringComparison.OrdinalIgnoreCase))
                throw new IOException();
            return handle;
        }
        catch { handle.Dispose(); throw; }
    }

    // FILE_ID_BOTH_DIR_INFO on Windows. The file name is a length-prefixed UTF-16
    // field beginning at byte 104. Validate every offset before interpreting a row.
    private readonly record struct Entry(uint Flags, long Bytes, long Modified, long Id, string Name);
    private static Entry Decode(ReadOnlySpan<byte> row, out int offset)
    {
        if (row.Length < 104) throw new InvalidDataException();
        int next = BinaryPrimitives.ReadInt32LittleEndian(row);
        int count = BinaryPrimitives.ReadInt32LittleEndian(row[60..]);
        if (next < 0 || next > row.Length || next % 8 != 0 || count is < 2 or > 510 || count % 2 != 0 ||
            (next == 0 ? row.Length : next) < 104 + count) throw new InvalidDataException();
        offset = next;
        return new(BinaryPrimitives.ReadUInt32LittleEndian(row[56..]),
            BinaryPrimitives.ReadInt64LittleEndian(row[40..]), BinaryPrimitives.ReadInt64LittleEndian(row[24..]),
            BinaryPrimitives.ReadInt64LittleEndian(row[96..]), Encoding.Unicode.GetString(row.Slice(104,count)));
    }

    private static void ScanArea(Volume volume, string suffix, Stats stats, long now, CancellationToken cancel)
    {
        const int MaxDepth = 5, MaxFolders = 256, MaxRows = 24000;
        var clock = Stopwatch.StartNew();
        string relative = suffix + "\\" + Relative(stats.Area);
        var pending = new Queue<(string Path,int Depth)>();
        var visited = new HashSet<long>();
        try
        {
            string current = volume.Key.TrimEnd('\\');
            string[] segments = relative.Split('\\');
            foreach (string part in segments[..^1])
            {
                cancel.ThrowIfCancellationRequested();
                current += "\\" + part;
                using var check = OpenDirectory(current,false);
            }
            pending.Enqueue((volume.Key + relative,0));
            var buffer = new byte[32768];
            int folders = 1, records = 0;
            while (pending.TryDequeue(out var item))
            {
                cancel.ThrowIfCancellationRequested();
                if (clock.Elapsed.TotalSeconds >= 2) { stats.State = Coverage.Limited; return; }
                try
                {
                    using var directory = OpenDirectory(item.Path,true);
                    if (item.Depth == 0) stats.State = Coverage.Complete;
                    while (true)
                    {
                        cancel.ThrowIfCancellationRequested();
                        if (clock.Elapsed.TotalSeconds >= 2) { stats.State = Coverage.Limited; return; }
                        if (!GetFileInformationByHandleEx(directory,10,buffer,buffer.Length))
                        {
                            if (Marshal.GetLastWin32Error() == 18) break; // ERROR_NO_MORE_FILES
                            throw new IOException();
                        }
                        int pos = 0;
                        while (true)
                        {
                            if (++records > MaxRows) { stats.State = Coverage.Limited; return; }
                            Entry e = Decode(buffer.AsSpan(pos),out int next);
                            if (e.Name is not ("." or ".."))
                            {
                                if ((e.Flags & Exclude) != 0 || !SafePart(e.Name)) stats.Ignored++;
                                else if ((e.Flags & DirectoryBit) != 0)
                                {
                                    if (stats.Area != Area.Thumbnails)
                                    {
                                        if (item.Depth >= MaxDepth || folders >= MaxFolders)
                                            { stats.Ignored++; stats.State = Coverage.Limited; }
                                        else { folders++; pending.Enqueue((item.Path + "\\" + e.Name,item.Depth+1)); }
                                    }
                                }
                                else if (TargetFile(stats.Area,e.Name) && (e.Id == 0 || visited.Add(e.Id)))
                                    stats.Include(e.Bytes,e.Modified,now);
                            }
                            if (next == 0) break;
                            pos += next;
                        }
                    }
                }
                catch (DirectoryNotFoundException) when (item.Depth == 0) { stats.State = Coverage.Absent; }
                catch (OperationCanceledException) { throw; }
                catch
                {
                    stats.Ignored++;
                    if (stats.State != Coverage.Unavailable) stats.State = Coverage.Limited;
                }
            }
        }
        catch (OperationCanceledException) { throw; }
        catch { stats.State = Coverage.Unavailable; }
    }
}
