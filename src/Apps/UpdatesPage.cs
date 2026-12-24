using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace Luma;

public static partial class AppsPage
{
    private static Updates DemoUpdates()=>new([
        new("7zip.7zip","25.01","26.04"),
        new("Git.Git","2.51.0","2.54.0"),
        new("Microsoft.VisualStudioCode","1.134.0","1.136.0"),
        new("Fabrikam.Studio","1.5","2.0")
    ],false);

    private static UpdateInfo DemoInfo(Upgrade item)
    {
        if(!DemoUpdates().Rows.Contains(item) || !Supported(item))throw new UpdateError(Issue.Package);
        string address=item.Id switch
        {
            "7zip.7zip"=>"https://www.7-zip.org/a/7z2604-x64.exe",
            "Git.Git"=>"https://github.com/git-for-windows/git/releases/download/v2.54.0.windows.1/Git-2.54.0-64-bit.exe",
            _=>"https://vscode.download.prss.microsoft.com/dbazure/download/stable/"+new string('a',40)+"/VSCodeUserSetup-x64-1.136.0.exe"
        };
        return new(item,item.Id=="Microsoft.VisualStudioCode"?"user":"machine",Vendors[item.Id].Type,address,new string('A',64));
    }

    private static string ErrorText(Exception e,bool ro)
    {
        string T(string en,string romanian)=>ro?romanian:en;
        string message=(e as UpdateError)?.Problem switch
        {
            Issue.Installer => T("The signed x64 App Installer package is unavailable or inaccessible. Check App Installer in Microsoft Store.",
                "Pachetul x64 semnat App Installer lipsește sau nu poate fi accesat. Verifică App Installer în Microsoft Store."),
            Issue.Source => T("The WinGet community source did not match the expected Microsoft configuration. No source was changed.",
                "Sursa WinGet nu corespunde configurației Microsoft verificate. Configurația surselor a rămas neschimbată."),
            Issue.Agreements => T("A source or package agreement needs your review. Luma does not accept terms. Use the publisher’s updater or WinGet directly.",
                "Trebuie să verifici condițiile sursei sau ale pachetului. Luma nu acceptă acorduri. Folosește programul editorului sau WinGet direct."),
            Issue.Output => T("WinGet returned an unsupported format. Check for updates in each app or in Microsoft Store.",
                "WinGet a returnat un format incompatibil. Caută actualizări în fiecare aplicație sau în Microsoft Store."),
            Issue.Changed => T("The app, version, scope or installer could not be matched exactly. Check again or use the app’s own updater.",
                "Identitatea aplicației, versiunea, domeniul instalării sau programul de instalare nu corespunde. Repetă verificarea sau actualizează din aplicație."),
            Issue.Package => T("This installer, its URL, hash or dependencies could not be verified. Use the publisher’s updater.",
                "Programul de instalare, adresa, amprenta sau dependențele nu au putut fi verificate. Folosește programul editorului."),
            Issue.Verify => T("The installer finished but the new version was not confirmed. Check the app before trying again.",
                "Instalarea s-a terminat, dar versiunea nouă nu a putut fi confirmată. Verifică aplicația înainte de a reîncerca."),
            Issue.Timeout => T("WinGet took too long to respond. Check the network and retry.",
                "WinGet nu a răspuns la timp. Verifică rețeaua și încearcă din nou."),
            _=>T("WinGet could not complete this step. Check the app and App Installer before retrying.",
                "WinGet nu a putut finaliza acest pas. Verifică aplicația și App Installer înainte să reîncerci.")
        };
        return e is UpdateError {Code:not 0} err ? message+$"  (0x{err.Code:X8})" : message;
    }

    public static FrameworkElement BuildUpdates(bool ro,bool demo,Action<string> log)
    {
        string T(string en,string romanian)=>ro?romanian:en;
        var root=new StackPanel();
        var head=new StackPanel();
        head.Children.Add(Label(T("Desktop app updates","Actualizări pentru aplicațiile desktop"),17,Ink,true));
        head.Children.Add(Hint(T("Checking uses the internet and the WinGet community catalog. WinGet may refresh its cache. Luma never accepts source or package agreements for you.",
            "Verificarea folosește internetul și catalogul comunității WinGet. WinGet poate actualiza memoria cache. Luma nu acceptă în locul tău acorduri pentru surse sau pachete.")));
        var notice=Hint("",Warn);
        var status=Hint("",Mint);
        var actions=new WrapPanel { Margin=new Thickness(0,14,0,0) };
        var check=Command(T("Check for updates","Caută actualizări"),primary:true);
        var stop=Command(T("Stop","Oprește"));
        var store=Command(T("Store updates","Actualizări Store"),()=>Launch(demo,"ms-windows-store://downloadsandupdates",ro,notice));
        var installer=Command("App Installer",()=>Launch(demo,"ms-windows-store://pdp/?ProductId=9NBLGGH4NNS1",ro,notice));
        actions.Children.Add(check);actions.Children.Add(stop);actions.Children.Add(store);actions.Children.Add(installer);
        head.Children.Add(actions);
        head.Children.Add(status);
        head.Children.Add(notice);
        root.Children.Add(Panel(head));
        var report=new StackPanel();
        root.Children.Add(report);
        var controls=new StackPanel();
        var search=QueryBox(T("Search updates by package or product","Caută actualizări după pachet sau produs"));
        controls.Children.Add(SearchLine(T("Search","Caută"),search));
        var review=Command(T("Review","Verifică"),primary:true);
        var clear=Command(T("Clear selection","Șterge selecția"));
        var toolbar=new WrapPanel();
        toolbar.Children.Add(review);
        toolbar.Children.Add(clear);
        controls.Children.Add(toolbar);
        var count=Hint("");
        count.Margin=new Thickness(1,3,1,12);
        controls.Children.Add(count);
        root.Children.Add(controls);
        var body=new StackPanel();
        root.Children.Add(body);
        var selection=new HashSet<Upgrade>();
        Updates? snapshot=demo?DemoUpdates():null;
        UpdateInfo[]? approved=null;
        CancellationTokenSource? pending=null;
        bool committing=false;
        int limit=40;

        void RefreshButtons()
        {
            bool active=pending!=null;
            stop.Visibility=active?Visibility.Visible:Visibility.Collapsed;
            stop.IsEnabled=active && pending?.IsCancellationRequested==false;
            check.Visibility=approved==null?Visibility.Visible:Visibility.Collapsed;
            store.IsEnabled=installer.IsEnabled=check.IsEnabled=!active;
            controls.Visibility=approved==null && snapshot is {Rows.Length:>0}?Visibility.Visible:Visibility.Collapsed;
            controls.IsEnabled=!active;
            Caption(review,T("Review","Verifică")+"  ·  "+selection.Count);
            review.IsEnabled=clear.IsEnabled=selection.Count>0;
            body.IsEnabled=!active;
        }

        void Results()
        {
            RefreshButtons();
            if(approved!=null)return;
            body.Children.Clear();
            if(snapshot==null)
            {
                var intro=new StackPanel();
                intro.Children.Add(Label(T("What the check covers","Ce poți verifica"),15,Ink,true));
                intro.Children.Add(Hint(T("Luma reads updates that WinGet can identify by ID and numeric version. Review is available for a limited set of x64 desktop installers. For other apps, use their own update command.",
                    "Luma citește actualizările pe care WinGet le identifică prin ID și versiune numerică. Poți verifica instalarea unui grup restrâns de pachete x64. Pentru celelalte aplicații, folosește comenzile proprii de actualizare.")));
                intro.Children.Add(Hint(string.Join("   ·   ",Vendors.Values.Select(v=>v.Title).OrderBy(x=>x))));
                body.Children.Add(Panel(intro));
                return;
            }
            var matches=snapshot.Rows.Where(p=>Matches(search.Text,p.Id,Vendors.GetValueOrDefault(p.Id)?.Title??""))
                .OrderByDescending(Supported).ThenBy(x=>x.Id).ToArray();
            count.Text=$"{matches.Length} / {snapshot.Rows.Length}    ·    "+T("Only supported packages can be selected. All selections appear in review.",
                "Poți selecta doar pachete acceptate. Toate selecțiile apar la verificare.");
            if(matches.Length==0)
            {
                body.Children.Add(Panel(Label(snapshot.Rows.Length==0?T("WinGet reported no matching updates from this source.",
                    "WinGet nu a raportat actualizări corespunzătoare în această sursă."):T("No matching packages.","Niciun pachet corespunzător."),13,Muted)));
                return;
            }
            foreach(var item in matches.Take(limit))
            {
                string versions=item.Installed+"   →   "+item.Available;
                if(Supported(item))
                {
                    var v=Vendors[item.Id];
                    var box=new CheckBox { IsChecked=selection.Contains(item) };
                    box.Checked+=(_,_)=>{selection.Add(item);RefreshButtons();};
                    box.Unchecked+=(_,_)=>{selection.Remove(item);RefreshButtons();};
                    var card=Row(v.Title,T(v.En,v.Ro),item.Id+"    ·    winget",Label(versions,13,Mint,true),box);
                    card.MouseLeftButtonUp+=(_,e)=>{if(!box.IsMouseOver&&!e.Handled)box.IsChecked=box.IsChecked!=true;};
                    body.Children.Add(card);
                }
                else body.Children.Add(Row(item.Id,T("Update in the app. Luma has no approved installer route for this package.",
                    "Actualizează din aplicație. Luma nu are o sursă de instalare aprobată pentru pachet."),"winget",Label(versions,13,Muted)));
            }
            if(matches.Length>limit)body.Children.Add(Command(T("Show more","Afișează mai multe"),()=>{limit+=40;Results();}));
        }

        void DisplayReview(UpdateInfo[] plan)
        {
            approved=plan;
            body.Children.Clear();
            var panel=new StackPanel();
            panel.Children.Add(Label(T("Review exact updates","Verifică actualizările selectate")+$"   ·   {plan.Length}",17,Ink,true));
            panel.Children.Add(Hint(T("WinGet will run the listed x64 installers one at a time. They may close apps, require administrator approval or request a restart. A machine update can affect other accounts. There is no automatic undo.",
                "WinGet va rula pe rând programele de instalare x64. Acestea pot închide aplicații, cere drepturi de administrator sau solicita repornirea. Actualizările la nivel de calculator pot afecta alte conturi. Nu există anulare automată."),Warn));
            panel.Children.Add(Hint(T("Review publisher prompts carefully. URLs and hashes are reported by the WinGet catalog. Luma rechecks these details before requesting each upgrade.",
                "Verifică atent mesajele editorului. Adresele și amprentele provin din catalogul WinGet. Luma verifică din nou detaliile înainte de fiecare actualizare.")));
            if(demo)panel.Children.Add(Hint(T("Simulated versions and hashes. No installers will run.","Versiuni și amprente simulate. Nu se lansează niciun program de instalare."),Mint));
            body.Children.Add(Panel(panel));
            foreach(var info in plan)
            {
                var item=info.Item;
                var v=Vendors[item.Id];
                var scope=info.Scope=="user"?T("Your account","Contul tău"):T("All accounts","Toate conturile");
                var card=new StackPanel();
                card.Children.Add(Label(v.Title+"    ·    "+item.Installed+"   →   "+item.Available,15,Ink,true));
                card.Children.Add(Hint(item.Id+"    ·    winget    ·    "+scope+"    ·    x64    ·    "+info.Installer,Mint));
                card.Children.Add(Hint(T(v.En,v.Ro)));
                card.Children.Add(Hint(info.Address));
                card.Children.Add(Hint("SHA-256    "+info.Hash));
                body.Children.Add(Panel(card));
            }
            var footer=new StackPanel();
            var consent=new CheckBox { Margin=new Thickness(0,0,0,12),Content=Label(T("I saved my work and approve only the updates listed above.",
                "Mi-am salvat munca și aprob doar actualizările enumerate mai sus.")) };
            var buttons=new WrapPanel();
            var back=Command(T("Back to results","Înapoi la rezultate"),()=>{approved=null;status.Text="";notice.Text="";Results();});
            var apply=Command(demo?T("Simulate","Simulează"):T("Install selected updates","Instalează actualizările selectate"),primary:true);
            apply.IsEnabled=false;
            consent.Checked+=(_,_)=>apply.IsEnabled=true;
            consent.Unchecked+=(_,_)=>apply.IsEnabled=false;
            apply.Click+=async (_,_)=>{
                if(consent.IsChecked==true && pending==null && ReferenceEquals(approved,plan))await Run(2);
            };
            buttons.Children.Add(back);buttons.Children.Add(apply);
            footer.Children.Add(consent);footer.Children.Add(buttons);
            body.Children.Add(Panel(footer));
            RefreshButtons();
        }

        async Task Run(int phase)
        {
            if(pending!=null || (phase==1&&selection.Count==0) || (phase==2 && approved==null))return;
            if(phase==2 && Interlocked.CompareExchange(ref inProgress,1,0)!=0)return;
            committing=phase==2;
            using var cancellation=new CancellationTokenSource();
            pending=cancellation;
            var token=cancellation.Token;
            int done=0;
            string current="";
            try
            {
                notice.Text="";
                report.Children.Clear();
                Caption(stop,committing?T("Stop after current app","Oprește după aplicația curentă"):T("Stop","Oprește"));
                RefreshButtons();
                root.BringIntoView(new Rect(0,0,1,1));
                if(phase==0)
                {
                    status.Text=T("Checking the WinGet catalog…","Se verifică catalogul WinGet…");
                    selection.Clear();snapshot=null;limit=40;search.Text="";
                    Results();
                    var found=await CheckUpdates(demo,token);
                    token.ThrowIfCancellationRequested();
                    snapshot=found;
                    status.Text=T("WinGet updates found","Actualizări găsite prin WinGet")+$"   ·   {found.Rows.Length}";
                    if(found.Partial)notice.Text=T("Some rows were ambiguous or incomplete. Check other apps individually.",
                        "Unele rânduri au fost ambigue sau incomplete. Verifică separat celelalte aplicații.");
                }
                else if(phase==1)
                {
                    var plan=new List<UpdateInfo>();
                    foreach(var item in selection.OrderBy(x=>x.Id))
                    {
                        token.ThrowIfCancellationRequested();
                        current=item.Id;
                        status.Text=T("Checking","Se verifică")+$" {plan.Count+1}/{selection.Count}    ·    "+current;
                        var detail=demo ? DemoInfo(item) : await Inspect(await ConnectWinGet(false,token),item,token);
                        plan.Add(detail);
                    }
                    token.ThrowIfCancellationRequested();
                    status.Text=T("Check complete. Review the plan below.","Verificare încheiată. Consultă planul de mai jos.");
                    DisplayReview(plan.ToArray());
                }
                else
                {
                    var plan=approved!;
                    foreach(var detail in plan)
                    {
                        token.ThrowIfCancellationRequested();
                        current=detail.Item.Id;
                        status.Text=T("Updating","Se actualizează")+$" {done+1}/{plan.Length}    ·    "+current;
                        if(!demo)
                        {
                            var runner=await ConnectWinGet(false,token);
                            log(T("WinGet upgrade requested","Actualizare WinGet solicitată")+" · "+current+" → "+detail.Item.Available);
                            await UpgradeExact(runner,detail,token);
                        }
                        done++;
                        var text=(demo?T("Simulated","Simulat"):T("Version confirmed","Versiune confirmată"))+"    ·    "+current+"    ·    "+detail.Item.Available;
                        report.Children.Add(Panel(Label(text,13,Mint,true)));
                        if(!demo)log(text);
                    }
                    status.Text=(demo?T("Simulation complete","Simulare finalizată"):T("Updates confirmed","Actualizări confirmate"))+$"   ·   {done}/{plan.Length}";
                }
            }
            catch(OperationCanceledException)
            {
                status.Text=T("Stopped.","Operație oprită.");
                if(committing)status.Text+="   ·   "+done+"/"+approved!.Length;
            }
            catch(Exception e)
            {
                status.Text=T("Stopped","Operație oprită")+(current==""?"":"    ·    "+current);
                notice.Text=ErrorText(e,ro);
                if(committing && !demo)try {log(status.Text+" · "+notice.Text);}catch { }
            }
            finally
            {
                if(committing)
                {
                    Interlocked.Exchange(ref inProgress,0);
                    approved=null;
                    selection.Clear();
                    snapshot=demo?DemoUpdates():null;
                }
                pending=null;
                committing=false;
                if(approved==null)Results();else RefreshButtons();
            }
        }
        check.Click+=async (_,_)=>await Run(0);
        review.Click+=async (_,_)=>await Run(1);
        clear.Click+=(_,_)=>{selection.Clear();Results();};
        stop.Click+=(_,_)=>{pending?.Cancel();stop.IsEnabled=false;};
        root.Unloaded+=(_,_)=>pending?.Cancel();
        search.TextChanged+=(_,_)=>{limit=40;Results();};
        Results();
        return root;
    }
}

