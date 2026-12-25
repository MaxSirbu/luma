using System.IO;
using System.Media;
using System.Runtime.InteropServices;

namespace Luma;

/// Report rate from the arrival times of mouse reports. Pauses are left out, so only movement counts.
sealed class RateMeter
{
    double last=double.NaN,span;
    readonly Queue<double> recent=new();
    public int Reports{get;private set;}
    int counted;
    public int Best{get;private set;}
    public void Add(double seconds)
    {
        Reports++;
        double gap=seconds-last;
        if(gap is >=0 and <0.03){span+=gap;counted++;}
        else recent.Clear();
        last=seconds;
        recent.Enqueue(seconds);
        while(recent.Count>0&&seconds-recent.Peek()>0.25)recent.Dequeue();
        // A full quarter of a second without a pause is long enough to trust.
        if(recent.Count>1&&seconds-recent.Peek()>0.24)Best=Math.Max(Best,(int)Math.Round((recent.Count-1)/(seconds-recent.Peek())));
    }
    public int Average=>counted<20||span<=0?0:(int)Math.Round(counted/span);
    /// Nearest standard rate when the measurement is within 15%.
    public int Standard{get{foreach(int s in new[]{125,250,500,1000,2000,4000,8000})if(Math.Abs(Best-s)<=s*0.15)return s;return 0;}}
}
/// A worn switch closes twice within a few milliseconds. A person needs longer between two presses.
sealed class BounceMeter(double limit)
{
    readonly Dictionary<int,double> released=new();
    readonly HashSet<int> held=new();
    public int Presses{get;private set;}
    public int Bounces{get;private set;}
    public int MostHeld{get;private set;}
    public int Held=>held.Count;
    public void Down(int key,double seconds)
    {
        if(!held.Add(key))return; // Automatic repeat of a held key.
        Presses++;MostHeld=Math.Max(MostHeld,held.Count);
        if(released.TryGetValue(key,out var t)&&seconds-t>=0&&seconds-t<limit)Bounces++;
    }
    public void Up(int key,double seconds){if(held.Remove(key))released[key]=seconds;}
    public void Release()=>held.Clear();
}

sealed record MicResult(string Verdict,double Peak,double Voice,double Floor);
static class SoundTests
{
    [StructLayout(LayoutKind.Sequential)] struct Wave{public short Tag,Channels;public int Rate,Bytes;public short Align,Bits,Extra;}
    [StructLayout(LayoutKind.Sequential)] struct Header{public IntPtr Data;public int Length,Recorded;public IntPtr User;public int Flags,Loops;public IntPtr Next,Reserved;}
    [DllImport("winmm.dll")] static extern int waveInOpen(out IntPtr handle,int device,ref Wave format,IntPtr callback,IntPtr instance,int flags);
    [DllImport("winmm.dll")] static extern int waveInPrepareHeader(IntPtr handle,IntPtr header,int size);
    [DllImport("winmm.dll")] static extern int waveInUnprepareHeader(IntPtr handle,IntPtr header,int size);
    [DllImport("winmm.dll")] static extern int waveInAddBuffer(IntPtr handle,IntPtr header,int size);
    [DllImport("winmm.dll")] static extern int waveInStart(IntPtr handle);
    [DllImport("winmm.dll")] static extern int waveInReset(IntPtr handle);
    [DllImport("winmm.dll")] static extern int waveInClose(IntPtr handle);
    internal const int Rate=48000;

    /// Records into memory only. The samples are measured and then dropped.
    internal static short[] Record(double seconds)
    {
        int bytes=(int)(Rate*seconds)*2,size=Marshal.SizeOf<Header>();
        var format=new Wave{Tag=1,Channels=1,Rate=Rate,Bytes=Rate*2,Align=2,Bits=16};
        if(waveInOpen(out var h,-1,ref format,IntPtr.Zero,IntPtr.Zero,0)!=0)throw new IOException();
        IntPtr data=Marshal.AllocHGlobal(bytes),header=Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(new Header{Data=data,Length=bytes},header,false);
            if(waveInPrepareHeader(h,header,size)!=0||waveInAddBuffer(h,header,size)!=0||waveInStart(h)!=0)throw new IOException();
            var clock=System.Diagnostics.Stopwatch.StartNew();
            while((Marshal.PtrToStructure<Header>(header).Flags&1)==0&&clock.Elapsed.TotalSeconds<seconds+3)Thread.Sleep(40);
            waveInReset(h);
            int got=Math.Clamp(Marshal.PtrToStructure<Header>(header).Recorded,0,bytes);
            var samples=new short[got/2];Marshal.Copy(data,samples,0,samples.Length);
            return samples;
        }
        finally
        {
            // Windows owns the buffer until the reset and close calls are done.
            waveInReset(h);waveInUnprepareHeader(h,header,size);waveInClose(h);
            Marshal.FreeHGlobal(header);Marshal.FreeHGlobal(data);
        }
    }
    static double Db(double value)=>value<=0?-120:Math.Max(-120,20*Math.Log10(value/32768));
    internal static MicResult Judge(short[] samples)
    {
        // The first moments contain the switch-on click of many microphones.
        int skip=Rate*3/10,window=Rate/20;
        var levels=new List<double>();int peak=0,clipped=0;
        for(int i=skip;i+window<=samples.Length;i+=window)
        {
            double sum=0;
            for(int n=i;n<i+window;n++){int s=samples[n],a=Math.Abs(s);peak=Math.Max(peak,a);if(a>=32700)clipped++;sum+=(double)s*s;}
            levels.Add(Db(Math.Sqrt(sum/window)));
        }
        if(levels.Count<10)return new("Short",-120,-120,-120);
        levels.Sort();
        double floor=levels[levels.Count/10],voice=levels[levels.Count*9/10],top=Db(peak);
        string verdict=peak<=2?"Silent":clipped>8?"Clipping":voice<-48?"Quiet":voice-floor<12?"Noisy":"Good";
        return new(verdict,top,voice,floor);
    }
    static SoundPlayer? player;
    /// A soft tone in the left, right or both channels, sent to the default device.
    internal static byte[] Tone(bool left,bool right)
    {
        const int rate=48000,frames=rate*9/10;
        using var stream=new MemoryStream();using var w=new BinaryWriter(stream);
        w.Write("RIFF"u8);w.Write(36+frames*4);w.Write("WAVEfmt "u8);w.Write(16);w.Write((short)1);w.Write((short)2);w.Write(rate);w.Write(rate*4);w.Write((short)4);w.Write((short)16);
        w.Write("data"u8);w.Write(frames*4);
        for(int i=0;i<frames;i++)
        {
            // Short fades avoid clicks at both ends.
            double fade=Math.Min(1,Math.Min(i,frames-1-i)/(rate*0.03));
            short s=(short)(Math.Sin(2*Math.PI*440*i/rate)*fade*0.18*32767);
            w.Write(left?s:(short)0);w.Write(right?s:(short)0);
        }
        return stream.ToArray();
    }
    internal static void Play(bool left,bool right)
    {
        player?.Stop();player?.Dispose();
        player=new SoundPlayer(new MemoryStream(Tone(left,right)));player.Play();
    }
}
