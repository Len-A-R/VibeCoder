using System.Globalization;

namespace VibeCoder;

// The native TextBox handles scrolling, hit testing, selection and copy.
// The gutter and the syntax layer paint only visible lines.
internal sealed class SourceLines:Grid
{
    readonly TextBox source;
    readonly SourceLink range;
    readonly bool sql;
    CancellationTokenSource? parsing;
    int fromLine=-1,toLine=-1,baseIndex;
    List<CodeHighlight.Token> colors=[];
    internal TextBox Editor=>source;
    internal IReadOnlyList<CodeHighlight.Token> Colors=>colors;
    internal SourceLines(string text,SourceLink range)
    {
        this.range=range;
        sql=MainWindow.Syntax(range.Path)=="sql";
        source=Box(text,true);
        source.IsReadOnly=true;source.IsInactiveSelectionHighlightEnabled=true;
        source.FontFamily=new FontFamily("Cascadia Mono, Consolas");source.FontSize=14;
        source.TextWrapping=TextWrapping.NoWrap;source.HorizontalScrollBarVisibility=ScrollBarVisibility.Auto;
        source.BorderThickness=new Thickness(0);source.Margin=new Thickness(64,0,0,0);
        source.Background=Brushes.Transparent;source.Padding=new Thickness(3,0,3,0);
        source.SelectionBrush=Paint("Brand");source.SelectionOpacity=.32;
        Margin=new Thickness(4,4,4,9);ClipToBounds=true;
        Children.Add(source);
        source.AddHandler(ScrollViewer.ScrollChangedEvent,new ScrollChangedEventHandler((_,_)=>Refresh()));
        source.Loaded+=(_,_)=>Refresh();
        source.Unloaded+=(_,_)=>{parsing?.Cancel();fromLine=-1;};
    }

    async void Refresh()
    {
        InvalidateVisual();
        if(!sql||!source.IsLoaded||source.LineCount<1)return;
        int first=source.GetFirstVisibleLineIndex(),last=source.GetLastVisibleLineIndex();
        if(first<0||last<first||fromLine>=0&&first>=fromLine&&last<=toLine)return;
        parsing?.Cancel();
        using var request=new CancellationTokenSource();
        parsing=request;
        try
        {
            fromLine=Math.Max(0,first-80);toLine=Math.Min(source.LineCount-1,last+60);
            int start=source.GetCharacterIndexFromLineIndex(fromLine);
            int end=toLine+1==source.LineCount?source.Text.Length:source.GetCharacterIndexFromLineIndex(toLine+1);
            if(start<0||end<=start){fromLine=-1;return;}
            var tokens=await CodeHighlight.Tokens(source.Text[start..end],"sql",request.Token);
            if(request.IsCancellationRequested)return;
            colors=tokens;baseIndex=start;
            // Fall back to the native text if no grammar or no useful tokens are available.
            if(tokens.Count==0)source.ClearValue(TextBox.ForegroundProperty);
            else source.Foreground=Brushes.Transparent;
            InvalidateVisual();
        }
        finally{if(parsing==request)parsing=null;}
    }

    void DrawSql(DrawingContext dc,int row,int index,Rect rect,Typeface face,double dpi,ref int token)
    {
        var value=source.GetLineText(row).TrimEnd('\r','\n');
        if(value.Length==0)return;
        var code=new FormattedText(value,CultureInfo.CurrentCulture,FlowDirection.LeftToRight,
            face,source.FontSize,Paint("Ink"),dpi);
        int start=index-baseIndex;
        while(token<colors.Count&&colors[token].End<=start)token++;
        for(int i=token;i<colors.Count&&colors[i].Start<start+value.Length;i++)
        {
            var span=colors[i];
            int left=Math.Max(0,span.Start-start),right=Math.Min(value.Length,span.End-start);
            if(right>left)code.SetForegroundBrush(Paint(span.Style),left,right-left);
        }
        dc.PushClip(new RectangleGeometry(new Rect(source.Margin.Left,0,source.ActualWidth,source.ActualHeight)));
        dc.DrawText(code,new Point(source.Margin.Left+rect.X,rect.Y+(rect.Height-code.Height)/2));
        dc.Pop();
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if(!source.IsLoaded||source.LineCount<1)return;
        int first=source.GetFirstVisibleLineIndex(),last=source.GetLastVisibleLineIndex();
        if(first<0||last<first)return;
        var typeface=new Typeface(source.FontFamily,FontStyles.Normal,FontWeights.Normal,FontStretches.Normal);
        double dpi=VisualTreeHelper.GetDpi(this).PixelsPerDip;
        int token=0;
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
            if(colors.Count!=0)DrawSql(dc,i,index,rect,typeface,dpi,ref token);
        }
    }
}
