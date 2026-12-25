using System.Runtime.InteropServices;

namespace Luma;

sealed record AudioDevice(string Id,bool Capture,string Name,string Hardware,string Bus,int Rate,int Bits,int Channels,int? Volume,bool? Muted,bool? EffectsOff,bool? Exclusive)
{
    /// The Bluetooth call profile. It carries voice only, so music sounds poor while its microphone is in use.
    public bool HandsFree=>Bus.StartsWith("BTHHFENUM",StringComparison.OrdinalIgnoreCase);
    public string Format=>Rate>0?$"{Rate/1000d:0.#} kHz  ·  {Bits} bit  ·  {Channels} ch":"";
}
/// Default playback and recording devices through the Windows Core Audio interfaces.
/// The enhancement and exclusive mode switches use IPolicyConfig, the interface behind the Windows sound panel. Microsoft does
/// not document it, so every write is read back and a failed call changes nothing else.
static class AudioDevices
{
    [StructLayout(LayoutKind.Sequential)] struct PropKey(string id,int n){public Guid Id=new(id);public int Number=n;}
    [StructLayout(LayoutKind.Sequential)] struct Variant{public ushort Type,A,B,C;public IntPtr Data,More;}
    [DllImport("ole32.dll")] static extern int PropVariantClear(ref Variant v);

    [ComImport,Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class EnumeratorClass;
    [ComImport,Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int flow,int mask,out IntPtr list);
        [PreserveSig] int GetDefaultAudioEndpoint(int flow,int role,out IDevice device);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id,out IDevice device);
    }
    [ComImport,Guid("D666063F-1587-4E43-81F1-B948E807363F"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDevice
    {
        [PreserveSig] int Activate(ref Guid id,int context,IntPtr parameters,[MarshalAs(UnmanagedType.IUnknown)] out object result);
        [PreserveSig] int OpenPropertyStore(int access,out IStoreCom store);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetState(out int state);
    }
    [ComImport,Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IStoreCom
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int GetAt(int index,out PropKey key);
        [PreserveSig] int GetValue(ref PropKey key,out Variant value);
    }
    [ComImport,Guid("5CDF2C82-841E-4546-9722-0CF74078229A"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IVolume
    {
        [PreserveSig] int Register(IntPtr callback);
        [PreserveSig] int Unregister(IntPtr callback);
        [PreserveSig] int GetChannelCount(out int count);
        [PreserveSig] int SetLevel(float db,ref Guid context);
        [PreserveSig] int SetScalar(float level,ref Guid context);
        [PreserveSig] int GetLevel(out float db);
        [PreserveSig] int GetScalar(out float level);
        [PreserveSig] int SetChannelLevel(int channel,float db,ref Guid context);
        [PreserveSig] int SetChannelScalar(int channel,float level,ref Guid context);
        [PreserveSig] int GetChannelLevel(int channel,out float db);
        [PreserveSig] int GetChannelScalar(int channel,out float level);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute,ref Guid context);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }
    [ComImport,Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9")] class PolicyClass;
    [ComImport,Guid("F8679F50-850A-41CF-9C72-430F290290C8"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPolicy
    {
        void Unused1();void Unused2();void Unused3();void Unused4();void Unused5();void Unused6();void Unused7();void Unused8();
        [PreserveSig] int GetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string id,int effects,ref PropKey key,out Variant value);
        [PreserveSig] int SetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string id,int effects,ref PropKey key,ref Variant value);
    }
    const string Endpoint="1DA5D803-D492-4EDD-8C23-E0C0FFEE7F0E",Interface="B3F8FA53-0004-438E-9003-51A46E139BFC",Device="A45C254E-DF1C-4EFD-8020-67D146A850E0";
    static PropKey Friendly=new(Device,14),Bus=new(Device,24),Card=new(Interface,6),Format=new("F19F064D-082C-4E27-BC73-6882A1BB8E4C",0),
        EffectsOff=new(Endpoint,5),Exclusive=new(Interface,3);

    static string Text(IStoreCom store,PropKey key)
    {
        if(store.GetValue(ref key,out var v)!=0)return "";
        try{return v.Type==31?DeviceInventory.Clean(Marshal.PtrToStringUni(v.Data),120):"";}
        finally{PropVariantClear(ref v);}
    }
    static int? Policy(string id,bool effects,PropKey key)
    {
        var policy=(IPolicy)new PolicyClass();
        try
        {
            if(policy.GetPropertyValue(id,effects?1:0,ref key,out var v)!=0)return null;
            // VT_EMPTY means the value was never set. VT_BOOL uses -1 for true.
            try{return v.Type switch{0=>-1,11=>(short)v.Data.ToInt64()!=0?1:0,18 or 19 or 3=>(int)(v.Data.ToInt64()&0xffffffff),_=>null};}
            finally{PropVariantClear(ref v);}
        }
        finally{Marshal.ReleaseComObject(policy);}
    }
    static bool SetPolicy(string id,bool effects,PropKey key,int value)
    {
        var policy=(IPolicy)new PolicyClass();
        try{var v=new Variant{Type=19,Data=value};return policy.SetPropertyValue(id,effects?1:0,ref key,ref v)==0;}
        finally{Marshal.ReleaseComObject(policy);}
    }
    static T Use<T>(string id,Func<IVolume,T> act)
    {
        var all=(IEnumerator)new EnumeratorClass();
        try
        {
            Marshal.ThrowExceptionForHR(all.GetDevice(id,out var device));
            var type=typeof(IVolume).GUID;
            Marshal.ThrowExceptionForHR(device.Activate(ref type,23,IntPtr.Zero,out var o));
            try{return act((IVolume)o);}
            finally{Marshal.ReleaseComObject(o);Marshal.ReleaseComObject(device);}
        }
        finally{Marshal.ReleaseComObject(all);}
    }
    /// The default device, or null when Windows has none. role 0 is the general default, 2 is the one for calls.
    [DllImport("advapi32.dll",CharSet=CharSet.Unicode,SetLastError=true)] static extern IntPtr OpenSCManagerW(string? machine,string? database,uint access);
    [DllImport("advapi32.dll",CharSet=CharSet.Unicode,SetLastError=true)] static extern IntPtr OpenServiceW(IntPtr manager,string name,uint access);
    [DllImport("advapi32.dll",SetLastError=true)] static extern bool QueryServiceStatus(IntPtr service,int[] status);
    [DllImport("advapi32.dll")] static extern bool CloseServiceHandle(IntPtr handle);
    /// Without its service Windows reports no devices instead of an error. Null means the state could not be read.
    public static bool? ServiceRunning()
    {
        var manager=OpenSCManagerW(null,null,1);
        if(manager==IntPtr.Zero)return null;
        var service=OpenServiceW(manager,"Audiosrv",4);
        try{var status=new int[7];return service!=IntPtr.Zero&&QueryServiceStatus(service,status)?status[1]==4:null;}
        finally{if(service!=IntPtr.Zero)CloseServiceHandle(service);CloseServiceHandle(manager);}
    }
    public static AudioDevice? Default(bool capture,int role=0)
    {
        var all=(IEnumerator)new EnumeratorClass();
        try
        {
            int code=all.GetDefaultAudioEndpoint(capture?1:0,role,out var device);
            if(code==unchecked((int)0x80070490))return null;
            Marshal.ThrowExceptionForHR(code);
            Marshal.ThrowExceptionForHR(device.GetId(out var id));
            Marshal.ThrowExceptionForHR(device.OpenPropertyStore(0,out var store));
            int rate=0,bits=0,channels=0;
            if(store.GetValue(ref Format,out var v)==0)
            {
                // A PROPVARIANT blob keeps its size first and the pointer second.
                if(v.Type==65&&(int)v.Data.ToInt64()>=16&&v.More!=IntPtr.Zero)
                {channels=Marshal.ReadInt16(v.More,2);rate=Marshal.ReadInt32(v.More,4);bits=Marshal.ReadInt16(v.More,14);}
                PropVariantClear(ref v);
            }
            int? volume=null;bool? muted=null;
            try{(volume,muted)=(ReadVolume(id),ReadMute(id));}catch{ }
            var effects=Policy(id,true,EffectsOff);var exclusive=Policy(id,false,Exclusive);
            var info=new AudioDevice(id,capture,Text(store,Friendly),Text(store,Card),Text(store,Bus),rate,bits,channels,volume,muted,
                effects==null?null:effects==1,exclusive==null?null:exclusive!=0);
            Marshal.ReleaseComObject(store);Marshal.ReleaseComObject(device);
            return info;
        }
        finally{Marshal.ReleaseComObject(all);}
    }
    // Hardware rounds the level to its own steps. Steps of five keep one state on both sides of a write.
    static int ReadVolume(string id)=>Use(id,v=>{Marshal.ThrowExceptionForHR(v.GetScalar(out var s));return (int)Math.Round(s*20)*5;});
    static bool ReadMute(string id)=>Use(id,v=>{Marshal.ThrowExceptionForHR(v.GetMute(out var m));return m;});
    static readonly Guid Origin=new("9f1c7c55-9f0b-4b43-8d0a-0f2f5b1b7a10");

    // Windows answers with a positive code when the device already had the requested state. Only negative codes are errors.
    public static SystemOption Volume(AudioDevice d)=>new("Audio/Volume/"+d.Id,"Devices",d.Capture?"Microphone":"Headphones and speakers",d.Capture?"Microphone level":"Volume",d.Capture?"Nivelul microfonului":"Volum",
        "Start with 85% and run the microphone test. Choose 100% if you are too quiet and 70% if your voice is distorted.",
        "Începe cu 85% și rulează testul microfonului. Alege 100% dacă ești auzit prea încet și 70% dacă vocea este distorsionată.",
        "Core Audio  →  IAudioEndpointVolume","https://learn.microsoft.com/en-us/windows/win32/api/endpointvolume/nn-endpointvolume-iaudioendpointvolume",
        [new("70","70%","70%"),new("85","85%","85%"),new("100","100%","100%")],()=>ReadVolume(d.Id).ToString(),Effect:"Immediate",Unit:"%",
        Direct:v=>int.Parse(v) is >=0 and <=100&&Use(d.Id,x=>{var o=Origin;return x.SetScalar(int.Parse(v)/100f,ref o)>=0;}));
    public static SystemOption Mute(AudioDevice d)=>new("Audio/Mute/"+d.Id,"Devices",d.Capture?"Microphone":"Headphones and speakers",d.Capture?"Microphone muted in Windows":"Playback muted in Windows",d.Capture?"Microfon oprit în Windows":"Sunet oprit în Windows",
        "This device is muted in Windows, so every app gets silence.","Dispozitivul este pus pe mut în Windows, deci nicio aplicație nu are sunet.",
        "Core Audio  →  IAudioEndpointVolume","https://learn.microsoft.com/en-us/windows/win32/api/endpointvolume/nn-endpointvolume-iaudioendpointvolume",
        [new("0","Sound on","Sunet pornit"),new("1","Muted","Pe mut")],()=>ReadMute(d.Id)?"1":"0",Advice:"0",Effect:"Immediate",
        Direct:v=>v is "0" or "1"&&Use(d.Id,x=>{var o=Origin;return x.SetMute(v=="1",ref o)>=0;}));
    public static SystemOption Effects(AudioDevice d)=>new("Audio/Effects/"+d.Id,"Devices",d.Capture?"Microphone":"Headphones and speakers",d.Capture?"Microphone enhancements":"Sound enhancements",d.Capture?"Îmbunătățiri pentru microfon":"Îmbunătățiri de sunet",
        d.Capture?"Driver effects such as noise suppression. Turn off if your voice crackles, fades or sounds robotic, or if your call app already cleans the sound.":
            "Driver effects such as bass boost or virtual surround. Turn off for unprocessed sound, or if you hear crackling, echo or uneven volume.",
        d.Capture?"Efecte ale driverului, precum reducerea zgomotului. Dezactivează dacă vocea pocnește, dispare sau sună robotic ori dacă aplicația de apel curăță deja sunetul.":
            "Efecte ale driverului, precum accentuarea basului sau sunetul spațial. Dezactivează pentru sunet neprelucrat sau dacă auzi pocnituri, ecou ori volum inegal.",
        "PKEY_AudioEndpoint_Disable_SysFx","https://learn.microsoft.com/en-us/windows/win32/coreaudio/pkey-audioendpoint-disable-sysfx",
        [new("0","On","Activ"),new("1","Off","Inactiv")],()=>Policy(d.Id,true,EffectsOff) is int n?(n==1?"1":"0"):null,Effect:"App",
        Direct:v=>v is "0" or "1"&&SetPolicy(d.Id,true,EffectsOff,int.Parse(v)));
    public static SystemOption ExclusiveMode(AudioDevice d)=>new("Audio/Exclusive/"+d.Id,"Devices",d.Capture?"Microphone":"Headphones and speakers","Exclusive control by apps","Control exclusiv al aplicațiilor",
        "An app with exclusive control can silence the others or change the level. Turn off if sound disappears when one app starts. Keep on for music players and recording software that use exclusive mode.",
        "O aplicație cu acces exclusiv le poate opri pe celelalte sau poate schimba nivelul. Dezactivează dacă sunetul dispare la pornirea unei aplicații. Păstrează activ pentru playere și programe de înregistrare care folosesc modul exclusiv.",
        "Sound panel  →  Advanced","https://learn.microsoft.com/en-us/windows/win32/coreaudio/exclusive-mode-streams",
        [new("0","Not allowed","Nepermis"),new("1","Allowed","Permis")],()=>Policy(d.Id,false,Exclusive) is int n?(n==0?"0":"1"):null,Effect:"App",
        Direct:v=>v is "0" or "1"&&SetPolicy(d.Id,false,Exclusive,int.Parse(v)));
    internal static readonly AudioDevice[] Samples=[
        new("demo-out",false,"Headphones (USB Headset)","USB Headset","USB",48000,16,2,60,false,false,true),
        new("demo-in",true,"Microphone (USB Headset)","USB Headset","USB",48000,16,1,40,true,false,true)];
    /// Any option by its saved name. The device part only fills the identifier.
    internal static SystemOption? Named(string id)
    {
        var parts=id.Split('/',3);
        if(parts.Length!=3||parts[0]!="Audio")return null;
        var d=new AudioDevice(parts[2],parts[2].StartsWith("{0.0.1.")||parts[2]=="demo-in","","","",0,0,0,null,null,null,null);
        return parts[1] switch{"Volume"=>Volume(d),"Mute"=>Mute(d),"Effects"=>Effects(d),"Exclusive"=>ExclusiveMode(d),_=>null};
    }
}
