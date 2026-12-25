using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Microsoft.Win32;

namespace Luma;
partial class Shell
{
    bool runningTool;
    void Launch(string exe,string args="")
    {
        if(demo)return;
        try{Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,exe),args){UseShellExecute=true,WorkingDirectory=Environment.SystemDirectory});}
        catch{Tell(L("Windows could not start this tool.","Windows nu a putut porni instrumentul."));}
    }
    FrameworkElement NativeLinks(string p)
    {
        var list=new WrapPanel();
        void Link(string en,string romanian,string route)
        {
            var btn=Btn(L(en,romanian)+"  ↗",()=>Open("ms-settings:"+route));
            btn.Margin=new Thickness(0,0,8,8);btn.IsEnabled=!demo;list.Children.Add(btn);
        }
        switch(p){
            case "Health":
                Link("Storage & cleanup","Stocare și curățare","storagesense");Link("Windows Update","Windows Update","windowsupdate");
                Link("Recovery","Recuperare","recovery");Link("Troubleshoot","Depanare","troubleshoot");break;
            case "Privacy":
                Link("Diagnostics","Diagnosticare","privacy-feedback");Link("Location","Locație","privacy-location");
                Link("Camera","Cameră","privacy-webcam");Link("Microphone","Microfon","privacy-microphone");Link("App permissions","Permisiuni aplicații","privacy");break;
            case "Performance":
                Link("Graphics","Grafică","display-advancedgraphics");Link("Power & battery","Alimentare și baterie","powersleep");Link("Game Mode","Mod Joc","gaming-gamemode");break;
            case "Debloat":
                Link("Optional features","Caracteristici opționale","optionalfeatures");Link("Installed apps","Aplicații instalate","appsfeatures");Link("Notifications","Notificări","notifications");break;
            case "Personalization":
                Link("Start menu","Meniu Start","personalization-start");Link("Taskbar","Bară de activități","taskbar");Link("Lock screen","Ecran de blocare","lockscreen");Link("Themes","Teme","themes");Link("Background","Fundal","personalization-background");break;
        }
        return V(Section(L("Open in Windows Settings","Deschide în Setările Windows")),list);
    }
    // The console window closes with the tool, so its report would be lost. Keep it open until a key is pressed
    // and pass the original exit code through. Every file and argument is an in-code constant.
    internal static string ConsoleArguments(string file,string args)=>
        "/d /v:on /c \"\""+Path.Combine(Environment.SystemDirectory,file)+"\" "+args+" & set LUMA_EXIT=!errorlevel!& echo.& pause & exit /b !LUMA_EXIT!\"";
    record Tool(string Title,string Info,string File,string Args,bool Repair);
    async Task RunTool(Tool t)
    {
        if(runningTool||demo||AppsPage.IsBusy||DrivePage.IsBusy)return;
        if(!Ask(t.Title+"\n\n"+t.Info+"\n\n"+t.File+" "+t.Args+"\n\n"+
            L("Windows will ask for administrator permission. Do not interrupt this operation. When it finishes, read the report in the tool window, then press a key to close it. Continue?","Windows va cere drepturi de administrator. Nu întrerupe operațiunea. La final, citește raportul din fereastra instrumentului, apoi apasă o tastă pentru a o închide. Continui?")))return;
        runningTool=true;Go("Health");
        try{
            // The administrator prompt blocks its caller. Keep the window responsive.
            using var proc=await Task.Run(()=>Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"cmd.exe"),ConsoleArguments(t.File,t.Args)){
                UseShellExecute=true,Verb="runas",WorkingDirectory=Environment.SystemDirectory,WindowStyle=ProcessWindowStyle.Normal}));
            if(proc==null)throw new IOException();
            await proc.WaitForExitAsync();
            string result=t.Title+"    /    "+L("Exit code ","Cod de ieșire ")+proc.ExitCode;
            Log(result);Tell(result+"\n\n"+L("An exit code alone does not establish system health. Rely on the report shown in the tool window. Logs: Windows\\Logs\\DISM\\dism.log and Windows\\Logs\\CBS\\CBS.log.","Codul de ieșire nu stabilește singur starea sistemului. Ține cont de raportul afișat de instrument. Jurnale: Windows\\Logs\\DISM\\dism.log și Windows\\Logs\\CBS\\CBS.log."));
        }catch(Exception e){Tell(e.Message);}
        finally{runningTool=false;checkup=null;if(page is "Health" or "Protect" or "Services" or "Performance" or "Apps" or "Updates" or "OneDrive")Go(page,true,true);}
    }
    FrameworkElement Health()
    {
        var panel=V(Intro(L("Use these Windows tools to investigate a specific problem. They run separately with your approval. Repairs cannot be reversed from Luma.","Folosește aceste instrumente Windows pentru o problemă concretă. Fiecare rulează separat, cu acordul tău. Reparațiile nu pot fi anulate din Luma.")));
        if(runningTool)panel.Children.Add(Notice(L("A Windows tool is running. Wait for it to finish.","Un instrument Windows rulează. Așteaptă să termine.")));
        var row=new WrapPanel();
        void Shortcut(string label,string file,string args=""){
            var b=Btn(label+"  ↗",()=>Launch(file,args));b.IsEnabled=!demo;b.Margin=new Thickness(0,0,8,8);row.Children.Add(b);
        }
        Shortcut(L("Reliability history","Istoric fiabilitate"),"perfmon.exe","/rel");
        Shortcut(L("Restore points","Puncte de restaurare"),"SystemPropertiesProtection.exe");
        Shortcut(L("Disk Cleanup","Curățare disc"),"cleanmgr.exe");
        Shortcut(L("Resource Monitor","Monitor resurse"),"resmon.exe");
        Shortcut(L("Memory test","Test de memorie"),"MdSched.exe");
        panel.Children.Add(row);
        void Add(Tool t)
        {
            var b=Btn(t.Repair?L("Repair…","Repară…"):L("Check…","Verifică…"),()=>_=RunTool(t));
            b.IsEnabled=!demo&&!runningTool;
            AutomationProperties.SetName(b,b.Content+" "+t.Title);
            panel.Children.Add(Box(Row(V(T(t.Title,15,Txt,true,5),T(t.Info,13,Muted),Space(T(t.File+" "+t.Args,12,t.Repair?Amber:Blue),0,9)),Space(b,20))));
        }
        panel.Children.Add(Section(L("Diagnostics","Diagnosticare")));
        Add(new("DISM  /  CheckHealth",L("Checks whether Windows already flagged component store corruption. No full scan.","Verifică dacă Windows a semnalat deja deteriorarea componentelor, fără o scanare completă."),"Dism.exe","/Online /Cleanup-Image /CheckHealth",false));
        Add(new("SFC  /  VerifyOnly",L("Validates protected system files without replacing them.","Verifică fișierele de sistem protejate fără a le înlocui."),"sfc.exe","/verifyonly",false));
        Add(new("DISM  /  AnalyzeComponentStore",L("Reports the size of the Windows component store and whether cleanup is recommended.","Raportează dimensiunea depozitului de componente Windows și dacă se recomandă curățarea."),"Dism.exe","/Online /Cleanup-Image /AnalyzeComponentStore",false));
        Add(new("CHKDSK  /  Scan",L("Online scan of the system volume. Requires NTFS. Windows may repair some errors online.","Scanează online volumul de sistem. Necesită NTFS. Windows poate repara unele erori în timpul scanării."),"chkdsk.exe",(demo?"C:":Path.GetPathRoot(Environment.SystemDirectory)!.TrimEnd('\\'))+" /scan",false));
        Add(new("REAGENTC  /  Info",L("Shows whether the recovery environment is ready to repair Windows when it cannot start.","Arată dacă mediul de recuperare este pregătit să repare Windows când acesta nu mai pornește."),"reagentc.exe","/info",false));
        panel.Children.Add(Section(L("Repair Windows","Repară Windows")));
        Add(new("1    DISM  /  RestoreHealth",L("Repairs the Windows image. May download files from Windows Update. Back up important data first.","Repară imaginea Windows. Poate descărca fișiere prin Windows Update. Salvează în prealabil datele importante."),"Dism.exe","/Online /Cleanup-Image /RestoreHealth",true));
        Add(new("2    SFC  /  ScanNow",L("After DISM completes successfully, scan protected files and replace damaged copies.","După finalizarea cu succes a DISM, verifică și înlocuiește fișierele de sistem deteriorate."),"sfc.exe","/scannow",true));
        Add(new("REAGENTC  /  Enable",L("Turns the recovery environment on again if the check reports it as disabled.","Repornește mediul de recuperare dacă verificarea îl arată dezactivat."),"reagentc.exe","/enable",true));
        panel.Children.Add(NativeLinks("Health"));return panel;
    }
}
