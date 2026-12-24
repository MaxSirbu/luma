using System;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;

namespace Luma;

public static partial class AppsPage
{
    private sealed record InventoryItem(string Name,string Publisher,string Version,bool User,string Kind,
        string Details,string Architecture,string Date,int SizeKiB,Package? App)
    {
        public string Label => App==null?"desktop":App.Signature=="System"?"system":"package";
        public string Access => User?"user":"machine";
    }
    private static string CleanField(string? value)
    {
        if(string.IsNullOrWhiteSpace(value))return "";
        var display=Regex.Replace(value.Trim(),@"[\p{Cc}\p{Cf}]"," ");
        return display.Length<=180?display:display[..177]+"…";
    }

    private static InventoryItem[] Inventory(Snapshot snapshot)
    {
        var items=new List<InventoryItem>();
        foreach(var p in snapshot.Packages)
        {
            var publisher=CleanField(p.Publisher);
            if(publisher.StartsWith("CN=",StringComparison.OrdinalIgnoreCase))publisher=publisher[3..].Split(',')[0].Trim().Trim('"');
            if(Guid.TryParse(publisher,out _))publisher="";
            string name=Lookup(p)?.Title ?? (string.IsNullOrWhiteSpace(p.StartTitle)?p.Name:p.StartTitle);
            var columns=p.Full.Split('_');
            items.Add(new(CleanField(name),publisher,CleanField(p.Version),true,"Appx / MSIX",CleanField(p.Full),
                columns.Length==5?CleanField(columns[2]):"","",0,p));
        }
        foreach(var x in snapshot.Programs)
            items.Add(new(CleanField(x.Title),CleanField(x.Publisher),CleanField(x.Version),x.User,"Desktop",
                x.View==""?"":"Registry "+x.View+"-bit","",x.LastServiced,x.SizeKiB,null));
        return items.ToArray();
    }

    private static InventoryItem[] FilterInventory(InventoryItem[] items,string query,int filter,int sort)
    {
        var rows=items.Where(x=>(filter switch
        {
            0=>true,1=>x.App==null,2=>x.App!=null,3=>x.Label=="system",4=>x.User,5=>!x.User,_=>false
        }) && Matches(query,x.Name,x.Publisher,x.Version,x.Architecture,x.Date,x.Details,x.Kind,x.App?.Family??"",
            x.App?.Signature??"",x.App?.Name??""));
        var ordered=sort switch
        {
            1=>rows.OrderBy(x=>x.Publisher=="").ThenBy(x=>x.Publisher,StringComparer.CurrentCultureIgnoreCase),
            2=>rows.OrderByDescending(x=>x.SizeKiB),
            3=>rows.OrderByDescending(x=>x.Date,StringComparer.Ordinal),
            _=>rows.OrderBy(x=>x.Name,StringComparer.CurrentCultureIgnoreCase)
        };
        return ordered.ThenBy(x=>x.Name,StringComparer.CurrentCultureIgnoreCase).ThenBy(x=>x.Version,StringComparer.Ordinal).ToArray();
    }

    // Snapshot entries are data only. Untrusted names, locations and vendor labels never leave memory.
    private sealed record InventoryStamp(string Id,string Revision,string Type,string Account,string PublicName,string Version);
    private sealed record InventoryFile(int Schema,string Salt,InventoryStamp[] Entries);
    private sealed record InventoryDiff(InventoryItem[] Added,InventoryItem[] Changed,InventoryStamp[] Missing,int Matching);
    private static string Digest(string salt,params string[] components)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(salt+"\0"+string.Join('\0',components))));
    private static InventoryStamp Stamp(InventoryItem x,string salt)
    {
        string anchor=x.App!=null?x.App.Family:x.Name+"\t"+x.Publisher+"\t"+x.Details;
        string id=Digest(salt,x.Label,x.Access,anchor.ToUpperInvariant());
        string version=Numeric(x.Version)?x.Version:"";
        string name=x.App is {Signature:"Store"} p && Allowed(p)?Lookup(p)!.Title:"";
        return new(id,Digest(salt,"version",x.Version),x.Label,x.Access,name,version);
    }
    private static InventoryFile MakeReport(InventoryItem[] inventory)
    {
        string salt=Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        return new(1,salt,inventory.Select(x=>Stamp(x,salt)).OrderBy(x=>x.Id,StringComparer.Ordinal).ToArray());
    }
    private const int ReportLimit=4_000_000;
    private static readonly JsonSerializerOptions ReportOptions=new()
    {
        UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,MaxDepth=6,WriteIndented=true
    };
    private static byte[] ReportBytes(InventoryFile report)
    {
        var data=JsonSerializer.SerializeToUtf8Bytes(report,ReportOptions);
        if(data.Length>ReportLimit||report.Entries.Length>10000)throw new InvalidDataException();
        return data;
    }
    private static InventoryFile ParseReport(byte[] bytes)
    {
        if(bytes.Length>ReportLimit)throw new InvalidDataException();
        var document=JsonSerializer.Deserialize<InventoryFile>(bytes,ReportOptions);
        static bool Hex(string? text,int size)=>text!=null && text.Length==size && text.All(char.IsAsciiHexDigit);
        if(document?.Schema!=1 || document.Entries==null || document.Entries.Length>10000 || !Hex(document.Salt,32))
            throw new InvalidDataException();
        foreach(var row in document.Entries)
            if(row==null || !Hex(row.Id,64) || !Hex(row.Revision,64) ||
                row.Account is not ("user" or "machine") || row.Type is not ("desktop" or "system" or "package") ||
                (row.Version!="" && (row.Version==null||!Numeric(row.Version))) ||
                (row.PublicName!="" && (row.Type!="package" || !Options.Any(c=>c.Title==row.PublicName))))
                throw new InvalidDataException();
        return document;
    }

    // Exact version matches are paired before replacements so parallel versions compare correctly.
    private static InventoryDiff Compare(InventoryFile original,InventoryItem[] now)
    {
        var before=original.Entries.GroupBy(x=>x.Id).ToDictionary(x=>x.Key,x=>x.ToList());
        var pending=new List<(InventoryItem App,InventoryStamp Stamp)>();
        var changed=new List<InventoryItem>();
        var added=new List<InventoryItem>();
        int same=0;
        foreach(var app in now)
        {
            var stamp=Stamp(app,original.Salt);
            if(before.TryGetValue(stamp.Id,out var group) && group.FindIndex(old=>old.Revision==stamp.Revision) is int i && i>=0)
            {group.RemoveAt(i);same++;}
            else pending.Add((app,stamp));
        }
        foreach(var item in pending)
        {
            if(before.TryGetValue(item.Stamp.Id,out var group)&&group.Count!=0)
            {changed.Add(item.App);group.RemoveAt(group.Count-1);}
            else added.Add(item.App);
        }
        return new(added.ToArray(),changed.ToArray(),before.Values.SelectMany(x=>x).ToArray(),same);
    }

    private sealed class ReportLocationError : IOException { }
    // Reject real links. OneDrive and other cloud folders also carry reparse tags, but have no link target.
    private static bool LocalJson(string path,bool reading)
    {
        if(!Path.IsPathFullyQualified(path)||path.StartsWith(@"\\",StringComparison.Ordinal)||!Eq(Path.GetExtension(path),".json")||
            path.Length<4||path[1]!=':'||path[2]!='\\'||path[3..].Contains(':')||Path.GetFullPath(path)!=path)return false;
        if(new DriveInfo(path[..3]).DriveType is not (DriveType.Fixed or DriveType.Removable))return false;
        for(var dir=Directory.GetParent(path);dir!=null;dir=dir.Parent)
            if(dir.LinkTarget!=null)return false;
        return reading?File.Exists(path)&&new FileInfo(path).LinkTarget==null:!File.Exists(path);
    }
    private static void SaveReport(string path,InventoryFile report)
    {
        if(!LocalJson(path,false))throw new ReportLocationError();
        byte[] bytes=ReportBytes(report);
        bool created=false;
        try
        {
            using var file=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None);
            created=true;
            file.Write(bytes);
            file.Flush(true);
        }
        catch
        {
            // Do not leave a truncated inventory behind. Only remove the file created above.
            if(created)try{File.Delete(path);}catch{}
            throw;
        }
    }
    private static InventoryFile LoadReport(string path)
    {
        if(!LocalJson(path,true))throw new ReportLocationError();
        using var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(file.Length>ReportLimit)throw new InvalidDataException();
        var bytes=new byte[(int)file.Length];
        file.ReadExactly(bytes);
        return ParseReport(bytes);
    }
}
