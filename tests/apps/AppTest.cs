using Luma;
using System;
using System.Windows;
using System.Windows.Controls;
using System.Reflection;
using System.IO;
class Test {
 [STAThread] static void Main()
 {
     Console.WriteLine("Tests " + AppsPage.SelfTest());
     try { UiTest.Run(); MockScript.Run(); } catch(Exception e) {Console.WriteLine(e);Environment.Exit(1); }
     foreach(string name in new[] {"InventoryScript", "RemovalScript","StartupScript","LocatorScript"})
       File.WriteAllText("ui/"+name+".txt",(string)typeof(AppsPage).GetField(name,BindingFlags.NonPublic|BindingFlags.Static)!.GetValue(null)!);
     foreach(var ro in new[]{false,true})
     {
         foreach(var root in new[]{AppsPage.Build(ro,true,_=>throw new Exception()),AppsPage.BuildStartup(ro,true,_=>throw new Exception())})
         {
             root.Measure(new Size(750,double.PositiveInfinity));
             root.Arrange(new Rect(0,0,750,root.DesiredSize.Height));
             Console.WriteLine($"{root.DesiredSize}");
         }
     }
 }
}

