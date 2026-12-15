using System.Windows.Input;
using System.Windows.Interop;

namespace VibeCoder;

public partial class MainWindow
{
    void ShowAbout(object sender,RoutedEventArgs e)=>new AboutWindow(this).ShowDialog();
}

internal partial class AboutWindow : Window
{
    internal AboutWindow(Window owner)
    {
        InitializeComponent();
        Owner=owner;
        BuildNumber.Text="v"+typeof(AboutWindow).Assembly.GetName().Version!.ToString(3);

        var area=System.Windows.Forms.Screen.FromHandle(new WindowInteropHelper(owner).Handle).WorkingArea;
        var dpi=VisualTreeHelper.GetDpi(owner);
        MaxWidth=area.Width/dpi.DpiScaleX;
        MaxHeight=area.Height/dpi.DpiScaleY;
    }

    void MoveWindow(object sender,MouseButtonEventArgs e)
    {
        if(e.LeftButton==MouseButtonState.Pressed)DragMove();
    }
}
