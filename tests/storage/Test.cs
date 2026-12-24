using System.IO;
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
        app.Resources.Source = new Uri("/StorageTest;component/Theme.xaml", UriKind.Relative);
        Console.WriteLine("Synthetic checks " + StoragePage.SelfTest());
        foreach (var ro in new[]{false,true})
        {
            var code=ro?"ro":"en";
            var page=StoragePage.Build(ro,true,_=>throw new Exception("No history in demo"));
            int width=ro?676:1000;
            void Layout()
            {
                page.InvalidateMeasure();
                page.Measure(new Size(width,double.PositiveInfinity));
                page.Arrange(new Rect(0,0,width,Math.Ceiling(page.DesiredSize.Height)));
                page.UpdateLayout();
            }
            void Render(string role)
            {
                Layout();
                int height=(int)Math.Ceiling(page.DesiredSize.Height);
                var bmp=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
                bmp.Render(page);
                var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bmp));
                using var file=File.Create(code+"-"+role+".png");
                encoder.Save(file);
                Console.WriteLine(code+" "+role+" "+width+" x "+height);
            }
            Button Find(string label,int n=0)
            {
                Layout();
                return Descendants(page).OfType<Button>().Where(b=>b.Content?.ToString()?.StartsWith(label)==true).Skip(n).First();
            }
            void Click(string label,int n=0)
            {
                var b=Find(label,n);
                if(!b.IsEnabled)throw new Exception("Unexpected disabled button");
                b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Layout();
            }
            Render("home");
            Click("30 ");
            foreach(var n in Enumerable.Range(0,7))
            {
                Click(ro?"Verifică":"Review",n);
                if(Find(ro?"Deschide în Windows":"Open in Windows").IsEnabled)throw new Exception("Unsafe demo");
                if(n==1)Render("confirm");
                Click(ro?"Anulează":"Cancel");
            }
            Click("D:");
            Render("data");
            Click(ro?"Șterge":"Clear");
            Render("blank");
            Click(ro?"Reîncarcă":"Reload");
            if(StoragePage.IsBusy)throw new Exception("Busy leaked");
        }
        Console.WriteLine("PASS");
    }
    static IEnumerable<DependencyObject> Descendants(DependencyObject node)
    {
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(node);i++)
        {
            var child=VisualTreeHelper.GetChild(node,i);
            yield return child;
            foreach(var item in Descendants(child))yield return item;
        }
    }
}
