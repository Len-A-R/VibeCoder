using System.Globalization;
using SkiaSharp;

namespace VibeCoder;

internal sealed partial class AnswerMapScene
{
    internal sealed record TopicLines(string[] Lines,float Left,float Right,float Pitch,string[] Badge,Piece[][]? Rich=null,TableBand[]? Bands=null)
    {
        internal float TextHeight=>Lines.Length*Pitch+(Bands?.Length??0)*2*CellPadding;
        internal float Footer=>Badge.Length==0?0:Badge.Length*14+8;
    }
    string? draftTitle;
    internal void PreviewTitle(string? title)
    {
        if(title==draftTitle||!State.Design.AutoSize&&draftTitle==null)return;
        draftTitle=title;
        measured=null;
        centers=Layout();
        if(title!=null&&centers.ContainsKey(EditingNode))EnsureVisible(EditingNode);
        Redraw?.Invoke();
    }
    TopicLines?[] captions=[];
    MapCard[] cards=[];
    MapState? measured;
    AnswerMap? measuredMap;
    internal TopicLines? Caption(int id)=>captions[id];
    internal MapCard Card(int id)=>cards[id];

    // Wrap at word boundaries where possible, and at whole graphemes for long identifiers.
    // Using offsets into the original string avoids repeatedly copying a long remaining tail.
    static string[] WrapLabel(string value,float width,SKPaint normal,SKPaint? selected=null)
    {
        if(value.Length==0)return [""];
        if(value.IndexOfAny(['\n','\r'])>=0)
            return value.ReplaceLineEndings("\n").Split('\n').SelectMany(line=>WrapLabel(line,width,normal,selected)).ToArray();
        int[] starts=StringInfo.ParseCombiningCharacters(value);
        int At(int index)=>index==starts.Length?value.Length:starts[index];
        bool Fits(int start,int end)
        {
            var text=value.AsSpan(At(start),At(end)-At(start));
            return normal.MeasureText(text)<=width&&(selected==null||selected.MeasureText(text)<=width);
        }
        var result=new List<string>();
        for(int i=0;i<starts.Length;)
        {
            int lo=i+1,hi=Math.Min(starts.Length,i+32);
            while(hi<starts.Length&&Fits(i,hi)){lo=hi;hi=Math.Min(starts.Length,i+2*(hi-i));}
            while(lo<hi)
            {
                int mid=(lo+hi+1)/2;
                if(Fits(i,mid))lo=mid;else hi=mid-1;
            }
            int next=lo;
            if(lo<starts.Length&&!char.IsWhiteSpace(value[At(lo)]))
            {
                for(int p=lo-1;p>i;p--)
                    if(char.IsWhiteSpace(value[At(p)])){next=p;break;}
            }
            result.Add(value[At(i)..At(next)].TrimEnd());
            i=next;
            while(i<starts.Length&&char.IsWhiteSpace(value[At(i)]))i++;
        }
        return result.ToArray();
    }

    MapCard[] MeasureCards()
    {
        if(measured==State&&measuredMap==Map)return cards;
        var nodes=Map.Nodes;
        captions=new TopicLines?[nodes.Count];
        bool auto=State.Design.AutoSize;
        using var chipPaint=new SKPaint{IsAntialias=true};
        var chips=ChipMeter(chipPaint);
        cards=auto?new MapCard[nodes.Count]:MapCard.Measure(nodes,State,chips);
        if(auto||nodes.Any(n=>n.Markup!=null))
        {
            using var paint=new SKPaint{IsAntialias=true};
            using var boldPaint=new SKPaint{IsAntialias=true};
            using var badgePaint=new SKPaint{IsAntialias=true,Typeface=regular.Value,TextSize=10.5f};
            using var detailPaint=new SKPaint{IsAntialias=true,Typeface=regular.Value,TextSize=12.5f};
            var summaries=State.Summaries.Select(s=>s.Topic).ToHashSet();
            var widths=new float[nodes.Count];
            var tables=new Dictionary<int,TablePlan[]>();
            int DetailCount(string text,double width)=>WrapLabel(text,(float)width,detailPaint).Length;
            void Prepare(MapNode n,string text)
            {
                var font=State.Format(n.Id).Text??new();
                TextPaint(paint,font,text,State.FontSize(n),WeightFor(n,false),SKColors.Black);
                TextPaint(boldPaint,font,text,State.FontSize(n),WeightFor(n,true),SKColors.Black);
            }
            float uniform=0;
            foreach(var n in nodes)
            {
                var style=State.Styles.GetValueOrDefault(n.Id);
                var fmt=State.Format(n.Id);
                var text=TitleOf(n);
                Prepare(n,text);
                float left=TextInset(style),right=n.Children.Count>0?32:11;
                float size=paint.TextSize;
                float min=summaries.Contains(n.Id)?84:W;
                float max=Math.Max(360,size*12);
                float natural=text.Length>2048?max:text.Split('\n').Max(line=>Math.Max(paint.MeasureText(line),boldPaint.MeasureText(line)))+left+right+5;
                natural=Math.Max(natural,badgePaint.MeasureText(Badge(style?.Details))+44);
                float padding=ShapeFor(n,fmt) switch{4=>.29f,5=>.25f,_=>0};
                float tableFloor=0;
                if(n.Markup is {Tables.Length:>0} rich&&!(n.Id==EditingNode&&draftTitle!=null))
                {
                    var plans=tables[n.Id]=rich.Tables.Select(t=>MeasureTable(n,t,paint)).ToArray();
                    float grid=(plans.Max(p=>p.Preferred.Sum())+left+right+3)/(1-padding);
                    tableFloor=MathF.Ceiling((plans.Max(p=>p.Minimum*p.Preferred.Length)+left+right+3)/(1-padding));
                    min=Math.Max(min,tableFloor);
                    max=Math.Max(min,Math.Max(max,Math.Min(580,grid)));
                    natural=Math.Max(natural,grid);
                }
                float requested=fmt.Width==0?Math.Clamp(MathF.Ceiling(natural),min,max):
                    Math.Max(fmt.Width,tableFloor);
                widths[n.Id]=Math.Max(requested,MathF.Ceiling((left+right+size*1.6f+4)/(1-padding)));
                if(n.Id>0&&!n.Omitted)uniform=Math.Max(uniform,widths[n.Id]);
            }
            foreach(var n in nodes)
            {
                int id=n.Id;
                var style=State.Styles.GetValueOrDefault(id);
                var text=TitleOf(n);
                Prepare(n,text);
                if(!auto&&n.Markup==null)continue;
                var plans=tables.GetValueOrDefault(id);
                float w=!auto&&plans==null?(float)cards[id].Title.Width:State.Design.Uniform&&id!=0?uniform:widths[id];
                int shape=ShapeFor(n,State.Format(id));
                float inset=shape==4?w*.145f:shape==5?Math.Min(24,w*.15f):0;
                float left=TextInset(style)+inset,right=(n.Children.Count>0?32:11)+inset;
                string[] rows;
                var badge=Badge(style?.Details);
                var tags=badge==""?Array.Empty<string>():WrapLabel(badge,w-44,badgePaint);
                float pitch=MathF.Ceiling(Math.Max(paint.FontSpacing,boldPaint.FontSpacing)+1);
                Piece[][]? rich=null;
                TableBand[]? bands=null;
                if(n.Markup!=null&&!(id==EditingNode&&draftTitle!=null))
                {
                    rich=RichRows(n,paint,w-left-right-3,auto?int.MaxValue:tags.Length>0?1:2,plans,out bands);
                    rows=rich.Select(row=>string.Concat(row.Select(p=>p.Run.Text))).ToArray();
                }
                else rows=WrapLabel(text,w-left-right-3,paint,boldPaint);
                var label=captions[id]=new TopicLines(rows,left,right,pitch,auto||plans!=null?tags:tags.Take(1).ToArray(),rich,bands);
                if(!auto&&plans==null)continue;
                float h=label.TextHeight+label.Footer+16;
                if(shape==4)h/= .70f;
                h=Math.Max(h,shape==4?76:shape==5?96:summaries.Contains(id)?32:H);
                cards[id]=new MapCard(style,w,Math.Ceiling(h),State.Design.Notes,DetailCount,chips);
            }
        }
        measured=State;measuredMap=Map;
        return cards;
    }
}
