using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace VibeCoder.Client;

public sealed partial class WorkspaceView
{
    internal static Grid TabStrip(StackPanel tabs,Func<Control?> selected)
    {
        var scroll=new ScrollViewer{Content=tabs,HorizontalScrollBarVisibility=ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility=ScrollBarVisibility.Disabled,Focusable=false};
        void Move(double steps)
        {
            double offset=scroll.Offset.X;
            double width=scroll.Viewport.Width;
            if(width<=0||steps==0)return;
            if(Math.Abs(steps)<1)offset+=steps*Math.Min(120,width*.9);
            else for(int i=0;i<Math.Min(12,Math.Abs(steps));i++)
            {
                double destination=steps>0?scroll.ScrollBarMaximum.X:0;
                foreach(var child in tabs.Children)
                {
                    double left=child.Bounds.X-child.Margin.Left;
                    if(left>offset+.5)
                    {
                        if(steps>0)destination=left;
                        break;
                    }
                    if(steps<0&&left<offset-.5)destination=left;
                }
                offset+=Math.Clamp(destination-offset,-width*.9,width*.9);
            }
            scroll.Offset=new Vector(Math.Clamp(offset,0,scroll.ScrollBarMaximum.X),0);
        }
        RepeatButton Arrow(int direction,string hint)
        {
            var icon=new Avalonia.Controls.Shapes.Path{
                Data=Geometry.Parse(direction<0?"M6 1L1 6L6 11":"M1 1L6 6L1 11"),
                Stroke=Muted,StrokeThickness=1.5,StrokeJoin=PenLineJoin.Round,StrokeLineCap=PenLineCap.Round,
                Width=7,Height=12};
            var button=new RepeatButton{Content=icon,Focusable=false,IsVisible=false,Width=24,Height=28,
                Padding=new Thickness(0),Background=Brushes.Transparent,VerticalAlignment=VerticalAlignment.Center,
                HorizontalContentAlignment=HorizontalAlignment.Center,VerticalContentAlignment=VerticalAlignment.Center,
                BorderThickness=new Thickness(0),CornerRadius=new CornerRadius(6),Delay=350,Interval=120};
            button.Click+=(_,_)=>Move(direction);
            ToolTip.SetTip(button,hint);
            Avalonia.Automation.AutomationProperties.SetName(button,hint);
            return button;
        }
        var previous=Arrow(-1,"Прокрутить вкладки влево");
        var next=Arrow(1,"Прокрутить вкладки вправо");
        var grid=Columns("Auto,*,Auto",previous,scroll,next);
        grid.ColumnSpacing=0;grid.Background=Brushes.Transparent;
        void Update()
        {
            // Compare with the whole row. The viewport excludes the arrows.
            bool overflow=grid.Bounds.Width>0&&tabs.DesiredSize.Width>grid.Bounds.Width+.5;
            previous.IsVisible=next.IsVisible=overflow;
            previous.IsEnabled=scroll.Offset.X>.5;
            next.IsEnabled=scroll.ScrollBarMaximum.X-scroll.Offset.X>.5;
        }
        void Reveal()=>Dispatcher.UIThread.Post(()=>{
            if(!grid.IsLoaded||selected() is not {} active||tabs.Children.Count==0)return;
            if(active==tabs.Children[0])scroll.Offset=default;
            else if(active==tabs.Children[^1])scroll.Offset=new Vector(scroll.ScrollBarMaximum.X,0);
            else active.BringIntoView();
        },DispatcherPriority.Loaded);
        grid.Loaded+=(_,_)=>{Update();Reveal();};
        grid.SizeChanged+=(_,_)=>Update();
        scroll.ScrollChanged+=(_,e)=>{Update();if(e.ViewportDelta.X!=0)Reveal();};
        grid.AddHandler(InputElement.PointerWheelChangedEvent,(_,e)=>{
            if(!next.IsVisible)return;
            Move(-((Math.Abs(e.Delta.Y)>=Math.Abs(e.Delta.X))?e.Delta.Y:e.Delta.X));
            e.Handled=true;
        },RoutingStrategies.Tunnel);
        return grid;
    }
}
