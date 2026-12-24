using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Luma;

public static partial class StoragePage
{
    private static int active;
    public static bool IsBusy => Volatile.Read(ref active) != 0;

    // Session-only results. No file names, user profile paths or drive labels are retained.
    private static Snapshot? current;
    private static char lastSelection;
    private static Dictionary<string,long> baseline = new(StringComparer.OrdinalIgnoreCase);

    public static FrameworkElement Build(bool ro,bool demo,Action<string> log) => new View(ro,demo,log).Root;

    private sealed class View
    {
        private const string Text = "#F1F5FB", Muted = "#A7B4C5", Dark = "#101419", Panel = "#191F27",
            Line = "#2A333F", Mint = "#69E3C0", Blue = "#8EBDFE", Amber = "#F7C37D", Slate = "#28323E", Purple = "#B6A5FF";
        private static readonly Dictionary<string,Brush> Colors = new();
        private static Brush B(string s)
        {
            if (!Colors.TryGetValue(s,out var ink))
            {
                ink = (Brush)new BrushConverter().ConvertFromString(s)!;
                ink.Freeze();
                Colors.Add(s,ink);
            }
            return ink;
        }

        internal StackPanel Root { get; } = new();
        private readonly bool ro, demo;
        private readonly Action<string> log;
        private readonly CultureInfo locale;
        private Snapshot? data;
        private char selected;
        private int age = 7;
        private CancellationTokenSource? running;
        private Route? preview;
        private string info = "";
        private string L(string en,string romanian) => ro ? romanian : en;
        private string S(long amount) => Size(amount,ro);
        private string Count(long n) => n.ToString("N0",locale);
        private string Percent(double ratio) => (ratio * 100).ToString("0.0",locale) + "%";
        private Volume? Selected => data?.Volumes.FirstOrDefault(x=>x.Letter == selected);

        internal View(bool ro,bool demo,Action<string> log)
        {
            this.ro = ro; this.demo = demo; this.log = log;
            locale = CultureInfo.GetCultureInfo(ro ? "ro-RO" : "en-US");
            data = demo ? Sample() : current;
            selected = demo ? 'C' : lastSelection;
            Root.Unloaded += (_,_) => running?.Cancel();
            Render();
        }

        private static TextBlock T(string t,double size=14,string color=Text,bool bold=false,double after=0) => new()
        {
            Text=t, TextWrapping=TextWrapping.Wrap, Foreground=B(color), FontSize=size,
            FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal, Margin=new Thickness(0,0,0,after),
            VerticalAlignment=VerticalAlignment.Center
        };
        private static StackPanel V(params UIElement[] children)
        {
            var panel = new StackPanel();
            foreach (var child in children) panel.Children.Add(child);
            return panel;
        }
        private static FrameworkElement Icon(string glyph,string color=Mint)
        {
            var t = T(glyph,18,color);
            t.FontFamily=new FontFamily("Segoe MDL2 Assets");
            t.TextWrapping=TextWrapping.NoWrap;
            return new Border { Child=t, Padding=new Thickness(10), CornerRadius=new CornerRadius(9),
                VerticalAlignment=VerticalAlignment.Top, Background=B("#233139") };
        }
        private static Border Card(UIElement content,double padding=16,string color=Panel,string edge=Line,double after=10) => new()
        {
            Background=B(color),BorderBrush=B(edge),BorderThickness=new Thickness(1),Padding=new Thickness(padding),
            CornerRadius=new CornerRadius(13),Margin=new Thickness(0,0,0,after),Child=content
        };
        private static Border Gap(UIElement child,double top=0,double bottom=0) => new()
            { Child=child,Margin=new Thickness(0,top,0,bottom) };
        private static DockPanel Row(UIElement fill,FrameworkElement? right=null,FrameworkElement? left=null)
        {
            var panel = new DockPanel();
            if (left!=null) { DockPanel.SetDock(left,Dock.Left); left.Margin=new Thickness(0,0,14,0); panel.Children.Add(left); }
            if (right!=null) { DockPanel.SetDock(right,Dock.Right); right.Margin=new Thickness(12,0,0,0); panel.Children.Add(right); }
            panel.Children.Add(fill);
            return panel;
        }
        private static WrapPanel Flow(params FrameworkElement[] kids)
        {
            var panel = new WrapPanel{Margin = new Thickness(0,0,-7,-7)};
            foreach (var child in kids)
            {
                child.Margin=new Thickness(0,0,7,7);
                panel.Children.Add(child);
            }
            return panel;
        }
        private static Button Btn(string title,Action? onClick,bool main=false,bool enabled=true)
        {
            var button = new Button {Content=title,IsEnabled=enabled,Background=B(main?Mint:Slate),
                Foreground=B(main?Dark:Text),Padding=new Thickness(13,8,13,8),VerticalAlignment=VerticalAlignment.Center};
            if (onClick!=null) button.Click+=(_,e)=>{e.Handled=true;onClick();};
            return button;
        }
        private static UniformGrid Columns(params UIElement[] kids)
        {
            var grid = new UniformGrid {Columns=kids.Length,Rows=1,Margin=new Thickness(-5,0,-5,0)};
            foreach (var kid in kids) grid.Children.Add(new Border { Child=kid,Margin=new Thickness(5,0,5,0) });
            return grid;
        }
        private static FrameworkElement Meter(double amount,string color,double height=7)
        {
            double n = Math.Clamp(amount,0,1);
            var bar = new Grid { Height=height };
            bar.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(n,GridUnitType.Star)});
            bar.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1-n,GridUnitType.Star)});
            bar.Children.Add(new Border {Background=B(color),CornerRadius=new CornerRadius(height/2)});
            return new Border {Background=B("#303D4B"),CornerRadius=new CornerRadius(height/2),Child=bar};
        }
        private static FrameworkElement Heading(string label) => Gap(T(label,17,Text,true),10,12);

        private void Render()
        {
            var body=Root.Children;
            body.Clear();
            var note = data == null
                ? L("Check fixed local drives and estimate temporary data. Scanning reads metadata only.",
                    "Verifică unitățile locale fixe și estimează datele temporare. Scanarea citește doar metadate.")
                : (demo ? L("Sample","Exemplu") : L("Last scan","Ultima scanare")) + "    " +
                  data.At.ToString(ro?"dd.MM.yyyy  HH:mm":"yyyy-MM-dd  HH:mm",CultureInfo.InvariantCulture) +
                  "    ·    " + L("Fixed local volumes","Volume locale fixe");
            var actions = running!=null
                ? Btn(L("Cancel","Anulează"),()=>running?.Cancel())
                : Btn(demo ? L("Reload sample","Reîncarcă exemplul") :
                    data == null ? L("Scan storage","Scanează stocarea") : L("Scan again","Scanează din nou"),()=>_=Start(),true);
            body.Add(Gap(Row(T(note,14,Muted),actions),0,15));
            if (info!="") body.Add(Card(T(info,13,Blue),13,"#1B2837"));
            if (running != null)
            {
                body.Add(Card(T(L("Reading volume, Recycle Bin and cache metadata…","Se citesc datele despre volume, Coș și memoria cache…"),14,Mint)));
                return;
            }
            if (data == null)
            {
                body.Add(Card(Row(V(T(L("A local space review","Analiza spațiului local"),17,Text,true,7),
                    T(L("See free space and Recycle Bin totals on each fixed drive. Luma also estimates local temporary files, DirectX shader cache and Explorer thumbnails for this user.",
                        "Vezi spațiul liber și conținutul Coșului pentru fiecare unitate fixă. Luma estimează și fișierele temporare locale, memoria cache pentru shadere DirectX și miniaturile Explorer ale utilizatorului curent."),14,Muted,false,10),
                    T(L("The scan skips network drives, links and cloud placeholders. Luma never deletes files. You decide what to remove in Windows.",
                        "Scanarea omite unitățile de rețea, legăturile și substituenții din cloud. Luma nu șterge fișiere. Tu alegi ce elimini în Windows."),13,Mint)),left:Icon("\uEDA2"))));
            }
            else if (Selected is Volume v)
            {
                var tabs = new WrapPanel();
                foreach (var volume in data.Volumes)
                {
                    string label = volume.Name + (volume.Windows ? "   Windows" : "") + "    ·    " + S(volume.Available) + L(" free"," liber");
                    var pick = Btn(label,()=>
                    {
                        selected=volume.Letter;
                        if (!demo) lastSelection=selected;
                        preview=null; info=""; Render();
                    },volume.Letter==selected);
                    pick.Margin=new Thickness(0,0,8,9);
                    tabs.Children.Add(pick);
                }
                body.Add(tabs);
                body.Add(SpacePanel(v));
                if (data.Skipped>0)
                    body.Add(T(L("Excluded or unavailable drive letters    ","Unități excluse sau indisponibile    ")+data.Skipped,12,Muted,false,10));
                body.Add(Card(T(Recommendation(data,v,ro),13,v.Low?Amber:Mint),
                    13,v.Low?"#302921":"#152C2B",v.Low?"#493826":"#22423C"));
                body.Add(BinPanel(v));
                if (data.Profile==v.Letter) body.Add(Caches(data.Areas));
                else body.Add(Card(T(data.Profile is char c
                    ? L($"The local profile cache is on {c}:. Select that drive for category estimates.",
                        $"Memoria cache a profilului local se află pe {c}:. Selectează acea unitate pentru estimări.")
                    : L("Could not verify a standard local profile path. Cache estimates were skipped.",
                        "Nu s-a putut confirma calea standard a profilului local. Estimările pentru cache au fost omise."),13,Muted),13));
            }
            else body.Add(Card(T(L("No eligible fixed volumes could be read. Try Windows storage settings.",
                "Nu s-a putut citi niciun volum fix eligibil. Consultă setările de stocare Windows."),14,Amber)));

            body.Add(Heading(L("Windows cleanup & maintenance","Curățare și întreținere Windows")));
            body.Add(T(L("Review each action first. Cleanup decisions are made inside Windows and cannot be undone in Luma.",
                "Verifică fiecare acțiune. Deciziile de curățare se iau în Windows și nu pot fi anulate din Luma."),13,Muted,false,12));
            foreach (var route in new[]{Route.Cleanup,Route.Recommendations,Route.Sense,Route.Storage,Route.Apps,Route.Optimize})
            {
                if (route==Route.Cleanup && Selected==null) continue;
                body.Add(Tool(route));
            }
            if (data!=null)
                body.Add(Flow(Btn(L("Clear scan results","Șterge rezultatele scanării"),Clear)));
        }

        private FrameworkElement SpacePanel(Volume v)
        {
            var panel=V(
                Row(T(v.Name + (v.Windows ? L("   Windows volume","   Volumul Windows") : L("   Local volume","   Volum local")),17,Text,true),
                    T(Percent(v.Fraction) + L(" used"," utilizat"),14,v.Low?Amber:Blue,true)),
                Gap(Meter(v.Fraction,v.Low?Amber:Blue,11),14,14),
                Columns(T(L("Used","Ocupat") + "    " + S(v.Used),14,Text,true),
                    T(L("Free","Liber") + "    " + S(v.Free),14,Mint,true),
                    T(L("Capacity","Capacitate") + "    " + S(v.Size),14,Muted,true)));
            if(v.Free > v.Available+(double)MiB)
                panel.Children.Add(Gap(T(L("Available to this account    ","Disponibil pentru acest cont    ")+S(v.Available),13,Amber),10));
            if(!demo && baseline.TryGetValue(v.Key,out long before))
            {
                long delta = v.Available - before;
                panel.Children.Add(Gap(T(L("Available space since previous scan    ","Diferență de spațiu disponibil față de scanarea anterioară    ")+
                    (delta<0?"−":delta>0?"+":"")+S(Math.Abs(delta))+"    ·    "+
                    L("Includes all activity","Include toată activitatea"),12,Muted),10));
            }
            return Card(panel);
        }

        private FrameworkElement BinPanel(Volume v)
        {
            string amount = v.Recycle is Bin bin ? S(bin.Bytes) + "     ·     " + Count(bin.Count) + L(" items"," elemente") : L("Unavailable","Indisponibil");
            var panel = V(Row(V(T(Name(Route.Bin,ro)+"    /    "+v.Name,15,Text,true,5),
                    T(amount,14,v.Recycle==null?Amber:Muted)),
                Btn(L("Review…","Verifică…"),()=>Toggle(Route.Bin)),Icon("\uE74D",Blue)));
            if (preview==Route.Bin) panel.Children.Add(Confirmation(Route.Bin));
            var frame = Card(panel);
            if (v.Recycle != null) frame.ToolTip=Count(v.Recycle.Bytes)+ L(" bytes reported by Windows"," octeți raportați de Windows");
            return frame;
        }

        private FrameworkElement Caches(Stats[] stats)
        {
            var ages = new[]{1,7,30}.Select(n=>Btn(n+" "+(n==1?L("day","zi"):n==30?L("days","de zile"):L("days","zile")),
                ()=>{age=n;preview=null;Render();},n==age)).ToArray();
            var panel = V(Row(T(L("Local temporary data","Date temporare locale"),16,Text,true),Flow(ages)),
                Gap(T(L("Bars compare logical file sizes. The age filter applies to the Temp folder only.",
                    "Barele compară dimensiunile logice. Filtrul de vechime se aplică doar folderului Temp."),13,Muted),8,4));
            long max=Math.Max(1,stats.Max(x=>x.Bytes));
            foreach (var item in stats)
            {
                var (name,color) = item.Area switch
                {
                    Area.Temp => (L("Temporary files","Fișiere temporare"),Blue),
                    Area.Graphics => (L("DirectX shader cache","Cache pentru shadere DirectX"),Purple),
                    _ => (L("Explorer thumbnails","Miniaturi Explorer"),Mint)
                };
                bool usable = item.State is Coverage.Complete or Coverage.Limited;
                string label = item.State switch
                {
                    Coverage.Absent => L("Folder absent","Folder absent"),
                    Coverage.Unavailable => L("Unavailable","Indisponibil"),
                    _ => S(item.Bytes)
                };
                string status = usable ? Count(item.Files) + L(" files"," fișiere") : "";
                if (item.State==Coverage.Limited) status+="   ·   "+L("Partial scan","Scanare parțială");
                if (item.Ignored>0) status+="   ·   "+L("Skipped  ","Omise  ")+Count(item.Ignored);
                string extra = item.Area == Area.Temp && usable
                    ? L("Last modified at least ","Modificate acum cel puțin ") + age +
                        (age==1?L(" day ago"," zi"):age==30?L(" days ago"," de zile"):L(" days ago"," zile")) + "     " + S(item.Older(age))
                    : status;
                var section = V(Row(T(name,14,Text,true),T(label,14,usable?color:Muted,true)));
                if (usable)
                {
                    section.Children.Add(Gap(Meter(item.Bytes/(double)max,color),7,5));
                    section.Children.Add(T(item.Area==Area.Temp ? status+"    ·    "+extra : status,12,Muted));
                }
                section.ToolTip=@"%LOCALAPPDATA%\" + Relative(item.Area);
                panel.Children.Add(Gap(section,14));
            }
            panel.Children.Add(Gap(T(L("Estimates are bounded and can differ from space Windows can reclaim. Age does not prove a file is unused. Rebuilding caches can slow the next app launch.",
                "Estimările sunt limitate și pot diferi de spațiul recuperabil. Vechimea nu dovedește că un fișier este inutil. Refacerea cache-ului poate încetini următoarea pornire a aplicației."),13,Muted),15));
            return Card(panel);
        }

        private void Clear()
        {
            if (IsBusy) return;
            data=null; selected='\0'; preview=null; info="";
            if (!demo){current=null; baseline.Clear(); lastSelection='\0';}
            Render();
        }
        private void Toggle(Route route)
        {
            if (running != null) return;
            preview=preview==route?null:route;
            info="";Render();
        }
        private FrameworkElement Tool(Route route)
        {
            string hint=route switch
            {
                Route.Cleanup => L("Choose categories on ","Alege categoriile de pe ")+Selected?.Name,
                Route.Recommendations => L("Review suggestions on the Windows drive.","Verifică sugestiile pentru unitatea Windows."),
                Route.Sense => L("Check scheduled cleanup and retention rules.","Verifică programul de curățare și regulile de păstrare."),
                Route.Storage => L("Inspect the Windows category breakdown.","Consultă detaliile pe categorii din Windows."),
                Route.Optimize => L("Check drive maintenance and scheduling.","Verifică întreținerea unităților și programarea."),
                _ => L("Find large or rarely used apps.","Identifică aplicațiile mari sau folosite rar.")
            };
            string glyph = route switch {Route.Optimize=>"\uE90F",Route.Sense=>"\uE823",Route.Apps=>"\uE71D",
                Route.Cleanup=>"\uE74D",Route.Storage=>"\uEDA2",_=>"\uE9D9"};
            var panel=V(Row(V(T(Name(route,ro),15,Text,true,4),T(hint,13,Muted)),
                Btn(L("Review…","Verifică…"),()=>Toggle(route)),Icon(glyph)));
            if (preview==route) panel.Children.Add(Confirmation(route));
            return Card(panel);
        }
        private FrameworkElement Confirmation(Route route)
        {
            var subject=Selected;
            var target=Destination(route,subject?.Letter??'C');
            var result=T("",13,Amber);
            result.Visibility=Visibility.Collapsed;
            var open=Btn(L("Open in Windows  ↗","Deschide în Windows  ↗"),null,true,!demo);
            var cancel=Btn(L("Cancel","Anulează"),()=>Toggle(route));
            open.Click += async (_,_) =>
            {
                if (demo || !Root.IsLoaded || preview!=route || Interlocked.CompareExchange(ref active,1,0)!=0) return;
                open.IsEnabled=false;
                try
                {
                    if (route==Route.Cleanup)
                    {
                        if (subject==null || await Task.Run(()=>LocalVolume(subject.Letter)) != subject.Key ||
                            !Root.IsLoaded || !open.IsLoaded || preview!=route || !ReferenceEquals(subject,Selected))
                            throw new InvalidOperationException();
                    }
                    string file = target.Settings ? target.Action : ToolPath(target);
                    using var child = Process.Start(new ProcessStartInfo(file,target.Options)
                        { UseShellExecute=true,WorkingDirectory=Environment.SystemDirectory });
                    result.Text=L("Sent to Windows. Scan again after changes to compare available space.",
                        "Cererea a fost trimisă către Windows. Scanează din nou după modificări pentru a compara spațiul disponibil.");
                    try{log(L("Requested Windows tool  /  ","Instrument Windows solicitat  /  ")+Name(route,ro));}
                    catch {result.Text+=" "+L("History unavailable.","Istoric indisponibil.");}
                }
                catch
                {
                    result.Text=L("Could not verify the volume or open this Windows tool. Rescan or open Storage settings.",
                        "Nu s-a putut verifica volumul sau deschide instrumentul Windows. Scanează din nou sau deschide setările de stocare.");
                }
                finally
                {
                    Interlocked.Exchange(ref active,0);
                    open.IsEnabled=false;
                    cancel.Content=L("Close","Închide");
                    result.Visibility=Visibility.Visible;
                }
            };
            var panel=V(T(Guidance(route,ro,subject?.Name??""),13,Text,false,9),
                T(target.Action+(target.Options.Length>0?"  "+target.Options:""),12,Blue,false,11),
                Flow(cancel,open),Gap(result,7));
            if (demo) panel.Children.Add(Gap(T(L("Windows tools are disabled in the sample.","Instrumentele Windows sunt oprite în exemplu."),12,Muted),6));
            return Gap(Card(panel,13,"#141A22",Line,0),12);
        }
        private async Task Start()
        {
            if (demo)
            {
                data=Sample();selected='C';age=7;preview=null;info="";Render();return;
            }
            if (!Root.IsLoaded || Interlocked.CompareExchange(ref active,1,0)!=0)
            {
                info=L("A previous request is finishing. Try again shortly.","Cererea anterioară se încheie. Încearcă din nou în curând.");
                Render();return;
            }
            using var cancel=new CancellationTokenSource();
            running=cancel;preview=null;info="";
            try
            {
                Render();
                var snapshot=await Task.Run(()=>Scan(cancel.Token),cancel.Token);
                cancel.Token.ThrowIfCancellationRequested();
                baseline=current?.Volumes.ToDictionary(x=>x.Key,x=>x.Available,StringComparer.OrdinalIgnoreCase) ??
                    new Dictionary<string,long>(StringComparer.OrdinalIgnoreCase);
                data=current=snapshot;
                if (Selected==null) selected=data.Volumes.FirstOrDefault()?.Letter??'\0';
                lastSelection=selected;
            }
            catch (OperationCanceledException)
            {
                info=L("Scan cancelled. Previous results are unchanged.","Scanare anulată. Rezultatele anterioare rămân neschimbate.");
            }
            catch
            {
                info=L("Could not finish the scan. Previous results are unchanged.","Scanarea nu a putut fi finalizată. Rezultatele anterioare rămân neschimbate.");
            }
            finally
            {
                Interlocked.Exchange(ref active,0);running=null;Render();
            }
        }
    }
}
