using SkiaSharp;

namespace VibeCoder;

internal sealed partial class AnswerMapScene
{
    internal sealed record DestinationHint(int Node,MapLink Link,SKRect Bounds,string Text);
    readonly List<DestinationHint> hints=[];
    internal IReadOnlyList<DestinationHint> DestinationHints=>hints;
    DestinationHint? downHint;
    SKPoint relationCursor,hoverCursor;
    internal SKRect RelationTooltip {get;private set;}
    internal MapLink? HighlightedEdge {get;private set;}
    long candidateSince,leftAt,litAt;
    float dim;
    bool MovingDots=>HighlightedEdge!=null&&pressed==null&&!Transient&&!exporting&&Options.Animate;

    // Hit testing stays immediate for clicking and editing. Only a deliberate hover
    // starts the spotlight, so crossing a bundle of edges cannot flash the canvas.
    void TrackRelation(MapLink? edge,SKPoint position)
    {
        hoverCursor=position;
        if(edge==HighlightedEdge)relationCursor=position;
        if(HotEdge==edge)return;
        long now=Environment.TickCount64;
        if(HighlightedEdge!=null&&HotEdge==HighlightedEdge)leftAt=now;
        HotEdge=edge;
        candidateSince=now;
        RequestFrame?.Invoke();
    }

    void ClearRelationHover()
    {
        HotEdge=HighlightedEdge=null;
        RelationTooltip=default;
        dim=0;
    }

    internal bool AdvanceRelationHover(long now)
    {
        if(HotEdge==null&&HighlightedEdge==null)return false;
        if(pressed!=null||Linking||Transient||exporting||HideMinorLinks)
        {
            ClearRelationHover();return false;
        }
        if(HotEdge!=null&&HotEdge!=HighlightedEdge&&now-candidateSince>=(HighlightedEdge==null?150:85))
        {
            if(HighlightedEdge==null)litAt=now;
            HighlightedEdge=HotEdge;relationCursor=hoverCursor;
        }
        if(HighlightedEdge==null)return true;
        bool animate=Options.Animate;
        dim=animate?Math.Clamp((now-litAt)/90f,0,1):1;
        if(HotEdge!=HighlightedEdge)
        {
            long away=now-leftAt;
            if(away>=(animate?180:90)){HighlightedEdge=null;dim=0;RelationTooltip=default;return HotEdge!=null;}
            if(away>90)dim*=1-(away-90)/90f;
            return true;
        }
        return MovingDots;
    }
    DestinationHint? HintAt(double x,double y)=>hints.FirstOrDefault(b=>b.Bounds.Contains((float)x,(float)y)&&ShowRelation(b.Link));

    static SKColor InTone(bool dark)=>dark?new(131,188,255):new(50,102,188);
    static SKColor OutTone(bool dark)=>dark?new(85,207,172):new(17,124,102);
    SKColor RelationTone(MapLink link,bool dark)=>link.To==Selected?InTone(dark):OutTone(dark);

    void Spotlight(SKCanvas canvas,MapLink edge,SKColor bg,SKColor ink,SKColor paper,SKColor[] palette,Action<int> node)
    {
        if(!ShowRelation(edge)||!Valid(edge.From)||!Valid(edge.To))return;
        // Source-over keeps context visible on both opaque and transparent back buffers.
        canvas.DrawColor(bg.WithAlpha((byte)(68*dim)),SKBlendMode.SrcOver);
        DrawLinks(canvas,paper,ink,palette,false,edge);
        using var paint=new SKPaint{IsAntialias=true,Style=SKPaintStyle.Stroke,StrokeWidth=2.3f/Scale};
        foreach(int id in new[]{edge.From,edge.To})
        {
            if(!Visible(id))continue;
            node(id);
            paint.Color=id==edge.From?InTone(ink.Red>140):OutTone(ink.Red>140);
            canvas.DrawRoundRect(Pad(Box(id),2/Scale),10,10,paint);
        }
        if(MovingDots&&PathFor(edge) is {} path)
        {
            double length=0;
            var prev=path.A;
            for(int i=1;i<=24;i++)
            {
                var point=path.At(i/24f);length+=Distance(prev,point);prev=point;
            }
            int particles=Math.Clamp((int)(length*Scale/110),1,30);
            float phase=(Environment.TickCount64%1300)/1300f;
            paint.Style=SKPaintStyle.Fill;
            for(int i=0;i<particles;i++)
            {
                var point=path.At((i+phase)/particles);
                paint.Color=paper;canvas.DrawCircle(point,4.2f/Scale,paint);
                paint.Color=RelationTone(edge,ink.Red>140);canvas.DrawCircle(point,3f/Scale,paint);
            }
        }
        DrawLinks(canvas,paper,ink,palette,true,edge);
    }

    SKPoint BorderPoint(MapLink edge,bool sourceVisible,SKPoint fallback,SKRect viewport)
    {
        if(PathFor(edge) is not {} path)return fallback;
        var line=path.Trace;
        int steps=line?.Length-1??40;
        SKPoint Point(int i)
        {
            int at=sourceVisible?i:steps-i;
            return Screen(line?[at]??path.At(at/(float)steps));
        }
        var a=Point(0);
        for(int i=1;i<=steps;i++)
        {
            var b=Point(i);
            if(viewport.Contains(a.X,a.Y)&&!viewport.Contains(b.X,b.Y))
            {
                float t=1;
                if(b.X<viewport.Left)t=Math.Min(t,(viewport.Left-a.X)/(b.X-a.X));
                if(b.X>viewport.Right)t=Math.Min(t,(viewport.Right-a.X)/(b.X-a.X));
                if(b.Y<viewport.Top)t=Math.Min(t,(viewport.Top-a.Y)/(b.Y-a.Y));
                if(b.Y>viewport.Bottom)t=Math.Min(t,(viewport.Bottom-a.Y)/(b.Y-a.Y));
                return Between(a,b,t);
            }
            a=b;
        }
        return fallback;
    }

    void PaintHints(SKCanvas canvas,float density,SKColor paper,SKColor ink)
    {
        hints.Clear();RelationTooltip=default;
        if(exporting||Transient||Linking||preview!=null||width<165||height<128||Relations==RelationView.Hidden)return;
        canvas.Save();canvas.Scale(density);
        float left=Reserve>0?Reserve+9:8,right=width-9,top=10,bottom=height-62;
        if(right-left<120)left=8;
        var viewport=new SKRect(0,0,width,height);
        bool OnScreen(int id)
        {
            if(!Visible(id))return false;
            var rect=Box(id);
            var p=Screen(new(rect.Left,rect.Top));
            return viewport.IntersectsWith(SKRect.Create(p.X,p.Y,rect.Width*Scale,rect.Height*Scale));
        }
        bool dark=ink.Red>140;
        using var paint=new SKPaint{IsAntialias=true,Typeface=bold.Value,TextSize=12};
        void Bubble(SKRect b,SKColor border)
        {
            paint.Style=SKPaintStyle.Fill;paint.Color=paper;canvas.DrawRoundRect(b,9,9,paint);
            paint.Style=SKPaintStyle.Stroke;paint.Color=border;paint.StrokeWidth=1.2f;
            canvas.DrawRoundRect(b,9,9,paint);paint.Style=SKPaintStyle.Fill;
        }
        var shown=new HashSet<int>();
        List<(SKPoint Start,SKPoint End,SKColor Color)> leaders=[];
        var occupied=new List<SKRect>();
        SKRect Project(SKRect rect)
        {
            var pt=Screen(new(rect.Left,rect.Top));
            return Pad(SKRect.Create(pt.X,pt.Y,rect.Width*Scale,rect.Height*Scale),4);
        }
        if(!HideMinorLinks&&pressed is null or -5 or -8)
        foreach(var link in ShownLinks.OrderByDescending(l=>l.From==Selected||l.To==Selected))
        {
            bool src=OnScreen(link.From),dst=OnScreen(link.To);
            if(src==dst)continue;
            int id=src?link.To:link.From;
            if(!Valid(id)||!shown.Add(id))continue;
            var near=Position(src?link.From:link.To);
            bool folded=!Visible(id);
            var far=folded?new MapPoint(right+1,near.Y):Position(id);
            if(occupied.Count==0)
            {
                foreach(var n in centers.Keys)
                    if(OnScreen(n))occupied.Add(Project(Box(n)));
                foreach(var route in routes.Values)
                    if(route.LabelBox is {} box)occupied.Add(Project(box));
            }
            var boundary=new SKRect(left,top,right,bottom);
            var anchor=BorderPoint(link,src,new((float)far.X,(float)far.Y),boundary);
            int side=folded?2:anchor.Y<=top+1?1:anchor.Y>=bottom-1?3:anchor.X<left+1?4:2;
            string arrow=folded?"▸":side switch{1=>"↑",2=>"→",3=>"↓",_=>"←"};
            string name=arrow+"  "+TrimLine(paint,Map.Nodes[id].Title.ReplaceLineEndings(" "),Math.Min(218,right-left-44));
            float w=Math.Min(right-left,paint.MeasureText(name)+24),h=29;
            float x=side==4?left:side==2?right-w:Math.Clamp(anchor.X-w/2,left,Math.Max(left,right-w));
            float y=side==1?top:side==3?bottom-h:Math.Clamp(anchor.Y-h/2,top,Math.Max(top,bottom-h));
            bool low=side is 1 or 3;
            SKRect? slot=null;
            for(int row=0;row<3&&slot==null;row++)
            for(int attempt=0;attempt<(low?width:height)/5+2;attempt++)
            {
                int n=(attempt+1)/2*(attempt%2==0?1:-1);
                var b=SKRect.Create(x+(low?n*10:row*(w+6)*(side==2?-1:1)),y+(low?row*(h+6)*(side==3?-1:1):n*10),w,h);
                if(b.Left<left-1||b.Right>right+1||b.Top<top-1||b.Bottom>bottom+1)continue;
                if(occupied.Any(r=>r.IntersectsWith(b)))continue;
                slot=b;break;
            }
            if(slot is not {} chosen)continue;
            var tone=src?OutTone(dark):InTone(dark);
            occupied.Add(Pad(chosen,4));
            hints.Add(new(id,link,chosen,name));
            if(!folded&&!chosen.Contains(anchor.X,anchor.Y))
            {
                leaders.Add((anchor,new SKPoint(Math.Clamp(anchor.X,chosen.Left+6,chosen.Right-6),Math.Clamp(anchor.Y,chosen.Top+5,chosen.Bottom-5)),tone));
            }
        }
        paint.Style=SKPaintStyle.Stroke;paint.StrokeWidth=1.2f;
        foreach(var leader in leaders)
        {
            paint.Color=leader.Color.WithAlpha(165);
            canvas.DrawLine(leader.Start,leader.End,paint);
        }
        foreach(var hint in hints)
        {
            var tone=hint.Node==hint.Link.To?OutTone(dark):InTone(dark);
            Bubble(hint.Bounds,tone);
            paint.Color=tone;canvas.DrawText(hint.Text,hint.Bounds.Left+12,hint.Bounds.MidY+4,paint);
        }
        if(HighlightedEdge is {} hot&&pressed==null&&ShowRelation(hot)&&Valid(hot.From)&&Valid(hot.To))
        {
            paint.TextSize=13;
            var text=DescribeLink(hot).ReplaceLineEndings(" ");
            float w=Math.Min(right-left,Math.Clamp(paint.MeasureText(text)+28,130,470));
            var lines=WrapLabel(text,w-24,paint).Take(Math.Max(1,(int)((height-42)/18))).ToArray();
            float h=lines.Length*18+18;
            float x=Math.Clamp(relationCursor.X+16,left,Math.Max(left,right-w));
            float y=relationCursor.Y+22+h<height-10?relationCursor.Y+22:Math.Max(6,relationCursor.Y-h-16);
            RelationTooltip=SKRect.Create(x,y,w,h);
            Bubble(RelationTooltip,RelationTone(hot,dark));
            paint.Color=ink;
            foreach(string line in lines){y+=18;canvas.DrawText(line,x+12,y+3,paint);}
        }
        canvas.Restore();
    }
}
