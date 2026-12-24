using System.Windows;
using System.Windows.Controls;
namespace Luma;
partial class Shell
{
    string Outcome(string status)=>status switch{
        "Applied"=>L("Applied and verified","Aplicat și verificat"),
        "Prepared"=>L("Backup saved. Check for interrupted changes.","Copie salvată. Verifică operațiunile întrerupte."),
        "Conflict"=>L("Windows values have changed. Review the conflicts.","Valorile s-au schimbat în Windows. Verifică diferențele."),
        "Blocked"=>L("The backup or validation failed. No writes were started.","Salvarea sau validarea a eșuat. Nu au început scrierile."),
        "Partial"=>L("Incomplete rollback. Inspect each value in History.","Revenire incompletă. Verifică fiecare valoare în Istoric."),
        "RolledBack"=>L("Operation failed. The changes were rolled back.","Operațiunea a eșuat. Modificările au fost anulate."),
        "Unfinalized"=>L("Could not finalize history. Check the saved backup and current settings.","Istoric nefinalizat. Verifică valorile și copia de siguranță."),
        _=>status};
    FrameworkElement Diff(Change c,bool editable)
    {
        if(!engine.Index.TryGetValue(c.Id,out var t))return T(c.Id);
        var info=V(T(t.Title(ro),15,Txt,true,5),
            T(State(t,c.Before)+" ("+c.Before.Label(ro)+")    →    "+State(t,c.After)+" ("+c.After.Label(ro)+")"+"     ·     "+WhenEffective(t)+"     ·     "+Risk(t),13,t.Risk>0?Amber:Muted),
            Space(T(c.Address??t.Address,12,Sub),0,6));
        if(editable)
        {
            info.Children.Add(Space(T(t.Info(ro),13,Muted),0,7));
            if(engine.Current[c.Id]!=c.Before)info.Children.Add(Space(T(L("Changed since selection. Current value  ","Valoarea s-a schimbat de la selectare. Acum  ")+(engine.Current[c.Id]?.Label(ro)??"—"),13,Amber,true),0,9));
        }
        return Box(Row(info,editable?IconBtn("\uE711",L("Remove from plan","Elimină din plan"),()=>{
            engine.Drop([c.Id]);Go(page,true,true);}):null),editable?PanelBg:"#151B22",14,9,editable?Line:"Transparent",7);
    }
    FrameworkElement Review()
    {
        if(engine.Pending.Count==0)return Box(Row(V(T(L("No pending changes","Nicio modificare în așteptare"),17,Txt,true,6),T(L("Select a profile or choose individual settings.","Selectează un profil sau setări individuale."),14,Muted)),Primary(NameOf("Profiles"),()=>Go("Profiles"))));
        engine.Refresh();
        var conflicts=engine.Conflicts();
        var body=V(Intro(L("Only the listed values in your account will change. Luma saves a backup first and verifies each write. Windows policies may override these preferences.","Se schimbă doar valorile de mai jos din contul tău. Luma salvează o copie și verifică fiecare scriere. Politicile Windows pot suprascrie preferințele.")));
        if(engine.UndoOf!="")body.Children.Add(Notice(L("Restoring a previous snapshot.","Restaurare dintr-o copie anterioară.")));
        var effects=string.Join("  ·  ",engine.Pending.Values.Select(c=>WhenEffective(engine.Index[c.Id])).Distinct());
        if(conflicts.Length>0)
        {
            body.Children.Add(Notice(L("These settings changed since the preview. Remove them or discard this plan.","Aceste setări s-au schimbat de la previzualizare. Exclude-le sau renunță la plan.")+"\n"+ListNames(conflicts),true));
            body.Children.Add(Space(Btn(L("Exclude conflicts","Exclude conflictele"),()=>{engine.Drop(conflicts);Go("Review");}),0,0,0,10));
        }
        var action=Primary(demo?L("Simulate","Simulează"):L("Apply changes","Aplică modificările"),()=>_=ApplyPlan(effects));
        action.IsEnabled=conflicts.Length==0;
        var commands=H();
        if(engine.UndoOf=="")commands.Children.Add(Space(Btn(L("Save profile","Salvează profilul"),()=>SaveLocal(engine.PendingProfile())),0,0,9));
        commands.Children.Add(Btn(L("Discard all","Renunță la tot"),()=>{engine.Clear();pointChoice=null;engine.Refresh();Go("Review");}));
        commands.Children.Add(Space(action,9));
        body.Children.Add(Box(Row(V(T($"{engine.Pending.Count}  "+L("selected","selectate"),18,Txt,true,5),T(effects,13,Muted)),
            commands)));
        body.Children.Add(SafetyCard());
        foreach(var c in engine.Pending.Values)body.Children.Add(Diff(c,true));
        return body;
    }
    void PreviewRestore(Entry entry)
    {
        if(!ReplacePlan())return;
        try
        {
            var report=engine.InspectRestore(entry);
            var warning=report.Conflicts.Count==0?"":L("Skipped due to a conflict or unavailable setting","Omise din cauza unui conflict sau a unei setări indisponibile")+"\n"+ListNames(report.Conflicts);
            if(report.Changes.Count==0)
            {
                Tell((report.Conflicts.Count==0?L("Already restored.","Valorile sunt deja restaurate."):L("No values can be restored safely.","Nicio valoare nu poate fi restaurată în siguranță."))+"\n\n"+warning);
                return;
            }
            if(warning!="" && !Ask(warning+"\n\n"+L("Preview only the unchanged items?","Verifici restaurarea celorlalte valori?")))return;
            engine.RestorePreview(entry,report.Changes.Keys.ToArray());
            Go("Review");
        }
        catch{Tell(L("Cannot restore safely. A value changed or the backup is unreadable.","Restaurarea nu este sigură. O valoare s-a schimbat sau copia nu poate fi citită."));}
    }
    private string historyView="";
    FrameworkElement History()
    {
        var body=V(Intro(L("Local activity and registry backups. Restore previews only values that still match the previous change. App removals and Windows repairs are separate operations.","Activitate locală și copii ale registrului. Restaurarea pregătește doar valorile care corespund încă modificării anterioare. Dezinstalările și reparațiile Windows sunt operațiuni separate.")));
        body.Children.Add(OperationsHeader());
        if(engine.Unreadable>0)body.Children.Add(Notice(L("Some records could not be read.","Unele înregistrări nu au putut fi citite."),true));
        if(engine.Entries.Count==0)body.Children.Add(Notice(L("No recorded activity yet.","Nu există activitate înregistrată.")));
        var views=new[]{("",L("All","Toate")),("Registry",L("Settings","Setări")),("Event",L("Other activity","Alte activități")),("Issue",L("Needs attention","De verificat"))};
        body.Children.Add(Choices(views,historyView,id=>{historyView=id;filter="";Go(page);}));
        var rows=engine.Entries.Where(e=>historyView switch{
            "Registry"=>e.Changes.Count>0,"Event"=>e.Status=="Event","Issue"=>e.Status is "Prepared" or "Partial",_=>true
        }).ToArray();
        if(rows.Length==0&&engine.Entries.Count!=0)body.Children.Add(Intro(L("Nothing in this category.","Nu sunt înregistrări în această categorie.")));
        int count=40;
        if(int.TryParse(filter,out int more))count=more;
        foreach(var entry in rows.Take(count))
        {
            var details=V();
            var actions=H();
            if(entry.Changes.Count>0){
                if(entry.Status!="RolledBack"&&!engine.Elevated)actions.Children.Add(Btn(L("Preview restore","Verifică restaurarea"),()=>PreviewRestore(entry)));
                actions.Children.Add(IconBtn("\uE70D",L("Show changes","Arată modificările"),()=>{
                    if(details.Children.Count==0)foreach(var c in entry.Changes)details.Children.Add(Diff(c,false));else details.Children.Clear();
                }));
            }
            var text=entry.Status=="Event"?entry.Note:Outcome(entry.Status)+"  ·  "+entry.Changes.Count;
            if(entry.Status!="Event"&&entry.Note!=""&&engine.Index.TryGetValue(entry.Note,out var issue))text+="  ·  "+issue.Title(ro);
            var color=entry.Status is "Prepared" or "Partial"?Amber:Txt;
            body.Children.Add(Box(V(Row(V(T(text,14,color,true,5),T(entry.Time.LocalDateTime.ToString("g")+(entry.UndoOf!=""?L("    /    Restore","    /    Restaurare"):""),12,Sub,false,6)),actions),details)));
        }
        if(count<rows.Length)body.Children.Add(Btn(L("Show more","Arată mai multe"),()=>{filter=(count+50).ToString();Go(page,true,true);}));
        return body;
    }
}
