#if WINDOWS
using System.Windows.Input;
using System.Windows.Automation;
using ShapePath=System.Windows.Shapes.Path;
#else
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Automation;
using Avalonia.Layout;
using Avalonia.Media;
using ShapePath=Avalonia.Controls.Shapes.Path;
#endif

namespace VibeCoder;

internal sealed partial class MapPitch
{
    internal MapInkLayer Ink {get;private set;}=null!;
    readonly StackPanel tray=new(){HorizontalAlignment=HorizontalAlignment.Center};
    readonly Dictionary<PitchTool,Button> pens=[];
    Button drawing=null!;
    bool drawingOpen;
    Button Icon(string path,string name,Action action)
    {
        var b=ButtonFor("",action);
        b.Content=new ShapePath{Data=Geometry.Parse(path),Width=18,Height=18,Stretch=Stretch.Uniform,
            Stroke=ink,StrokeThickness=1.6};
        b.Padding=new Thickness(7);b.MinWidth=34;
        AutomationProperties.SetName(b,name);
#if WINDOWS
        b.ToolTip=name;
#else
        ToolTip.SetTip(b,name);
#endif
        return b;
    }
    void ChoosePen(PitchTool tool)
    {
        Ink.SetTool(Ink.Tool==tool?PitchTool.Navigate:tool);
        drawingOpen=Ink.Tool is not (PitchTool.Navigate or PitchTool.Laser);
        UpdatePens();
    }
    void UpdatePens()
    {
        foreach(var (tool,b) in pens)b.Background=Ink.Tool==tool?edge:Brushes.Transparent;
        drawing.Background=drawingOpen?edge:Brushes.Transparent;
        Visible(tray,drawingOpen&&!choosing);
        Wake();
    }
    void InstallPens(StackPanel row)
    {
        void PenTool(StackPanel panel,PitchTool tool,string path,string name)
        {
            var b=Icon(path,name,()=>ChoosePen(tool));pens[tool]=b;panel.Children.Add(b);
        }
        PenTool(row,PitchTool.Laser,"M6 17L15 8L18 11L9 20Z M17 5V2 M21 7H24 M20 4L22 2","Лазерный указатель · L");
        drawing=Icon("M3 16L15 4L20 9L8 21H3Z M12 7L17 12 M12 21H22","Рисование",()=>{
            if(drawingOpen){Ink.SetTool(PitchTool.Navigate);drawingOpen=false;UpdatePens();}
            else ChoosePen(PitchTool.Pencil);
        });
        row.Children.Add(drawing);
        var actions=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center};
        PenTool(actions,PitchTool.Pencil,"M3 16L16 3L21 8L8 21H3Z M13 6L18 11","Карандаш");
        PenTool(actions,PitchTool.Highlighter,"M3 21H21 M5 16L7 12L17 2L22 7L12 17L8 19Z M7 12L12 17","Маркер");
        PenTool(actions,PitchTool.Arrow,"M3 21L21 3 M8 3H21V16","Стрелка");
        PenTool(actions,PitchTool.Eraser,"M4 13L15 2L22 9L11 20H8L2 14Z M8 8L16 16 M12 20H22","Ластик");
        actions.Children.Add(Icon("M8 4L2 10L8 16 M2 10H15Q21 10 21 18","Отменить пометку · Ctrl+Z",Ink.Undo));
        actions.Children.Add(Icon("M3 6H21 M9 6V3H15V6 M6 6L7 21H17L18 6 M10 10V17 M14 10V17","Очистить все пометки",Ink.ClearAll));
        tray.Children.Add(actions);
        var swatches=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center};
        var chips=new List<Button>();
        foreach(int i in Enumerable.Range(0,MapInkLayer.Colors.Length))
        {
            var chip=ButtonFor("●",()=>{
                chips[Ink.InkColor].Background=Brushes.Transparent;Ink.InkColor=i;
                chips[i].Background=edge;
                if(Ink.Tool==PitchTool.Eraser)ChoosePen(PitchTool.Pencil);
            });
            chip.Foreground=new SolidColorBrush(MapInkLayer.Colors[i]);chip.FontSize=19;
            chip.MinHeight=31;chip.Padding=new Thickness(4);
            if(i==0)chip.Background=edge;
            chips.Add(chip);swatches.Children.Add(chip);
        }
        tray.Children.Add(swatches);Visible(tray,false);
    }

    void ConnectSurface(Border surface)
    {
        bool pressed=false;
#if WINDOWS
        surface.MouseWheel+=(_,e)=>{
            var p=e.GetPosition(surface);
            if(display.PageRelations(p.X,p.Y,-Math.Sign(e.Delta))||display.ScrollComment(p.X,p.Y,e.Delta))e.Handled=true;
        };
#else
        surface.PointerWheelChanged+=(_,e)=>{
            var p=e.GetPosition(surface);
            if(display.PageRelations(p.X,p.Y,-Math.Sign(e.Delta.Y))||display.ScrollComment(p.X,p.Y,e.Delta.Y))e.Handled=true;
        };
#endif
        void Down(Point p)
        {
            Wake();Focus();pressed=true;
            if(!blank)Ink.Start(p);
        }
        void Motion(Point p)
        {
            if(!blank)Ink.Track(p);
            if(Ink.Inking)Wake();
        }
        void Up(Point p)
        {
            if(!pressed)return;
            pressed=false;
            if(!blank&&Ink.Tool==PitchTool.Navigate&&display.PageRelations(p.X,p.Y,1))return;
            if(blank||Ink.Tool==PitchTool.Navigate){AdvanceAt(p.X);return;}
            Ink.End(p);stepStart=Environment.TickCount64;
        }
        void Lost(){if(pressed){pressed=false;Ink.Cancel();}}
#if WINDOWS
        surface.MouseLeftButtonDown+=(_,e)=>{
            if(pressed||e.StylusDevice!=null)return;
            e.Handled=true;surface.CaptureMouse();Down(e.GetPosition(surface));
        };
        surface.MouseMove+=(_,e)=>{if(e.StylusDevice==null)Motion(e.GetPosition(surface));};
        surface.MouseLeftButtonUp+=(_,e)=>{
            if(e.StylusDevice!=null)return;
            e.Handled=true;Up(e.GetPosition(surface));surface.ReleaseMouseCapture();
        };
        surface.LostMouseCapture+=(_,_)=>Lost();
        // WPF reports both pen and touch via the stylus pipeline. Consume promoted clicks once.
        Stylus.SetIsPressAndHoldEnabled(surface,false);
        Stylus.SetIsFlicksEnabled(surface,false);
        surface.StylusDown+=(_,e)=>{
            e.Handled=true;if(pressed)return;
            e.StylusDevice.Capture(surface);Down(e.GetPosition(surface));
        };
        surface.StylusMove+=(_,e)=>{if(e.StylusDevice.Captured==surface)Motion(e.GetPosition(surface));};
        surface.StylusInAirMove+=(_,e)=>Motion(e.GetPosition(surface));
        surface.StylusUp+=(_,e)=>{
            if(e.StylusDevice.Captured!=surface)return;
            e.Handled=true;Up(e.GetPosition(surface));e.StylusDevice.Capture(null);Ink.Leave();
        };
        surface.LostStylusCapture+=(_,_)=>Lost();
        surface.MouseLeave+=(_,_)=>Ink.Leave();
#else
        surface.PointerPressed+=(_,e)=>{
            if(pressed)return;
            e.Handled=true;e.Pointer.Capture(surface);Down(e.GetPosition(surface));
        };
        surface.PointerMoved+=(_,e)=>{if(!pressed||e.Pointer.Captured==surface)Motion(e.GetPosition(surface));};
        surface.PointerReleased+=(_,e)=>{
            if(e.Pointer.Captured!=surface)return;
            e.Handled=true;Up(e.GetPosition(surface));e.Pointer.Capture(null);
            if(e.Pointer.Type!=PointerType.Mouse)Ink.Leave();
        };
        surface.PointerCaptureLost+=(_,_)=>Lost();
        surface.PointerExited+=(_,_)=>Ink.Leave();
#endif
    }
}
