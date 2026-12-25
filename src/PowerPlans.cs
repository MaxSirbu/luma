using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;

namespace Luma;
record PowerPlan(Guid Id,string Name);
record PowerState(Guid Selected,PowerPlan[] Plans);
static class PowerSettings
{
    public static readonly Guid Balanced=new("381b4222-f694-41f0-9685-ff5bb260df2e");
    public static readonly Guid Efficiency=new("a1841308-3541-4fab-bc81-f71556f20b4a");
    public static readonly Guid Performance=new("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c");
    [DllImport("powrprof.dll")]static extern uint PowerGetActiveScheme(IntPtr key,out IntPtr ptr);
    [DllImport("powrprof.dll")]static extern uint PowerReadFriendlyName(IntPtr key,ref Guid scheme,IntPtr subgroup,IntPtr setting,byte[] data,ref uint length);
    [DllImport("powrprof.dll")]static extern uint PowerEnumerate(IntPtr key,IntPtr scheme,IntPtr subgroup,int accessor,uint index,out Guid result,ref uint length);
    [DllImport("powrprof.dll")]static extern uint PowerSetActiveScheme(IntPtr key,ref Guid scheme);
    [DllImport("kernel32.dll")]static extern IntPtr LocalFree(IntPtr ptr);
    [DllImport("powrprof.dll")]static extern uint PowerReadACValueIndex(IntPtr key,ref Guid scheme,ref Guid subgroup,ref Guid setting,out uint value);
    [DllImport("powrprof.dll")]static extern uint PowerWriteACValueIndex(IntPtr key,ref Guid scheme,ref Guid subgroup,ref Guid setting,uint value);
    public static string? ReadAc(Guid scheme,Guid group,Guid setting)=>PowerReadACValueIndex(IntPtr.Zero,ref scheme,ref group,ref setting,out var v)==0&&v<1000?v.ToString():null;
    /// Only the active plan can be changed. Selecting it again makes Windows use the new value.
    public static bool WriteAc(Guid scheme,Guid group,Guid setting,uint value)=>
        Current()==scheme&&PowerWriteACValueIndex(IntPtr.Zero,ref scheme,ref group,ref setting,value)==0&&PowerSetActiveScheme(IntPtr.Zero,ref scheme)==0;
    public static Guid Current()
    {
        if(PowerGetActiveScheme(IntPtr.Zero,out var p)!=0 || p==IntPtr.Zero)throw new IOException();
        try{return Marshal.PtrToStructure<Guid>(p);}
        finally{LocalFree(p);}
    }
    static string Caption(Guid id)
    {
        var data=new byte[4096];uint length=(uint)data.Length;
        if(PowerReadFriendlyName(IntPtr.Zero,ref id,IntPtr.Zero,IntPtr.Zero,data,ref length)!=0 || length<2 || length>data.Length)
            return id.ToString();
        var name=Encoding.Unicode.GetString(data,0,(int)length).TrimEnd('\0').Trim();
        return name.Length==0?id.ToString():name;
    }
    public static PowerState Read()
    {
        var plans=new List<PowerPlan>();
        for(uint i=0;i<256;i++)
        {
            uint size=16;
            uint result=PowerEnumerate(IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,16,i,out var id,ref size);
            if(result==259)break; // ERROR_NO_MORE_ITEMS
            if(result!=0||size!=16||id==Guid.Empty)throw new IOException();
            plans.Add(new(id,Caption(id)));
        }
        var current=Current();
        if(plans.Count==0||!plans.Any(x=>x.Id==current))throw new IOException();
        return new(current,plans.ToArray());
    }
    public static bool Apply(Guid expected,Guid next)
    {
        var state=Read();
        if(expected==next||state.Selected!=expected||!state.Plans.Any(p=>p.Id==next))return false;
        return PowerSetActiveScheme(IntPtr.Zero,ref next)==0;
    }
}
partial class Shell
{
    Guid demoPlan=PowerSettings.Balanced;
    bool plansVisible;
    string ExplainPlan(Guid id)
    {
        if(id==PowerSettings.Balanced)return L("Balances power use and responsiveness as demand changes.","Adaptează consumul și performanța în funcție de sarcină.");
        if(id==PowerSettings.Efficiency)return L("Favors battery life. Some workloads can run more slowly.","Favorizează autonomia. Unele operațiuni pot fi mai lente.");
        if(id==PowerSettings.Performance)return L("May increase heat, fan noise and power consumption. Speed gains depend on the workload.","Poate crește temperatura, zgomotul ventilatoarelor și consumul. Câștigurile depind de sarcină.");
        return L("Custom or vendor plan. Review its cooling, battery and sleep settings in Windows.","Plan personalizat sau al producătorului. Verifică în Windows răcirea, autonomia și repausul.");
    }
    FrameworkElement Power()
    {
        var open=Btn(L("Windows options  ↗","Opțiuni Windows  ↗"),()=>Launch("control.exe","powercfg.cpl"));open.IsEnabled=!demo;
        PowerState state;
        try{
            state=demo?new(demoPlan,[
                new(PowerSettings.Balanced,L("Balanced","Echilibrat")),
                new(PowerSettings.Efficiency,L("Power saver","Economisire energie")),
                new(PowerSettings.Performance,L("High performance","Performanță înaltă"))
            ]):PowerSettings.Read();
        }
        catch{return Box(Row(T(L("Cannot read power plans. Review them in Windows.","Nu pot citi planurile de alimentare. Verifică-le în Windows."),14,Amber),open));}
        var current=state.Plans.First(x=>x.Id==state.Selected);
        var prev=changes.Recent("Power",state.Selected.ToString());
        var previous=state.Plans.FirstOrDefault(plan=>plan.Id.ToString()==prev?.Before);
        var content=V();
        var others=V();
        Button activate(PowerPlan next,bool undo)
        {
            var b=Btn(undo?L("Restore","Restaurare"):L("Activate","Activează"),()=>_=ChangeNow(
                L("Power plan","Plan de alimentare")+"    /    "+current.Name+"   →   "+next.Name,"Power",current.Id.ToString(),next.Id.ToString(),
                ExplainPlan(next.Id)+"\n\n"+L("Applies immediately, separate from Review. Switch back on this page.","Se aplică imediat, separat de pagina Verifică. Poți reveni de pe această pagină."),
                ()=>Task.FromResult<string?>((demo?demoPlan:PowerSettings.Current()).ToString()),
                ()=>{ if(demo){demoPlan=next.Id;return Task.FromResult(true);}return Task.FromResult(PowerSettings.Apply(current.Id,next.Id)); }
            ));
            b.IsEnabled=!operationallyBlocked&&!changes.ReadError&&!runningTool;return b;
        }
        var buttons=H(open);
        if(state.Plans.Length>1)
        {
            Button expand=null!;
            string More()=>plansVisible?L("Hide plans","Ascunde planuri"):L("View plans","Vezi planuri");
            expand=Btn(More(),()=>{plansVisible=!plansVisible;others.Visibility=plansVisible?Visibility.Visible:Visibility.Collapsed;expand.Content=More();},Soft,Mint);
            buttons.Children.Add(Space(expand,8));
        }
        content.Children.Add(Row(V(T(L("Power plan","Plan de alimentare")+"    /    "+current.Name,16,Txt,true,6),T(ExplainPlan(current.Id),13,Muted)),Space(buttons,14)));
        if(state.Plans.Length==1)
            content.Children.Add(Space(T(L("Windows exposes one plan. Power mode may still be adjustable in Settings.","Windows oferă un singur plan. Modul de alimentare poate fi încă disponibil în Setări."),13,Sub),0,12));
        if(previous!=null)
            content.Children.Add(Space(Row(T(L("Previous plan  ·  ","Plan anterior  ·  ")+previous.Name,13,Mint),activate(previous,true)),0,12));
        foreach(var plan in state.Plans.Where(x=>x.Id!=state.Selected))
            others.Children.Add(Space(Box(Row(V(T(plan.Name,14,Txt,true,5),T(ExplainPlan(plan.Id),13,Muted)),Space(activate(plan,false),18)),"#131A21",13,9,Line,0),0,10));
        others.Visibility=plansVisible?Visibility.Visible:Visibility.Collapsed;
        content.Children.Add(others);return Box(content,bottom:16);
    }
}
