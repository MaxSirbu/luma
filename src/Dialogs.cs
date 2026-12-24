using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace Luma;
partial class Shell
{
    // All confirm buttons default to Cancel. The confirmation itself never performs
    // a system operation. Callers recheck preconditions after a modal dialog closes.
    private bool Modal(string title, FrameworkElement body, string? confirm = null, bool warn = false,
        Func<bool>? valid = null, UIElement? initial = null, int width = 530)
    {
        var dialog = new Window {
            Title = "Luma", Owner = this, Background = B(Bg), Foreground = B(Txt), FontFamily = FontFamily,
            FontSize = 14, Width = Math.Min(width, Math.Max(360, ActualWidth-32)), SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false, UseLayoutRounding = true, WindowStyle = WindowStyle.SingleBorderWindow
        };
        dialog.SourceInitialized += (_,_) => { int yes = 1; DwmSetWindowAttribute(new WindowInteropHelper(dialog).Handle,20,ref yes,4); };
        var buttons = H();
        buttons.HorizontalAlignment = HorizontalAlignment.Right;
        Button cancel = Btn(confirm == null ? L("Close","Închide") : L("Cancel","Anulează"), () => dialog.DialogResult=false);
        cancel.IsCancel = true;
        cancel.IsDefault = initial == null;
        buttons.Children.Add(cancel);
        if(confirm != null)
        {
            var accept = Btn(confirm, () => { if(valid==null || valid()) dialog.DialogResult=true; }, warn?Amber:Mint, Bg);
            accept.IsDefault = initial != null;
            buttons.Children.Add(Space(accept,9));
        }
        var titleBlock = Row(T(title,19,Txt,true), null, Space(IconBox(warn?"\uE7BA":"\uE946",warn?Amber:Mint,warn?"#3B3024":Soft),0,0,14));
        var content = new ScrollViewer {
            VerticalScrollBarVisibility=ScrollBarVisibility.Auto, HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,
            Content=body, MaxHeight=Math.Clamp(ActualHeight - 265,165,560)
        };
        dialog.Content=Space(V(titleBlock,Space(content,0,16,0,24),buttons),24,20,24,21);
        dialog.ContentRendered += (_,_) => (initial??cancel).Focus();
        return dialog.ShowDialog()==true;
    }
#if QA
    internal Func<string,bool>? ConfirmInTest;
    internal readonly List<string> NoticesInTest = new();
#endif
    void Tell(string message)
    {
#if QA
        NoticesInTest.Add(message);return;
#else
        Modal(L("Details","Detalii"),T(message,14,Muted));
#endif
    }
    bool Ask(string message)
    {
#if QA
        return ConfirmInTest?.Invoke(message)??false;
#else
        return Modal(L("Confirm action","Confirmare"),T(message,14,Muted),L("Continue","Continuă"),true);
#endif
    }
    string? GetName(string title,string? current,Func<string,string?> validate)
    {
        var field=new TextBox{Text=current??"",MaxLength=60};
        AutomationProperties.SetName(field,L("Name","Nume"));
        field.SelectAll();
        var error=T("",13,Amber);
        var body=V(T(L("Profile name","Numele profilului"),13,Muted,true,5),field,Space(error,0,7));
        bool Check()
        {
            error.Text=validate(field.Text.Trim())??"";
            if(error.Text=="")return true;
            field.Focus();return false;
        }
        return Modal(title,body,L("Save","Salvează"),valid:Check,initial:field)?field.Text.Trim():null;
    }
}
