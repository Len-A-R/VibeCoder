using System.Runtime.InteropServices;
using System.Windows.Interop;
using NativePoint=System.Drawing.Point;
using Screen=System.Windows.Forms.Screen;

namespace VibeCoder;

public partial class MainWindow
{
    [StructLayout(LayoutKind.Sequential)]
    struct MinMaxInfo
    {
        public NativePoint Reserved,MaxSize,MaxPosition,MinTrackSize,MaxTrackSize;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var source=(HwndSource)PresentationSource.FromVisual(this);
        source.AddHook(MeasureWindowFrame);
        if(!testing)FitToMonitor();
        if(Pref.Maximized&&!testing)WindowState=WindowState.Maximized;
    }

    internal void FitToMonitor()
    {
        var source=(HwndSource)PresentationSource.FromVisual(this);
        var area=Screen.FromHandle(source.Handle).WorkingArea;
        var transform=source.CompositionTarget.TransformFromDevice;
        var corner=transform.Transform(new Point(area.Left,area.Top));
        var size=transform.Transform(new Vector(area.Width,area.Height));
        if(Width>size.X){Width=size.X;Left=corner.X;}
        if(Height>size.Y){Height=size.Y;Top=corner.Y;}
    }

    static nint MeasureWindowFrame(nint hwnd,int message,nint wParam,nint lParam,ref bool handled)
    {
        const int WmGetMinMaxInfo=0x0024;
        if(message!=WmGetMinMaxInfo||lParam==0)return 0;

        // A frameless, resizable window otherwise maximizes beyond the visible work area.
        // MINMAXINFO uses device pixels and offsets relative to the current monitor.
        var screen=Screen.FromHandle(hwnd);
        var area=screen.WorkingArea;
        var bounds=screen.Bounds;
        var metrics=Marshal.PtrToStructure<MinMaxInfo>(lParam);
        metrics.MaxPosition=new NativePoint(area.Left-bounds.Left,area.Top-bounds.Top);
        metrics.MaxSize=new NativePoint(area.Width,area.Height);
        Marshal.StructureToPtr(metrics,lParam,false);
        // Continue through WPF to apply the window's DPI-scaled MinWidth and MinHeight.
        return 0;
    }
}
