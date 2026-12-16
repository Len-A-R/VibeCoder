using System.Windows.Automation;
using System.Windows.Input;

namespace VibeCoder;

internal sealed partial class ChatPane
{
    readonly DockPanel main=new();
    readonly ColumnDefinition center=new(),divider=new(){Width=new GridLength(0)},right=new(){Width=new GridLength(0)};
    readonly GridSplitter splitter=new(){ResizeDirection=GridResizeDirection.Columns,ResizeBehavior=GridResizeBehavior.PreviousAndNext,
        HorizontalAlignment=HorizontalAlignment.Stretch,VerticalAlignment=VerticalAlignment.Stretch,Background=Brushes.Transparent,Visibility=Visibility.Collapsed};
    internal Button SideButton {get;private set;}=null!;
    internal ChatPane? SidePane {get;private set;}

    void InitializeSide(WrapPanel top)
    {
        ColumnDefinitions.Add(center);
        Children.Add(main);
        var bar=new DockPanel();
        top.MinHeight=34;
        var header=new Grid();
        header.Children.Add(top);
        if(d.Imported)header.Children.Add(historyBar);
        if(d.MainChat==null)
        {
            ColumnDefinitions.Add(divider);ColumnDefinitions.Add(right);
            SetColumn(splitter,1);Children.Add(splitter);
            splitter.DragCompleted+=(_,_)=>{
                d.SideFraction=Math.Clamp(right.ActualWidth/Math.Max(1,ActualWidth-divider.ActualWidth),.2,.8);
                host.Changed(d);
            };
            SizeChanged+=(_,e)=>{if(e.WidthChanged)ArrangeSide();};
            SideButton=Btn("",ToggleSide,"","Боковой чат  ·  Ctrl+Alt+S");
            SideButton.Content=new System.Windows.Shapes.Path{
                Data=Geometry.Parse("M4,2 H18 Q21,2 21,5 V15 Q21,18 18,18 H4 Q1,18 1,15 V5 Q1,2 4,2 Z M13,2 V18 M16,6 H18 M16,9 H18"),
                Stroke=Paint("Ink"),StrokeThickness=1.5,StrokeLineJoin=PenLineJoin.Round,
                StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round};
            SideButton.IsEnabled=!d.ReadOnlyHistory;
            AutomationProperties.SetName(SideButton,"Боковой чат");
            PreviewKeyDown+=(_,e)=>{
                if((e.Key==Key.System?e.SystemKey:e.Key)==Key.S&&Keyboard.Modifiers==(ModifierKeys.Control|ModifierKeys.Alt)&&!e.IsRepeat)
                {ToggleSide();e.Handled=true;}
            };
        }
        else
        {
            SideButton=Btn("\uE711",()=>d.MainChat!.SideOpen=false,"","Закрыть боковой чат");
            SideButton.FontFamily=new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
            AutomationProperties.SetName(SideButton,"Закрыть боковой чат");
            Background=Paint("Rail");
        }
        SideButton.Padding=new Thickness(8,6,8,6);
        SideButton.Margin=new Thickness(4,4,10,4);
        SideButton.VerticalAlignment=VerticalAlignment.Center;
        bar.Place(SideButton,System.Windows.Controls.Dock.Right);
        bar.Children.Add(header);
        main.Place(bar);
    }

    internal void ToggleSide()
    {
        var parent=d.MainChat??d;
        if(!parent.ReadOnlyHistory)parent.SideOpen=!parent.SideOpen;
    }

    void UpdateSide(bool focus)
    {
        if(d.SideOpen&&!d.ReadOnlyHistory)
        {
            if(SidePane==null)
            {
                var branch=host.GetSideChat(d);
                SidePane=new ChatPane(host,branch){DataContext=branch};
                SetColumn(SidePane,2);Children.Add(SidePane);
            }
            if(focus)SidePane.FocusInput();
        }
        else if(SidePane!=null)
        {
            Children.Remove(SidePane);SidePane=null;
            if(focus)FocusInput();
        }
        SideButton.Background=SidePane==null?Brushes.Transparent:Paint("Tint");
        ArrangeSide();
    }

    void ArrangeSide()
    {
        bool open=SidePane!=null;
        bool split=open&&ActualWidth>=680;
        main.Visibility=!open||split?Visibility.Visible:Visibility.Collapsed;
        splitter.Visibility=split?Visibility.Visible:Visibility.Collapsed;
        center.MinWidth=split?335:0;right.MinWidth=split?300:0;
        var fraction=Math.Clamp(d.SideFraction,.2,.8);
        center.Width=new GridLength(!open?1:split?1-fraction:0,GridUnitType.Star);
        divider.Width=new GridLength(split?5:0);
        right.Width=new GridLength(!open?0:split?fraction:1,GridUnitType.Star);
    }
}
