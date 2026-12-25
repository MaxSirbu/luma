using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using System.Windows.Interop;
using System.Windows.Automation;

namespace Luma;

static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        var app=new Application();
        app.Resources.Source=new Uri("/Luma;component/Theme.xaml",UriKind.Relative);
#if QA
        return Quality.Run(args);
#else
        static bool Is(string a,string name)=>string.Equals(a,name,StringComparison.OrdinalIgnoreCase);
        bool verify=args.Length==1&&Is(args[0],"--verify"), demo=args.Length==1&&Is(args[0],"--demo");
        // A mistyped option must never open the live app in place of the simulation.
        if(args.Length>0&&!verify&&!demo)
        {
            MessageBox.Show("Unknown option. Use --demo or --verify. / Opțiune necunoscută. Folosește --demo sau --verify.","Luma");
            return 4;
        }
        if(verify)
        {
            try
            {
                var preview=new Shell(true);
                return preview.VerifyBundle()?0:2;
            }
            catch{return 3;}
        }
        Mutex? created=null;bool first;
        try{created=new Mutex(true,@"Local\Luma11_0B26E723_"+demo,out first);}
        catch(UnauthorizedAccessException){first=false;} // Held by an elevated Luma window.
        using var mutex=created;
        if(!first){MessageBox.Show("Luma is already open. / Luma este deja deschisă.");return 0;}
        try
        {
            var window=new Shell(demo);
            app.DispatcherUnhandledException+=(s,e)=>{
                MessageBox.Show("Luma stopped an operation. Check History and refresh before continuing.\n\nLuma a întrerupt o operațiune. Verifică istoricul și reîncarcă datele.\n\n"+e.Exception.Message,"Luma",MessageBoxButton.OK,MessageBoxImage.Warning);
                e.Handled=true;
            };
            return app.Run(window);
        }
        catch(Exception ex){MessageBox.Show(ex.Message,"Luma");return 1;}
#endif
    }
}
partial class Shell : Window
{
    const string Mint="#69E3C0", Txt="#F1F5FB", Muted="#A7B4C5", Sub="#90A1B6", Bg="#101419", PanelBg="#191F27", Line="#2A333F", Amber="#F7C37D", Blue="#8EBDFE", Purple="#B6A5FF",Soft="#1D3736";
    static readonly Dictionary<string,Brush> BrushesByName=new();
    static Brush B(string hex)
    {
        if(!BrushesByName.TryGetValue(hex,out var b)){b=(Brush)new BrushConverter().ConvertFromString(hex)!;b.Freeze();BrushesByName.Add(hex,b);}
        return b;
    }
    static TextBlock T(string s,double size=14,string color=Txt,bool bold=false,double bottom=0)=>new(){
        Text=s,FontSize=size,Foreground=B(color),FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,
        TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,bottom),VerticalAlignment=VerticalAlignment.Center};
    static TextBlock I(string glyph,double size=17,string color=Muted){
        var t=T(glyph,size,color);t.FontFamily=new FontFamily("Segoe MDL2 Assets");t.TextWrapping=TextWrapping.NoWrap;return t;
    }
    static StackPanel V(params UIElement[] kids){var p=new StackPanel();foreach(var k in kids)p.Children.Add(k);return p;}
    static StackPanel H(params UIElement[] kids){var p=V(kids);p.Orientation=Orientation.Horizontal;p.VerticalAlignment=VerticalAlignment.Center;return p;}
    static Border Box(UIElement child,string color=PanelBg,double pad=18,double radius=13,string edge=Line,double bottom=10)=>new(){
        Background=B(color),BorderBrush=B(edge),BorderThickness=new Thickness(edge=="Transparent"?0:1),
        Padding=new Thickness(pad),Child=child,CornerRadius=new CornerRadius(radius),Margin=new Thickness(0,0,0,bottom)};
    static Border Space(UIElement child,double left=0,double top=0,double right=0,double bottom=0)=>new(){Child=child,Margin=new Thickness(left,top,right,bottom)};
    static DockPanel Row(UIElement fill, UIElement? right=null, UIElement? left=null)
    {
        var p=new DockPanel();
        if(left!=null){DockPanel.SetDock(left,Dock.Left);p.Children.Add(left);}
        if(right!=null){DockPanel.SetDock(right,Dock.Right);p.Children.Add(right);}
        p.Children.Add(fill);return p;
    }
    static UniformGrid Columns(params UIElement[] kids)
    {
        var g=new UniformGrid{Rows=1,Columns=kids.Length,Margin=new Thickness(-6,0,-6,0)};
        foreach(var k in kids)g.Children.Add(Space(k,6,0,6));return g;
    }
    static Button Btn(object label,Action act,string bg="#28323E",string fg=Txt,double pad=15)
    {
        var b=new Button{Content=label,Background=B(bg),Foreground=B(fg),Padding=new Thickness(pad,9,pad,9),VerticalAlignment=VerticalAlignment.Center};
        b.Click+=(s,e)=>{e.Handled=true;act();};return b;
    }
    static Button Primary(string s,Action a)=>Btn(s,a,Mint,Bg);
    static Button IconBtn(string icon,string label,Action a)
    {
        var b=Btn(I(icon,16,Muted),a,"Transparent",Muted,10);
        b.ToolTip=label;AutomationProperties.SetName(b,label);return b;
    }
    static Border Badge(string s,string fg=Mint,string bg=Soft)
    {
        var b=Box(T(s,12,fg,true),bg,0,6,"Transparent",0);b.Padding=new Thickness(9,4,9,4);b.HorizontalAlignment=HorizontalAlignment.Left;b.VerticalAlignment=VerticalAlignment.Center;return b;
    }
    static Border IconBox(string glyph,string color=Mint,string bg=Soft,double sz=17)
    {
        var x=Box(I(glyph,sz,color),bg,10,10,"Transparent",0);x.VerticalAlignment=VerticalAlignment.Center;return x;
    }
    static Border Section(string s)=>Space(T(s,18,Txt,true),0,13,0,12);
    static Border Intro(string s)=>Space(T(s,14,Muted),0,0,0,19);
    static Border Notice(string s,bool warn=false)=>Box(T(s,13,warn?Amber:Mint),warn?"#302921":"#152C2B",14,10,warn?"#493826":"#22423C",13);
    static string PrefPath=>Path.Combine(Files.Root,"Preferences.json");
    readonly Engine engine;
    readonly bool demo;
    Prefs prefs=new();
    bool ro=>prefs.Ro;
    string L(string en,string romanian)=>ro?romanian:en;
    string page="Home",filter="",back="Home";
    DockPanel layout=new();
    StackPanel nav=new(), footer=new();
    Border rail=new(), logo=new(), topBar=new(), searchFrame=new();
    Grid searchBox=new();
    readonly Dictionary<string,(double Offset,string Group)> positions=new();
    readonly HashSet<string> expanded=new();
    bool compact;
    ScrollViewer scroll=new();
    TextBox search=new();
    TextBlock heading=new();
    Button review=new();
    bool changing;
    readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromSeconds(2)};
    readonly Dictionary<string,(string en,string ro,string icon)> pages=new(){
        ["Home"]=("Overview","Prezentare","\uE80F"),["Performance"]=("Performance","Performanță","\uE9D9"),
        ["Health"]=("System health","Starea sistemului","\uE95E"),["Stability"]=("Stability report","Raport de stabilitate","\uE9D2"),
        ["Protect"]=("Stability settings","Setări de stabilitate","\uEA18"),
        ["Storage"]=("Storage","Stocare","\uEDA2"),["Devices"]=("Devices","Dispozitive","\uE772"),["Services"]=("Services","Servicii","\uE90F"),
        ["Startup"]=("Startup","Pornire","\uE7E8"),["Apps"]=("Applications","Aplicații","\uE71D"),
        ["Updates"]=("App updates","Actualizări aplicații","\uE895"),["Debloat"]=("Debloat","Simplificare","\uE74D"),["OneDrive"]=("OneDrive","OneDrive","\uE753"),
        ["Privacy"]=("Privacy","Confidențialitate","\uE72E"),["Personalization"]=("Personalization","Personalizare","\uE790"),
        ["Favorites"]=("Favorites","Favorite","\uE734"),["Profiles"]=("Profiles","Profiluri","\uE8A9"),["Backups"]=("Backups","Copii de siguranță","\uE777"),["History"]=("History","Istoric","\uE81C"),
        ["Settings"]=("Settings","Setări","\uE713"),["Review"]=("Review changes","Verifică modificările","\uE8FD"),
        ["Search"]=("Search results","Rezultate","\uE721")};
    string NameOf(string p)=>ro?pages[p].ro:pages[p].en;
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd,int attrib,ref int val,int size);
    public Shell(bool demoMode=false,bool romanian=false)
    {
        demo=demoMode;
        if(!demo && File.Exists(PrefPath))try{prefs=Files.Load<Prefs>(PrefPath);}catch{}
        if(demo)prefs=new(romanian);
        if(prefs.RestorePoints is not ("Auto" or "Always" or "Never"))prefs=prefs with{RestorePoints="Auto"};
        Simulation? sim=null;
        if(demo)
        {
            sim=new();
            int n=0;
            foreach(var t in Catalog.All){if(n%5!=0)sim.Data[t.Id]=t.Target(n%3==0);n++;}
        }
        engine=new(sim);
        changes=new AdjustmentLog(demo?null:Path.Combine(Files.Root,"Operations.json"));
        library=new ProfileLibrary(demo?null:Path.Combine(Files.Root,"Profiles.json"));
        Title=demo?"Luma   /   Demo":"Luma";
        FontFamily=new FontFamily("Segoe UI");FontSize=14;
        Background=B(Bg);Foreground=B(Txt);
        Width=Math.Min(SystemParameters.WorkArea.Width*0.95,1280);
        Height=Math.Min(SystemParameters.WorkArea.Height*0.94,870);
        MinWidth=Math.Max(500,Math.Min(805,SystemParameters.WorkArea.Width-25));
        MinHeight=Math.Max(365,Math.Min(515,SystemParameters.WorkArea.Height-45));
        if(prefs.Landing is "Home" or "Profiles" or "Favorites" or "Personalization" or "Health")page=prefs.Landing;
        WindowStartupLocation=WindowStartupLocation.CenterScreen;
        UseLayoutRounding=true;
        SourceInitialized+=(s,e)=>{int yes=1;DwmSetWindowAttribute(new WindowInteropHelper(this).Handle,20,ref yes,4);};
        timer.Tick+=(s,e)=>UpdateMetrics();
        PreviewKeyDown+=(s,e)=>{
            if(e.Key==Key.K && Keyboard.Modifiers==ModifierKeys.Control){search.Focus();search.SelectAll();e.Handled=true;}
            if(e.Key==Key.Enter && search.IsKeyboardFocusWithin && page=="Search" && !AppsPage.IsBusy && !DrivePage.IsBusy)
            {
                var id=pages.Keys.FirstOrDefault(p=>p!="Search" && (MatchTerm(pages[p].en,search.Text.Trim())||MatchTerm(pages[p].ro,search.Text.Trim())));
                if(id!=null)Go(id);e.Handled=true;
            }
            if(e.Key==Key.Escape && search.Text!=""){search.Clear();e.Handled=true;}
        };
        Closing+=(s,e)=>{
            if(busyAdjustment||runningTool||DrivePage.IsBusy||AppsPage.IsBusy){e.Cancel=true;Tell(L("Wait for the system tool to finish.","Așteaptă finalizarea instrumentului."));return;}
            if(engine.Pending.Count>0 && !Ask(L("Discard pending changes and close?","Renunți la modificările în așteptare și închizi?")))e.Cancel=true;
        };
        Closed+=(s,e)=>timer.Stop();
        Frame();
    }
    internal bool VerifyBundle()
    {
        if(!demo)return false;
        if(DrivePage.SelfTest()<50 || AppsPage.SelfTest()<25 || StabilityPage.SelfTest()<50 || StoragePage.SelfTest()<50)return false;
        foreach(var item in pages.Keys)
        {
            Go(item,true);
            if(serviceLoad?.IsFaulted==true||checkupLoad?.IsFaulted==true)return false;
            layout.Measure(new Size(1100,770));layout.Arrange(new Rect(0,0,1100,770));layout.UpdateLayout();
        }
        return Catalog.All.Count>=80;
    }
    void Frame()
    {
        layout=new();Content=layout;compact=Width<1050;
        var side=new DockPanel();
        logo=Space(Brand(),compact?13:20,20,0,20);DockPanel.SetDock(logo,Dock.Top);side.Children.Add(logo);
        footer=new StackPanel();
        var bottom=Space(footer,7,4,7,10);DockPanel.SetDock(bottom,Dock.Bottom);side.Children.Add(bottom);
        nav=new(){Margin=new Thickness(12,0,12,5)};
        side.Children.Add(new ScrollViewer{Content=nav,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled});
        rail=Box(side,"#121820",0,0,Line,0);rail.Width=compact?64:230;rail.BorderThickness=new Thickness(0,0,1,0);
        DockPanel.SetDock(rail,Dock.Left);layout.Children.Add(rail);
        heading=T("",25,Txt,true);
        review=Btn("",()=>Go("Review"));
        search=new TextBox{Background=Brushes.Transparent,BorderThickness=new Thickness(0),Padding=new Thickness(0,6,0,6),FontSize=13};
        var hint=T(L("Search settings","Caută setări"),13,Sub);hint.IsHitTestVisible=false;
        searchBox=new Grid{Width=compact?111:154};searchBox.Children.Add(hint);searchBox.Children.Add(search);
        AutomationProperties.SetName(search,hint.Text);
        searchFrame=Box(H(Space(I("\uE721",14),0,0,10),searchBox,Badge("Ctrl K",Sub,"#242D38")),"#161D26",0,9,Line,0);
        searchFrame.Padding=new Thickness(11,2,5,2);searchFrame.VerticalAlignment=VerticalAlignment.Center;
        search.TextChanged+=(s,e)=>{
            hint.Visibility=search.Text.Length==0?Visibility.Visible:Visibility.Hidden;
            if(changing)return;
            if(page!="Search")back=page;
            Go(search.Text.Trim()==""?back:"Search",true);
        };
        topBar=Box(Row(heading,H(searchFrame,Space(IconBtn("\uE72C",L("Refresh","Actualizează"),()=>{engine.Refresh();checkup=null;micResult=null;Go(page,true);}),10,0,10),review)),Bg,0,0,Line,0);
        topBar.Padding=compact?new Thickness(16,13,16,13):new Thickness(29,19,29,19);topBar.BorderThickness=new Thickness(0,0,0,1);
        DockPanel.SetDock(topBar,Dock.Top);layout.Children.Add(topBar);
        scroll=new(){VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
        layout.Children.Add(scroll);
        layout.SizeChanged+=(_,e)=>{ if(e.WidthChanged||e.HeightChanged)Adapt(e.NewSize); };
        Go(page);
    }
    FrameworkElement Brand()
    {
        var mark=new Mark{Width=36,Height=36,ToolTip=demo?"Luma DEMO":"Luma"};
        return compact?mark:H(mark,Space(T("Luma",25,Txt,true),10),Space(Badge(demo?"DEMO":"1.1",Sub,"#202830"),11,3));
    }
    Thickness PageMargin()=>compact?new Thickness(16,17,16,28):new Thickness(29,23,29,35);
    void Adapt(Size size)
    {
        compact=size.Width<1050;
        rail.Width=compact?64:230;
        logo.Child=Brand();
        logo.Margin=new Thickness(compact?13:20,compact?12:20,0,compact?11:20);
        searchBox.Width=compact?115:154;
        topBar.Padding=compact?new Thickness(16,13,16,13):new Thickness(29,19,29,19);
        heading.FontSize=compact?21:25;
        if(scroll.Content is StackPanel panel)panel.Margin=PageMargin();
        // On a narrow scaled monitor retain enough layout space for multi-action cards.
        double available=size.Width-rail.Width-12;
        double factor=Math.Min(1,Math.Max(.55,available/770));
        scroll.LayoutTransform=factor<1?new ScaleTransform(factor,factor):Transform.Identity;
        DrawNav();
    }
    void DrawNav()
    {
        nav.Children.Clear();
        nav.Margin=new Thickness(compact?6:10,0,compact?5:10,5);
        footer.Children.Clear();
        foreach(string p in pages.Keys.TakeWhile(p=>p!="Review"))
        {
            var title=p switch{"Home"=>L("SYSTEM","SISTEM"),"Apps"=>L("MANAGE","ADMINISTRARE"),"Favorites"=>L("WORKSPACE","SPAȚIU DE LUCRU"),_=>""};
            if(title!="")
            {
                if(!compact)nav.Children.Add(Space(T(title,11,Sub,true),12,p=="Home"?0:12,0,7));
                else if(p!="Home")nav.Children.Add(new Border{Height=1,Background=B(Line),Margin=new Thickness(5,5,5,5)});
            }
            bool selected=page==p;
            var glyph=I(pages[p].icon,17,selected?Mint:Muted);
            var b=Btn(compact?glyph:H(glyph,Space(T(NameOf(p),14,selected?Mint:"#C0CCDB",selected),13)),()=>Go(p),selected?Soft:"Transparent",Txt,compact?7:13);
            b.HorizontalContentAlignment=compact?HorizontalAlignment.Center:HorizontalAlignment.Left;
            b.Height=layout.ActualHeight is >0 and <780?35:38;
            if(compact)b.ToolTip=NameOf(p);
            AutomationProperties.SetName(b,NameOf(p));
            (p=="Settings"?footer:nav).Children.Add(b);
        }
        ReviewCount();
    }
    void ReviewCount()
    {
        var count=engine.Pending.Count;
        review.Background=B(count>0?Mint:"#26303B");
        var color=count>0?Bg:Txt;
        review.Content=H(I("\uE8FD",15,color),Space(T(L("Review","Verifică")+"  ·  "+count,13,color,true),8));
        AutomationProperties.SetName(review,NameOf("Review")+" "+count);
    }
    internal void Go(string p,bool keepSearch=false,bool preserve=false)
    {
        if(busyAdjustment||DrivePage.IsBusy||AppsPage.IsBusy){if(!keepSearch)Tell(L("Please wait for the current operation.","Așteaptă finalizarea operațiunii."));return;}
        double old=scroll.VerticalOffset;
        string? focused=Keyboard.FocusedElement is Button active&&layout.IsAncestorOf(active)?FocusKey(active):null;
        if(p=="Services"&&preserve)serviceOffset=old;else serviceLimit=30;
        timer.Stop();
        double restoreOffset=0;
        bool remember=prefs.RememberPosition && page is "Privacy" or "Devices" or "Protect" or "Performance" or "Debloat" or "Personalization" or "Favorites" or "Settings" or "Profiles";
        if(page!=p)
        {
            if(remember)positions[page]=(old,filter);
            if(prefs.RememberPosition&&positions.TryGetValue(p,out var last)){filter=last.Group;restoreOffset=last.Offset;}
            else filter="";
        }
        if(p=="Home" && stats!=null && !demo)stats.Sample();
        if(!keepSearch && p!="Search"){changing=true;search.Clear();changing=false;}
        page=p;heading.Text=NameOf(page);
        DrawNav();
        var wrap=new StackPanel{Margin=PageMargin(),MaxWidth=1340};
        if(demo)wrap.Children.Add(Notice(L("Demo  /  Simulated data. No system changes.","Demo  /  Date simulate. Sistemul nu va fi modificat.")));
        if(engine.Elevated)wrap.Children.Add(Notice(L("Run Luma as a standard user to edit settings.","Pornește Luma fără drepturi de administrator pentru a modifica setările."),true));
        if(engine.Build<22000)wrap.Children.Add(Notice(L("Requires Windows 11.","Necesită Windows 11."),true));
        FrameworkElement content=p switch{
            "Home"=>Overview(),"Services"=>Services(),"Health"=>Health(),"Profiles"=>Profiles(),
            "Settings"=>Settings(),"History"=>History(),"Backups"=>BackupsPage(),"Storage"=>StoragePage.Build(ro,demo,Log),"Review"=>Review(),
            "Protect"=>ProtectPage(),"Devices"=>DevicesPage(),
            "Apps" or "Updates" or "OneDrive" when runningTool=>Notice(L("A Windows tool is running. Wait for it to finish.","Un instrument Windows rulează. Așteaptă să termine."),true),
            "Apps" or "Updates" or "Startup" or "OneDrive" when engine.Elevated||engine.Build<22000=>Notice(L("This module is unavailable in this session.","Acest modul nu este disponibil în sesiunea curentă."),true),
            "Apps"=>AppsPage.Build(ro,demo,Log),"Startup"=>AppsPage.BuildStartup(ro,demo,Log),
            "Updates"=>AppsPage.BuildUpdates(ro,demo,Log),"Stability"=>StabilityPage.Build(ro,demo,Log),
            "OneDrive"=>DrivePage.Build(ro,demo,Log),_=>Tweaks()
        };
        wrap.Children.Add(content);scroll.Content=wrap;
        scroll.ScrollToVerticalOffset(preserve?old:restoreOffset);
        if(focused!=null)RestoreFocus(p,focused);
    }
    static string FocusKey(Button b)=>AutomationProperties.GetName(b) is {Length:>0} name?name:b.Content as string??"";
    // Every navigation rebuilds the controls. Return the keyboard to the equivalent button when it is unambiguous.
    void RestoreFocus(string target,string key)=>Dispatcher.BeginInvoke(DispatcherPriority.Loaded,()=>{
        if(page!=target||key==""||Keyboard.FocusedElement is TextBox)return;
        var matches=ButtonsIn(layout).Where(b=>b.IsEnabled&&b.IsVisible&&FocusKey(b)==key).Take(2).ToList();
        if(matches.Count==1)matches[0].Focus();
    });
    static IEnumerable<Button> ButtonsIn(DependencyObject root)
    {
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
        {
            var child=VisualTreeHelper.GetChild(root,i);
            if(child is Button b)yield return b;
            foreach(var nested in ButtonsIn(child))yield return nested;
        }
    }
    void Log(string note)
    {
        if(!Dispatcher.CheckAccess()){Dispatcher.Invoke(()=>Log(note));return;}
        try{engine.Record(note);}catch{Tell(L("Could not save the history entry.","Nu s-a putut salva istoricul."));}
    }
    void SavePrefs()
    {
        if(!demo)try{Files.Save(PrefPath,prefs);}catch{Tell(L("Preferences could not be saved.","Preferințele nu au putut fi salvate."));}
    }
}
