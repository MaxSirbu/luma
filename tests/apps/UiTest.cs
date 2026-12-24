using Luma;
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Windows.Markup;
public static class UiTest
{
    public static IEnumerable<T> Desc<T>(DependencyObject parent) where T:DependencyObject
    {
        if(parent is T t) yield return t;
        foreach(var x in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
           foreach(var y in Desc<T>(x)) yield return y;
    }
    public static void Run()
    {
        var app = new Application();
        using(var fs = File.OpenRead("src/Theme.xaml")) app.Resources=(ResourceDictionary)XamlReader.Load(fs);
        foreach(bool lang in new[]{true,false})
        {
            var apps=AppsPage.Build(lang,true,_=>throw new Exception());
            var startup=AppsPage.BuildStartup(lang,true,_=>throw new Exception());
            var updates=AppsPage.BuildUpdates(lang,true,_=>throw new Exception());
            var inventory=AppsPage.Build(lang,true,_=>throw new Exception());
            Click(Desc<Button>(inventory).ElementAt(5));
            var confirmation=AppsPage.BuildUpdates(lang,true,_=>throw new Exception());
            Desc<CheckBox>(confirmation).First().IsChecked=true;
            Desc<CheckBox>(confirmation).Last().IsChecked=true;
            Click(Desc<Button>(confirmation).ElementAt(4));
            foreach(var (page,id) in new[]{(apps,"apps"),(startup,"startup"),(updates,"updates"),(confirmation,"confirm"),(inventory,"inventory")})
            {
                var host=new Border{Child=page,Background=new SolidColorBrush(Color.FromRgb(16,20,25)),Width=780,Padding=new Thickness(15)};
                host.Measure(new Size(780,double.PositiveInfinity));
                host.Arrange(new Rect(0,0,780,host.DesiredSize.Height));
                host.UpdateLayout();
                var map=new RenderTargetBitmap(780,780,96,96,PixelFormats.Pbgra32);
                map.Render(host);
                var enc=new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(map));
                using var image=File.Create($"ui/{id}-{lang}.png");
                enc.Save(image);
            }
            void Expect(bool v){if(!v)throw new Exception("UI");}
            void Click(Button b) => b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Expect(Desc<CheckBox>(updates).Count()==3);
            Expect(Desc<CheckBox>(confirmation).Count()==1);
            Expect(!Desc<Button>(confirmation).Last().IsEnabled);
            Desc<CheckBox>(confirmation).First().IsChecked=true;
            Expect(Desc<Button>(confirmation).Last().IsEnabled);
            Click(Desc<Button>(confirmation).Last());
            Expect(!AppsPage.IsBusy);
            Expect(Desc<TextBlock>(confirmation).Any(t=>t.Text.Contains("2/2")));
            var upsearch=Desc<TextBox>(updates).First();
            upsearch.Text="7zip";
            Expect(Desc<CheckBox>(updates).Count()==1);
            Desc<CheckBox>(updates).First().IsChecked=true;
            upsearch.Text="vscode";
            Expect(Desc<CheckBox>(updates).Count()==0);
            Click(Desc<Button>(updates).ElementAt(4));
            Expect(Desc<CheckBox>(updates).Count()==1);
            Click(Desc<Button>(updates).ElementAt(6));
            Expect(!AppsPage.IsBusy);
            Click(Desc<Button>(updates).First());
            Expect(Desc<CheckBox>(updates).Count()==3);
            var buttons=Desc<Button>(apps).ToArray();
            var checkboxes=Desc<CheckBox>(apps).ToArray();
            Expect(!buttons[0].IsEnabled && checkboxes.Length==8);
            checkboxes[0].IsChecked=true;
            checkboxes[1].IsChecked=true;
            Expect(buttons[0].IsEnabled && ((TextBlock)buttons[0].Content).Text.EndsWith("2"));
            var search=Desc<TextBox>(apps).First();
            search.Text="__no__";
            Expect(((TextBlock)buttons[0].Content).Text.EndsWith("2") && Desc<CheckBox>(apps).Count()==0);
            search.Text="";
            Expect(Desc<CheckBox>(apps).Count(x=>x.IsChecked==true)==2);
            Click(buttons[1]);
            Expect(!buttons[0].IsEnabled && Desc<CheckBox>(apps).All(x=>x.IsChecked!=true));
            Click(buttons[5]);
            Expect(Desc<TextBlock>(apps).Any(t=>t.Text=="Contoso Studio"));
            Click(buttons[6]);
            Expect(Desc<Button>(apps).Count()==7+2+36);
            Click(Desc<Button>(apps).Last());
            Expect(Desc<TextBlock>(apps).Any(t=>t.Text.Contains(lang?"simulare":"simulation")));
            var filters=Desc<Button>(startup).ToArray();
            Click(filters[3]);
            Expect(!Desc<TextBlock>(startup).Any(t=>t.Text=="Contoso Audio"));
            Click(filters[4]);
            Expect(Desc<TextBlock>(startup).Any(t=>t.Text=="Contoso Audio"));
            Click(filters[2]);
            Click(filters[7]);
            Expect(Desc<TextBlock>(startup).Any(t=>t.Text=="Fabrikam Notes.lnk"));
            Expect(!Desc<TextBlock>(startup).Any(t=>t.Text=="Contoso Audio"));
            Click(filters[8]);
            Expect(Desc<TextBlock>(startup).Any(t=>t.Text=="MSTeams"));
            Expect(!Desc<TextBlock>(startup).Any(t=>t.Text=="Fabrikam Notes.lnk"));
            Click(filters[0]);
            Expect(Desc<TextBlock>(startup).Any(t=>t.Text.Contains(lang?"simulare":"simulation")));
            Console.WriteLine($"UI {lang} passed");
        }
    }
}
