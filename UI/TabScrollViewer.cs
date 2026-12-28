using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;

namespace VibeCoder;

// Scroll the header row only. The document containers and selected item remain
// owned by the original tab control, including during drag and detach.
internal sealed class TabScrollViewer : ScrollViewer
{
    public const double ArrowWidth=24;
    RepeatButton? previous,next;
    bool pendingReveal;

    public TabScrollViewer()
    {
        Focusable=false;
        CanContentScroll=false;
        HorizontalScrollBarVisibility=ScrollBarVisibility.Hidden;
        VerticalScrollBarVisibility=ScrollBarVisibility.Disabled;
        Loaded+=(_,_)=>{UpdateArrows();RevealSelection();};
        SizeChanged+=(_,_)=>UpdateArrows();
        AddHandler(Selector.SelectedEvent,new RoutedEventHandler((_,e)=>{
            if(e.OriginalSource is TabItem)RevealSelection();
        }),true);
    }

    public override void OnApplyTemplate()
    {
        if(previous!=null)previous.Click-=Step;
        if(next!=null)next.Click-=Step;
        base.OnApplyTemplate();
        previous=GetTemplateChild("PreviousTab") as RepeatButton;
        next=GetTemplateChild("NextTab") as RepeatButton;
        if(previous!=null)previous.Click+=Step;
        if(next!=null)next.Click+=Step;
        UpdateArrows();
    }

    protected override void OnScrollChanged(ScrollChangedEventArgs e)
    {
        base.OnScrollChanged(e);
        UpdateArrows();
        if(e.ViewportWidthChange!=0)RevealSelection();
    }

    void UpdateArrows()
    {
        if(previous==null||next==null)return;
        // The viewport already excludes visible arrows. Compare with the full
        // width or they would stay visible after the last overflowing tab closes.
        // ScrollViewer.ExtentWidth can still refer to the previous project on
        // SizeChanged. The panel was measured unconstrained in this layout pass.
        bool overflow=ActualWidth>0&&Content is UIElement row&&row.DesiredSize.Width>ActualWidth+.5;
        previous.Visibility=next.Visibility=overflow?Visibility.Visible:Visibility.Collapsed;
        previous.IsEnabled=HorizontalOffset>.5;
        next.IsEnabled=ScrollableWidth-HorizontalOffset>.5;
    }

    void RevealSelection()
    {
        if(pendingReveal||Content is not Panel {IsItemsHost:true})return;
        pendingReveal=true;
        Dispatcher.InvokeAsync(()=>{
            pendingReveal=false;
            if(IsVisible&&Content is Panel panel)
                panel.Children.OfType<TabItem>().FirstOrDefault(t=>t.IsSelected)?.BringIntoView();
        },DispatcherPriority.Loaded);
    }

    void Step(object sender,RoutedEventArgs e)=>ScrollTabs(sender==next?1:-1);

    protected override void OnPreviewMouseWheel(MouseWheelEventArgs e)
    {
        if(ScrollableWidth>.5&&e.Delta!=0)
        {
            ScrollTabs(-e.Delta/120d);
            e.Handled=true;
        }
        else base.OnPreviewMouseWheel(e);
    }

    void ScrollTabs(double steps)
    {
        if(Content is not Panel tabs||ViewportWidth<=0)return;
        double offset=HorizontalOffset;
        double maxStep=Math.Max(1,ViewportWidth*.9);
        if(Math.Abs(steps)<1)
            offset+=steps*Math.Min(120,maxStep);
        else for(int i=0;i<Math.Min(12,Math.Abs(steps));i++)
        {
            double destination=steps>0?ScrollableWidth:0;
            foreach(UIElement child in tabs.Children)
            {
                double left=VisualTreeHelper.GetOffset(child).X-(child is FrameworkElement element?element.Margin.Left:0);
                if(left>offset+.5)
                {
                    if(steps>0)destination=left;
                    break;
                }
                if(steps<0&&left<offset-.5)destination=left;
            }
            offset+=Math.Clamp(destination-offset,-maxStep,maxStep);
        }
        ScrollToHorizontalOffset(Math.Clamp(offset,0,ScrollableWidth));
    }
}
