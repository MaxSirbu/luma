using System;
using System.Linq;
using System.Text.Json;

namespace Luma;

public static partial class AppsPage
{
    public static int SelfTest()
    {
        int count=0;
        void Expect(bool value)
        {
            if(!value) throw new InvalidOperationException($"Apps test {count+1} failed");
            count++;
        }
        Expect(Options.Length == Options.Select(x=>x.Family).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Expect(Original.Count == Options.Length);
        var samples=Options.Select(Sample).ToArray();
        Expect(Options.All(c=>c.Description(true).Length>30 && c.Description(false).Length>30 && !c.Store.Contains(' ')));
        Expect(samples.All(p=>Ready(p,samples)));
        var first=samples[0];
        Expect(samples.All(p=>!Allowed(p with { Eligible=false })));
        Expect(!Allowed(first with { Full=first.Full + "'" }));
        Expect(!Allowed(first with { Family=first.Family.Replace("8wekyb3d8bbwe", "bad") }));
        Expect(!Allowed(first with { Full=first.Full.Replace("1.0.0.0","2.0.0.0") }));
        Expect(!Allowed(first with { Name=first.Name+"*", Full=first.Full.Replace(first.Name,first.Name+"*") }));
        Expect(!Allowed(first with { Full=first.Full.Replace("x64__","x64_resources_") }));
        Expect(!Allowed(first with { Full=first.Full.Replace("x64","x64;") }));
        Expect(!Ready(first,[]));
        Expect(!Ready(first,[first,first]));
        Expect(!Ready(first,[first with { Full="X" }]));
        Expect(!Ready(first,[first with { Eligible=false }]));
        Expect(new[] { "Microsoft.WindowsStore", "Microsoft.DesktopAppInstaller", "Microsoft.SecHealthUI",
            "Microsoft.VCLibs.140.00", "Microsoft.Windows.StartMenuExperienceHost", "Microsoft.OneDrive", "Microsoft.WindowsCalculator" }
            .All(key=>!Allowed(Sample(Options[0] with {Name=key}))));
        Expect(!RemovalScript.Contains("-AllUsers") && !RemovalScript.Contains("-User ") && !RemovalScript.Contains("Provisioned"));
        Expect(!InventoryScript.Contains("Remove-") && !StartupScript.Contains("Remove-"));
        Expect(!IsBusy);
        var simulation=Scan(true).GetAwaiter().GetResult();
        Expect(simulation.Packages.Count(x=>Ready(x,simulation.Packages))==8);
        Expect(simulation.Programs.Length==2);
        Expect(JsonSerializer.Deserialize<Package[]>(JsonSerializer.Serialize(simulation.Packages))!.SequenceEqual(simulation.Packages));
        var startup=StartupScan(true).GetAwaiter().GetResult();
        Expect(startup.Entries.Select(x=>x.Source).Distinct().Count()==4);
        Expect(startup.Entries.All(x=>Explain(x,true)!=Explain(x,false) && SourceName(x,true)!=SourceName(x,false)));
        Expect(startup.Entries.All(x=>OriginMatches(x,0) && Enumerable.Range(1,3).Count(n=>OriginMatches(x,n))==1));
        Expect(startup.Entries.Count(x=>OriginMatches(x,1))==3);
        Expect(startup.Entries.All(x=>OriginPath(x).Length>10 && !OriginMatches(x,4)));
        Expect(Matches("  editor ", "Video Editor", "Clipchamp") && !Matches("editor", "Teams"));
        TestUpdates(Expect);
        return count;
    }
}

