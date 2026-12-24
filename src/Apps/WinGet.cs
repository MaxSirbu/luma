using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Luma;

public static partial class AppsPage
{
    // Only locate the registered, signed Store package. Never resolve WinGet on PATH.
    private const string LocatorScript = Prelude + """
        $found = @(Get-AppxPackage -Name Microsoft.DesktopAppInstaller -PackageTypeFilter Main)
        if ($found.Count -ne 1) { throw 'App Installer unavailable.' }
        $p = $found[0]
        if ($p.PackageFamilyName -ne 'Microsoft.DesktopAppInstaller_8wekyb3d8bbwe' -or
            $p.IsDevelopmentMode -ne $false -or $p.IsFramework -ne $false -or
            $p.IsPartiallyStaged -ne $false -or [string]$p.SignatureKind -ne 'Store' -or
            [string]$p.Status -ne 'Ok') { throw 'App Installer identity mismatch.' }
        ConvertTo-Json -InputObject ([pscustomobject]@{
            Package=[string]$p.PackageFullName; Directory=[string]$p.InstallLocation
        }) -Compress
        """;

    private sealed record AppInstaller(string Package, string Directory);
    private sealed record Upgrade(string Id, string Installed, string Available);
    private sealed record UpdateInfo(Upgrade Item, string Scope, string Installer, string Address, string Hash);
    private sealed record Updates(Upgrade[] Rows, bool Partial);
    private sealed record Reply(int Exit, string Output);
    private sealed record Vendor(string Title, string Type, string PathPattern, string En, string Ro);
    private enum Issue { Installer, Source, Agreements, Output, Changed, Package, Command, Verify, Timeout }
    private sealed class UpdateError(Issue problem, int code=0) : Exception
    {
        public Issue Problem { get; } = problem;
        public int Code { get; } = code;
    }

    private const string SourceIdentity = "Microsoft.Winget.Source_8wekyb3d8bbwe";
    private const string SourceUri = "https://cdn.winget.microsoft.com/cache";
    private const int NotFound = unchecked((int)0x8A150014);
    private const int NotApplicable = unchecked((int)0x8A15002B);

    // Route patterns are matched over the entire URL. Each expression contains an explicit
    // domain and filename. Only normal desktop installers qualify, never archives or scripts.
    private static readonly Dictionary<string,Vendor> Vendors = new(StringComparer.Ordinal)
    {
        ["7zip.7zip"] = new("7-Zip","exe", @"www\.7-zip\.org/a/7z[0-9]+-x64\.exe",
            "Close archive windows before updating the shell extension.", "Închide arhivele înainte de actualizarea extensiei Explorer."),
        ["Git.Git"] = new("Git for Windows","inno", @"github\.com/git-for-windows/git/releases/download/v[0-9.]+windows\.[0-9]+/Git-[0-9.]+-64-bit\.exe",
            "Finish repository operations and close terminal sessions.", "Finalizează operațiunile Git și închide sesiunile din terminal."),
        ["Microsoft.VisualStudioCode"] = new("Visual Studio Code","inno", @"vscode\.download\.prss\.microsoft\.com/dbazure/download/stable/[a-f0-9]{40}/VSCode(?:User)?Setup-x64-[0-9.]+\.exe",
            "Save your edits and stop debugging sessions.", "Salvează modificările și oprește sesiunile de depanare."),
        ["Microsoft.PowerToys"] = new("Microsoft PowerToys","burn", @"github\.com/microsoft/PowerToys/releases/download/v[0-9.]+/PowerToys(?:User)?Setup-[0-9.]+-x64\.exe",
            "Shortcuts and window layouts may stop working during the update.", "Comenzile rapide și aranjamentele ferestrelor se pot opri în timpul actualizării."),
        ["Microsoft.PowerShell"] = new("PowerShell","wix", @"github\.com/PowerShell/PowerShell/releases/download/v[0-9.]+/PowerShell-[0-9.]+-win-x64\.msi",
            "Finish scripts and close PowerShell 7 sessions.", "Finalizează scripturile și închide sesiunile PowerShell 7."),
        ["VideoLAN.VLC"] = new("VLC media player","nullsoft", @"download\.videolan\.org/videolan/vlc/[0-9.]+/win64/vlc-[0-9.]+-win64\.exe",
            "Finish recordings and stop playback.", "Finalizează înregistrările și oprește redarea."),
        ["Notepad++.Notepad++"] = new("Notepad++","nullsoft", @"github\.com/notepad-plus-plus/notepad-plus-plus/releases/download/v[0-9.]+/npp\.[0-9.]+\.Installer\.x64\.exe",
            "Save unsaved tabs and check plugin compatibility.", "Salvează filele deschise și verifică compatibilitatea extensiilor."),
        ["OpenJS.NodeJS.LTS"] = new("Node.js LTS","wix", @"nodejs\.org/dist/v[0-9.]+/node-v[0-9.]+-x64\.msi",
            "Check project compatibility and stop development servers.", "Verifică dacă proiectele sunt compatibile și oprește serverele de dezvoltare."),
        ["BlenderFoundation.Blender"] = new("Blender","wix", @"download\.blender\.org/release/Blender[0-9.]+/blender-[0-9.]+-windows-x64\.msi",
            "Save scenes and finish renders. Check add-on compatibility.", "Salvează scenele și finalizează randările. Verifică extensiile."),
        ["SumatraPDF.SumatraPDF"] = new("SumatraPDF","exe", @"files2\.sumatrapdfreader\.org/software/sumatrapdf/rel/[0-9.]+/SumatraPDF-[0-9.]+-64-install\.exe",
            "Close open documents and save annotations.", "Închide documentele și salvează adnotările."),
        ["Audacity.Audacity"] = new("Audacity","inno", @"github\.com/audacity/audacity/releases/download/Audacity-[0-9.]+/audacity-win-[0-9.]+-64bit\.exe",
            "Stop recording and save your audio projects.", "Oprește înregistrarea și salvează proiectele audio."),
        ["ShareX.ShareX"] = new("ShareX","inno", @"github\.com/ShareX/ShareX/releases/download/v[0-9.]+/ShareX-[0-9.]+-setup\.exe",
            "Complete pending captures and uploads.", "Finalizează capturile și încărcările în curs."),
        ["Python.Python.3.12"] = new("Python 3.12","burn", @"www\.python\.org/ftp/python/3\.12\.[0-9]+/python-3\.12\.[0-9]+-amd64\.exe",
            "Finish Python tasks and check your virtual environments.", "Finalizează sarcinile Python și verifică mediile virtuale."),
        ["Python.Python.3.13"] = new("Python 3.13","burn", @"www\.python\.org/ftp/python/3\.13\.[0-9]+/python-3\.13\.[0-9]+-amd64\.exe",
            "Finish Python tasks and check your virtual environments.", "Finalizează sarcinile Python și verifică mediile virtuale.")
    };

    private static bool TrustedSource(string text)
    {
        try
        {
            using var json=JsonDocument.Parse(text.Trim().TrimStart('\uFEFF'));
            var o=json.RootElement;
            var names=o.EnumerateObject().Select(p=>p.Name).ToList();
            if (names.Count!=names.Distinct(StringComparer.OrdinalIgnoreCase).Count() ||
                names.Any(n=>n is not ("Name" or "Type" or "Identifier" or "Arg" or "Data" or "TrustLevel" or "Explicit" or "Priority")))
                return false;
            if (o.TryGetProperty("Explicit",out var e) && e.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) return false;
            // Newer WinGet versions always export the numeric source priority.
            if (o.TryGetProperty("Priority",out var rank) && (rank.ValueKind!=JsonValueKind.Number || !rank.TryGetInt32(out _))) return false;
            var flags=o.GetProperty("TrustLevel").EnumerateArray().Select(f=>f.GetString()).ToArray();
            return o.GetProperty("Name").GetString()=="winget" &&
                o.GetProperty("Type").GetString()=="Microsoft.PreIndexed.Package" &&
                o.GetProperty("Arg").GetString()==SourceUri &&
                o.GetProperty("Identifier").GetString()==SourceIdentity &&
                o.GetProperty("Data").GetString()==SourceIdentity &&
                flags.Length==2 && flags.Contains("Trusted") && flags.Contains("StoreOrigin");
        }
        catch { return false; }
    }

    private static bool ValidPackagePath(AppInstaller app,string programFiles)
    {
        if (string.IsNullOrEmpty(programFiles) || app.Package==null || app.Directory==null ||
            !Regex.IsMatch(app.Package,@"\AMicrosoft\.DesktopAppInstaller_[0-9]{1,5}(\.[0-9]{1,5}){3}_x64__8wekyb3d8bbwe\z"))
            return false;
        return Eq(Path.Combine(programFiles,"WindowsApps",app.Package),app.Directory);
    }

    private static async Task<string> WinGetPath(bool demo,CancellationToken ct)
    {
        if (demo || RuntimeInformation.OSArchitecture!=Architecture.X64) throw new UpdateError(Issue.Installer);
        try
        {
            var json=await Execute(false,null,locateWinGet:true,cancel:ct);
            var app=JsonSerializer.Deserialize<AppInstaller>(json)!;
            string root=Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            if (!ValidPackagePath(app,root)) throw new InvalidDataException();
            var exe=Path.Combine(app.Directory,"winget.exe");
            foreach (var file in new[]{Path.Combine(root,"WindowsApps"),app.Directory,exe})
                if ((File.GetAttributes(file)&FileAttributes.ReparsePoint)!=0) throw new InvalidDataException();
            if(!File.Exists(exe)) throw new FileNotFoundException();
            return exe;
        }
        catch(OperationCanceledException) when(ct.IsCancellationRequested) { throw; }
        catch { throw new UpdateError(Issue.Installer); }
    }

    private static string[] Lines(string text)
    {
        if (text.Length>2_000_000) throw new UpdateError(Issue.Output);
        return text.Split(['\r','\n'],StringSplitOptions.RemoveEmptyEntries)
            .Select(x=>x.TrimEnd()).Where(x=>x.Length>0).ToArray();
    }

    private static bool Numeric(string v) => v.Length<=42 && Regex.IsMatch(v,@"\A[0-9]{1,8}(\.[0-9]{1,8}){1,4}\z");
    private static bool IdShape(string id) => id.Length<=100 && Regex.IsMatch(id,@"\A[A-Za-z0-9][A-Za-z0-9_+\-]*(\.[A-Za-z0-9][A-Za-z0-9_+\-]*)+\z");
    private static bool Newer(string after,string before)
    {
        if(!Numeric(after)||!Numeric(before))return false;
        var a=after.Split('.');var b=before.Split('.');
        for (int n=0;n<Math.Max(a.Length,b.Length);n++)
        {
            int x=n<a.Length?int.Parse(a[n],System.Globalization.CultureInfo.InvariantCulture):0;
            int y=n<b.Length?int.Parse(b[n],System.Globalization.CultureInfo.InvariantCulture):0;
            if(x!=y)return x>y;
        }
        return false;
    }

    private static bool Supported(Upgrade p) => Vendors.ContainsKey(p.Id) && Newer(p.Available,p.Installed);
    private static bool Divider(string s) => s.Length>=8 && s.All(c=>c=='-');

    // The translated headings and app names never become executable arguments. A single
    // source may omit its own column. Parse from the right, reject incomplete identities.
    private static Upgrade? ParseRow(string row,bool allowCurrent)
    {
        if (row.Length>2048 || row.Any(c=>char.IsControl(c) && c!='\t')) return null;
        var fields = row.Split([' ','\t'],StringSplitOptions.RemoveEmptyEntries);
        int end=fields.Length;
        if(end>0 && fields[end-1]=="winget") end--;
        if (end>=4 && IdShape(fields[end-3]) && Numeric(fields[end-2]) && Numeric(fields[end-1]))
            return new(fields[end-3],fields[end-2],fields[end-1]);
        if (allowCurrent && end>=3 && IdShape(fields[end-2]) && Numeric(fields[end-1]))
            return new(fields[end-2],fields[end-1],"");
        return null;
    }

    private static Updates ReadTable(Reply result)
    {
        if(result.Exit is NotFound or NotApplicable) return new([],false);
        var lines=Lines(RequireOk(result));
        int divider=Array.FindIndex(lines,Divider);
        if(divider<1)
        {
            // With nothing to update, WinGet exits with 0 and prints a translated sentence, not a table.
            if(lines.Length>0 && lines.All(x=>!Divider(x) && !x.Contains('…') && ParseRow(x,false)==null)) return new([],false);
            throw new UpdateError(Issue.Output);
        }
        var list=new List<Upgrade>();
        bool partial=false;
        foreach (string row in lines.Skip(divider+1))
        {
            if(Divider(row)) { partial=true;break; }
            var p=ParseRow(row,false);
            if (p==null || !Newer(p.Available,p.Installed))
            {
                if(row.Contains('…') || Regex.IsMatch(row,@"\S\.\S"))partial=true;
                continue;
            }
            list.Add(p);
        }
        var unique=list.GroupBy(x=>x.Id,StringComparer.OrdinalIgnoreCase).Where(g=>g.Count()==1).Select(g=>g.First()).ToArray();
        if (unique.Length==0)
        {
            // Updates exist, but none has an identity and version Luma can act on.
            if(list.Count==0 && partial) return new([],true);
            throw new UpdateError(Issue.Output);
        }
        return new(unique,partial || unique.Length!=list.Count);
    }

    private static void CheckSingle(Reply result,Upgrade item,bool post)
    {
        var lines=Lines(RequireOk(result));
        int i=Array.FindIndex(lines,Divider);
        if (i<1 || i+1>=lines.Length || lines.Count(Divider)!=1) throw new UpdateError(Issue.Changed);
        var parsed=ParseRow(lines[i+1],post);
        if(parsed==null || parsed.Id!=item.Id || (post ? parsed.Installed!=item.Available : parsed!=item))
            throw new UpdateError(post ? Issue.Verify : Issue.Changed);
        // Normal list output has exactly one row for an exact id, with no summary line.
        if(lines.Length!=i+2) throw new UpdateError(Issue.Changed);
    }

    private static bool TrustedInstaller(Upgrade item,string address)
    {
        if(!Supported(item) || address.Length>512 || address.Contains("..",StringComparison.Ordinal)) return false;
        var v=Vendors[item.Id];
        if(!Regex.IsMatch(address,@"\Ahttps://"+v.PathPattern+@"\z",RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(250)))
            return false;
        // Avoid approving a route whose filename no longer matches the version being reviewed.
        string file=address[(address.LastIndexOf('/')+1)..];
        if(item.Id=="7zip.7zip")return file=="7z"+item.Available.Replace(".","")+"-x64.exe";
        string release=item.Available;
        if(item.Id=="Microsoft.PowerShell" && release.Count(c=>c=='.')==3 && release.EndsWith(".0",StringComparison.Ordinal))
            release=release[..^2];
        return Regex.IsMatch(file,@"(?<![0-9])"+Regex.Escape(release)+@"(?![0-9]|\.[0-9])",RegexOptions.CultureInvariant);
    }

    private static UpdateInfo ReadMetadata(Reply reply,Upgrade item,string scope)
    {
        if(!Supported(item) || scope is not ("user" or "machine")) throw new UpdateError(Issue.Package);
        var vendor=Vendors[item.Id];
        var lines=Lines(RequireOk(reply));
        var ids=lines.Select((s,i)=>(s,i)).Where(x=>x.s.EndsWith("["+item.Id+"]",StringComparison.Ordinal)).ToArray();
        if(ids.Length!=1 || ids[0].i+1>=lines.Length || !lines[ids[0].i+1].EndsWith(" "+item.Available,StringComparison.Ordinal))
            throw new UpdateError(Issue.Changed);
        var hashes=lines.Select((s,i)=>(s,i)).Where(x=>Regex.IsMatch(x.s,@" [a-fA-F0-9]{64}\z")).ToArray();
        if(hashes.Length!=1 || hashes[0].i<3) throw new UpdateError(Issue.Package);
        int h=hashes[0].i;
        string url=lines[h-1].Split(' ')[^1], hash=lines[h][^64..];
        bool type=lines.Skip(Math.Max(0,h-3)).Take(2).Any(l=>l.EndsWith(" "+vendor.Type,StringComparison.OrdinalIgnoreCase));
        if(h<ids[0].i+4 || !type || !TrustedInstaller(item,url) || lines.Skip(h+1).Any(x=>x.TrimStart().StartsWith("- ",StringComparison.Ordinal)))
            throw new UpdateError(Issue.Package);
        if(item.Id is "Microsoft.VisualStudioCode" or "Microsoft.PowerToys")
            if((scope=="user")!=url.Contains("UserSetup",StringComparison.Ordinal)) throw new UpdateError(Issue.Package);
        return new(item,scope,vendor.Type,url,hash.ToUpperInvariant());
    }

    private static string RequireOk(Reply r)
    {
        if (r.Exit==0) return r.Output;
        if (r.Exit is unchecked((int)0x8A150041) or unchecked((int)0x8A150046)) throw new UpdateError(Issue.Agreements,r.Exit);
        throw new UpdateError(Issue.Command,r.Exit);
    }

    private static string[] ExactList(Upgrade item, string? scope=null)
    {
        if(!Supported(item) || scope is not (null or "machine" or "user")) throw new UpdateError(Issue.Package);
        string[] args=["list","--id",item.Id,"--exact","--source","winget","--disable-interactivity"];
        return scope==null?args:[..args,"--scope",scope];
    }

    private static string[] InstallerArgs(Upgrade item, string scope, bool install)
    {
        if(!Supported(item) || scope is not ("machine" or "user")) throw new UpdateError(Issue.Package);
        string[] args=[install?"upgrade":"show","--source","winget","--exact","--id",item.Id,"--version",item.Available,
            "--scope",scope,"--architecture","x64","--installer-type",Vendors[item.Id].Type,"--disable-interactivity"];
        return install?[..args,"--interactive","--skip-dependencies"]:args;
    }

    private delegate Task<Reply> Runner(string[] arguments,CancellationToken ct);

    private static async Task<Reply> RunCli(string exe,string[] args,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        bool install=args[0]=="upgrade";
        var start=new ProcessStartInfo(exe)
        {
            UseShellExecute=false, CreateNoWindow=true, WorkingDirectory=Path.GetDirectoryName(exe)!,
            RedirectStandardOutput=true, RedirectStandardError=true,RedirectStandardInput=true,
            StandardOutputEncoding=Encoding.UTF8, StandardErrorEncoding=Encoding.UTF8
        };
        foreach(string arg in args) start.ArgumentList.Add(arg);
        using var process=Process.Start(start)??throw new UpdateError(Issue.Installer);
        process.StandardInput.Close();
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(install?CancellationToken.None:token);
        if(!install)limit.CancelAfter(TimeSpan.FromSeconds(100));
        var output=process.StandardOutput.ReadToEndAsync(limit.Token);
        var errors=process.StandardError.ReadToEndAsync(limit.Token);
        try
        {
            // Never kill a running installer. Stop requests are honored between applications.
            await process.WaitForExitAsync(limit.Token);
            var stdout=await output;
            var stderr=await errors;
            if(process.ExitCode==0 && !string.IsNullOrWhiteSpace(stderr) && !install)throw new UpdateError(Issue.Output);
            return new(process.ExitCode,stdout);
        }
        catch(OperationCanceledException) when(!install)
        {
            try { if(!process.HasExited) process.Kill(); } catch { }
            if (!token.IsCancellationRequested) throw new UpdateError(Issue.Timeout);
            throw;
        }
    }

    private static async Task<Runner> ConnectWinGet(bool demo,CancellationToken ct)
    {
        if(demo) throw new UpdateError(Issue.Installer);
        var exe=await WinGetPath(demo,ct);
        ct.ThrowIfCancellationRequested();
        Runner runner=(args,token)=>RunCli(exe,args,token);
        await CheckSource(runner,ct);
        return runner;
    }

    private static async Task CheckSource(Runner run,CancellationToken ct)
    {
        var response=await run(["source","export","--name","winget","--disable-interactivity"],ct);
        if(!TrustedSource(RequireOk(response))) throw new UpdateError(Issue.Source);
    }

    private static async Task<Updates> CheckUpdates(bool demo,CancellationToken ct)
    {
        if(demo) return DemoUpdates();
        var run=await ConnectWinGet(false,ct);
        return ReadTable(await run(["list","--source","winget","--upgrade-available","--disable-interactivity"],ct));
    }

    private static async Task<UpdateInfo> Inspect(Runner run, Upgrade item, CancellationToken ct)
    {
        var offered=ReadTable(await run([..ExactList(item),"--upgrade-available"],ct));
        if(offered.Partial || offered.Rows.Length!=1 || offered.Rows[0]!=item)throw new UpdateError(Issue.Changed);
        CheckSingle(await run(ExactList(item),ct),item,false);
        var user=await run(ExactList(item,"user"),ct);
        var machine=await run(ExactList(item,"machine"),ct);
        if(user.Exit!=NotFound && machine.Exit!=NotFound) throw new UpdateError(Issue.Changed);
        string scope=user.Exit==NotFound?"machine":"user";
        CheckSingle(scope=="machine"?machine:user,item,false);
        return ReadMetadata(await run(InstallerArgs(item,scope,false),ct),item,scope);
    }

    private static async Task UpgradeExact(Runner run,UpdateInfo reviewed, CancellationToken ct)
    {
        var fresh=await Inspect(run,reviewed.Item,ct);
        if(fresh!=reviewed)throw new UpdateError(Issue.Changed);
        await CheckSource(run,ct);
        ct.ThrowIfCancellationRequested();
        RequireOk(await run(InstallerArgs(fresh.Item,fresh.Scope,true),CancellationToken.None));
        try
        {
            await CheckSource(run,CancellationToken.None);
            CheckSingle(await run(ExactList(fresh.Item,fresh.Scope),CancellationToken.None),fresh.Item,true);
        }
        catch { throw new UpdateError(Issue.Verify); }
    }
}

