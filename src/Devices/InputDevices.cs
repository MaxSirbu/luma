using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Luma;

sealed record InputDevice(bool Mouse,string Name,string Link);
static class InputDevices
{
    [StructLayout(LayoutKind.Sequential)] struct Item{public IntPtr Handle;public uint Type;}
    [DllImport("user32.dll",SetLastError=true)] static extern uint GetRawInputDeviceList([Out] Item[]? list,ref uint count,uint size);
    [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)] static extern uint GetRawInputDeviceInfoW(IntPtr device,uint command,[Out] char[]? data,ref uint size);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)] static extern SafeFileHandle CreateFileW(string name,uint access,uint share,IntPtr security,uint mode,uint flags,IntPtr template);
    [DllImport("hid.dll")] static extern bool HidD_GetProductString(SafeFileHandle device,byte[] text,uint length);
    [DllImport("hid.dll")] static extern bool HidD_GetManufacturerString(SafeFileHandle device,byte[] text,uint length);

    static string Text(Func<byte[],bool> read)
    {
        var data=new byte[252];
        if(!read(data))return "";
        var text=System.Text.Encoding.Unicode.GetString(data);int end=text.IndexOf('\0');
        return DeviceInventory.Clean(end<0?text:text[..end],80);
    }
    /// "HID#VID_046D&PID_C08B&MI_00#..." → "046D:C08B". Several interfaces of one device share it.
    internal static string Hardware(string path)
    {
        var part=path.Split('#').ElementAtOrDefault(1)?.ToUpperInvariant()??"";
        string Id(string mark){int i=part.IndexOf(mark,StringComparison.Ordinal);if(i<0)return "";var s=part[(i+mark.Length)..].TrimStart('_','&');s=mark.EndsWith("VID")&&s.Length>=6&&part.Contains("VID&")?s.Substring(2,4):s[..Math.Min(4,s.Length)];return s.Length==4&&s.All(char.IsAsciiHexDigit)?s:"";}
        string vendor=Id("VID"),product=Id("PID");
        return vendor!=""&&product!=""?vendor+":"+product:part;
    }
    internal static string LinkOf(string path)
    {
        var p=path.ToUpperInvariant();
        return p.Contains("{00001124-")||p.Contains("{00001812-")?"Bluetooth":p.Contains("VID_")?"USB":p.Contains("ACPI#")?"PS/2":"";
    }
    public static InputDevice[] Read()
    {
        uint count=0,size=(uint)Marshal.SizeOf<Item>();
        if(GetRawInputDeviceList(null,ref count,size)!=0||count>256)throw new IOException();
        var list=new Item[count];
        uint got=GetRawInputDeviceList(list,ref count,size);
        if(got==uint.MaxValue)throw new IOException();
        var found=new Dictionary<string,InputDevice>();
        foreach(var item in list.Take((int)got).Where(i=>i.Type<2))
        {
            uint length=0;GetRawInputDeviceInfoW(item.Handle,0x20000007,null,ref length);
            if(length is 0 or >1024)continue;
            var chars=new char[length];
            if(GetRawInputDeviceInfoW(item.Handle,0x20000007,chars,ref length)==uint.MaxValue)continue;
            var path=new string(chars).TrimEnd('\0');
            // Remote sessions and Windows itself add root devices that are not hardware.
            if(path.Contains("#ROOT#",StringComparison.OrdinalIgnoreCase)||path.Contains("RDP_",StringComparison.OrdinalIgnoreCase))continue;
            string name="";
            if(path.Contains("HID#",StringComparison.OrdinalIgnoreCase))
            {
                // No read or write access is requested, so Windows allows this for mice and keyboards.
                using var file=CreateFileW(path,0,3,IntPtr.Zero,3,0,IntPtr.Zero);
                if(!file.IsInvalid)
                {
                    name=Text(b=>HidD_GetProductString(file,b,(uint)b.Length));
                    var maker=Text(b=>HidD_GetManufacturerString(file,b,(uint)b.Length));
                    if(name!=""&&maker!=""&&!name.Contains(maker.Split(' ')[0],StringComparison.OrdinalIgnoreCase))name=maker+" "+name;
                }
            }
            bool mouse=item.Type==0;
            var id=(mouse?"M":"K")+Hardware(path);
            if(!found.TryGetValue(id,out var old)||old.Name==""&&name!="")found[id]=new(mouse,name,LinkOf(path));
        }
        return found.Values.OrderBy(d=>d.Name=="").ThenBy(d=>d.Name).ToArray();
    }
}
