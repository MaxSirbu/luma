using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace Luma;

sealed record Adjustment(string Id,string Before,string After,DateTimeOffset At,string Result);
/// Captures recoverable transitions outside HKCU (the active power plan and
/// optional service startup mode). Only in-code adapters can execute operations.
/// An entry is never replayed by reopening Luma or loading a JSON profile.
sealed class AdjustmentLog
{
    private readonly string? file;
    private readonly Action<IReadOnlyList<Adjustment>>? testWriter;
    public IReadOnlyList<Adjustment> Items { get; private set; } = Array.Empty<Adjustment>();
    public bool ReadError {get;private set;}
    public AdjustmentLog(string? storageFile,Action<IReadOnlyList<Adjustment>>? writer=null)
    {
        file=storageFile;
        testWriter=writer;
        if(file==null||!File.Exists(file))return;
        try
        {
            var data=Files.Load<List<Adjustment>>(file);
            if(data.Count>500||data.Any(item=>item is null||item.Id is null or {Length:>120} || item.Before is null or {Length:>80}
                ||item.After is null or {Length:>80}||item.Before==item.After||
                item.Result is not ("Prepared" or "Applied" or "Failed" or "Unverified")))throw new InvalidDataException();
            Items=data;
        }
        catch{ReadError=true;}
    }
    void Write(List<Adjustment> next)
    {
        if(ReadError)throw new IOException();
        if(file!=null)Files.Save(file,next);
        testWriter?.Invoke(next);
        Items=next;
    }
    // Items are newest first. A later confirmed result settles an earlier unknown one.
    public IEnumerable<Adjustment> Unresolved => Items.GroupBy(x=>x.Id).Select(g=>g.First()).Where(c=>c.Result is "Prepared" or "Unverified");
    public Adjustment? Recent(string key,string current) => Items.FirstOrDefault(x=>x.Id==key&&x.Result!="Failed") is Adjustment a && a.After==current?a:null;

    public async Task<string> Execute(string key,string before,string after,Func<Task<string?>> read,Func<Task<bool>> act)
    {
        if(before==after || ReadError)return "Blocked";
        var record=new Adjustment(key,before,after,DateTimeOffset.Now,"Prepared");
        var next=Items.Take(499).Prepend(record).ToList();
        try
        {
            if(await read()!=before)return "Conflict";
            Write(next);
        }
        catch{return "Blocked";}
        bool successful=false;
        try{successful=await act();}
        catch{ /* Query again even if the native tool reported failure. */ }
        string? actual=null;
        try{actual=await read();}catch{ }
        string result=successful&&actual==after?"Applied":actual==before?"Failed":"Unverified";
        try{Write(next.Skip(1).Prepend(record with{Result=result}).ToList());}
        catch{return "Unfinalized";}
        return result;
    }
}
partial class Shell
{
    readonly AdjustmentLog changes;
    bool busyAdjustment;
    async Task ChangeNow(string name,string key,string before,string after,string prompt,Func<Task<string?>> read,Func<Task<bool>> act)
    {
        if(busyAdjustment||runningTool||AppsPage.IsBusy||DrivePage.IsBusy)return;
        if(operationallyBlocked){Tell(L("Open Luma on Windows 11 as a standard user.","Deschide Luma fără drepturi de administrator pe Windows 11."));return;}
        if(!Ask((demo?L("Simulation","Simulare")+"\n\n":"")+name+"\n\n"+prompt))return;
        // A startup mode affects every account, so it always counts as a sensitive change.
        if(key.StartsWith("Service/")&&prefs.RestorePoints!="Never"&&PointAvailable&&await PreparePoint()==null)return;
        busyAdjustment=true;
        layout.IsEnabled=false;
        Cursor=System.Windows.Input.Cursors.Wait;
        string status;
        try{status=await changes.Execute(key,before,after,read,act);}
        finally{busyAdjustment=false;layout.IsEnabled=true;Cursor=null;}
        var outcome=status switch{
            "Blocked"=>L("Cannot read or save the original configuration. No action started.","Nu pot citi sau salva configurația inițială. Operațiunea nu a început."),
            "Failed"=>L("The original value is still active. The action was canceled, denied or failed.","Valoarea inițială este încă activă. Operațiunea a fost anulată, refuzată sau a eșuat."),
            "Conflict"=>L("The configuration changed. Review the current value first.","Configurația s-a schimbat. Verifică valoarea actuală."),
            "Unverified"=>L("The outcome could not be confirmed. Inspect Windows before trying again.","Rezultatul nu a putut fi confirmat. Verifică în Windows înainte de a reîncerca."),
            _=>Outcome(status)
        };
        Log(name+"    /    "+outcome);
        Tell(name+"\n\n"+outcome);
        Go(page,true,true);
    }
    bool operationallyBlocked=>engine.Elevated||engine.Build<22000;
    FrameworkElement OperationsHeader()
    {
        var box=V();
        if(changes.ReadError)box.Children.Add(Notice(L("The power and service backup file cannot be read. Those changes are disabled.","Nu se poate citi copia pentru alimentare și servicii. Aceste modificări sunt dezactivate."),true));
        var open=changes.Unresolved.Take(5).ToList();
        if(open.Count>0)box.Children.Add(Notice(L("Unconfirmed actions. Check current values in Performance or Services.","Operațiuni neconfirmate. Verifică valorile în Performanță sau Servicii.")+"\n"+string.Join("\n",open.Select(c=>c.Id+"   ·   "+c.At.LocalDateTime.ToString("g"))),true));
        return box;
    }
}
