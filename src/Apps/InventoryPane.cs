using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace Luma;

public static partial class AppsPage
{
    private sealed class InventoryPane(bool ro,bool demo)
    {
        private readonly StackPanel pane=new();
        private InventoryItem[] all=[];
        private Snapshot? snapshot;
        private InventoryDiff? diff;
        private InventoryFile? savedDemo;
        private int group,sort,capacity=30;
        private string query="",message="";
        private string T(string en,string romanian)=>ro?romanian:en;

        public FrameworkElement View(Snapshot inventory,string search)
        {
            if(!ReferenceEquals(snapshot,inventory))
            {
                snapshot=inventory;
                all=Inventory(inventory);
                capacity=30;
                diff=null;
                message="";
            }
            if(query!=search)capacity=30;
            query=search;
            Render();
            return pane;
        }

        private string Scope(bool user)=>user?T("Your account","Contul tău"):T("All accounts","Toate conturile");
        private string Size(int kib)
        {
            if(kib<=0)return "";
            var format=CultureInfo.GetCultureInfo(ro?"ro-RO":"en-US");
            if(kib<1024)return kib+" KiB";
            return kib>=1048576?(kib/1048576d).ToString("0.##",format)+" GiB":(kib/1024d).ToString("0.##",format)+" MiB";
        }

        private string Signature(string raw)=>raw switch
        {
            "System"=>T("System","Sistem"),"Store"=>"Microsoft Store","Developer"=>T("Developer","Dezvoltator"),
            "Enterprise"=>T("Enterprise","Organizație"),_=>T("Unavailable","Indisponibilă")
        };

        private static string Joined(params string[] parts)=>string.Join("    ·    ",parts.Where(x=>!string.IsNullOrWhiteSpace(x)));
        private TextBlock Data(string title,string value)
        {
            var line=Hint(title+"    "+(value.Length==0?"—":value));
            line.Margin=new Thickness(0,2,0,3);
            return line;
        }

        private StackPanel Details(InventoryItem item)
        {
            var details=new StackPanel { Margin=new Thickness(0,12,0,2) };
            var note=Hint("",Warn);
            var actions=new WrapPanel { Margin=new Thickness(0,10,0,0) };
            details.Children.Add(Data(T("Publisher","Editor"),item.Publisher));
            details.Children.Add(Data(T("Version","Versiune"),item.Version));
            if(item.App is { } p)
            {
                if (Lookup(p) is { } c)details.Children.Add(Hint(c.Description(ro)));
                details.Children.Add(Data(T("Package","Pachet"),item.Details));
                details.Children.Add(Data(T("Package family","Familie de pachete"),CleanField(p.Family)));
                details.Children.Add(Data(T("Signature","Semnătură"),Signature(p.Signature)));
                if(p.StartId.Length>0)details.Children.Add(Data(T("Start menu ID","Identificator Start"),CleanField(p.StartId)));
                details.Children.Add(Hint(T("Windows may offer Repair, Reset or Uninstall in Advanced options. Reset or removal can erase local app data. Save it first.",
                    "În Opțiuni avansate, Windows poate oferi Reparare, Resetare sau Dezinstalare. Salvează datele locale înainte de resetare sau dezinstalare, deoarece se pot pierde."),Warn));
                if(AllowStart(p) && snapshot!.Packages.Count(x=>Eq(x.Family,p.Family))==1)
                    actions.Children.Add(OpenButton(p,demo,ro,note));
                if(AppSettings(p) is string uri)
                    actions.Children.Add(Command(T("App settings","Setările aplicației"),()=>Launch(demo,uri,ro,note),true));
                if(Lookup(p) is { } choice)
                    actions.Children.Add(Command(T("Search Store","Caută în Store"),()=>Launch(demo,choice.Store,ro,note)));
            }
            else
            {
                details.Children.Add(Data(T("Registry view","Vizualizare registru"),item.Details));
                details.Children.Add(Data(T("Estimated size","Dimensiune estimată"),Size(item.SizeKiB)));
                details.Children.Add(Data(T("Reported install or service date","Data raportată a instalării sau întreținerii"),item.Date));
                details.Children.Add(Hint(T("Windows lists this desktop program by name. Find it in Installed apps and choose Modify, Repair or Uninstall where available. Check the publisher first.",
                    "Caută programul după nume în Aplicații instalate. Verifică editorul, apoi alege Modificare, Reparare sau Dezinstalare, dacă opțiunea este disponibilă.")));
            }
            actions.Children.Add(Command(T("Installed apps","Aplicații instalate"),()=>Launch(demo,"ms-settings:appsfeatures",ro,note)));
            details.Children.Add(actions);
            details.Children.Add(note);
            return details;
        }

        private Border Card(InventoryItem item)
        {
            var container=new StackPanel();
            var line=new DockPanel();
            var more=Command(T("Details","Detalii"));
            more.Margin=new Thickness(14,0,0,0);
            System.Windows.Automation.AutomationProperties.SetName(more,T("Details for ","Detalii pentru ")+item.Name);
            DockPanel.SetDock(more,Dock.Right);
            line.Children.Add(more);
            var text=new StackPanel();
            text.Children.Add(Label(item.Name,15,Ink,true));
            string meta=Joined(item.Publisher,item.Version,Size(item.SizeKiB),item.Date);
            if(meta!="")text.Children.Add(Hint(meta));
            string source=Joined(item.Kind,item.App==null?"":Signature(item.App.Signature),item.Architecture,Scope(item.User));
            text.Children.Add(Hint(source,"#98ABC1"));
            if(diff!=null)text.Children.Add(Hint(diff.Added.Contains(item)?T("New match","Înregistrare nouă"):T("Version changed","Versiune modificată"),Mint));
            line.Children.Add(text);
            container.Children.Add(line);
            more.Click+=(_,_)=>{
                if(container.Children.Count==1)
                {
                    container.Children.Add(Details(item));
                    Caption(more,T("Collapse","Restrânge"));
                }
                else
                {
                    container.Children.RemoveAt(1);
                    Caption(more,T("Details","Detalii"));
                }
            };
            return Panel(container);
        }

        private WrapPanel Segments(string[] labels,int current,Action<int> change)
        {
            var panel=new WrapPanel();
            for(int i=0;i<labels.Length;i++)
            {
                int n=i;
                var button=Command(labels[n],()=>{ change(n);capacity=30;Render(); });
                button.Padding=new Thickness(12,7,12,8);
                if(n==current){button.Background=ColorOf("#1B3935");button.Foreground=ColorOf(Mint);}
                panel.Children.Add(button);
            }
            return panel;
        }

        private void Export()
        {
            try
            {
                if(snapshot is not {PackagesUnavailable:false,Incomplete:false})return;
                var file=MakeReport(all);
                if(demo)
                {
                    savedDemo=ParseReport(ReportBytes(file));
                    message=T("Simulation saved in memory. No file was written.","Simulare salvată în memorie. Nu s-a scris niciun fișier.");
                }
                else
                {
                    var picker=new SaveFileDialog { AddExtension=true,DefaultExt=".json",CheckPathExists=true,
                        OverwritePrompt=false,Filter="JSON  (*.json)|*.json",FileName="Luma-apps-"+DateTime.Now.ToString("yyyyMMdd-HHmmss",CultureInfo.InvariantCulture),
                        Title=T("Save a new local inventory file","Salvează un inventar local nou") };
                    if(picker.ShowDialog(Window.GetWindow(pane))!=true)return;
                    SaveReport(picker.FileName,file);
                    message=T("Saved the full inventory to a new JSON file.","Inventarul complet a fost salvat într-un fișier JSON nou.");
                }
            }
            catch(ReportLocationError) { message=T("Choose a new local JSON filename. Existing files and linked or network folders are excluded.",
                "Alege un nume nou pentru fișierul JSON local. Se exclud fișierele existente, folderele redirecționate și cele de rețea."); }
            catch { message=T("The inventory could not be saved. Check free space and write access to the folder.",
                "Inventarul nu a putut fi salvat. Verifică spațiul liber și dreptul de scriere în folder."); }
            Render();
        }

        private void CompareWithFile()
        {
            try
            {
                if(snapshot is not {PackagesUnavailable:false,Incomplete:false})return;
                InventoryFile previous;
                if(demo)
                {
                    var sample=all.Skip(1).Select((x,i)=>i==0?x with {Version="0.9"}:x)
                        .Append(all[^1] with {Name="Earlier demo",Version="1.0"}).ToArray();
                    previous=savedDemo??MakeReport(sample);
                }
                else
                {
                    var picker=new OpenFileDialog { Filter="JSON  (*.json)|*.json",CheckFileExists=true,Multiselect=false,
                        Title=T("Compare with a previous inventory","Compară cu un inventar anterior") };
                    if(picker.ShowDialog(Window.GetWindow(pane))!=true)return;
                    previous=LoadReport(picker.FileName);
                }
                diff=Compare(previous,all);
                message="";
                group=0;
                capacity=30;
            }
            catch(ReportLocationError) { message=T("Choose a file from a local folder. Linked and network folders are excluded.",
                "Alege un fișier dintr-un folder local. Se exclud legăturile și folderele de rețea."); }
            catch { message=T("Select an intact local Luma inventory under 4 MB.",
                "Alege un inventar Luma local, intact, mai mic de 4 MB."); }
            Render();
        }

        private void Render()
        {
            pane.Children.Clear();
            pane.Children.Add(Segments([T("All","Toate"),"Desktop",T("Packages","Pachete"),T("System","Sistem"),
                Scope(true),Scope(false)],group,i=>group=i));
            pane.Children.Add(Segments([T("Name A–Z","Nume A–Z"),T("Publisher","Editor"),
                T("Largest first","Cele mai mari"),T("Most recent","Cele mai recente")],sort,i=>sort=i));
            var tools=new WrapPanel();
            var export=Command(T("Export snapshot","Exportă inventar"),Export);
            var compare=Command(T("Compare","Compară"),CompareWithFile);
            var complete=snapshot is {PackagesUnavailable:false,Incomplete:false};
            compare.IsEnabled=export.IsEnabled=complete;
            tools.Children.Add(export);tools.Children.Add(compare);
            if(diff!=null)
                tools.Children.Add(Command(T("Leave comparison","Închide comparația"),()=>{diff=null;message="";Render();}));
            pane.Children.Add(tools);
            pane.Children.Add(Hint(complete?T("Full snapshot · JSON includes versions and public catalog names. Other names are hashed. File paths and publishers are omitted.",
                "Inventar complet · JSON include versiunile și numele publice din catalog. Alte nume sunt codificate prin hash. Căile și editorii sunt excluși."):
                T("A complete scan is required to export and compare.","Este necesară o scanare completă pentru export și comparare.")));
            if(sort>=2)pane.Children.Add(Hint(T("Only some desktop apps report estimated size and installation or service dates. Missing values appear last.",
                "Doar unele programe desktop raportează dimensiunea estimată și data instalării sau întreținerii. Valorile lipsă apar la final.")));
            if(message!="")pane.Children.Add(Hint(message,Warn));
            var source=all;
            InventoryStamp[] missing=[];
            if(diff!=null)
            {
                source=diff.Added.Concat(diff.Changed).ToArray();
                missing=diff.Missing.Where(x=>(group switch
                {
                    0=>true,1=>x.Type=="desktop",2=>x.Type!="desktop",3=>x.Type=="system",4=>x.Account=="user",5=>x.Account=="machine",_=>false
                }) && Matches(query,x.PublicName,x.Version,x.Id[..10],x.Type)).ToArray();
                pane.Children.Add(Hint(T($"Full comparison · {diff.Added.Length} new · {diff.Changed.Length} versions changed · {diff.Missing.Length} unmatched · {diff.Matching} unchanged",
                    $"Comparație completă · {diff.Added.Length} noi · {diff.Changed.Length} versiuni modificate · {diff.Missing.Length} negăsite · {diff.Matching} neschimbate"),Mint));
                if(diff.Missing.Length>0)pane.Children.Add(Hint(T("A different name or publisher can also cause a missing match.",
                    "Și o schimbare a numelui sau a editorului poate duce la lipsa unei potriviri.")));
            }
            var visible=FilterInventory(source,query,group,sort);
            int total=visible.Length+missing.Length;
            var count=Label(T($"Matching entries   ·   {total}",$"Înregistrări găsite   ·   {total}"),13,Mint,true);
            count.Margin=new Thickness(0,12,0,10);
            pane.Children.Add(count);
            foreach(var x in visible.Take(capacity))pane.Children.Add(Card(x));
            foreach(var old in missing.Take(Math.Max(0,capacity-visible.Length)))
            {
                var name=old.PublicName!=""?old.PublicName:(old.Type=="desktop"?"Desktop":"Appx / MSIX")+"  ·  #"+old.Id[..10];
                pane.Children.Add(Row(name,T("No current match","Nicio potrivire actuală"),Joined(old.Version,Scope(old.Account=="user"))));
            }
            if(total>capacity)pane.Children.Add(Command(T("Show more","Afișează mai multe"),()=>{capacity+=30;Render();}));
            if(total==0)pane.Children.Add(Panel(Label(diff!=null?T("No differences for these filters.","Nu sunt diferențe pentru aceste filtre."):
                T("No matches. Change the search or filters.","Nicio potrivire. Modifică filtrele sau căutarea."),13,Muted)));
        }
    }
}
