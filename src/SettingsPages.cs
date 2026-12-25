using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace Luma;
partial class Shell
{
    string WhenEffective(Tweak t)=>t.Effect switch{
        "Immediate"=>L("Immediate","Imediat"),"Explorer"=>L("Restart Explorer","Repornește Explorer"),
        "App"=>L("Reopen app","Redeschide aplicația"),"SignOut"=>L("Sign out","Deconectare"),
        _=>L("Restart Windows","Repornește Windows")};
    string Risk(Tweak t)=>t.Risk==0?L("Low risk","Risc redus"):L("Caution","Atenție");
    string State(Tweak t,Value? v)=>v==null?L("Unavailable","Indisponibil"):t.Matches(v) switch{
        true=>L("On","Activ"),false=>L("Off","Inactiv"),_=>v==Value.Missing?L("Default","Implicit"):L("Custom","Personalizat")};
    void Open(string uri)
    {
        if(demo){Tell(L("External links are off in demo mode.","Linkurile externe sunt oprite în demo."));return;}
        try{Process.Start(new ProcessStartInfo(uri){UseShellExecute=true});}
        catch{Tell(L("Windows could not open this link.","Windows nu a putut deschide această adresă."));}
    }
    FrameworkElement Choices(IEnumerable<(string key,string name)> options,string selected,Action<string> select)
    {
        var panel=new WrapPanel();
        foreach(var item in options)
        {
            var button=Btn(item.name,()=>select(item.key),selected==item.key?Soft:"#202833",selected==item.key?Mint:Muted,13);
            button.Margin=new Thickness(0,0,7,8);panel.Children.Add(button);
        }
        return panel;
    }
    internal static bool MatchTerm(string text,string term)
    {
        var c=System.Globalization.CultureInfo.InvariantCulture.CompareInfo;
        return c.IndexOf(text,term,System.Globalization.CompareOptions.IgnoreCase|System.Globalization.CompareOptions.IgnoreNonSpace)>=0;
    }
    bool Favorite(string id)=>prefs.Favorites?.Contains(id)==true;
    void ToggleFavorite(Tweak item)
    {
        var chosen=(prefs.Favorites??Array.Empty<string>()).Where(id=>id!=null&&engine.Index.ContainsKey(id)).ToHashSet();
        if(!chosen.Remove(item.Id))chosen.Add(item.Id);
        prefs=prefs with{Favorites=chosen.ToArray()};SavePrefs();Go(page,true,true);
    }
    FrameworkElement TweakCard(Tweak t)
    {
        var v=engine.Current[t.Id];
        var plan=engine.Pending.GetValueOrDefault(t.Id);
        var danger=t.Risk>0;
        var details=V();
        bool Shown()=>prefs.Details!=expanded.Contains(t.Id);
        details.Visibility=Shown()?Visibility.Visible:Visibility.Collapsed;
        Button detailBtn=null!;
        detailBtn=IconBtn(Shown()?"\uE70E":"\uE70D",L("Technical details and source","Detalii tehnice și sursă"),()=>{
            if(!expanded.Remove(t.Id))expanded.Add(t.Id);
            details.Visibility=Shown()?Visibility.Visible:Visibility.Collapsed;
            detailBtn.Content=I(Shown()?"\uE70E":"\uE70D",16);
        });
        void Choose(bool? on)
        {
            if(on is bool state)engine.Stage(t,state);else engine.Pending.Remove(t.Id);
            Go(page,true,true);
        }
        var actions=H();
        if(v!=null && !engine.Elevated && engine.UndoOf=="")
        {
            bool? active=t.Matches(plan?.After??v);
            foreach(var b in new[]{false,true})
            {
                bool match=b==active;
                var button=Btn(b?L("On","Activ"):L("Off","Inactiv"),()=>Choose(b),match?(plan!=null?Mint:"#31544E"):"#222B35",match?(plan!=null?Bg:Mint):Muted,11);
                button.ToolTip=t.Title(ro)+"  ·  "+t.Target(b).Label(ro);
                AutomationProperties.SetName(button,t.Title(ro)+": "+(b?L("On","Activ"):L("Off","Inactiv")));
                if(match)AutomationProperties.SetItemStatus(button,L("Selected","Selectat"));
                actions.Children.Add(Space(button,4));
            }
            if(plan!=null)actions.Children.Add(IconBtn("\uE7A7",L("Discard","Renunță"),()=>Choose(null)));
        }
        bool star=Favorite(t.Id);
        var fav=IconBtn(star?"\uE735":"\uE734",star?L("Remove from favorites","Elimină din favorite"):L("Add to favorites","Adaugă la favorite"),()=>ToggleFavorite(t));
        if(star)fav.Content=I("\uE735",16,Amber);
        actions.Children.Add(Space(fav,5));
        actions.Children.Add(detailBtn);
        var summary=V(T(t.Title(ro),15,Txt,true,5),T(t.Info(ro),13,Muted));
        var caption=new WrapPanel{Margin=new Thickness(0,11,0,0)};
        caption.Children.Add(Badge(State(t,v),v==null?Amber:Blue,"#233041"));
        caption.Children.Add(Space(T(Risk(t),12,danger?Amber:Sub),14));
        caption.Children.Add(Space(T(WhenEffective(t),12,Sub),14));
        if(plan!=null)caption.Children.Add(Space(T(L("Pending","În așteptare"),12,Mint,true),14));
        summary.Children.Add(caption);
        details.Children.Add(Space(T("HKCU\\"+t.Path+"  →  "+t.Name,13,Muted),0,16,0,6));
        var values=L("Current","Acum")+"  "+(v?.Label(ro)??"—")+"     /     "+L("Off","Inactiv")+"  "+t.Target(false).Label(ro)+"     /     "+L("On","Activ")+"  "+t.Target(true).Label(ro);
        details.Children.Add(Row(T(values,13),Btn(L("Source  ↗","Sursă  ↗"),()=>Open(t.Source))));
        if(!t.Supports(engine.Build))details.Children.Add(T(L("Unsupported build.","Versiune Windows incompatibilă."),13,Amber));
        else if(v==null)details.Children.Add(T(L("Cannot read the value or unexpected data type.","Valoare inaccesibilă sau tip de date neașteptat."),13,Amber));
        return Box(V(Row(summary,Space(actions,16)),details),pad:17,edge:plan!=null?"#3A7366":Line);
    }
    FrameworkElement Tweaks()
    {
        bool find=page=="Search", favorites=page=="Favorites";
        var body=V();
        var term=search.Text.Trim();
        bool Fits(params string[] strings)=>strings.Any(x=>MatchTerm(x,term));
        if(find) {
            foreach(var p in pages.Where(p=>p.Key!="Search"&&Fits(p.Value.en,p.Value.ro)))
                body.Children.Add(Space(Btn(NameOf(p.Key)+"   →",()=>Go(p.Key)),0,0,0,6));
        }
        else
        {
            if(page=="Performance")body.Children.Add(Power());
            if(page=="Debloat")body.Children.Add(Box(Row(T(L("Remove individual Store apps or check OneDrive separately.","Elimină aplicații Store sau verifică OneDrive separat."),14,Muted),
                H(Btn(NameOf("Apps"),()=>Go("Apps")),Space(Btn("OneDrive",()=>Go("OneDrive")),9)))));
        }
        var rows=Catalog.All.Where(t=>find?Fits(t.TitleEn,t.TitleRo,t.GroupEn,t.GroupRo,t.Id,t.Address,t.DescriptionEn,t.DescriptionRo):favorites?Favorite(t.Id):t.Category==page)
            .Where(t=>find||favorites||!prefs.HideUnavailable||engine.Current[t.Id]!=null).ToArray();
        if(favorites&&rows.Length==0)return Box(Row(V(T(L("Your favorite settings","Setările tale favorite"),17,Txt,true,7),
            T(L("Use the star on any preference to keep it here. This does not change Windows.","Apasă steluța de lângă orice preferință pentru a o păstra aici. Această acțiune nu modifică Windows."),14,Muted)),Space(Primary(NameOf("Personalization"),()=>Go("Personalization")),19)));
        if(filter!=""&&!rows.Any(t=>t.GroupEn==filter))filter="";
        if(find && rows.Length==0 && body.Children.Count==0 && !SystemOptions.All.Any(o=>Fits(o.En,o.Ro,o.InfoEn,o.InfoRo,o.Address)))return Intro(L("No matching page or setting.","Nu am găsit pagini sau setări potrivite."));
        if(rows.Length>0)body.Children.Add(Intro(L("Choose On or Off, then Review. Default means Windows has no explicit value stored for this account.","Alege Activ sau Inactiv, apoi Verifică. Implicit înseamnă că Windows nu are o valoare explicită pentru acest cont.")));
        if(engine.UndoOf!="")body.Children.Add(Notice(L("Finish or discard the pending restore before editing.","Finalizează restaurarea sau renunță la ea înainte de editare."),true));
        if(!find && !favorites && rows.Select(t=>t.GroupEn).Distinct().Count()>1)
        {
            var choices=rows.Select(t=>(t.GroupEn,t.Group(ro))).Distinct().Prepend(("",L("All","Toate")+"  "+rows.Length));
            body.Children.Add(Choices(choices,filter,x=>{filter=x;Go(page);}));
        }
        foreach(var group in rows.Where(t=>filter==""||filter==t.GroupEn).GroupBy(t=>(find||favorites?NameOf(t.Category)+"   /   ":"")+t.Group(ro)))
        {
            body.Children.Add(Section(group.Key));
            foreach(var t in group)body.Children.Add(TweakCard(t));
        }
        if(find)foreach(var o in SystemOptions.All.Where(o=>Fits(o.En,o.Ro,o.InfoEn,o.InfoRo,o.Address)))body.Children.Add(OptionCard(o));
        if(!find&&!favorites)body.Children.Add(NativeLinks(page));
        return body;
    }
    FrameworkElement Settings()
    {
        var lang=Choices(new[]{("en","English"),("ro","Română")},ro?"ro":"en",key=>{prefs=prefs with{Ro=key=="ro"};SavePrefs();Frame();});
        var live=Choices(new[]{("yes",L("Live","În direct")),("no",L("Manual","Manual"))},prefs.Live?"yes":"no",key=>{prefs=prefs with{Live=key=="yes"};stats=null;SavePrefs();Go(page);});
        FrameworkElement Preference(string name,string text,bool state,Func<bool,Prefs> update)
        {
            var choices=Choices(new[]{("no",L("Off","Inactiv")),("yes",L("On","Activ"))},state?"yes":"no",key=>{
                prefs=update(key=="yes");SavePrefs();if(!prefs.RememberPosition)positions.Clear();expanded.Clear();Go(page,true,true);
            });
            return Box(Row(V(T(name,16,Txt,true,5),T(text,13,Muted)),Space(choices,20)));
        }
        var front=new[]{"Home","Profiles","Favorites","Personalization","Health"};
        var start=Choices(front.Select(id=>(id,NameOf(id))),prefs.Landing,id=>{prefs=prefs with{Landing=id};SavePrefs();Go(page,true,true);});
        return V(Box(Row(V(T(L("Language","Limbă"),16,Txt,true,5),T(L("Applies immediately to Luma.","Se aplică imediat în Luma."),13,Muted)),lang)),
            Box(Row(V(T(L("Resource updates","Actualizarea resurselor"),16,Txt,true,5),T(L("Refresh CPU, memory and storage every two seconds on Overview.","Actualizează procesorul, memoria și stocarea la fiecare două secunde în Prezentare."),13,Muted)),live)),
            Box(V(T(L("Start page","Pagina inițială"),16,Txt,true,12),start)),
            Preference(L("Remember position","Memorează poziția"),L("Keep the group and scroll position when switching between settings pages.","Păstrează grupul și poziția la schimbarea paginii de setări."),prefs.RememberPosition,b=>prefs with{RememberPosition=b}),
            Preference(L("Hide unavailable options","Ascunde opțiunile indisponibile"),L("Search and Favorites still show unavailable settings.","Căutarea și Favorite păstrează și setările indisponibile."),prefs.HideUnavailable,b=>prefs with{HideUnavailable=b}),
            Preference(L("Expand technical details","Extinde detaliile tehnice"),L("Show registry values and sources by default.","Afișează implicit valorile din registru și sursele."),prefs.Details,b=>prefs with{Details=b}),
            Section(L("About Luma","Despre Luma")),
            Box(V(H(new Mark{Width=32,Height=32},Space(T("Luma   1.1.0   ·   x64",17,Txt,true),12)),
                Space(T(L("Dark theme. No telemetry. Settings and history stay on this PC. Windows tools and external links may use the internet.","Temă întunecată. Fără telemetrie. Preferințele și istoricul rămân pe PC. Instrumentele Windows și linkurile externe pot folosi internetul."),14,Muted),0,15,0,14),
                T(L("Local data","Date locale")+"    %LocalAppData%\\Luma11",13,Blue,false,12),
                T(L("Hover over controls for details. Use Ctrl K to search and Esc to clear. See NOTICE.txt for third-party credits.","Ține cursorul pe comenzi pentru detalii. Ctrl K pentru căutare și Esc pentru golire. Vezi NOTICE.txt pentru atribuiri."),13,Sub))));
    }
}
