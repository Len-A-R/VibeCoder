using System.Windows.Automation;

namespace VibeCoder;

public partial class MainWindow
{
    internal bool WideChat=>session.Main.Pref.WideChat;
    internal event Action? ReadingWidthChanged;
    internal void SetReadingWidth(bool wide)
    {
        if(wide==WideChat)return;
        foreach(var window in session.Windows)
        {
            window.Pref.WideChat=wide;
            window.ReadingWidthChanged?.Invoke();
        }
        timer.Start();
    }
}

internal sealed partial class ChatPane
{
    internal const double ColumnWidth=800;
    internal readonly UsageCircle Tokens=new();
    readonly Button fitColumn=WidthButton("По центру · около 100 символов","M2,2 V18 M18,2 V18 M6,5 H14 M6,10 H14 M6,15 H14");
    readonly Button fitPane=WidthButton("На всю ширину","M1,2 V18 M19,2 V18 M4,10 H16 M7,7 L4,10 7,13 M13,7 L16,10 13,13");

    static Button WidthButton(string label,string geometry)
    {
        var b=Btn("",()=>{},"",label);
        b.Width=30;b.Height=28;b.Padding=new Thickness(5,4,5,4);
        var path=new System.Windows.Shapes.Path{Data=Geometry.Parse(geometry),Width=17,Height=16,Stretch=Stretch.Fill,
            StrokeThickness=1.5,StrokeLineJoin=PenLineJoin.Round,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round};
        b.Content=path;
        AutomationProperties.SetName(b,label);
        return b;
    }
    void AddWidthButtons(DockPanel bar)
    {
        fitColumn.Click+=(_,_)=>host.SetReadingWidth(false);
        fitPane.Click+=(_,_)=>host.SetReadingWidth(true);
        var group=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(2,0,9,0)};
        group.Children.Add(fitColumn);group.Children.Add(fitPane);
        bar.Place(group,System.Windows.Controls.Dock.Right);
        ApplyWidth();
    }
    void ApplyWidth()
    {
        bool wide=host.WideChat;
        thread.MaxWidth=bottom.MaxWidth=surveyHost.MaxWidth=wide?double.PositiveInfinity:ColumnWidth;
        scroll.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        foreach(var b in new[]{fitColumn,fitPane})
        {
            bool active=wide==(b==fitPane);
            b.Background=active?Paint("Tint"):Brushes.Transparent;
            ((System.Windows.Shapes.Path)b.Content).Stroke=Paint(active?"Brand":"Muted");
        }
    }
}

internal sealed class UsageCircle:FrameworkElement
{
    internal double? Fraction {get;private set;}
    string? usage;
    internal UsageCircle()
    {
        Width=Height=26;Margin=new Thickness(3,0,3,0);VerticalAlignment=VerticalAlignment.Center;
        ToolTipService.SetInitialShowDelay(this,150);
    }
    internal void ShowUsage(string text)
    {
        if(text==usage)return;
        usage=text;
        Fraction=ChatText.TokenFraction(text);
        string tip=string.IsNullOrWhiteSpace(text)?"Агент пока не сообщил расход токенов":
            Fraction is {} part?$"Контекст · {part:P1}\n{text}":"Расход токенов\n"+text;
        ToolTip=tip;AutomationProperties.SetName(this,tip);
        InvalidateVisual();
    }
    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent,null,new Rect(RenderSize));
        var center=new Point(13,13);
        var track=new Pen(Paint("Muted"),2);
        dc.PushOpacity(.35);dc.DrawEllipse(null,track,center,8,8);dc.Pop();
        if(Fraction is not {} part)
        {
            if(!string.IsNullOrWhiteSpace(usage))dc.DrawEllipse(Paint("Brand"),null,center,2,2);
            return;
        }
        if(part<=0)return;
        var pen=new Pen(Paint(part>=.9?"Warning":"Brand"),2.4){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round};
        if(part>=1){dc.DrawEllipse(null,pen,center,8,8);return;}
        var path=new StreamGeometry();
        double angle=Math.Tau*part;
        using(var line=path.Open())
        {
            line.BeginFigure(new Point(13,5),false,false);
            line.ArcTo(new Point(13+8*Math.Sin(angle),13-8*Math.Cos(angle)),new Size(8,8),0,
                part>.5,SweepDirection.Clockwise,true,false);
        }
        dc.DrawGeometry(null,pen,path);
    }
}
