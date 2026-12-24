using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Luma;

public static partial class AppsPage
{
    private const string SourceSample =
        """{"Arg":"https://cdn.winget.microsoft.com/cache","Data":"Microsoft.Winget.Source_8wekyb3d8bbwe","Explicit":false,"Identifier":"Microsoft.Winget.Source_8wekyb3d8bbwe","Name":"winget","TrustLevel":["Trusted","StoreOrigin"],"Type":"Microsoft.PreIndexed.Package"}""";
    private const string SampleHeader = "Nume    ID     Versiune   Disponibilă   Sursă\n--------------------------------------------\n";
    private const string SampleRow = "7-Zip 25.01 (x64)       7zip.7zip     25.01  26.04  winget";
    private static string SampleMetadata(UpdateInfo info) =>
        $"Găsit [{info.Item.Id}]\nVersiune: {info.Item.Available}\nProgram de instalare:\n  Tip: {info.Installer}\n  Adresă: {info.Address}\n  SHA256: {info.Hash}\n  Distribuție offline: da";

    private static void TestUpdates(Action<bool> expect)
    {
        static bool Reject(Action action)
        {
            try { action();return false; }
            catch(UpdateError){ return true; }
        }
        var sample=DemoUpdates().Rows[0];
        var info=DemoInfo(sample);
        var show=SampleMetadata(info);
        // Release examples from microsoft/winget-pkgs. These strings are never fetched or launched.
        var examples=new (string Id,string Version,string Url)[]
        {
            ("7zip.7zip","26.04","https://www.7-zip.org/a/7z2604-x64.exe"),
            ("Git.Git","2.54.0","https://github.com/git-for-windows/git/releases/download/v2.54.0.windows.1/Git-2.54.0-64-bit.exe"),
            ("Microsoft.VisualStudioCode","1.136.0","https://vscode.download.prss.microsoft.com/dbazure/download/stable/520fb30b2d3d324b4cb2342f6e88e2cd93751de1/VSCodeUserSetup-x64-1.136.0.exe"),
            ("Microsoft.PowerToys","0.78.0","https://github.com/microsoft/PowerToys/releases/download/v0.78.0/PowerToysUserSetup-0.78.0-x64.exe"),
            ("Microsoft.PowerShell","7.5.4.0","https://github.com/PowerShell/PowerShell/releases/download/v7.5.4/PowerShell-7.5.4-win-x64.msi"),
            ("VideoLAN.VLC","3.0.20","https://download.videolan.org/videolan/vlc/3.0.20/win64/vlc-3.0.20-win64.exe"),
            ("Notepad++.Notepad++","8.8.9","https://github.com/notepad-plus-plus/notepad-plus-plus/releases/download/v8.8.9/npp.8.8.9.Installer.x64.exe"),
            ("OpenJS.NodeJS.LTS","24.17.0","https://nodejs.org/dist/v24.17.0/node-v24.17.0-x64.msi"),
            ("BlenderFoundation.Blender","4.1.0","https://download.blender.org/release/Blender4.1/blender-4.1.0-windows-x64.msi"),
            ("SumatraPDF.SumatraPDF","3.5.2","https://files2.sumatrapdfreader.org/software/sumatrapdf/rel/3.5.2/SumatraPDF-3.5.2-64-install.exe"),
            ("Audacity.Audacity","3.7.4","https://github.com/audacity/audacity/releases/download/Audacity-3.7.4/audacity-win-3.7.4-64bit.exe"),
            ("ShareX.ShareX","17.0.0","https://github.com/ShareX/ShareX/releases/download/v17.0.0/ShareX-17.0.0-setup.exe"),
            ("Python.Python.3.12","3.12.0","https://www.python.org/ftp/python/3.12.0/python-3.12.0-amd64.exe"),
            ("Python.Python.3.13","3.13.0","https://www.python.org/ftp/python/3.13.0/python-3.13.0-amd64.exe"),
        };
        expect(examples.Length==Vendors.Count);
        foreach(var route in examples)
        {
            var pkg=new Upgrade(route.Id,"0.0",route.Version);
            expect(TrustedInstaller(pkg,route.Url));
            expect(!TrustedInstaller(pkg,route.Url+".zip"));
            expect(!TrustedInstaller(pkg,route.Url.Replace("https://","https://example.invalid/")));
        }
        var single=new Reply(0,SampleHeader+SampleRow);
        expect(TrustedSource(SourceSample));
        expect(!TrustedSource(SourceSample.Replace("cdn.winget.microsoft.com","example.invalid")));
        expect(!TrustedSource(SourceSample.Replace("cache","cache/../other")));
        expect(!TrustedSource(SourceSample.Replace("StoreOrigin","Explicit")));
        expect(!TrustedSource(SourceSample.Replace("Microsoft.PreIndexed.Package","Microsoft.Rest")));
        expect(!TrustedSource(SourceSample.Replace("Trusted","trusted")));
        expect(!TrustedSource(SourceSample.Replace("8wekyb3d8bbwe","0000000000000")));
        expect(!TrustedSource(SourceSample.Replace("\"Arg\":","\"Arg\":\"invalid\",\"Arg\":")));
        expect(!TrustedSource(SourceSample.Replace("}",",\"Header\":1}")));
        expect(TrustedSource(SourceSample.Replace("}",",\"Priority\":0}")));
        expect(!TrustedSource(SourceSample.Replace("}",",\"Priority\":\"0\"}")));
        expect(!TrustedSource("[]"));
        expect(!TrustedSource(SourceSample+SourceSample));
        expect(!LocatorScript.Contains("Remove-") && !LocatorScript.Contains("Add-"));
        string full="Microsoft.DesktopAppInstaller_1.26.1000.0_x64__8wekyb3d8bbwe";
        string path=@"C:\Program Files\WindowsApps\"+full;
        expect(ValidPackagePath(new(full,path),@"C:\Program Files"));
        expect(!ValidPackagePath(new(full,@"D:\WindowsApps\"+full),@"C:\Program Files"));
        expect(!ValidPackagePath(new(full+"..",path+".."),@"C:\Program Files"));
        expect(!ValidPackagePath(new(full.Replace("x64","x86"),path.Replace("x64","x86")),@"C:\Program Files"));
        expect(ParseRow(SampleRow,false)==sample);
        expect(ParseRow("圧縮アプリ    7zip.7zip   25.01   26.04",false)==sample);
        expect(ParseRow("Éditeur   Notepad++.Notepad++  8.8.0 8.8.9 winget",false)?.Id=="Notepad++.Notepad++");
        expect(ParseRow("7-Zip 7zip.7zip 25.01 26.04 other",false)==null);
        expect(ParseRow("7-Zip 7zip.7… 25.01 26.04 winget",false)==null);
        expect(ParseRow("7-Zip 7zip.7zip Unknown 26.04 winget",false)==null);
        expect(ParseRow("7-Zip 7zip.7zip 25.01 26.04-rc1",false)==null);
        expect(ParseRow("7-Zip 7zip.7zip 25.01 26.04;test",false)==null);
        expect(ParseRow("7-Zip 7zip.7zip 25.01 --force",false)==null);
        expect(!Supported(new("Contoso.Unverified","1.0","2.0")));
        expect(!Supported(new("7ZIP.7zip","1.0","2.0")));
        expect(!Supported(new("7zip.7zip","3.0","2.0")));
        expect(!Supported(new("7zip.7zip","3.0","3.0.0")));
        expect(!Newer("999999999999.0","2.0"));
        expect(Newer("1.10.0","1.9.9"));
        expect(ReadTable(new(NotFound,"")).Rows.Length==0);
        expect(ReadTable(new(0,"No installed package found matching input criteria.")) is {Rows.Length:0,Partial:false});
        expect(ReadTable(new(0,"Nu s-a găsit niciun pachet instalat.\r\n")) is {Rows.Length:0,Partial:false});
        expect(Reject(()=>ReadTable(new(0,""))));
        expect(Reject(()=>ReadTable(new(0,"7-Zip 7zip.7… 25.01 26.04 winget"))));
        expect(ReadTable(new(0,SampleHeader+"Tool App.Thing 1.2.0 1.2.3-beta winget")) is {Rows.Length:0,Partial:true});
        expect(ReadTable(single).Rows.SequenceEqual([sample]));
        expect(ReadTable(new(0, single.Output+"\n1 upgrade available.")).Partial==false);
        expect(ReadTable(new(0,single.Output+"\nUnreadable App.Thing Unknown 4.0")).Partial);
        expect(Reject(()=>ReadTable(new(0,single.Output+"\n"+SampleRow))));
        expect(Reject(()=>ReadTable(new(0,SampleRow))));
        expect(Reject(()=>CheckSingle(new(0,single.Output+"\n"+SampleRow),sample,false)));
        expect(Reject(()=>CheckSingle(single,sample,true)));
        expect(Reject(()=>CheckSingle(new(0,single.Output.Replace("26.04","27.00")),sample,false)));
        expect(DemoUpdates().Rows.Where(Supported).All(p=>{
            var demo=DemoInfo(p);return ReadMetadata(new(0,SampleMetadata(demo)),p,demo.Scope)==demo;
        }));
        expect(Reject(()=>ReadMetadata(new(0,show.Replace("7-zip.org","7-zip.org.example.invalid")),sample,"machine")));
        expect(Reject(()=>ReadMetadata(new(0,show.Replace("https://","http://")),sample,"machine")));
        expect(Reject(()=>ReadMetadata(new(0,show.Replace("7z2604","../../7z2604")),sample,"machine")));
        expect(Reject(()=>ReadMetadata(new(0,show.Replace("7z2604","7z2605")),sample,"machine")));
        expect(Reject(()=>ReadMetadata(new(0,show.Replace("x64.exe","x64.exe?alternate")),sample,"machine")));
        expect(Reject(()=>ReadMetadata(new(0,show.Replace("26.04","26.05")),sample,"machine")));
        expect(Reject(()=>ReadMetadata(new(0,show.Replace("Tip: exe","Tip: zip")),sample,"machine")));
        expect(Reject(()=>ReadMetadata(new(0,show.Replace(info.Hash,"invalid")),sample,"machine")));
        expect(Reject(()=>ReadMetadata(new(0,show+"\n  Hash: "+info.Hash),sample,"machine")));
        expect(Reject(()=>ReadMetadata(new(0,show+"\n    - Package dependencies"),sample,"machine")));
        expect(Reject(()=>ReadMetadata(new(0,show.Replace("[7zip.7zip]","[7zip.Other]")),sample,"machine")));
        expect(Reject(()=>InstallerArgs(sample with { Id="Unknown.Package" },"machine",true)));
        expect(Reject(()=>InstallerArgs(sample,"global",true)));
        expect(Reject(()=>InstallerArgs(sample with { Available="2.0 --silent" },"machine",true)));
        string[] bad=["--all","--accept-package-agreements","--accept-source-agreements","--silent","--override",
            "--force","--allow-reboot","--ignore-security-hash","--include-pinned","--include-unknown"];
        var args=InstallerArgs(sample,"machine",true);
        expect(!args.Intersect(bad).Any() && args[0]=="upgrade" && args.Contains("--interactive") && args.Contains("--exact"));
        expect(args[Array.IndexOf(args,"--version")+1]==sample.Available && args[Array.IndexOf(args,"--id")+1]==sample.Id);
        expect(args[Array.IndexOf(args,"--source")+1]=="winget");
        expect(CheckUpdates(true,default).GetAwaiter().GetResult().Rows.Length==4);

        foreach(string scenario in new[]{"success","stale","moved","blocked","changed-hash","untrusted","license","unconfirmed","both-scopes","unavailable"})
        {
            int calls=0;
            Task<Reply> Fixture(string[] argv,CancellationToken ct)
            {
                ct.ThrowIfCancellationRequested();
                if(argv.Intersect(bad).Any())throw new InvalidOperationException("Unexpected WinGet argument");
                Reply result;
                switch(argv[0])
                {
                    case "source":
                        result=new(0,scenario=="untrusted"?"{}":SourceSample);
                        break;
                    case "list":
                        if(argv.Contains("user") && scenario!="both-scopes")result=new(NotFound,"");
                        else if(argv.Contains("--upgrade-available") && scenario=="blocked")result=new(NotApplicable,"");
                        else if(calls>0 && scenario!="unconfirmed")result=new(0,SampleHeader+"7-Zip 26.04   7zip.7zip   26.04   winget");
                        else result=scenario=="stale"?new(0,single.Output.Replace("25.01  26.04","25.02  26.04")):single;
                        break;
                    case "show":
                        result=scenario switch
                        {
                            "moved"=>new(0,show.Replace("7-zip.org","host.invalid")),
                            "changed-hash"=>new(0,show.Replace(info.Hash,new string('B',64))),
                            "unavailable"=>new(NotApplicable,""),
                            _=>new(0,show)
                        };
                        break;
                    case "upgrade":
                        calls++;
                        if(!argv.SequenceEqual(args))throw new InvalidOperationException("Changed WinGet upgrade request");
                        result=new(scenario=="license"?unchecked((int)0x8A150041):0,"");
                        break;
                    default: throw new InvalidOperationException("Unexpected WinGet command");
                }
                return Task.FromResult(result);
            }
            bool failed=Reject(()=>UpgradeExact(Fixture,info,default).GetAwaiter().GetResult());
            expect(failed==(scenario!="success"));
            expect(calls==(scenario is "success" or "unconfirmed" or "license"?1:0));
        }
    }
}

