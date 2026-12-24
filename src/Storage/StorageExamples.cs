using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace Luma;

public static partial class StoragePage
{
    private static Snapshot Sample()
    {
        const string key1 = @"\\?\Volume{0f9719a4-a178-4254-ab49-031dbd57111d}\";
        const string key2 = @"\\?\Volume{5ea76432-4267-427a-a805-7c726dbbea03}\";
        var volumes = new Volume[]
        {
            new('C', key1, 476 * GiB, 33 * GiB + 419 * MiB, 33 * GiB + 419 * MiB, true, new(2420 * MiB,164)),
            new('D', key2, 931 * GiB, 568 * GiB, 568 * GiB, false, new(128 * MiB,7))
        };
        var stats = new Stats[]
        {
            new(Area.Temp){ Files=813, Bytes=3392 * MiB, Day=2840 * MiB, Week=1350 * MiB, Month=645 * MiB },
            new(Area.Graphics){ Files=298, Bytes=755 * MiB, Day=680 * MiB, Week=432 * MiB, Month=112 * MiB },
            new(Area.Thumbnails){ Files=16, Bytes=218 * MiB, Day=80 * MiB, Week=42 * MiB, Month=4 * MiB }
        };
        return new(new(2026,11,28,18,45,0,TimeSpan.FromHours(2)),volumes,0,'C',stats);
    }

    /// <summary>In-memory checks only. No files, registry access, processes or native probes.</summary>
    public static int SelfTest()
    {
        int count = 0;
        void Check(bool ok,string why)
        {
            if (!ok) throw new InvalidOperationException("Storage test failed: " + why);
            count++;
        }
        var example = Sample();
        var volume = example.Volumes[0];
        Check(IsKey(volume.Key),"volume token");
        Check(!IsKey(@"\\server\share\"),"network root");
        Check(FixedDevice(@"\Device\HarddiskVolume3"),"fixed device");
        foreach (var device in new[]{@"\??\D:\Folder",@"\Device\Mup\server\share",@"\Device\LanmanRedirector",
            @"\Device\CdRom0",@"\Device\HarddiskVolume1\directory",@"\Device\HarddiskVolume",""})
            Check(!FixedDevice(device),"device alias");
        const string profile = @"C:\Users\Example";
        Check(LocalSuffix(profile,profile + @"\AppData\Local") == @"Users\Example\AppData\Local","local suffix");
        Check(LocalSuffix(profile,@"D:\Data") == null,"redirected");
        foreach (var path in new[]{@"\\server\folder",@"X:\Users\..\folder",@"C:\OneDrive - Example\Profile",@"C:\user.",@"C:\u/v"})
            Check(LocalSuffix(path,path + @"\AppData\Local") == null,"root guard");
        foreach (var path in new[]{"", ".", "..", "A:B", "OneDrive", "ONEDRIVE - Example", "foo ", "bad.", "a\\b", "a/b", "nul\0name"})
            Check(!SafePart(path),"rejected path part");
        Check(SafePart("project-01") && SafePart("fișiere"),"ordinary name");
        Check(TargetFile(Area.Thumbnails,"ThumbCache_32.db") && !TargetFile(Area.Thumbnails,"iconcache_32.db") &&
            !TargetFile(Area.Thumbnails,"thumbcache_32.db.bak"),"thumbnail filter");
        foreach (uint flag in new uint[]{0x400,0x1000,0x40000,0x80000,0x100000,0x400000})
            Check((flag & Exclude)!=0,"cloud or link mask");
        Check(Marshal.SizeOf<BinInfo>()==24 && Marshal.OffsetOf<BinInfo>(nameof(BinInfo.Bytes)).ToInt32()==8,"x64 shell ABI");
        Check(BinResult(0,new(){Bytes=8L*GiB, Items=5300000000L}) == new Bin(8L*GiB,5300000000L),"64-bit bin");
        Check(BinResult(1,new()) == null && BinResult(-1,new()) == null,"shell failure");
        Check(BinResult(0,new(){Bytes=-1}) == null && BinResult(0,new(){Items=-1}) == null,"negative count");
        Check(BinResult(0,new()) == new Bin(0,0),"empty bin");
        const long now = 2000L * TimeSpan.TicksPerDay;
        var stats = new Stats(Area.Temp);
        foreach(int d in new[] {0,1,7,30,90}) stats.Include(100,now - d * TimeSpan.TicksPerDay,now);
        stats.Include(500,0,now);
        stats.Include(500,now+1,now);
        Check(stats.Bytes == 1500 && stats.Files == 7,"logical size");
        Check(stats.Older(1)==400 && stats.Older(7)==300 && stats.Older(30)==200,"age bands");
        stats.Include(-1,now,now); stats.Include(long.MaxValue,now,now);
        Check(stats.Ignored == 2 && stats.Bytes == 1500 && stats.State == Coverage.Limited,"overflow");
        Check(volume.Low && !example.Volumes[1].Low && volume.Fraction is >0.9 and <1,"space threshold");
        Check(!((volume with { Size=100,Available=10 }).Low),"exact threshold");
        var buffer = new byte[256];
        static void Set32(byte[] block, int pos, int value) => BinaryPrimitives.WriteInt32LittleEndian(block.AsSpan(pos),value);
        Set32(buffer,0,128);
        Set32(buffer,60,Encoding.Unicode.GetBytes("fișier",buffer.AsSpan(104)));
        BinaryPrimitives.WriteInt64LittleEndian(buffer.AsSpan(40),13*GiB);
        BinaryPrimitives.WriteInt64LittleEndian(buffer.AsSpan(24),now);
        BinaryPrimitives.WriteInt64LittleEndian(buffer.AsSpan(96),123);
        var decoded = Decode(buffer,out int next);
        Check(decoded == new Entry(0,13*GiB,now,123,"fișier") && next==128,"directory layout");
        foreach (var pair in new[]{(-8,4),(16,2),(121,4),(264,6),(128,26),(128,-1),(0,512),(0,3),(0,0)})
        {
            Set32(buffer,0,pair.Item1); Set32(buffer,60,pair.Item2);
            bool rejected=false;
            try { Decode(buffer,out _); } catch (InvalidDataException) { rejected=true; }
            Check(rejected,"directory bounds");
        }
        foreach (char letter in new[]{'a','/','?',':','0','['})
        {
            bool rejected=false;
            try { Destination(Route.Cleanup,letter); } catch (ArgumentOutOfRangeException) { rejected=true; }
            Check(rejected,"drive argument");
        }
        foreach (var route in Enum.GetValues<Route>())
        {
            var target=Destination(route,'D');
            Check(route switch
            {
                Route.Cleanup => target.Action=="cleanmgr.exe" && target.Options=="/d D:",
                Route.Bin => target.Action=="explorer.exe" && target.Options=="shell:RecycleBinFolder",
                Route.Optimize => target.Action=="dfrgui.exe" && target.Options=="",
                _ => target.Settings && target.Action.StartsWith("ms-settings:",StringComparison.Ordinal) && target.Options==""
            },"allowlist");
            Check(target.Settings || System.IO.File.Exists(ToolPath(target)),"tool location");
            foreach (var ro in new[]{false,true})
                Check(Name(route,ro).Length > 5 && Guidance(route,ro,"D:").Length > 50,"localized actions");
        }
        foreach (var ro in new[]{false,true})
        {
            Check(Size(1024,ro)=="1 KiB" && Size(0,ro)=="0 B" && Size(2*GiB,ro)=="2 GiB","sizes");
            Check(Recommendation(example,volume,ro).Contains("C:"),"bin suggestion");
            Check(Recommendation(example,volume with { Recycle=null },ro).Contains("Windows"),"low free space");
            Check(Recommendation(example,volume with { Available=10 },ro).Length>30,"quota suggestion");
        }
        return count;
    }
}
