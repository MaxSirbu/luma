using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Luma;

/// Windows reads mouse and keyboard values at sign-in. After Luma writes one of them, this passes the stored value
/// to the current session, so the change works at once. Nothing here writes to the registry.
static class LiveInput
{
    [StructLayout(LayoutKind.Sequential)] struct Flags2{public int Size,Flags;}
    [StructLayout(LayoutKind.Sequential)] struct Filter{public int Size,Flags,Wait,Delay,Repeat,Bounce;}
    [DllImport("user32.dll",SetLastError=true)] static extern bool SystemParametersInfoW(uint action,uint value,IntPtr data,uint save);
    [DllImport("user32.dll",SetLastError=true,EntryPoint="SystemParametersInfoW")] static extern bool Numbers(uint action,uint value,int[] data,uint save);
    [DllImport("user32.dll",SetLastError=true,EntryPoint="SystemParametersInfoW")] static extern bool Number(uint action,uint value,out int data,uint save);
    [DllImport("user32.dll",SetLastError=true,EntryPoint="SystemParametersInfoW")] static extern bool Keys(uint action,uint value,ref Flags2 data,uint save);
    [DllImport("user32.dll",SetLastError=true,EntryPoint="SystemParametersInfoW")] static extern bool Slow(uint action,uint value,ref Filter data,uint save);

    static int Stored(string path,string name,int fallback)
    {
        using var key=Registry.CurrentUser.OpenSubKey(path);
        return key?.GetValue(name) switch{int n=>n,string s when int.TryParse(s,NumberStyles.None,CultureInfo.InvariantCulture,out var n)=>n,_=>fallback};
    }
    internal static bool Refresh(Tweak t)
    {
        try
        {
            switch(t.Id)
            {
                case "mouse-precision":
                {
                    const string path=@"Control Panel\Mouse";
                    int speed=Stored(path,"MouseSpeed",1);
                    // Windows stores 0 for both thresholds while acceleration is off. Its own switch uses 6 and 10 when on.
                    int first=Stored(path,"MouseThreshold1",6),second=Stored(path,"MouseThreshold2",10);
                    if(speed==0)first=second=0;else if(first==0&&second==0){first=6;second=10;}
                    return Numbers(4,0,[first,second,speed],0);
                }
                case "hover-scroll":return SystemParametersInfoW(0x201D,0,(IntPtr)Math.Clamp(Stored(t.Path,t.Name,2),0,2),0);
                case "key-delay":return SystemParametersInfoW(0x17,(uint)Math.Clamp(Stored(t.Path,t.Name,1),0,3),IntPtr.Zero,0);
                case "key-rate":return SystemParametersInfoW(0x0B,(uint)Math.Clamp(Stored(t.Path,t.Name,31),0,31),IntPtr.Zero,0);
                case "sticky-shortcut":{var k=new Flags2{Size=8,Flags=Stored(t.Path,t.Name,510)};return Keys(0x3B,8,ref k,0);}
                case "toggle-shortcut":{var k=new Flags2{Size=8,Flags=Stored(t.Path,t.Name,62)};return Keys(0x35,8,ref k,0);}
                case "filter-shortcut":
                {
                    var f=new Filter{Size=24};
                    if(!Slow(0x32,24,ref f,0))return false;
                    f.Flags=Stored(t.Path,t.Name,126);return Slow(0x33,24,ref f,0);
                }
                case "language-shortcut" or "layout-shortcut":return SystemParametersInfoW(0x5B,0,IntPtr.Zero,0);
                default:return true;
            }
        }
        catch{return false;}
    }
    /// The value the session uses now. For tests and for the state shown on the Devices page.
    internal static int? Active(string id)
    {
        int n;
        switch(id)
        {
            case "mouse-precision":{var a=new int[3];return Numbers(3,0,a,0)?a[2]:null;}
            case "hover-scroll":return Number(0x201C,0,out n,0)?n:null;
            case "key-delay":return Number(0x16,0,out n,0)?n:null;
            case "key-rate":return Number(0x0A,0,out n,0)?n:null;
            case "sticky-shortcut":{var k=new Flags2{Size=8};return Keys(0x3A,8,ref k,0)?k.Flags:null;}
            case "toggle-shortcut":{var k=new Flags2{Size=8};return Keys(0x34,8,ref k,0)?k.Flags:null;}
            case "filter-shortcut":{var f=new Filter{Size=24};return Slow(0x32,24,ref f,0)?f.Flags:null;}
            case "pointer-speed":return Number(0x70,0,out n,0)?n:null;
            default:return null;
        }
    }
    // 10 is the middle of the Windows slider, where one mouse step moves the pointer by one pixel.
    internal static readonly SystemOption PointerSpeed=new("Device/PointerSpeed","Devices","Mouse","Pointer speed","Viteza indicatorului",
        "At 10 of 20, the middle of the Windows slider, one mouse step is one pixel. Other values skip or merge steps when acceleration is off. Prefer the DPI buttons or the mouse software to go faster.",
        "La 10 din 20, mijlocul cursorului din Windows, un pas al mouse-ului înseamnă un pixel. Alte valori sar sau unesc pași când accelerația este oprită. Pentru mai multă viteză, folosește butoanele DPI sau aplicația mouse-ului.",
        @"HKCU\Control Panel\Mouse  →  MouseSensitivity","https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-systemparametersinfow",
        [new("10","10 / 20  ·  1:1","10 / 20  ·  1:1")],()=>Active("pointer-speed")?.ToString(),Advice:"10",Effect:"Immediate",Unit:" / 20",
        Direct:v=>int.Parse(v) is >=1 and <=20&&SystemParametersInfoW(0x71,0,(IntPtr)int.Parse(v),3));
}
