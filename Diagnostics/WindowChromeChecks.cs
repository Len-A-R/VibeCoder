using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Shell;
using System.Windows.Threading;

namespace VibeCoder;

internal static partial class SelfTest
{
    [DllImport("user32.dll",EntryPoint="SendMessageW")]
    static extern nint WindowMessage(nint hwnd,uint message,nint wParam,nint lParam);

    static async Task WindowChromeChecks(MainWindow w)
    {
        const int client=1,caption=2,left=10,right=11,top=12,bottom=15;
        const uint wmNcHitTest=0x84;
        var hwnd=new WindowInteropHelper(w).Handle;
        static int Position(FrameworkElement element,double x,double y)
        {
            var pt=element.PointToScreen(new Point(x,y));
            return (((int)pt.Y&0xffff)<<16)|((int)pt.X&0xffff);
        }
        int Hit(FrameworkElement element,double x,double y)=>(int)WindowMessage(hwnd,wmNcHitTest,0,Position(element,x,y));
        int Middle(FrameworkElement element)=>Hit(element,element.ActualWidth/2,element.ActualHeight/2);
        async Task Layout()
        {
            await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
            w.UpdateLayout();
        }
        var chrome=WindowChrome.GetWindowChrome(w);
        var original=w.Width;
        Check(w.WindowStyle==WindowStyle.None&&chrome is {UseAeroCaptionButtons:false}&&
              chrome.CaptionHeight+chrome.ResizeBorderThickness.Top==w.WindowBar.ActualHeight,"single integrated title bar");
        var tools=w.AgentTools.Children.OfType<Button>().Concat(w.WorkspaceTools.Children.OfType<Button>()).ToArray();
        var buttons=new[]{w.MinimizeWindowButton,w.MaximizeWindowButton,w.CloseWindowButton};
        foreach(var width in new[]{w.MinWidth,1060d,1320d})
        {
            w.Width=width;await Layout();
            Check(w.DragArea.ActualWidth>=70&&Middle(w.DragArea)==caption&&Hit(w.WindowBar,35,28)==caption,
                "native drag and double-click caption at "+width);
            Check(tools.Length==6&&tools.All(b=>Middle(b)==client&&b.ToolTip!=null),"toolbar receives client clicks at "+width);
            Check(w.SettingsButton.IsVisible&&w.AgentsButton.IsVisible&&w.SettingsButton.TranslatePoint(new Point(),w).Y>
                w.AgentsButton.TranslatePoint(new Point(),w).Y&&w.AgentsButton.TranslatePoint(new Point(),w).Y>w.ActualHeight*.65,
                "agents and settings at bottom of activity bar");
            Check(Middle(w.AddProjectButton)==client&&Middle(w.ProjectMenuButton)==client&&
                Middle(w.ProjectTabs.Children.OfType<Border>().First())==client,"project tabs and picker receive client clicks at "+width);
            Check(buttons.All(b=>Middle(b)==client)&&w.CloseWindowButton.TranslatePoint(new Point(w.CloseWindowButton.ActualWidth,0),w).X<=w.ActualWidth,
                "three usable window buttons at "+width);
            Check(Hit(w,2,100)==left&&Hit(w,w.ActualWidth-2,100)==right&&Hit(w,200,2)==top&&Hit(w,200,w.ActualHeight-2)==bottom,
                "native resize borders at "+width);
        }
        Check(Middle(w.Dock)==client,"work area outside the caption");
        var metrics=Marshal.AllocHGlobal(40);
        try
        {
            Marshal.Copy(new int[10],0,metrics,10);
            WindowMessage(hwnd,0x24,0,metrics);
            var minimum=PresentationSource.FromVisual(w).CompositionTarget.TransformToDevice.Transform(new Point(w.MinWidth,w.MinHeight));
            int width=Marshal.ReadInt32(metrics,24),height=Marshal.ReadInt32(metrics,28);
            Check(width>=minimum.X-1&&height>=minimum.Y-1,$"native minimum tracking size {width} x {height}");
        }
        finally{Marshal.FreeHGlobal(metrics);}
        w.Width=w.MinWidth;await Layout();
        await Capture(w,"chrome-narrow");
        w.Width=original;await Layout();
        if(!Environment.GetCommandLineArgs().Contains("--chrome-only"))return;
        // Exercise the non-client path of this isolated diagnostics window.
        w.Opacity=0;
        var source=(HwndSource)PresentationSource.FromVisual(w);
        var screens=System.Windows.Forms.Screen.AllScreens;
        void MoveTo(System.Windows.Forms.Screen target)
        {
            var area=target.WorkingArea;
            var fromPixels=source.CompositionTarget.TransformFromDevice;
            var point=fromPixels.Transform(new Point(area.Left+32,area.Top+32));
            w.Width=w.MinWidth;w.Height=w.MinHeight;
            w.Left=point.X;w.Top=point.Y;
        }
        async Task DoubleClick()
        {
            const uint wmNcLButtonDblClk=0x00A3;
            WindowMessage(hwnd,wmNcLButtonDblClk,caption,Position(w.DragArea,w.DragArea.ActualWidth/2,30));
            await Layout();
        }
        async Task Click(Button b)
        {
            b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Layout();
        }
        foreach(var screen in screens)
        {
            MoveTo(screen);await Layout();
            var area=screen.WorkingArea;
            var before=w.WindowBar.PointToScreen(new Point());
            Check(System.Windows.Forms.Screen.FromHandle(hwnd).DeviceName==screen.DeviceName,$"normal window moved to screen {area} at {before}");
            w.Width=1320;
            await Layout();
            w.FitToMonitor();await Layout();
            var closeRight=w.CloseWindowButton.PointToScreen(new Point(w.CloseWindowButton.ActualWidth,0)).X;
            Check(closeRight<=area.Right&&closeRight>area.Left&&w.WindowBar.PointToScreen(new Point()).X>=area.Left,
                "saved window width fits current screen and leaves close button visible");
            await DoubleClick();
            Check(w.WindowState==WindowState.Maximized&&w.MaximizeWindowButton.ToolTip as string=="Восстановить","double-click maximizes and updates the button");
            var content=(FrameworkElement)w.Content;
            var corner=content.PointToScreen(new Point());
            var lower=content.PointToScreen(new Point(content.ActualWidth,content.ActualHeight));
            Check(Math.Abs(corner.X-area.Left)<=1&&Math.Abs(corner.Y-area.Top)<=1&&
                Math.Abs(lower.X-area.Right)<=1&&Math.Abs(lower.Y-area.Bottom)<=1,
                $"maximized content fits working area {area} {corner} {lower}");
            await DoubleClick();
            Check(w.WindowState==WindowState.Normal&&w.MaximizeWindowButton.ToolTip as string=="Развернуть","double-click restores window");
        }
        await Click(w.MaximizeWindowButton);
        Check(w.WindowState==WindowState.Maximized,"maximize button");
        await Click(w.MaximizeWindowButton);
        Check(w.WindowState==WindowState.Normal,"restore button");
        await Click(w.MinimizeWindowButton);
        Check(w.WindowState==WindowState.Minimized,"minimize button");
        SystemCommands.RestoreWindow(w);
        await Layout();
    }
}
