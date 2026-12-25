using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Luma;
partial class Shell
{
    static readonly (string En,string Ro,string Icon)[] DeviceGroups=[
        ("Mouse","Mouse","\uE962"),("Keyboard","Tastatură","\uE92E"),("Headphones and speakers","Căști și boxe","\uE7F6"),("Microphone","Microfon","\uE720"),("Connection","Conexiune","\uE88E")];
    MicResult? micResult;
    bool recording;
    FrameworkElement DevicesPage()
    {
        var body=V(Intro(L("Settings and tests for what you have connected. Sensors, wireless range and microphone quality depend on the hardware, so use the tests to see what really improves.","Setări și teste pentru dispozitivele conectate. Senzorul, raza wireless și calitatea microfonului depind de hardware, deci folosește testele ca să vezi ce se îmbunătățește cu adevărat.")));
        if(!DeviceGroups.Any(g=>g.En==filter))filter="";
        body.Children.Add(Choices(DeviceGroups.Select(g=>(g.En,ro?g.Ro:g.En)).Prepend(("",L("All","Toate"))),filter,x=>{filter=x;Go(page);}));
        if(engine.UndoOf!="")body.Children.Add(Notice(L("Finish or discard the pending restore before editing.","Finalizează restaurarea sau renunță la ea înainte de editare."),true));
        if(engine.Pending.Count>0)body.Children.Add(Notice(L("Choices with On and Off are applied from Review.","Opțiunile Activ și Inactiv se aplică din pagina Verifică.")));
        InputDevice[]? input=null;AudioDevice? speaker=null,mic=null,call=null;bool audio=true;
        try{input=demo?[new(true,"Example Gaming Mouse","USB"),new(false,"Example Keyboard","Bluetooth")]:InputDevices.Read();}catch{ }
        try{(speaker,mic,call)=demo?(AudioDevices.Samples[0],AudioDevices.Samples[1],AudioDevices.Samples[1]):(AudioDevices.Default(false),AudioDevices.Default(true),AudioDevices.Default(true,2));audio=demo||AudioDevices.ServiceRunning()!=false;}catch{audio=false;}
        foreach(var g in DeviceGroups.Where(g=>filter==""||filter==g.En))
        {
            body.Children.Add(Space(H(I(g.Icon,18,Mint),Space(T(ro?g.Ro:g.En,18,Txt,true),12)),0,13,0,12));
            switch(g.En)
            {
                case "Mouse":
                    body.Children.Add(DeviceHeader(Names(input,true),L("Measure the report rate and find a worn button that clicks twice.","Măsoară rata de raportare și găsește un buton uzat care face dublu clic."),
                        L("Test mouse","Testează mouse-ul"),()=>InputTest(true),("ms-settings:mousetouchpad",L("Mouse settings","Setări mouse"))));
                    AddTweaks(g.En);body.Children.Add(OptionCard(LiveInput.PointerSpeed));break;
                case "Keyboard":
                    body.Children.Add(DeviceHeader(Names(input,false),L("Check how many keys work together and find a key that types twice.","Verifică câte taste merg împreună și găsește o tastă care scrie dublu."),
                        L("Test keyboard","Testează tastatura"),()=>InputTest(false),("ms-settings:typing",L("Typing settings","Setări tastare"))));
                    AddTweaks(g.En);break;
                case "Headphones and speakers":
                    AudioSection(speaker,audio,false);AddTweaks(g.En);break;
                case "Microphone":
                    if(call?.HandsFree==true||mic?.HandsFree==true)body.Children.Add(Notice(L("The microphone of a Bluetooth headset is in use as the default. While an app records, Windows switches the headset to the call profile and music sounds poor. Choose another microphone in Sound settings to keep full quality, or use a headset with Bluetooth LE Audio.",
                        "Microfonul implicit este cel al unor căști Bluetooth. Cât timp o aplicație înregistrează, Windows trece căștile pe profilul de apel și muzica se aude slab. Alege alt microfon în Setări sunet pentru calitate deplină sau folosește căști cu Bluetooth LE Audio."),true));
                    MicAccess();AudioSection(mic,audio,true);break;
                case "Connection":
                    try{body.Children.Add(OptionCard(SystemOptions.Usb(ActivePlan())));}
                    catch{body.Children.Add(Notice(L("Cannot read the active power plan.","Nu pot citi planul de alimentare activ."),true));}
                    foreach(var t in Catalog.All.Where(t=>t.Id=="usb-alerts"))body.Children.Add(TweakCard(t));
                    body.Children.Add(Notice(L("For a wireless mouse or headset, put the receiver on a front USB port or a short extension cable, away from USB 3 drives. Interference from those is a common cause of stutter that no setting can fix.",
                        "Pentru un mouse sau căști wireless, pune receptorul într-un port USB frontal sau pe un prelungitor scurt, departe de unități USB 3. Interferențele acestora provoacă des sacadări pe care nicio setare nu le repară.")));
                    break;
            }
        }
        return body;

        void AddTweaks(string group){foreach(var t in Catalog.All.Where(t=>t.Category=="Devices"&&t.GroupEn==group&&(!prefs.HideUnavailable||engine.Current[t.Id]!=null)))body.Children.Add(TweakCard(t));}
        string Names(InputDevice[]? all,bool mouse)
        {
            if(all==null)return L("Windows did not return the device list.","Windows nu a returnat lista dispozitivelor.");
            var rows=all.Where(d=>d.Mouse==mouse).Select(d=>(d.Name==""?L("Standard device","Dispozitiv standard"):d.Name)+(d.Link==""?"":"  ("+d.Link+")")).Distinct().Take(4).ToArray();
            return rows.Length==0?L("No device detected","Niciun dispozitiv detectat"):string.Join("   ·   ",rows);
        }
        void MicAccess()
        {
            if(demo||MicrophoneAllowed()!=false)return;
            body.Children.Add(Box(Row(V(T(L("Microphone access is off in Windows","Accesul la microfon este oprit în Windows"),15,Amber,true,5),
                T(L("Apps cannot record until you allow access in Privacy settings.","Aplicațiile nu pot înregistra până permiți accesul în setările de confidențialitate."),13,Muted)),
                Space(Btn(L("Open settings  ↗","Deschide setările  ↗"),()=>Open("ms-settings:privacy-microphone")),16)),"#302921",edge:"#493826"));
        }
        void AudioSection(AudioDevice? d,bool available,bool capture)
        {
            var restart=Btn(L("Restart Windows audio…","Repornește sunetul Windows…"),()=>_=RestartAudio());
            restart.IsEnabled=!demo&&!operationallyBlocked&&!runningTool;
            if(d==null)
            {
                body.Children.Add(Box(Row(V(T(available?capture?L("No microphone detected","Niciun microfon detectat"):L("No playback device detected","Niciun dispozitiv de redare detectat"):L("Windows audio is not running","Sunetul Windows nu rulează"),15,Txt,true,5),
                    T(available?L("Connect one, then refresh this page. If it is already connected, restart Windows audio.","Conectează unul, apoi actualizează pagina. Dacă este deja conectat, repornește sunetul Windows."):L("Restarting the audio service usually helps.","De obicei ajută repornirea serviciului audio."),13,Muted)),Space(restart,16))));
                return;
            }
            var info=d.Name+(d.Format==""?"":"   ·   "+d.Format);
            var row=new WrapPanel{Margin=new Thickness(0,13,0,0)};
            void Add(Button b){b.Margin=new Thickness(0,0,8,4);row.Children.Add(b);}
            if(capture)
            {
                var test=Primary(recording?L("Listening…","Ascult…"):L("Test microphone","Testează microfonul"),()=>_=TestMicrophone());
                test.IsEnabled=!demo&&!recording;Add(test);
            }
            else foreach(var (name,left,right) in new[]{(L("Left","Stânga"),true,false),(L("Right","Dreapta"),false,true),(L("Both","Ambele"),true,true)})
            {
                var b=Btn(L("Play: ","Redă: ")+name,()=>{try{SoundTests.Play(left,right);}catch{Tell(L("The test sound could not be played.","Sunetul de test nu a putut fi redat."));}});
                b.IsEnabled=!demo;Add(b);
            }
            var panel=Btn(L("Sound settings  ↗","Setări sunet  ↗"),()=>Open("ms-settings:sound"));panel.IsEnabled=!demo;Add(panel);
            if(!capture)Add(restart);
            var card=V(T(info,15,Txt,true,5),T(capture?L("Speak normally for five seconds. The sound is measured in memory and is not saved.","Vorbește normal cinci secunde. Sunetul este măsurat în memorie și nu se salvează."):
                L("Check that left and right are not swapped and that both sides are equally loud.","Verifică dacă stânga și dreapta nu sunt inversate și dacă ambele părți se aud la fel de tare."),13,Muted),row);
            if(capture&&micResult!=null)card.Children.Add(Space(T(MicText(micResult),13,micResult.Verdict=="Good"?Mint:Amber,true),0,11));
            body.Children.Add(Box(card));
            if(d.Muted==true||changes.Recent("Audio/Mute/"+d.Id,"0")!=null)body.Children.Add(OptionCard(AudioDevices.Mute(d)));
            if(capture&&d.Volume!=null)body.Children.Add(OptionCard(AudioDevices.Volume(d)));
            // A driver without its own effects has nothing to turn off.
            if(d.EffectsOff!=null)body.Children.Add(OptionCard(AudioDevices.Effects(d)));
            if(d.Exclusive!=null)body.Children.Add(OptionCard(AudioDevices.ExclusiveMode(d)));
        }
    }
    FrameworkElement DeviceHeader(string names,string text,string test,Action act,(string Route,string Name) link)
    {
        var start=Primary(test,act);
        var open=Btn(link.Name+"  ↗",()=>Open(link.Route));open.IsEnabled=!demo;
        return Box(Row(V(T(names,15,Txt,true,5),T(text,13,Muted)),Space(H(start,Space(open,8)),16)));
    }
    static bool? MicrophoneAllowed()
    {
        const string path=@"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\microphone";
        try
        {
            using var machine=Registry.LocalMachine.OpenSubKey(path);using var user=Registry.CurrentUser.OpenSubKey(path);using var desktop=Registry.CurrentUser.OpenSubKey(path+@"\NonPackaged");
            var all=new[]{machine,user,desktop}.Select(k=>k?.GetValue("Value") as string).ToArray();
            return all.Any(v=>v=="Deny")?false:all.Any(v=>v=="Allow")?true:null;
        }
        catch{return null;}
    }
    string MicText(MicResult r)
    {
        string levels=r.Verdict is "Short" or "Silent"?"":$"   ({L("voice","voce")} {r.Voice:0} dB, {L("background","fundal")} {r.Floor:0} dB, {L("peak","vârf")} {r.Peak:0} dB)";
        return r.Verdict switch{
            "Good"=>L("Good level: your voice is clear above the background.","Nivel bun: vocea se distinge clar de fundal."),
            "Quiet"=>L("Too quiet. Raise the level or move the microphone closer.","Prea încet. Crește nivelul sau apropie microfonul."),
            "Clipping"=>L("Distorted: the sound is cut at the top. Lower the level.","Distorsionat: sunetul este tăiat la vârf. Scade nivelul."),
            "Noisy"=>L("Your voice is close to the background noise. Move closer, then lower the level, or keep noise suppression on.","Vocea este apropiată de zgomotul de fundal. Apropie-te, apoi scade nivelul sau păstrează activă reducerea zgomotului."),
            "Silent"=>L("No signal. Check the mute switch on the device, the cable and the microphone permission.","Fără semnal. Verifică butonul de mut de pe dispozitiv, cablul și permisiunea pentru microfon."),
            _=>L("The recording was too short. Try again.","Înregistrarea a fost prea scurtă. Încearcă din nou.")}+levels;
    }
    async Task TestMicrophone()
    {
        if(recording||demo)return;
        recording=true;micResult=null;Go(page,true,true);
        try{micResult=await Task.Run(()=>SoundTests.Judge(SoundTests.Record(5)));}
        catch{Tell(MicrophoneAllowed()==false?L("Windows blocks the microphone. Allow access in Privacy settings, then try again.","Windows blochează microfonul. Permite accesul în setările de confidențialitate, apoi încearcă din nou."):L("The microphone could not be opened. Another app may be using it exclusively.","Microfonul nu a putut fi deschis. Poate fi folosit exclusiv de altă aplicație."));}
        finally{recording=false;if(page=="Devices"&&!busyAdjustment)Go(page,true,true);}
    }
    internal static string AudioRestart=>$"{Exe("net.exe")} stop Audiosrv /y & {Exe("net.exe")} start Audiosrv";
    static string Exe(string name)=>SystemOptions.Exe(name);
    async Task RestartAudio()
    {
        if(runningTool||demo||busyAdjustment||AppsPage.IsBusy||DrivePage.IsBusy)return;
        if(!Ask(L("Restart the Windows audio service? Sound stops for a few seconds and apps may need to be reopened. Windows asks for administrator permission.","Repornești serviciul audio Windows? Sunetul se oprește câteva secunde și unele aplicații pot necesita redeschidere. Windows cere drepturi de administrator.")))return;
        busyAdjustment=true;layout.IsEnabled=false;Cursor=System.Windows.Input.Cursors.Wait;
        bool ok=false;
        try
        {
            ok=await Elevated.Run([AudioRestart]);
            // The devices come back a moment after the service.
            for(int i=0;ok&&i<12&&await Task.Run(()=>{try{return AudioDevices.Default(false)==null;}catch{return true;}});i++)await Task.Delay(250);
        }
        catch{ }
        finally{busyAdjustment=false;layout.IsEnabled=true;Cursor=null;}
        var text=ok?L("Windows audio was restarted.","Sunetul Windows a fost repornit."):L("Windows audio was not restarted. The request was canceled or failed.","Sunetul Windows nu a fost repornit. Cererea a fost anulată sau a eșuat.");
        Log(text);Tell(text);Go(page,true,true);
    }

    // Raw input goes only to this window while it is in front. Keys are counted, never shown or stored.
    [StructLayout(LayoutKind.Sequential)] struct RawDevice{public ushort Page,Usage;public uint Flags;public IntPtr Target;}
    [DllImport("user32.dll",SetLastError=true)] static extern bool RegisterRawInputDevices(RawDevice[] devices,uint count,uint size);
    [DllImport("user32.dll",SetLastError=true)] static extern uint GetRawInputData(IntPtr input,uint command,byte[] data,ref uint size,uint header);
    void InputTest(bool mouse)
    {
        var rate=new RateMeter();var switches=new BounceMeter(mouse?0.045:0.025);
        var clock=Stopwatch.StartNew();
        TextBlock first=T("—",26,Mint,true),second=T("0",26,Txt,true),third=T("0",26,Txt,true),note=T("",13,Muted);
        AutomationProperties.SetAutomationId(first,"first");AutomationProperties.SetAutomationId(second,"second");AutomationProperties.SetAutomationId(third,"third");
        Border Cell(string name,TextBlock value)=>Box(V(T(name,13,Muted,false,5),value),pad:14);
        var body=V(T(mouse?L("Move the mouse in fast circles for a few seconds, then click each button about twenty times at normal speed.","Mișcă mouse-ul în cercuri rapide câteva secunde, apoi apasă fiecare buton de circa douăzeci de ori, în ritm normal."):
                L("Hold as many keys as you use together, then type normally. Keys are counted, not shown or saved. Keyboards without N-key rollover stop at about six.","Ține apăsate tastele pe care le folosești împreună, apoi scrie normal. Tastele sunt numărate, nu afișate sau salvate. Tastaturile fără N-key rollover se opresc la circa șase."),14,Muted,false,16),
            mouse?Columns(Cell(L("Report rate","Rată de raportare"),first),Cell(L("Clicks","Clicuri"),second),Cell(L("Double by fault","Duble din defect"),third)):
                Columns(Cell(L("Most at once","Maxim simultan"),first),Cell(L("Key presses","Apăsări"),second),Cell(L("Double by fault","Duble din defect"),third)),note);
        var dialog=new Window{Title="Luma",Owner=this,Background=B(Bg),Foreground=B(Txt),FontFamily=FontFamily,FontSize=14,Width=Math.Min(620,Math.Max(420,ActualWidth-32)),SizeToContent=SizeToContent.Height,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,ResizeMode=ResizeMode.NoResize,ShowInTaskbar=false,UseLayoutRounding=true};
        var close=Btn(L("Close","Închide"),()=>dialog.Close());close.HorizontalAlignment=HorizontalAlignment.Right;
        // Space and Enter are part of the keyboard test and must not press the button.
        close.Focusable=false;
        dialog.Content=Space(V(Space(T(mouse?L("Mouse test","Test mouse"):L("Keyboard test","Test tastatură"),19,Txt,true),0,0,0,14),body,Space(close,0,16)),24,20,24,21);
        dialog.PreviewKeyDown+=(_,e)=>{if(!mouse&&e.Key!=System.Windows.Input.Key.System)e.Handled=true;};
        dialog.Deactivated+=(_,_)=>switches.Release();
        var tick=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(150)};
        tick.Tick+=(_,_)=>{
            second.Text=switches.Presses.ToString();third.Text=switches.Bounces.ToString();third.Foreground=B(switches.Bounces>0?Amber:Txt);
            first.Text=mouse?rate.Best==0?"—":rate.Best+" Hz":switches.MostHeld.ToString();
            note.Text=(mouse&&rate.Best>0?rate.Standard>0?L("Matches a rate of ","Corespunde ratei de ")+rate.Standard+" Hz. ":L("Between two standard rates. Move faster or check the mouse software. ","Între două rate standard. Mișcă mai repede sau verifică aplicația mouse-ului. "):"")+
                (switches.Bounces>0?L("Some presses came back within a few milliseconds, which usually means a worn switch. Repeat the test to confirm.","Unele apăsări au revenit în câteva milisecunde, ceea ce indică de obicei un contact uzat. Repetă testul pentru confirmare."):"");
        };
        dialog.SourceInitialized+=(_,_)=>{
            int yes=1;var handle=new WindowInteropHelper(dialog).Handle;DwmSetWindowAttribute(handle,20,ref yes,4);
            HwndSource.FromHwnd(handle)!.AddHook((IntPtr h,int message,IntPtr w,IntPtr l,ref bool handled)=>{
                if(message==0xFF)ReadRaw(l,mouse,clock.Elapsed.TotalSeconds,rate,switches);
                return IntPtr.Zero;
            });
            if(!RegisterRawInputDevices([new RawDevice{Page=1,Usage=(ushort)(mouse?2:6),Target=handle}],1,(uint)Marshal.SizeOf<RawDevice>()))
                note.Text=L("Windows did not allow the test.","Windows nu a permis testul.");
            tick.Start();
        };
        dialog.Closed+=(_,_)=>{tick.Stop();RegisterRawInputDevices([new RawDevice{Page=1,Usage=(ushort)(mouse?2:6),Flags=1}],1,(uint)Marshal.SizeOf<RawDevice>());};
#if QA
        dialog.Content=null;tick.Stop();
#else
        dialog.ShowDialog();
#endif
    }
    static readonly byte[] raw=new byte[256];
    static void ReadRaw(IntPtr input,bool mouse,double now,RateMeter rate,BounceMeter switches)
    {
        uint size=(uint)raw.Length;const int header=24;
        uint got=GetRawInputData(input,0x10000003,raw,ref size,header);
        if(got==uint.MaxValue||got<header+16)return;
        Parse(raw,mouse,now,rate,switches);
    }
    /// RAWINPUT on x64: a 24 byte header, then RAWMOUSE or RAWKEYBOARD.
    internal static void Parse(byte[] data,bool mouse,double now,RateMeter rate,BounceMeter switches)
    {
        const int body=24;
        if(BitConverter.ToInt32(data,0)!=(mouse?0:1))return;
        if(mouse)
        {
            int buttons=BitConverter.ToUInt16(data,body+4);
            if(BitConverter.ToInt32(data,body+12)!=0||BitConverter.ToInt32(data,body+16)!=0)rate.Add(now);
            // Each button has a down bit followed by an up bit.
            for(int b=0;b<5;b++){if((buttons&(1<<(b*2)))!=0)switches.Down(b,now);if((buttons&(2<<(b*2)))!=0)switches.Up(b,now);}
        }
        else
        {
            int code=BitConverter.ToUInt16(data,body),flags=BitConverter.ToUInt16(data,body+2);
            if(code is 0 or 0xFF)return; // Not a key: overrun or a synthetic event.
            int key=code|(flags&6)<<8;
            if((flags&1)==0)switches.Down(key,now);else switches.Up(key,now);
        }
    }
}
