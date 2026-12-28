using SkiaSharp;
#if WINDOWS
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
#else
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using FrameworkElement=Avalonia.Controls.Control;
#endif

namespace VibeCoder;

internal sealed partial class AnswerMapCanvas:FrameworkElement
{
    readonly AnswerMapScene scene;
    readonly Func<bool> dark;
    WriteableBitmap? pixels;
    bool down,right;
    internal Func<bool>? EscapeEditor;
#if WINDOWS
    HwndSource? window;
    // Precision touchpads report two-finger motion as vertical/horizontal wheel input.
    IntPtr WheelHook(IntPtr hwnd,int message,IntPtr wp,IntPtr lp,ref bool handled)
    {
        if(message==0x020E&&IsVisible&&IsMouseOver&&IsEnabled)
        {
            scene.Pan(-((short)(wp.ToInt64()>>16))*.48,0);handled=true;
        }
        return IntPtr.Zero;
    }
#endif
    internal AnswerMapCanvas(AnswerMapScene scene,Func<bool> dark)
    {
        this.scene=scene;this.dark=dark;
        Focusable=true;ClipToBounds=true;UseLayoutRounding=true;
        // Skia already rasterizes the scene at display resolution, including antialiasing.
        // Fractional pane origins must not blend adjacent pixels a second time.
#if WINDOWS
        SnapsToDevicePixels=true;
        RenderOptions.SetBitmapScalingMode(this,BitmapScalingMode.NearestNeighbor);
#else
        RenderOptions.SetBitmapInterpolationMode(this,BitmapInterpolationMode.None);
#endif
        scene.Redraw+=InvalidateVisual;
        clock.Tick+=(_,_)=>{if(!scene.AdvanceCamera())clock.Stop();};
#if WINDOWS
        Loaded+=(_,_)=>AttachCamera();Unloaded+=(_,_)=>DetachCamera();
#else
        AttachedToVisualTree+=(_,_)=>AttachCamera();DetachedFromVisualTree+=(_,_)=>DetachCamera();
#endif
#if WINDOWS
        SizeChanged+=(_,e)=>scene.Resize(e.NewSize.Width,e.NewSize.Height);
        Loaded+=(_,_)=>{window=PresentationSource.FromVisual(this) as HwndSource;window?.AddHook(WheelHook);};
        MouseDown+=(_,e)=>{
            if(e.ChangedButton is MouseButton.XButton1 or MouseButton.XButton2)
            {scene.Browse(e.ChangedButton==MouseButton.XButton1?-1:1);e.Handled=true;}
        };
        MouseRightButtonDown+=(_,e)=>{
            if(down)return;
            var p=e.GetPosition(this);Focus();CaptureMouse();down=right=true;scene.Press(p.X,p.Y,pan:true);e.Handled=true;
        };
        MouseRightButtonUp+=(_,e)=>{
            if(!down||!right)return;
            var p=e.GetPosition(this);right=down=false;ReleaseMouseCapture();scene.Release(p.X,p.Y);e.Handled=true;
        };
        MouseLeftButtonDown+=(_,e)=>{
            if(down)return;
            right=false;
            var p=e.GetPosition(this);Focus();e.Handled=true;
            var mods=Keyboard.Modifiers;
            if(e.ClickCount==2&&mods==ModifierKeys.None&&scene.PreviewImage(p.X,p.Y))return;
            if(e.ClickCount==2&&mods==ModifierKeys.None&&scene.Hit(p.X,p.Y)<0&&!scene.Interactive(p.X,p.Y)&&scene.LinkAt(p.X,p.Y)==null)
            {scene.AddFloating(p.X,p.Y);return;}
            if(e.ClickCount==2&&mods==ModifierKeys.None&&!scene.SelectionMode&&scene.Hit(p.X,p.Y) is int target&&scene.CanRename(target,p.X,p.Y))
            {scene.QuickTitle(target);return;}
            CaptureMouse();down=true;
            scene.Press(p.X,p.Y,mods.HasFlag(ModifierKeys.Control),mods.HasFlag(ModifierKeys.Shift));
        };
        MouseMove+=(_,e)=>{
            var p=e.GetPosition(this);
            Cursor=down?Cursors.SizeAll:scene.Hover(p.X,p.Y)||scene.Hit(p.X,p.Y)>=0?Cursors.Hand:Cursors.Arrow;
            if(down)scene.Move(p.X,p.Y);
        };
        MouseLeave+=(_,_)=>scene.PointerGone();
        MouseLeftButtonUp+=(_,e)=>{
            if(!down||right)return;
            var p=e.GetPosition(this);down=false;ReleaseMouseCapture();scene.Release(p.X,p.Y);e.Handled=true;
        };
        LostMouseCapture+=(_,_)=>{if(down){down=false;scene.CancelDrag();}};
        MouseWheel+=(_,e)=>{
            var p=e.GetPosition(this);
            if((Keyboard.Modifiers==ModifierKeys.None&&scene.ScrollComment(p.X,p.Y,e.Delta))||scene.MiniZoom(p.X,p.Y,e.Delta/120d)){e.Handled=true;return;}
            if(Keyboard.Modifiers.HasFlag(ModifierKeys.Control))scene.Zoom(Math.Pow(1.15,e.Delta/120d),p.X,p.Y);
            else if(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))scene.Pan(e.Delta*.48,0);
            else scene.Pan(0,e.Delta*.48);
            e.Handled=true;
        };
        Unloaded+=(_,_)=>{window?.RemoveHook(WheelHook);window=null;scene.ReleaseImages();pixels=null;};
#else
        SizeChanged+=(_,e)=>scene.Resize(e.NewSize.Width,e.NewSize.Height);
        Holding+=(_,e)=>{
            if(e.HoldingState!=HoldingState.Started||right||touchGesture)return;
            if(touches.Count>0)touchGesture=true;
            down=false;scene.CancelDrag();scene.ContextAt(e.Position.X,e.Position.Y);e.Handled=true;
        };
        PointerPressed+=(_,e)=>{
            var p=e.GetPosition(this);
            if(e.Pointer.Type==PointerType.Touch)
            {
                if(down)return;
                e.Handled=true;Focus();
                TouchStart(e.Pointer.Id,p,e.ClickCount,e.KeyModifiers);
                e.Pointer.Capture(this);
                return;
            }
            if(down||touches.Count>0)return;
            Focus();e.Handled=true;
            var props=e.GetCurrentPoint(this).Properties;
            if(props.IsXButton1Pressed||props.IsXButton2Pressed){scene.Browse(props.IsXButton1Pressed?-1:1);return;}
            right=props.IsRightButtonPressed;
            if(!right&&e.ClickCount==2&&e.KeyModifiers==KeyModifiers.None&&DoubleTap(p))return;
            e.Pointer.Capture(this);down=true;
            scene.Press(p.X,p.Y,(e.KeyModifiers&(KeyModifiers.Control|KeyModifiers.Meta))!=0,e.KeyModifiers.HasFlag(KeyModifiers.Shift),right);
        };
        PointerMoved+=(_,e)=>{
            var p=e.GetPosition(this);
            if(e.Pointer.Type==PointerType.Touch)
            {
                TouchMove(e.Pointer.Id,p);e.Handled=true;return;
            }
            if(touches.Count>0)return;
            if(!down){scene.Hover(p.X,p.Y);return;}
            if(e.Pointer.Captured==this)scene.Move(p.X,p.Y);
        };
        PointerExited+=(_,_)=>{if(touches.Count==0)scene.PointerGone();};
        PointerReleased+=(_,e)=>{
            if(e.Pointer.Type==PointerType.Touch)
            {
                TouchEnd(e.Pointer.Id,e.GetPosition(this));
                if(e.Pointer.Captured==this)e.Pointer.Capture(null);
                e.Handled=true;return;
            }
            if(!down||e.Pointer.Captured!=this)return;
            var p=e.GetPosition(this);down=false;e.Pointer.Capture(null);scene.Release(p.X,p.Y);e.Handled=true;
        };
        PointerCaptureLost+=(_,e)=>{
            if(e.Pointer.Type==PointerType.Touch){TouchEnd(e.Pointer.Id,null);return;}
            if(down){down=false;scene.CancelDrag();}
        };
        PointerWheelChanged+=(_,e)=>{
            var p=e.GetPosition(this);
            if((e.KeyModifiers==KeyModifiers.None&&scene.ScrollComment(p.X,p.Y,e.Delta.Y))||scene.MiniZoom(p.X,p.Y,e.Delta.Y)){e.Handled=true;return;}
            if((e.KeyModifiers&(KeyModifiers.Control|KeyModifiers.Meta))!=0)scene.Zoom(Math.Pow(1.15,e.Delta.Y),p.X,p.Y);
            else scene.Pan(e.Delta.X*46,e.Delta.Y*46);
            e.Handled=true;
        };
        DetachedFromVisualTree+=(_,_)=>{ResetTouches();scene.ReleaseImages();pixels?.Dispose();pixels=null;};
#endif
        KeyDown+=(_,e)=>{
#if WINDOWS
            bool alt=Keyboard.Modifiers.HasFlag(ModifierKeys.Alt);
            bool shift=Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
            bool ctrl=Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
#else
            bool alt=e.KeyModifiers.HasFlag(KeyModifiers.Alt);
            bool shift=e.KeyModifiers.HasFlag(KeyModifiers.Shift);
            bool ctrl=(e.KeyModifiers&(KeyModifiers.Control|KeyModifiers.Meta))!=0;
#endif
#if WINDOWS
            var key=e.Key==Key.System?e.SystemKey:e.Key;
#else
            var key=e.Key;
#endif
            switch(key)
            {
                case Key.Left when alt:scene.Browse(-1);break;
                case Key.Right when alt:scene.Browse(1);break;
                case Key.Escape when !down&&!scene.Linking&&EscapeEditor?.Invoke()==true:break;
                case Key.Escape when !down&&!scene.Linking&&scene.EscapeView():break;
                case Key.Right or Key.Down or Key.Space when scene.Studying:scene.StudyStep(1);break;
                case Key.Left or Key.Up when scene.Studying:scene.StudyStep(-1);break;
                case Key.Escape when down:down=false;scene.CancelDrag();break;
                case Key.Up when alt:_=scene.Reorder(-1);break;
                case Key.Down when alt:_=scene.Reorder(1);break;
                case Key.C when ctrl:_=scene.CopySelection(false);break;
                case Key.X when ctrl&&scene.Writable:_=scene.CopySelection(true);break;
                case Key.V when ctrl&&scene.Writable:_=scene.PasteSelection();break;
                case Key.Escape when scene.ZoneMode||scene.ZoneSelection!=null||scene.ArtIndex>=0:scene.DeselectObject();break;
                case Key.Delete or Key.Back when scene.Writable&&(scene.ZoneSelection!=null||scene.ArtIndex>=0):scene.RemoveObject();break;
                case Key.Escape when scene.Linking:scene.ToggleLink();break;
                case Key.Escape when scene.EdgeSelection!=null:scene.ResetEdge();break;
                case Key.Delete or Key.Back when scene.EdgeSelection is {} link&&scene.Writable:
                    _=scene.Edit(new("unlink",link.From,link.To));break;
                case Key.Escape when !scene.Empty||scene.SelectionMode:scene.ClearSelection();break;
                case Key.A when ctrl:scene.SelectAll();break;
                case Key.Enter when ctrl||!scene.Writable:if(scene.HasTopic)scene.ShowSource();break;
                case Key.Space when scene.HasTopic&&scene.Current.Children.Count>0:scene.LocalFold(scene.Selected);break;
                case Key.Down:case Key.Right:scene.Step(1,shift);break;
                case Key.Up:case Key.Left:scene.Step(-1,shift);break;
                default:return;
            }
            e.Handled=true;
        };
    }

    static int Pixels(double size,double scale)=>Math.Max(1,(int)Math.Round(size*scale));

    void Draw(int w,int h,IntPtr address,int stride,double scale)
    {
        using var surface=SKSurface.Create(new SKImageInfo(w,h,SKColorType.Bgra8888,SKAlphaType.Premul),address,stride);
        scene.Paint(surface.Canvas,(float)scale,dark());surface.Canvas.Flush();
    }
#if WINDOWS
    protected override void OnDpiChanged(DpiScale oldDpi,DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi,newDpi);
        pixels=null;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        if(ActualWidth<1||ActualHeight<1)return;
        double scale=VisualTreeHelper.GetDpi(this).DpiScaleX;
        int w=Pixels(ActualWidth,scale),h=Pixels(ActualHeight,scale);
        if(pixels==null||pixels.PixelWidth!=w||pixels.PixelHeight!=h)
            pixels=new(w,h,96*scale,96*scale,PixelFormats.Pbgra32,null);
        pixels.Lock();
        try{Draw(w,h,pixels.BackBuffer,pixels.BackBufferStride,scale);pixels.AddDirtyRect(new Int32Rect(0,0,w,h));}
        finally{pixels.Unlock();}
        dc.DrawImage(pixels,new Rect(0,0,w/scale,h/scale));
    }
#else
    public override void Render(DrawingContext dc)
    {
        if(Bounds.Width<1||Bounds.Height<1)return;
        double scale=TopLevel.GetTopLevel(this)?.RenderScaling??1;
        int w=Pixels(Bounds.Width,scale),h=Pixels(Bounds.Height,scale);
        if(pixels==null||pixels.PixelSize.Width!=w||pixels.PixelSize.Height!=h)
        {
            pixels?.Dispose();
            // DrawImage's source rectangle is measured in bitmap units. The destination
            // maps the full pixel buffer to DIPs; applying display DPI here crops on phones.
            pixels=new(new PixelSize(w,h),new Vector(96,96),PixelFormat.Bgra8888,AlphaFormat.Premul);
        }
        using(var frame=pixels.Lock())Draw(w,h,frame.Address,frame.RowBytes,scale);
        dc.DrawImage(pixels,new Rect(0,0,w/scale,h/scale));
    }
#endif
}
