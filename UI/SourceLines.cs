using System.Globalization;

namespace VibeCoder;

// Keep the TextBox text selectable. Draw only the visible line numbers behind it.
internal sealed class SourceLines:Grid
{
    readonly TextBox source;
    readonly SourceLink range;
    internal SourceLines(TextBox source,SourceLink range)
    {
        this.source=source;this.range=range;
        Margin=new Thickness(4,4,4,9);ClipToBounds=true;
        Children.Add(source);
        source.AddHandler(ScrollViewer.ScrollChangedEvent,new ScrollChangedEventHandler((_,_)=>InvalidateVisual()));
        source.Loaded+=(_,_)=>InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if(!source.IsLoaded||source.LineCount<1)return;
        int first=source.GetFirstVisibleLineIndex(),last=source.GetLastVisibleLineIndex();
        if(first<0||last<first)return;
        var typeface=new Typeface(source.FontFamily,FontStyles.Normal,FontWeights.Normal,FontStretches.Normal);
        double dpi=VisualTreeHelper.GetDpi(this).PixelsPerDip;
        for(int i=first;i<=last&&i<source.LineCount;i++)
        {
            int index=source.GetCharacterIndexFromLineIndex(i);
            if(index<0)continue;
            var rect=source.GetRectFromCharacterIndex(index);
            if(rect.IsEmpty)continue;
            bool marked=i+1>=range.First&&i+1<=range.Last;
            if(marked)
            {
                dc.DrawRectangle(Paint("Tint"),null,new Rect(0,rect.Y,ActualWidth,rect.Height));
                dc.DrawRectangle(Paint("Brand"),null,new Rect(0,rect.Y,3,rect.Height));
            }
            var text=new FormattedText((i+1).ToString(CultureInfo.InvariantCulture),CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,typeface,12,Paint(marked?"Brand":"Muted"),dpi);
            dc.DrawText(text,new Point(54-text.Width,rect.Y+(rect.Height-text.Height)/2));
        }
    }
}
