using System;
using System.Globalization;
using System.Linq;

namespace Luma;

public static partial class StoragePage
{
    private const long MiB = 1L << 20, GiB = 1L << 30;
    private sealed record Target(string Action, string Options, bool Settings = false);
    private static Target Destination(Route route, char letter)
    {
        if (letter is < 'A' or > 'Z') throw new ArgumentOutOfRangeException(nameof(letter));
        return route switch
        {
            Route.Bin => new("explorer.exe","shell:RecycleBinFolder"),
            Route.Cleanup => new("cleanmgr.exe", "/d " + letter + ":"),
            Route.Recommendations => new("ms-settings:storagerecommendations", "", true),
            Route.Sense => new("ms-settings:storagepolicies", "", true),
            Route.Storage => new("ms-settings:storagesense", "", true),
            Route.Optimize => new("dfrgui.exe",""),
            Route.Apps => new("ms-settings:appsfeatures","",true),
            _ => throw new ArgumentOutOfRangeException(nameof(route))
        };
    }
    // Explorer is in the Windows folder. The other tools are in System32.
    private static string ToolPath(Target target) => System.IO.Path.Combine(target.Action == "explorer.exe"
        ? Environment.GetFolderPath(Environment.SpecialFolder.Windows) : Environment.SystemDirectory, target.Action);
    private static string Size(long amount, bool ro)
    {
        if (amount < 0) return "—";
        double n = amount;
        int i = 0;
        string[] labels = ["B","KiB","MiB","GiB","TiB","PiB","EiB"];
        while (n >= 1024 && i < labels.Length - 1) { n /= 1024; i++; }
        return n.ToString(i == 0 ? "0" : "0.##",CultureInfo.GetCultureInfo(ro ? "ro-RO" : "en-US")) + " " + labels[i];
    }
    private static string Name(Route route, bool ro) => route switch
    {
        Route.Bin => ro ? "Coș de reciclare" : "Recycle Bin",
        Route.Cleanup => ro ? "Curățare disc" : "Disk Cleanup",
        Route.Recommendations => ro ? "Recomandări de curățare" : "Cleanup recommendations",
        Route.Sense => ro ? "Monitorizare stocare" : "Storage Sense",
        Route.Storage => ro ? "Setări de stocare" : "Storage settings",
        Route.Optimize => ro ? "Optimizare unități" : "Optimize Drives",
        Route.Apps => ro ? "Aplicații instalate" : "Installed apps",
        _ => throw new ArgumentOutOfRangeException(nameof(route))
    };
    private static string Guidance(Route route, bool ro, string volume)
    {
        string L(string en, string romanian) => ro ? romanian : en;
        return route switch
        {
            Route.Bin => L("Opens the combined Recycle Bin for all drives. Check original locations and restore anything you need. Emptying the bin removes files permanently.",
                "Deschide Coșul de reciclare pentru toate unitățile. Verifică locațiile inițiale și restaurează ce îți trebuie. Golirea coșului șterge fișierele definitiv."),
            Route.Cleanup => L($"Opens the Windows review dialog for {volume} with no automatic deletion. Review every category before confirming. Removing an earlier Windows installation can prevent a rollback.",
                $"Deschide fereastra de verificare Windows pentru {volume} fără ștergere automată. Verifică fiecare categorie înainte de confirmare. Ștergerea instalării Windows anterioare poate împiedica revenirea la ea."),
            Route.Recommendations => L("Review Windows suggestions on the system drive. Check Downloads, personal files and previous Windows installations before choosing anything in Settings.",
                "Consultă sugestiile Windows pentru unitatea de sistem. Verifică Descărcări, fișierele personale și instalările Windows anterioare înainte de a alege ceva în Setări."),
            Route.Sense => L("Review automatic cleanup on the Windows drive. Check the retention rules for Downloads, Recycle Bin and cloud content before enabling a schedule.",
                "Verifică regulile de curățare automată pentru unitatea Windows. Consultă perioadele de păstrare pentru Descărcări, Coș și conținutul din cloud înainte de activarea unui program."),
            Route.Storage => L("Open the Windows storage breakdown. Use Advanced storage settings to inspect other drives. This page has its own cleanup controls.",
                "Deschide detaliile de stocare din Windows. În setările avansate poți vedea și alte unități. Pagina include comenzi proprii de curățare."),
            Route.Optimize => L("Open the Windows drive maintenance utility. Check media type and schedule before proceeding. Windows chooses between actions such as SSD trimming and hard drive defragmentation.",
                "Deschide utilitarul de întreținere Windows. Verifică tipul unității și programul înainte de a continua. Windows alege operațiunea, de exemplu TRIM pentru SSD sau defragmentare pentru hard disk."),
            Route.Apps => L("Sort installed apps by size or filter by drive. Back up app data before uninstalling anything in Windows.",
                "Sortează aplicațiile după dimensiune sau filtrează după unitate. Păstrează o copie a datelor înainte de a dezinstala ceva în Windows."),
            _ => throw new ArgumentOutOfRangeException(nameof(route))
        };
    }

    private static string Recommendation(Snapshot snapshot, Volume v, bool ro)
    {
        string L(string en, string romanian) => ro ? romanian : en;
        if (v.Free > v.Available + (double)MiB)
            return L("Windows reports less space available to your account than is free on the volume. Check storage quotas before removing any files.",
                "Windows raportează pentru contul tău mai puțin spațiu disponibil decât există liber pe volum. Verifică limitele de stocare înainte de a șterge fișiere.");
        if (v.Low)
        {
            if (v.Recycle?.Bytes >= GiB)
                return L($"Under 10% available. Start by reviewing {Size(v.Recycle.Bytes,ro)} in the Recycle Bin on {v.Name} and restore anything important.",
                    $"Mai puțin de 10% disponibil. Verifică mai întâi cei {Size(v.Recycle.Bytes,ro)} din Coș pentru {v.Name} și restaurează fișierele importante.");
            return v.Windows
                ? L("Under 10% available on the Windows drive. Review cleanup recommendations and large apps before your next update.",
                    "Mai puțin de 10% disponibil pe unitatea Windows. Verifică recomandările de curățare și aplicațiile mari înainte de următoarea actualizare.")
                : L("Under 10% available. Check apps installed on this drive. Storage Sense manages only the Windows drive.",
                    "Mai puțin de 10% disponibil. Verifică aplicațiile instalate aici. Monitorizarea stocării gestionează numai unitatea Windows.");
        }
        if (snapshot.Profile == v.Letter && snapshot.Areas.Any(a=>a.Area == Area.Temp && a.Month >= GiB))
            return L("At least 1 GiB of local temporary files have not changed in 30 days. Check Windows cleanup categories. Older files may still be in use.",
                "Cel puțin 1 GiB de fișiere temporare locale nu s-au modificat în 30 de zile. Verifică categoriile de curățare Windows. Unele fișiere vechi pot fi încă folosite.");
        if (v.Recycle?.Bytes >= GiB)
            return L("The Recycle Bin on this volume holds at least 1 GiB. Review it when convenient and restore anything you want to keep.",
                "Coșul de reciclare de pe acest volum conține cel puțin 1 GiB. Verifică-l când ai timp și restaurează ce vrei să păstrezi.");
        return L("At least 10% remains available. Routine cleanup is optional. Leave caches in place unless you need space or troubleshooting calls for a rebuild.",
            "Cel puțin 10% rămâne disponibil. Curățarea periodică este opțională. Păstrează memoria cache dacă ai spațiu suficient și nu trebuie să o reconstruiești pentru depanare.");
    }
}
