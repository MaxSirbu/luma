using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
namespace Luma;
static class Test
{
    [STAThread]
    public static void Main()
    {
        var app = new Application();
        app.Resources.Source = new Uri("/Test;component/Theme.xaml",UriKind.Relative);
        Console.WriteLine("Metadata checks " + StabilityPage.SelfTest());
        foreach(bool ro in new[]{ false,true }) {
            string lang = ro?"ro":"en";
            var page = StabilityPage.Build(ro,true, _=> throw new Exception("No log expected"));
            var panel = new Border {Child=page, Background = (Brush)new BrushConverter().ConvertFromString("#101419")!, Padding=new Thickness(18)};
            void Render(string name,int width)
            {
                panel.Measure(new Size(width,double.PositiveInfinity));
                int height = (int)Math.Ceiling(panel.DesiredSize.Height);
                panel.Arrange(new Rect(0,0,width,height));panel.UpdateLayout();
                var bmp = new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
                bmp.Render(panel);
                using var target=File.Create(lang+"-"+name+".png");
                var fmt=new PngBitmapEncoder();fmt.Frames.Add(BitmapFrame.Create(bmp));fmt.Save(target);
                Console.WriteLine(lang+" "+name+" "+width+"x"+height);
            }
            void Click(string label)
            {
                var button = Descendants(panel).OfType<Button>().FirstOrDefault(b=>label==b.Content?.ToString()) ?? throw new Exception("Missing "+label);
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            Render("summary",ro?756:980);
            Click(ro?"Vezi exportul":"Preview export");
            Render("preview",756);
            Click(ro?"Închide previzualizarea":"Close preview");
            Click(ro?"30 de zile":"30 days");
            Click("Application");
            Render("30days",756);
            Click("24 h");Click("System");
            Render("24h",756);
            Click(ro?"Șterge":"Clear");
            Render("blank",756);
            Click(ro?"Încarcă exemplul":"Load sample");
            Render("again",756);
        }
        Console.WriteLine("PASS");
    }
    static IEnumerable<DependencyObject> Descendants(DependencyObject o)
    {
        for (int i=0; i<VisualTreeHelper.GetChildrenCount(o);i++) {
            var child=VisualTreeHelper.GetChild(o,i);
            yield return child;
            foreach (var node in Descendants(child)) yield return node;
        }
    }
}
