#if QA
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Luma;

static partial class Quality
{
    static int checks;
    internal static void Test(bool b,string label)
    {
        if(!b)throw new Exception("Failed: "+label);
        checks++;
    }
    static void RequireFailure(Action action,string label)
    {
        try{action();}catch{checks++;return;}
        throw new Exception("Expected failure: "+label);
    }
    static string ConsoleLine(string file,string args)=>Shell.ConsoleArguments(file,args);
    public static int Run(string[] args)
    {
        try{
            string dir=Path.GetFullPath(args[0]);Directory.CreateDirectory(dir);
            Files.Root=dir;
            var unique=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var keys=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Test(Catalog.All.Count>=80,"count");
            foreach(var t in Catalog.All)
            {
                Test(unique.Add(t.Id),"unique id "+t.Id);
                Test(keys.Add(t.Path+"\\"+t.Name),"unique key "+t.Name);
                Test(t.Path.StartsWith(@"Software\Microsoft\",StringComparison.OrdinalIgnoreCase)||t.Path.StartsWith(@"Control Panel\",StringComparison.OrdinalIgnoreCase)||t.Path==@"Keyboard Layout\Toggle",t.Path);
                Test(t.TitleEn!=""&&t.TitleRo!=""&&t.DescriptionEn.Length>10&&t.DescriptionRo.Length>10,"labels "+t.Id);
                Test(Uri.TryCreate(t.Source,UriKind.Absolute,out var url)&&url.Scheme=="https","url "+t.Id);
                Test(t.MinBuild<=t.MaxBuild,"build bounds");
                Test(t.On.GetType()==t.Off.GetType() && !Equals(t.On,t.Off),"values "+t.Id);
                Test(t.Effect is "Immediate" or "Explorer" or "SignOut" or "Restart" or "App","effect "+t.Effect);
                Test(t.Risk==0||t.Profiles=="","profile excludes caution "+t.Id);
                var s=new Simulation();var e=new Engine(s,t.MinBuild);
                var custom=t.On is int?Value.From(2345):Value.From("custom");
                foreach(var prior in new[]{Value.Missing,custom,t.Target(false),t.Target(true)})
                {
                    s.Data[t.Id]=prior;e.Refresh();
                    e.Stage(t,prior!=t.Target(true));
                    Test(s.Read(t)==prior,"staging writes nothing");
                    Test(e.Commit()=="Applied","commit "+t.Id);
                    Test(s.Read(t)==t.Target(prior!=t.Target(true)),"verify");
                    e.RestorePreview(e.Entries.First());
                    Test(e.Commit()=="Applied" && s.Read(t)==prior,"undo "+t.Id);
                }
            }
            var store=new Simulation();
            var eng=new Engine(store);
            var all=eng.Index.Values.Where(t=>t.Supports(eng.Build)).ToArray();
            var one=all[0];var two=all[1];
            eng.Stage(one,true);eng.Stage(two,false);
            store.FailOnce=two.Id;
            Test(eng.Commit()=="RolledBack" && store.Read(one)==Value.Missing && store.Read(two)==Value.Missing,"partial failure rollback");
            eng.Stage(one,true);store.Data[one.Id]=one.Target(false);
            Test(eng.Commit()=="Conflict"&&store.Read(one)==one.Target(false),"conflict protection");
            eng.Clear();eng.Refresh();eng.Stage(one,true);
            var file=Path.Combine(dir,"test.json");
            Files.Save(file,eng.Export());eng.Clear();eng.Import(Files.Load<Profile>(file));
            Test(eng.Pending.Count==1 && eng.Pending[one.Id].After==one.Target(true),"round trip");
            RequireFailure(()=>eng.Import(new(1,new(){["untrusted-id"]=true})),"allowlist");
            Test(eng.Pending.Count==1,"unchanged plan after bad import");
            Test(eng.Commit()=="Applied","profile commit");
            var saved=eng.Entries.First();Files.Save(file,saved);
            Test(Files.Load<Entry>(file).Changes[0]==saved.Changes[0],"snapshot round trip");
            store.Data.Remove(one.Id);
            RequireFailure(()=>eng.RestorePreview(saved),"undo conflict");
            Test(ConsoleLine("Dism.exe","/Online /x").EndsWith("exit /b !LUMA_EXIT!\"")&&ConsoleLine("sfc.exe","/verifyonly").Contains("\\sfc.exe\" /verifyonly & "),"tool report stays open");
            foreach(var b in new[]{21999,22000,22621,26100,26200})
            {
                var e=new Engine(new Simulation(),b);
                Console.WriteLine($"Build {b}: {e.Current.Values.Count(v=>v!=null)} supported");
                if(b<22000)Test(!e.Current.Values.Any(v=>v!=null),"old OS");
                foreach(var t in Catalog.All.Where(t=>t.Supports(b)))e.Stage(t,true);
                if(b>=22000)Test(e.Commit()=="Applied","batch");
            }
            FaultTests(dir);
            AdjustmentChecks();
            OptionChecks();
            DeviceChecks();
            BackupChecks(dir);
            foreach(bool ro in new[]{false,true})new Shell(true,ro).CheckInteractions();

            foreach(bool ro in new[]{false,true})new Shell(true,ro).CheckScreens(dir);
            new Shell(true,true).CheckCompact(dir);
            Console.WriteLine($"Core checks {checks}, applications {AppsPage.SelfTest()}, OneDrive {DrivePage.SelfTest()}, stability {StabilityPage.SelfTest()}, storage {StoragePage.SelfTest()}");
            using var icon=File.Create(Path.Combine(dir,"Luma.ico"));
            using var writer=new BinaryWriter(icon);
            var sizes=new[]{16,24,32,48,64,128,256};
            var images=sizes.Select(sz=>{
                var m=new Mark{Width=sz,Height=sz};
                return Render(m,sz,sz);
            }).ToList();
            writer.Write((short)0);writer.Write((short)1);writer.Write((short)sizes.Length);
            int offset=6+sizes.Length*16;
            for(int i=0;i<sizes.Length;i++){
                writer.Write((byte)sizes[i]);writer.Write((byte)sizes[i]);writer.Write((short)0);writer.Write((short)1);
                writer.Write((short)32);writer.Write(images[i].Length);writer.Write(offset);offset+=images[i].Length;
            }
            foreach(var image in images)writer.Write(image);
            Console.WriteLine("PASS");return 0;
        }
        catch(Exception ex){Console.Error.WriteLine(ex);return 2;}
    }
    public static byte[] Render(FrameworkElement el,int w,int h)
    {
        el.Measure(new Size(w,h));el.Arrange(new Rect(0,0,w,h));el.UpdateLayout();
        var bmp=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);bmp.Render(el);
        var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bmp));
        using var stream=new MemoryStream();png.Save(stream);return stream.ToArray();
    }
}
partial class Shell
{
    internal void CheckScreens(string dir)
    {
        layout.Background=B(Bg);
        foreach(var p in pages.Keys)
        {
            if(p=="Search")search.Text="Explorer";
            if(p is "History" or "Backups"){engine.Stage(Catalog.All.First(x=>x.Supports(engine.Build)),true);engine.Commit();}
            if(p=="Review")foreach(var t in Catalog.All.Where(x=>x.Profiles.Contains("Balanced")&&x.Supports(engine.Build)))engine.Stage(t,true);
            Go(p,true);
            var data=Quality.Render(layout,ro?1060:1260,ro?735:850);
            File.WriteAllBytes(Path.Combine(dir,(ro?"ro-":"en-")+p+".png"),data);
        }
        Console.WriteLine($"Rendered {pages.Count} pages, RO={ro}");
    }
}
#endif
