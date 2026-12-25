#if QA
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace Luma;

static partial class Quality
{
    static void OptionChecks()
    {
        var ids=new HashSet<string>();var plan=Guid.NewGuid();
        var sound=AudioDevices.Samples.SelectMany(d=>new[]{AudioDevices.Volume(d),AudioDevices.Mute(d),AudioDevices.Effects(d),AudioDevices.ExclusiveMode(d)});
        foreach(var o in SystemOptions.All.Append(SystemOptions.Usb(plan)).Append(SystemOptions.Pcie(plan)).Append(LiveInput.PointerSpeed).Concat(sound))
        {
            Test(ids.Add(o.Id)&&o.Id.Length<=120,"option id "+o.Id);
            Test(o.En!=""&&o.Ro!=""&&o.InfoEn.Length>20&&o.InfoRo.Length>20&&o.Page is "Protect" or "Devices","option text "+o.Id);
            Test(Uri.TryCreate(o.Source,UriKind.Absolute,out var u)&&u.Scheme=="https","option source "+o.Id);
            Test(o.Command==null!=(o.Direct==null),"one way to write "+o.Id);
            Test(o.Choices.Length>0&&o.Choices.Select(c=>c.Value).Distinct().Count()==o.Choices.Length&&(o.Advice==null||o.Choices.Any(c=>c.Value==o.Advice)),"option choices "+o.Id);
            Test(o.Advice==null||o.IsGood(o.Advice)&&!o.Caution,"advice "+o.Id);
            Test(o.Effect is "Immediate" or "Restart" or "App","option effect "+o.Id);
            foreach(var bad in new[]{"","1 & calc","\"","-1","1000","C:\\x\\pagefile.sys 1 1","none","custom","auto\" /f & calc"})
                Test(!o.CanWrite(bad)||o.Direct!=null&&SystemOptions.IsNumber(bad),"rejects "+bad+" in "+o.Id);
        }
        Test(SystemOptions.DecodePages([@"?:\pagefile.sys"])=="auto"&&SystemOptions.DecodePages([])=="none"&&SystemOptions.DecodePages(null)=="none"&&SystemOptions.DecodePages([""])=="none","page file modes");
        Test(SystemOptions.DecodePages([@"C:\pagefile.sys 1024 4096"])==@"C:\pagefile.sys 1024 4096"&&SystemOptions.DecodePages([@"C:\pagefile.sys"])==@"C:\pagefile.sys 0 0"&&SystemOptions.DecodePages([@"C:\other.sys 1 1"])=="custom","fixed page file");
        Test(SystemOptions.PageCommand(@"C:\pagefile.sys 16 16|D:\pagefile.sys 0 0")!.Contains(@"/d ""C:\pagefile.sys 16 16\0D:\pagefile.sys 0 0"" /f")&&SystemOptions.PageCommand("none")==null,"page file command");
        var pages=SystemOptions.All.First(o=>o.Id=="System/PageFile");
        Test(pages.IsGood("auto")&&pages.IsGood(@"C:\pagefile.sys 0 0")&&!pages.IsGood("none")&&!pages.IsGood(@"C:\pagefile.sys 800 800")&&!pages.IsGood("custom"),"page file advice");
        var dump=SystemOptions.All.First(o=>o.Id=="System/CrashDump");
        Test(dump.IsGood("7")&&dump.IsGood("1")&&!dump.IsGood("0")&&!dump.IsGood("absent"),"dump advice");
        var protect=SystemOptions.All.First(o=>o.Id=="System/Protection");
        Test(protect.CanWrite("1")&&!protect.CanWrite("0"),"protection is never turned off here");
        Test(Elevated.Arguments(["a","b"])=="/d /c \"a & b\"","one prompt for several commands");
        Test(Elevated.Arguments(SystemOptions.All.Where(o=>o.Advice!=null).Select(o=>o.Command!(o.Advice!)!)).Length<8000,"command length");
        Test(AudioDevices.Named("Audio/Mute/{0.0.1.00000000}.{x}")?.En.StartsWith("Microphone")==true&&AudioDevices.Named("Audio/Other/x")==null&&AudioDevices.Named("x")==null,"saved sound option");

        var state=new Dictionary<string,string>{["a"]="0",["b"]="1"};
        Task<string?> Read(string id)=>Task.FromResult<string?>(state[id]);
        string[] Run(AdjustmentLog log,Func<bool> act,params (string,string,string)[] list)=>log.ExecuteAll(list,Read,()=>Task.FromResult(act())).GetAwaiter().GetResult();
        var log=new AdjustmentLog(null);
        Test(Run(log,()=>{state["a"]="1";return true;},("a","0","1"),("b","1","0")).SequenceEqual(["Applied","Failed"])&&log.Items.Count==2,"partial batch is reported per value");
        Test(log.Recent("a","1")?.Before=="0"&&log.Recent("b","1")==null,"batch restore source");
        Test(Run(log,()=>throw new Exception(),("a","0","1")).SequenceEqual(["Conflict"])&&log.Items.Count==2,"batch conflict starts nothing");
        Test(Run(log,()=>true,("a","1","0"),("a","1","0")).SequenceEqual(["Blocked","Blocked"])&&Run(log,()=>true).Length==0,"invalid batch");
        for(int i=0;i<520;i++){var v=state["a"];Run(log,()=>{state["a"]=v=="1"?"0":"1";return true;},("a",v,v=="1"?"0":"1"));}
        Test(log.Items.Count==500,"log limit");
    }
    static void DeviceChecks()
    {
        foreach(int hz in new[]{125,500,1000,8000})
        {
            var m=new RateMeter();double t=1;
            for(int part=0;part<3;part++){for(int i=0;i<hz;i++)m.Add(t+=1d/hz);t+=0.7;}
            Test(m.Standard==hz&&Math.Abs(m.Average-hz)<=hz*0.02,"report rate "+hz+" "+m.Best+" "+m.Average);
        }
        var slow=new RateMeter();slow.Add(1);slow.Add(1.01);Test(slow.Best==0&&slow.Average==0&&slow.Standard==0,"too few reports");
        var b=new BounceMeter(0.045);
        b.Down(0,1);b.Up(0,1.08);b.Down(0,1.2);b.Up(0,1.25);Test(b.Presses==2&&b.Bounces==0,"normal double click");
        b.Down(0,1.262);b.Up(0,1.3);Test(b.Presses==3&&b.Bounces==1,"worn switch");
        b.Down(1,2);b.Down(2,2);b.Down(1,2.03);b.Down(3,2.1);Test(b.MostHeld==3&&b.Presses==6&&b.Held==3,"keys together, repeat ignored");
        b.Release();Test(b.Held==0,"focus lost");

        byte[] Mouse(int buttons,int x){var d=new byte[48];BitConverter.GetBytes((ushort)buttons).CopyTo(d,28);BitConverter.GetBytes(x).CopyTo(d,36);return d;}
        byte[] Key(int code,int flags){var d=new byte[48];d[0]=1;BitConverter.GetBytes((ushort)code).CopyTo(d,24);BitConverter.GetBytes((ushort)flags).CopyTo(d,26);return d;}
        var r=new RateMeter();var s=new BounceMeter(0.045);
        Shell.Parse(Mouse(0,3),true,1,r,s);Shell.Parse(Mouse(1,0),true,1.1,r,s);Shell.Parse(Mouse(2,0),true,1.2,r,s);Shell.Parse(Key(30,0),true,1.3,r,s);
        Test(r.Reports==1&&s.Presses==1&&s.Held==0,"mouse reports");
        var k=new BounceMeter(0.025);
        Shell.Parse(Key(30,0),false,1,r,k);Shell.Parse(Key(29,0),false,1,r,k);Shell.Parse(Key(29,2),false,1,r,k);Shell.Parse(Key(255,0),false,1,r,k);Shell.Parse(Key(30,1),false,1.1,r,k);
        Test(k.MostHeld==3&&k.Held==2,"left and right keys differ, overrun ignored");

        Test(InputDevices.Hardware(@"\\?\HID#VID_046D&PID_C08B&MI_00#7&1#{x}")=="046D:C08B"&&InputDevices.Hardware(@"\\?\HID#{00001812-0000-1000-8000-00805f9b34fb}_Dev_VID&02046d_PID&b025_REV&0013#8&1#{x}")=="046D:B025","hardware id");
        Test(InputDevices.LinkOf(@"\\?\HID#{00001124-0000&x")=="Bluetooth"&&InputDevices.LinkOf(@"\\?\ACPI#PNP0303#4")=="PS/2"&&InputDevices.LinkOf(@"\\?\HID#VID_1")=="USB","link");

        short[] Voice(double loud,double noise,double seconds=5)
        {
            var random=new Random(4);var a=new short[(int)(SoundTests.Rate*seconds)];
            for(int i=0;i<a.Length;i++)
            {
                double talk=i/(SoundTests.Rate/2)%2==0?Math.Sin(i*0.05)*loud:0;
                a[i]=(short)Math.Clamp((talk+(random.NextDouble()*2-1)*noise)*32767,-32767,32767);
            }
            return a;
        }
        foreach(var (expected,samples) in new[]{("Good",Voice(.3,.002)),("Quiet",Voice(.002,.0001)),("Clipping",Voice(1.6,.002)),("Noisy",Voice(.05,.05)),("Silent",new short[SoundTests.Rate*5]),("Short",new short[4000])})
            Test(SoundTests.Judge(samples).Verdict==expected,"microphone "+expected+" "+SoundTests.Judge(samples));
        var tone=SoundTests.Tone(true,false);int left=0,right=0;
        for(int i=44;i+3<tone.Length;i+=4){left=Math.Max(left,Math.Abs((int)BitConverter.ToInt16(tone,i)));right=Math.Max(right,Math.Abs((int)BitConverter.ToInt16(tone,i+2)));}
        Test(BitConverter.ToInt32(tone,4)==tone.Length-8&&BitConverter.ToInt32(tone,40)==tone.Length-44&&left is >5000 and <7000&&right==0,"left tone");
    }
}
partial class Shell
{
    internal void CheckDevicePages(Action<string> click)
    {
        ConfirmInTest=_=>true;
        click(NameOf("Protect"));
        int wanted=Improvements().Count;
        Quality.Test(page=="Protect"&&wanted>=5,"improvements offered");
        ConfirmInTest=_=>false;click(L("Apply recommended","Aplică recomandările"));
        Quality.Test(Improvements().Count==wanted,"improvements canceled");
        ConfirmInTest=_=>true;click(L("Apply recommended","Aplică recomandările"));
        Quality.Test(Improvements().Count==0&&demoOptions["System/PageFile"]=="auto"&&demoOptions["System/Protection"]=="1","improvements applied");
        click(L("Page file","Fișier de paginare")+": "+L("Restore","Restaurare"));
        Quality.Test(demoOptions["System/PageFile"]==@"C:\pagefile.sys 800 800"&&Improvements().Count==1,"fixed page file restored");
        click(L("Fast Startup","Pornire rapidă")+": "+L("Restore","Restaurare"));
        Quality.Test(demoOptions["System/FastStartup"]=="1","fast startup restored");
        click(L("Keep Windows Update from replacing drivers","Windows Update nu înlocuiește driverele")+": "+L("On","Activ"));
        Quality.Test(demoOptions["System/DriverUpdates"]=="1","driver choice");
        click(NameOf("Backups"));
        Quality.Test(changes.Items.All(x=>Describe(x).Name!=x.Id),"every system change has a name");
        click(NameOf("Devices"));
        Quality.Test(page=="Devices"&&serviceLoad?.IsFaulted!=true,"devices page");
        click(L("Pointer speed","Viteza indicatorului")+": 10 / 20  ·  1:1");Quality.Test(demoOptions["Device/PointerSpeed"]=="10","pointer speed");
        click(L("Pointer speed","Viteza indicatorului")+": "+L("Restore","Restaurare"));Quality.Test(demoOptions["Device/PointerSpeed"]=="14","pointer speed restored");
        click(L("Microphone muted in Windows","Microfon oprit în Windows")+": "+L("Sound on","Sunet pornit"));Quality.Test(demoOptions["Audio/Mute/demo-in"]=="0","microphone unmuted");
        click(L("Microphone level","Nivelul microfonului")+": 85%");Quality.Test(demoOptions["Audio/Volume/demo-in"]=="85","microphone level");
        click(L("Keyboard","Tastatură"));
        Quality.Test(filter=="Keyboard","device filter");
        click(L("No Sticky Keys prompt from Shift","Fără mesajul Taste adezive la Shift")+": "+L("On","Activ"));
        Quality.Test(engine.Pending.ContainsKey("sticky-shortcut")||engine.Current["sticky-shortcut"]==engine.Index["sticky-shortcut"].Target(true),"keyboard choice waits for review");
        engine.Clear();filter="";
        foreach(string verdict in new[]{"Good","Quiet","Clipping","Noisy","Silent","Short"})Quality.Test(MicText(new(verdict,-3,-20,-60)).Length>20,"microphone text");
        search.Text=L("page file","paginare");
        layout.Measure(new Size(1120,760));layout.Arrange(new Rect(0,0,1120,760));layout.UpdateLayout();
        Quality.Test(page=="Search"&&Visuals(layout).OfType<TextBlock>().Any(t=>t.Text==L("Page file","Fișier de paginare")),"search finds a stability setting");
        search.Clear();ConfirmInTest=null;
    }
}
#endif
