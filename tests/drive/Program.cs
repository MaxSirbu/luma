using System;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using Luma;
internal static class Runner
{
 [STAThread]
 static void Main()
 {
  Console.WriteLine("Checks " + DrivePage.SelfTest());
  Console.WriteLine("Native layout " + DriveNative.ValidLayout());
  var sample = new DriveAudit.Reading(DateTimeOffset.UnixEpoch, new DriveService.Snapshot{Startup="SECRET", Redirected="Documents, SECRET"});
  System.IO.Directory.CreateDirectory("report");
  var reportPath=System.IO.Path.GetFullPath("report/"+Guid.NewGuid().ToString("N")+".txt");
  var message=new DriveAudit(true).Report(sample, null, [], true);
  DrivePage.WriteNewReport(reportPath,message);
  try {DrivePage.WriteNewReport(reportPath,"bad"); throw new Exception("overwrite");}
  catch(System.IO.IOException){}
  if(System.IO.File.ReadAllText(reportPath)!=message || message.Contains("SECRET"))throw new Exception("export mismatch");
  Console.WriteLine("Mock report round trip, redaction and overwrite rejection passed");
  foreach (var ro in new[]{true,false})
  {
    var root=DrivePage.Build(ro,true, _=>throw new InvalidOperationException("Demo cannot log"));
    void Layout() {
     root.Measure(new Size(760, double.PositiveInfinity));
     root.Arrange(new Rect(0,0,760,root.DesiredSize.Height));
     if(root.DesiredSize.Width>761 || root.ActualHeight==0) throw new Exception("Page size");
    }
    IEnumerable<FrameworkElement> Descend(FrameworkElement e) {
      yield return e;
      foreach(var child in LogicalTreeHelper.GetChildren(e).OfType<FrameworkElement>())
       foreach(var item in Descend(child)) yield return item;
    }
    void Press(string caption) {
      Descend(root).OfType<Button>().Single(x=>Equals(x.Content,caption)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
      Layout();
    }
    Layout();
    Press(ro?"Pregătit pentru dezinstalare":"Ready to remove");
    Press(ro?"Dezinstalează OneDrive":"Uninstall OneDrive");
    Descend(root).OfType<CheckBox>().Single().IsChecked=true;
    if(Descend(root).OfType<Button>().Single(x=>Equals(x.Content,ro?"Doar demo":"Demo only")).IsEnabled) throw new Exception("Execution exposed");
    Press(ro?"Client eliminat":"Client removed");
    Press(ro?"Elimină intrarea de pornire rămasă":"Remove stale startup entry");
    Press(ro?"Anulează":"Cancel");
    Press(ro?"Ascunde pictograma rămasă în Explorer":"Hide leftover Explorer icon");
    Press(ro?"Anulează":"Cancel");
    Press(ro?"Vezi integrările":"Inspect integrations");
    Press(ro?"Previzualizează raportul":"Preview report");
    if(!Descend(root).OfType<TextBlock>().Any(t=>t.Text.Contains("First check")&&t.Text.Contains("Ultima verificare")))throw new Exception("missing report");
    if(Descend(root).OfType<Button>().Any(x=>Equals(x.Content,ro?"Salvează raportul":"Save report")))throw new Exception("Demo export");
    Press(ro?"Închide previzualizarea":"Close preview");
    Press(ro?"Cont conectat":"Linked account");
    Console.WriteLine("Demo passed "+ro);
  }
 }
}
