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

    public async Task<string> Execute(string key,string before,string after,Func<Task<string?>> read,Func<Task<bool>> act)=>
        (await ExecuteAll([(key,before,after)],_=>read(),act))[0];
    /// Several values written by one action. Every value is checked before and read again after it.
    public async Task<string[]> ExecuteAll(IReadOnlyList<(string Key,string Before,string After)> plan,Func<string,Task<string?>> read,Func<Task<bool>> act)
    {
        string[] All(string status)=>plan.Select(_=>status).ToArray();
        if(plan.Count is 0 or >50||plan.Any(p=>p.Before==p.After)||plan.Select(p=>p.Key).Distinct().Count()!=plan.Count||ReadError)return All("Blocked");
        var records=plan.Select(p=>new Adjustment(p.Key,p.Before,p.After,DateTimeOffset.Now,"Prepared")).ToList();
        var older=Items.Take(500-plan.Count).ToList();
        try
        {
            foreach(var p in plan)if(await read(p.Key)!=p.Before)return All("Conflict");
            Write(records.Concat(older).ToList());
        }
        catch{return All("Blocked");}
        bool successful=false;
        try{successful=await act();}
        catch{ /* Query again even if the native tool reported failure. */ }
        for(int i=0;i<records.Count;i++)
        {
            string? actual=null;
            try{actual=await read(plan[i].Key);}catch{ }
            records[i]=records[i] with{Result=successful&&actual==plan[i].After?"Applied":actual==plan[i].Before?"Failed":"Unverified"};
        }
        try{Write(records.Concat(older).ToList());}
        catch{return All("Unfinalized");}
        return records.Select(r=>r.Result).ToArray();
    }
}
partial class Shell
{
    readonly AdjustmentLog changes;
    bool busyAdjustment;
    async Task ChangeNow(string name,string key,string before,string after,string prompt,Func<Task<string?>> read,Func<Task<bool>> act,string next="")
    {
        if(busyAdjustment||runningTool||AppsPage.IsBusy||DrivePage.IsBusy)return;
        if(operationallyBlocked){Tell(L("Open Luma on Windows 11 as a standard user.","Deschide Luma fără drepturi de administrator pe Windows 11."));return;}
        if(!Ask((demo?L("Simulation","Simulare")+"\n\n":"")+name+"\n\n"+prompt))return;
        // A startup mode affects every account, so it always counts as a sensitive change.
        if((key.StartsWith("Service/")||key.StartsWith("System/"))&&prefs.RestorePoints!="Never"&&PointAvailable&&await PreparePoint()==null)return;
        busyAdjustment=true;
        layout.IsEnabled=false;
        Cursor=System.Windows.Input.Cursors.Wait;
        string status;
        try{status=await changes.Execute(key,before,after,read,act);}
        finally{busyAdjustment=false;layout.IsEnabled=true;Cursor=null;}
        var outcome=AdjustmentOutcome(status);
        Log(name+"    /    "+outcome);
        Tell(name+"\n\n"+outcome+(status=="Applied"&&next!=""?"\n\n"+next:""));
        Go(page,true,true);
    }
    string AdjustmentOutcome(string status)=>status switch{
            "Blocked"=>L("Cannot read or save the original configuration. No action started.","Nu pot citi sau salva configurația inițială. Operațiunea nu a început."),
            "Failed"=>L("The original value is still active. The action was canceled, denied or failed.","Valoarea inițială este încă activă. Operațiunea a fost anulată, refuzată sau a eșuat."),
            "Conflict"=>L("The configuration changed. Review the current value first.","Configurația s-a schimbat. Verifică valoarea actuală."),
            "Unverified"=>L("The outcome could not be confirmed. Inspect Windows before trying again.","Rezultatul nu a putut fi confirmat. Verifică în Windows înainte de a reîncerca."),
            _=>Outcome(status)
        };
    bool operationallyBlocked=>engine.Elevated||engine.Build<22000;
    FrameworkElement OperationsHeader()
    {
        var box=V();
        if(changes.ReadError)box.Children.Add(Notice(L("The system changes file cannot be read. Those changes are disabled.","Nu se poate citi fișierul cu modificările de sistem. Aceste modificări sunt dezactivate."),true));
        var open=changes.Unresolved.Take(5).ToList();
        if(open.Count>0)box.Children.Add(Notice(L("Unconfirmed actions. Check the current values on their pages.","Operațiuni neconfirmate. Verifică valorile actuale pe paginile lor.")+"\n"+string.Join("\n",open.Select(c=>Describe(c).Name+"   ·   "+c.At.LocalDateTime.ToString("g"))),true));
        return box;
    }
}
