using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace Luma;

sealed class Mark : FrameworkElement
{
    protected override void OnRender(DrawingContext d)
    {
        d.PushTransform(new ScaleTransform(ActualWidth/40,ActualHeight/40));
        d.DrawGeometry(new LinearGradientBrush(Color.FromRgb(137,255,213),Color.FromRgb(35,181,157),90),null,Geometry.Parse("M 2,31 L 15,5 Q 17,1 21,3 L 26,6 13,32 Q 11,36 7,34 Z"));
        d.DrawGeometry(new LinearGradientBrush(Color.FromRgb(83,203,225),Color.FromRgb(146,239,216),30),null,Geometry.Parse("M 15,36 L 27,12 37,31 Q 39,36 33,36 Z"));
        d.Pop();
    }
}
sealed class Waves : FrameworkElement
{
    protected override void OnRender(DrawingContext d)
    {
        var width=ActualWidth;var height=ActualHeight;
        d.PushClip(new RectangleGeometry(new Rect(0,0,width,height),14,14));
        d.PushTransform(new ScaleTransform(width/950,height/174));
        var glow=new RadialGradientBrush(Color.FromArgb(58,39,204,171),Colors.Transparent);
        d.DrawEllipse(glow,null,new Point(748,90),346,206);
        for(int x=406;x<950;x+=17)
            for(int y=9;y<174;y+=17)
                d.DrawEllipse(new SolidColorBrush(Color.FromArgb(46,138,210,211)),null,new Point(x,y),.75,.75);
        for(int i=0;i<47;i++)
        {
            var g=new StreamGeometry();
            using(var c=g.Open()){
                c.BeginFigure(new(325,170-i*1.05),false,false);
                c.BezierTo(new(465,175-i*3),new(497,230-i*4),new(635,109+i*0.64),true,false);
                c.BezierTo(new(758,1+i*5),new(771,16-i*2.2),new(973,132-i*3.8),true,false);
            }
            var brush=new LinearGradientBrush{StartPoint=new(0,0),EndPoint=new(1,0),GradientStops={
                new(Colors.Transparent,0),new(Color.FromArgb(85,52,203,177),.3),
                new(Color.FromArgb((byte)(210-i*2),110,255,211),.61),new(Color.FromArgb(132,74,157,248),1)}};
            d.DrawGeometry(null,new Pen(brush,i%8==0?1.3:.85),g);
        }
        d.Pop();d.Pop();
    }
}
sealed class Ring : FrameworkElement
{
    public double Fraction;
    public Brush Stroke=Brushes.White;
    protected override void OnRender(DrawingContext d)
    {
        var center=new Point(30,30);
        d.DrawEllipse(null,new Pen(new SolidColorBrush(Color.FromRgb(48,58,70)),5),center,26,26);
        if(Fraction<=0)return;
        double a=Math.Min(.999,Fraction)*Math.PI*2;
        var g=new StreamGeometry();
        using(var c=g.Open()){
            c.BeginFigure(new(30,4),false,false);
            c.ArcTo(new(30+26*Math.Sin(a),30-26*Math.Cos(a)),new(26,26),0,a>Math.PI,SweepDirection.Clockwise,true,false);
        }
        d.DrawGeometry(null,new Pen(Stroke,5){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round},g);
    }
}
sealed class Metrics
{
    [StructLayout(LayoutKind.Sequential)]
    struct Memory { public uint Size,Load;public ulong Total,Free,A,B,C,D,E; }
    [DllImport("kernel32.dll")]static extern bool GlobalMemoryStatusEx(ref Memory m);
    [DllImport("kernel32.dll")]static extern bool GetSystemTimes(out long idle,out long kernel,out long user);
    long total,idle;
    public string Win="Windows 11",Release="",Cpu="—",Gpu="—",Machine="—",Drive="C:",Board="—";
    public double Processor=-1,Used,Capacity,Disk,Size;
    public long Uptime;
    public Metrics(bool demo)
    {
        if(demo){Win="Windows 11 Pro";Release="24H2";Cpu="AMD Ryzen 7 7700X";Gpu="NVIDIA GeForce RTX 4070";Machine="STUDIO-PC";Board="Studio desktop";Processor=.23;Used=12.5;Capacity=32;Disk=534;Size=953;Uptime=258240000;return;}
        static string Reg(string path,string name,string fallback=""){
            try{using var k=Registry.LocalMachine.OpenSubKey(path);return k?.GetValue(name)?.ToString()?.Trim()??fallback;}catch{return fallback;}
        }
        Machine=Environment.MachineName;
        const string os=@"SOFTWARE\Microsoft\Windows NT\CurrentVersion";
        Win=Reg(os,"ProductName","Windows");
        if(Environment.OSVersion.Version.Build>=22000)Win=Win.Replace("Windows 10","Windows 11");
        Release=Reg(os,"DisplayVersion");
        Cpu=Reg(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0","ProcessorNameString","—");
        Board=Reg(@"HARDWARE\DESCRIPTION\System\BIOS","SystemProductName","—");
        const string disp=@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";
        try{
            using var key=Registry.LocalMachine.OpenSubKey(disp);
            var gpus=key?.GetSubKeyNames().Where(n=>int.TryParse(n,out _)).Select(n=>Reg(disp+"\\"+n,"DriverDesc")).Where(s=>s!="").Distinct().ToList();
            if(gpus?.Count>0)Gpu=string.Join("  /  ",gpus);
        }catch{}
        Drive=Path.GetPathRoot(Environment.SystemDirectory)!.TrimEnd('\\');
        Sample();
    }
    public void Sample()
    {
        Uptime=Environment.TickCount64;
        if(GetSystemTimes(out var i,out var k,out var u)){
            if(total>0 && k+u>total)Processor=Math.Clamp(1-(i-idle)/(double)(k+u-total),0,1);
            idle=i;total=k+u;
        }
        var m=new Memory{Size=(uint)Marshal.SizeOf<Memory>()};
        if(GlobalMemoryStatusEx(ref m)){Capacity=m.Total/1073741824d;Used=(m.Total-m.Free)/1073741824d;}
        try{var d=new DriveInfo(Drive);Size=d.TotalSize/1073741824d;Disk=Size-d.TotalFreeSpace/1073741824d;}catch{}
    }
}
partial class Shell
{
    Metrics? stats;
    readonly List<(Ring ring,TextBlock value,TextBlock label)> gauges=new();
    TextBlock uptime=new();
    Border Gauge(string title,string icon,string color)
    {
        var ring=new Ring{Width=60,Height=60,Stroke=B(color)};
        var canvas=new Grid{VerticalAlignment=VerticalAlignment.Center};
        canvas.Children.Add(ring);
        var sym=I(icon,21,color);sym.HorizontalAlignment=HorizontalAlignment.Center;canvas.Children.Add(sym);
        var val=T("—",26,Txt,true);var detail=T("",12,Muted);
        gauges.Add((ring,val,detail));
        return Box(Row(V(T(title,13,Muted,true),val,detail),Space(canvas,5)),pad:17);
    }
    void UpdateMetrics(bool sample=true)
    {
        if(stats==null || page!="Home")return;
        if(!demo&&sample)stats.Sample();
        void Show(int n,double v,string detail)
        {
            var (ring,val,label)=gauges[n];ring.Fraction=v;ring.InvalidateVisual();
            val.Text=v>=0?$"{v*100:0}%":"—";label.Text=detail;
        }
        Show(0,stats.Processor,demo?"16 "+L("logical cores","procesoare logice"):Environment.ProcessorCount+L(" logical CPUs"," procesoare logice"));
        Show(1,stats.Capacity>0?stats.Used/stats.Capacity:-1,$"{stats.Used:0.0} / {stats.Capacity:0.#} GiB");
        Show(2,stats.Size>0?stats.Disk/stats.Size:-1,$"{stats.Disk:0} / {stats.Size:0} GiB");
        var t=TimeSpan.FromMilliseconds(stats.Uptime);
        uptime.Text=$"{t.Days}"+L("d  ","z  ")+$"{t.Hours}h  {t.Minutes}m";
    }
    FrameworkElement Overview()
    {
        var m=stats??=new Metrics(demo);
        var hero=new Grid{MinHeight=174};
        hero.Children.Add(new Waves());
        var banner=V(H(I("\uE7F8",15,Mint),Space(T(m.Machine,12,Mint,true),9)),
            Space(T(m.Win,29,Txt,true),0,8,0,3),
            T($"{m.Release}    /    Build {engine.Build}    /    x64",13,Muted),
            Space(H(Primary(L("Explore profiles","Explorează profilurile"),()=>Go("Profiles")),Space(Btn(L("System health","Starea sistemului"),()=>Go("Health"),"#253840"),10)),0,17));
        banner.HorizontalAlignment=HorizontalAlignment.Left;banner.MaxWidth=480;
        hero.Children.Add(Space(banner,25,21,25,21));
        gauges.Clear();
        var meters=Columns(Gauge(L("CPU usage","Utilizare CPU"),"\uE950",Mint),
            Gauge(L("Memory","Memorie"),"\uE964",Blue),Gauge(L("Storage  ","Stocare  ")+m.Drive,"\uEDA2",Purple));
        var head=Row(Section(L("Resources","Resurse")),H(I("\uE915",12,Mint),Space(T(prefs.Live?L("Live  ·  2 s","În direct  ·  2 s"):L("Snapshot","Instantaneu"),12,Muted),6)));
        uptime=T("");
        FrameworkElement Detail(string label,UIElement value,bool last=false){
            var title=T(label,13,Muted);title.Width=105;
            var line=Box(Row(value,null,title),"Transparent",0,0,Line,0);
            line.Padding=new Thickness(0,11,0,11);line.BorderThickness=new Thickness(0,0,0,last?0:1);return line;
        }
        var specs=Box(V(T(L("Device details","Detalii dispozitiv"),17,Txt,true,5),
            Detail(L("Model","Model"),T(m.Board)),Detail(L("Processor","Procesor"),T(m.Cpu)),
            Detail(L("Graphics","Grafică"),T(m.Gpu)),Detail(L("Uptime","Timp activ"),uptime,true)));
        Button Link(string id,string desc,string color,string bg)
        {
            var b=Btn(Row(V(T(NameOf(id),14,Txt,true,2),T(desc,12,Muted)),Space(I("\uE76C",12),8),Space(IconBox(pages[id].icon,color,bg),0,0,13)),()=>Go(id),PanelBg,Txt,15);AutomationProperties.SetName(b,NameOf(id)+". "+desc);
            b.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            b.BorderBrush=B(Line);b.BorderThickness=new Thickness(1);b.Padding=new Thickness(15,13,15,13);b.Margin=new Thickness(0,0,0,9);return b;
        }
        var shortcuts=V(Link("Apps",L("Review installed software","Verifică aplicațiile instalate"),Blue,"#223043"),
            Link("Startup",L("Inspect what starts at sign-in","Vezi ce pornește la conectare"),Mint,Soft),
            Link("Personalization",L("Customize Start, Explorer and more","Personalizează Start, Explorer și altele"),Purple,"#302A45"));
        UpdateMetrics(false);if(prefs.Live&&!demo)timer.Start();
        var result=V(Box(hero,"#14242B",0,15,"#284044",4),head,meters,Space(Columns(specs,shortcuts),0,6));
        if(m.Size>0 && m.Disk>.9*m.Size)result.Children.Add(Notice(L("Less than 10% free on your system drive. Review storage in System health.","Mai puțin de 10% liber pe discul de sistem. Verifică stocarea în Starea sistemului."),true));
        return result;
    }
}
