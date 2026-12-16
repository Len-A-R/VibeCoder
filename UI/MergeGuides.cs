using System.Globalization;

namespace VibeCoder;

// A non-interactive gutter behind the plain-text editor. No marker text is inserted into the file.
internal sealed class MergeGuides : FrameworkElement
{
    internal TextBox Editor=null!;
    MergeDocument? document;
    int active,lineCount;
    readonly List<(int Top,int Lines)> spans=[];
    internal int CurrentLine=>spans[active].Top;
    internal int VisibleMarks {get;private set;}
    internal void Update(MergeDocument doc,int index)
    {
        document=doc;active=index;spans.Clear();
        int line=0,offset=0;
        foreach(var b in doc.Blocks)
        {
            line+=doc.Result.AsSpan(offset,b.Start-offset).Count('\n');
            var part=doc.Result.AsSpan(b.Start,b.Length);
            int rows=part.Count('\n');
            spans.Add((line,Math.Max(1,rows+(part.EndsWith("\n")?0:1))));
            line+=rows;offset=b.End;
        }
        lineCount=line+doc.Result.AsSpan(offset).Count('\n')+1;
        InvalidateVisual();
    }
    internal double LineHeight=19;
    static readonly Brush Pending=BrushFor(0x24,0xF5,0xB4,0x42),Done=BrushFor(0x20,0x2A,0xCA,0x85);
    static Brush BrushFor(byte a,byte r,byte g,byte b)
    {
        var brush=new SolidColorBrush(Color.FromArgb(a,r,g,b));brush.Freeze();return brush;
    }
    protected override void OnRender(DrawingContext dc)
    {
        VisibleMarks=0;
        if(Editor==null||document==null)return;
        var y=Editor.VerticalOffset;
        dc.DrawRectangle(Paint("Rail"),null,new Rect(0,0,45,ActualHeight));
        dc.DrawRectangle(Paint("Edge"),null,new Rect(44,0,1,ActualHeight));
        for(int i=0;i<spans.Count;i++)
        {
            var block=document.Blocks[i];
            double top=spans[i].Top*LineHeight-y;
            if(top>ActualHeight)break;
            double height=spans[i].Lines*LineHeight;
            if(top+height<0)continue;
            VisibleMarks++;
            bool pending=block.Choice==MergeChoice.Pending;
            dc.DrawRectangle(pending?Pending:Done,null,new Rect(45,top,Math.Max(0,ActualWidth-45),height));
            dc.DrawRectangle(Paint(pending?"Warning":"Green"),null,new Rect(40,top,i==active?5:2,height));
            if(i==active)
            {
                var outline=new Pen(Paint(pending?"Warning":"Green"),1);
                dc.DrawLine(outline,new Point(45,top+.5),new Point(ActualWidth,top+.5));
                dc.DrawLine(outline,new Point(45,top+height-.5),new Point(ActualWidth,top+height-.5));
            }
        }
        var face=new Typeface(Editor.FontFamily,FontStyles.Normal,FontWeights.Normal,FontStretches.Normal);
        for(int i=(int)(y/LineHeight);i<lineCount&&i*LineHeight-y<ActualHeight;i++)
        {
            var label=new FormattedText((i+1).ToString(),CultureInfo.CurrentCulture,FlowDirection.LeftToRight,
                face,11,Paint("Muted"),VisualTreeHelper.GetDpi(this).PixelsPerDip);
            dc.DrawText(label,new Point(35-label.Width,i*LineHeight-y+(LineHeight-label.Height)/2));
        }
    }
}
