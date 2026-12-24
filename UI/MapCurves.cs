using SkiaSharp;

namespace VibeCoder;

internal sealed partial class AnswerMapScene
{
    internal float ViewWidth=>width;
    void DecorationBounds(ref double left,ref double top,ref double right,ref double bottom)
    {
        foreach(int id in centers.Keys)
        {
            var b=Box(id);left=Math.Min(left,b.Left);right=Math.Max(right,b.Right);top=Math.Min(top,b.Top);bottom=Math.Max(bottom,b.Bottom);
        }
        foreach(var z in VisibleZones)
        {
            var t=ZoneCaption(z);left=Math.Min(left,z.X-6);right=Math.Max(right,Math.Max(z.X+z.Width+6,t.Right));
            top=Math.Min(top,t.Top-6);bottom=Math.Max(bottom,z.Y+z.Height+6);
        }
        {
            using var paint=new SKPaint{Typeface=regular.Value,TextSize=12.5f};
            foreach(var edge in ShownLinks)
            {
                if(PathFor(edge) is not {} curve)continue;
                foreach(var p in curve.Trace??curve.Points)
                {
                    left=Math.Min(left,p.X-10);right=Math.Max(right,p.X+10);
                    top=Math.Min(top,p.Y-10);bottom=Math.Max(bottom,p.Y+10);
                }
                var pill=LinkLabel(curve,edge.Label,edge.Design?.Text,paint);
                left=Math.Min(left,pill.Left);right=Math.Max(right,pill.Right);
                top=Math.Min(top,pill.Top);bottom=Math.Max(bottom,pill.Bottom);
            }
        }
        for(int i=0;i<State.Summaries.Count;i++)
        {
            if(Bracket(i) is not {} s)continue;
            left=Math.Min(left,s.Box.Left-30);right=Math.Max(right,s.Box.Right+30);
            top=Math.Min(top,s.Box.Top-8);bottom=Math.Max(bottom,s.Box.Bottom+8);
        }
        foreach(var group in State.Styles.Where(p=>p.Value.Region!=""&&centers.ContainsKey(p.Key)).GroupBy(p=>p.Value.Region))
        {
            var (rect,label)=RegionBounds(group.Key,group.Select(x=>x.Key).ToArray());
            left=Math.Min(left,rect.Left-6);right=Math.Max(right,rect.Right+6);
            top=Math.Min(top,label.Top-6);bottom=Math.Max(bottom,rect.Bottom+6);
        }
    }
    internal sealed record Curve(SKPoint A,SKPoint B,SKPoint C,SKPoint D,int Mode=0)
    {
        internal SKPoint[]? Trace {get;init;}
        internal SKRect? LabelBox {get;set;}
        internal SKPoint? Leader {get;set;}
        float[]? distances;
        internal SKPoint At(float t)
        {
            if(Trace is {Length:>1} line)
            {
                if(t<=0)return line[0];
                if(t>=1)return line[^1];
                if(distances==null)
                {
                    distances=new float[line.Length];
                    for(int i=1;i<line.Length;i++)distances[i]=distances[i-1]+Distance(line[i-1],line[i]);
                }
                float along=distances[^1]*t;
                int j=Array.BinarySearch(distances,along);
                if(j>=0)return line[j];
                j=Math.Clamp(~j,1,line.Length-1);
                return Interpolate(line[j-1],line[j],(along-distances[j-1])/Math.Max(.001f,distances[j]-distances[j-1]));
            }
            static SKPoint Interpolate(SKPoint a,SKPoint b,float f)=>new(a.X+(b.X-a.X)*f,a.Y+(b.Y-a.Y)*f);
            if(Mode==1)return Interpolate(A,D,t);
            if(Mode>=2)
            {
                bool vertical=Math.Abs(B.Y-A.Y)>Math.Abs(B.X-A.X);
                var p=vertical?new SKPoint(A.X,(B.Y+C.Y)/2):new SKPoint((B.X+C.X)/2,A.Y);
                var q=vertical?new SKPoint(D.X,p.Y):new SKPoint(p.X,D.Y);
                if(Mode==4)
                {
                    float first=Distance(A,p),across=Distance(p,q),last=Distance(q,D);
                    float radius=Math.Min(13,Math.Min(across*.45f,Math.Min(first,last)*.85f));
                    if(radius>1)
                    {
                        var a=Interpolate(p,A,radius/first);var b=Interpolate(p,q,radius/across);
                        var c=Interpolate(q,p,radius/across);var d=Interpolate(q,D,radius/last);
                        static SKPoint Turn(SKPoint a,SKPoint b,SKPoint c,float u)=>
                            Interpolate(Interpolate(a,b,u),Interpolate(b,c,u),u);
                        if(t<.125f)return Interpolate(A,a,t*8);
                        if(t<.25f)return Turn(a,p,b,t*8-1);
                        if(t<.75f)return Interpolate(b,c,2*t-.5f);
                        if(t<.875f)return Turn(c,q,d,t*8-6);
                        return Interpolate(d,D,t*8-7);
                    }
                }
                if(Mode==3)
                {
                    p=vertical?new SKPoint(A.X,D.Y):new SKPoint(D.X,A.Y);
                    return t<.5f?Interpolate(A,p,2*t):Interpolate(p,D,2*t-1);
                }
                return t<.25f?Interpolate(A,p,4*t):t<.75f?Interpolate(p,q,2*t-.5f):Interpolate(q,D,4*t-3);
            }
            float s=1-t,l=s*s*s,m=3*s*s*t,n=3*t*t*s,r=t*t*t;
            return new(l*A.X+m*B.X+n*C.X+r*D.X,l*A.Y+m*B.Y+n*C.Y+r*D.Y);
        }
        internal SKPoint[] Points=>[A,B,C,D];
    }
    static SKPoint Direction(int port)=>port switch{1=>new(0,-1),2=>new(1,0),3=>new(0,1),_=>new(-1,0)};
    static SKPoint Offset(SKPoint origin,SKPoint unit,float length)=>new(origin.X+unit.X*length,origin.Y+unit.Y*length);
    SKPoint Port(int id,int port)
    {
        var b=Box(id);var dir=Direction(port);
        return new(b.MidX+dir.X*b.Width/2,b.MidY+dir.Y*b.Height/2);
    }
    static float Distance(SKPoint p,SKPoint q)=>MathF.Sqrt((p.X-q.X)*(p.X-q.X)+(p.Y-q.Y)*(p.Y-q.Y));
    internal SKPoint Screen(SKPoint p)=>new(tx+Scale*p.X,ty+Scale*p.Y);
    SKPoint World(double x,double y)=>new(((float)x-tx)/Scale,((float)y-ty)/Scale);
    int Nearest(int p,SKPoint mouse)=>Enumerable.Range(1,4).MinBy(i=>Distance(Port(p,i),mouse));
    internal SKPoint PortPosition(int id,int port)=>Screen(Port(id,port));
    int PortHit(int id,double x,double y)
    {
        if(!centers.TryGetValue(id,out var center))return 0;
        var point=World(x,y);
        int port=Nearest(id,point);
        return Distance(Port(id,port),point)*Scale<=8?port:0;
    }
    Curve? BasicPath(MapLink link)
    {
        if(!centers.TryGetValue(link.From,out var from)||!centers.TryGetValue(link.To,out var to))return null;
        var route=link.Route??new();
        int a=route.Start,b=route.End;
        bool side=Math.Abs(from.X-to.X)>(Card(link.From).Width+Card(link.To).Width)/2+4;
        int common=link.JiraRoot!=""&&from.X<centers[VisibleRoot].X?4:2;
        if(!side&&State.Summaries.Any(s=>s.Members.Contains(link.From)||s.Members.Contains(link.To)))
            common=(from.X+to.X)/2>=centers[VisibleRoot].X?4:2;
        if(a==0)a=side?from.X<to.X?2:4:common;
        if(b==0)b=side?from.X<to.X?4:2:common;
        var start=Port(link.From,a);var end=Port(link.To,b);
        float len=Math.Clamp(Distance(start,end)*.42f,42,165);
        if(a==b)len=Math.Max(90,len);
        var first=route.First is {} one?new SKPoint(start.X+(float)one.X,start.Y+(float)one.Y):
            Offset(start,Direction(a),len);
        var second=route.Second is {} two?new SKPoint(end.X+(float)two.X,end.Y+(float)two.Y):
            Offset(end,Direction(b),len);
        return new(start,first,second,end,link.Design?.Stroke.Shape??0);
    }

    internal SKRect LinkLabel(Curve curve,string text,MapText? format=null)
    {
        using var paint=new SKPaint();
        return LinkLabel(curve,text,format,paint);
    }
    SKRect LinkLabel(Curve curve,string text,MapText? format,SKPaint paint)
    {
        format??=LinkDesign.Default.Text;
        string title=format.Transform(text);
        TextPaint(paint,format,title,12.5f,1,SKColors.Black);
        if(curve.LabelBox is {} placed)return placed;
        float w=Math.Max(54,paint.MeasureText(title)+18),h=paint.TextSize*1.35f+8;
        SKRect At(SKPoint middle)=>SKRect.Create(middle.X-w/2,middle.Y-h/2,w,h);
        if(text=="")return At(curve.At(.5f));
        foreach(float t in new[]{.5f,.41f,.59f,.32f,.68f,.24f,.76f,.16f,.84f})
        {
            var p=curve.At(t);
            if(!centers.Any(n=>Math.Abs(n.Value.X-p.X)<(w+Card(n.Key).Width)/2+3&&Math.Abs(n.Value.Y-p.Y)<(h+Card(n.Key).Height)/2+3))return At(p);
        }
        return At(curve.At(.5f));
    }

    static float SegmentDistance(SKPoint p,SKPoint a,SKPoint b)
    {
        float x=b.X-a.X,y=b.Y-a.Y;
        float t=Math.Clamp(((p.X-a.X)*x+(p.Y-a.Y)*y)/Math.Max(.0001f,x*x+y*y),0,1);
        return Distance(p,new(a.X+t*x,a.Y+t*y));
    }
    internal MapLink? EdgeSelection {get;private set;}
    internal MapLink? HotEdge {get;private set;}
    internal event Action<MapLink>? RenameLink;
    MapLink? dragEdge,pressedEdge;
    SKPoint? pointer;
    int startPort,targetPort,toNode=-1,handle=-1;
    bool startedPort;
    internal void ClearEdge()
    {
        ClearRelationHover();
        EdgeSelection=pressedEdge=dragEdge=null;
        handle=-1;startedPort=false;
        pointer=null;startPort=targetPort=0;toNode=-1;
        SelectionVersion++;
    }

    internal MapLink? LinkAt(double x,double y,MapLink? prefer=null)
    {
        if(preview!=null||HideMinorLinks)return null;
        var cursor=World(x,y);
        MapLink? nearest=null;
        float best=6/Scale;
        foreach(var edge in ShownLinks.Reverse())
        {
            if(PathFor(edge) is not {} curve)continue;
            if(!Simplified(edge.From)&&edge.Label!=""&&LinkLabel(curve,edge.Label,edge.Design?.Text).Contains(cursor.X,cursor.Y))return edge;
            // Keep the hovered line through tiny pointer deviations at crossings.
            float bias=edge==prefer?2.5f/Scale:0;
            float tolerance=6/Scale+bias;
            var points=curve.Trace??curve.Points;
            if(cursor.X<points.Min(p=>p.X)-tolerance||cursor.X>points.Max(p=>p.X)+tolerance||
               cursor.Y<points.Min(p=>p.Y)-tolerance||cursor.Y>points.Max(p=>p.Y)+tolerance)continue;
            var previous=curve.A;
            int steps=curve.Trace?.Length-1??48;
            for(int i=1;i<=steps;i++)
            {
                var current=curve.Trace?[i]??curve.At(i/48f);
                float distance=SegmentDistance(cursor,previous,current)-bias;
                if(distance<best){best=distance;nearest=edge;}
                previous=current;
            }
        }
        return nearest;
    }
    int HandleAt(double x,double y)
    {
        if(!Writable||EdgeSelection==null||PathFor(EdgeSelection) is not {} curve)return -1;
        var list=curve.Points;
        foreach(int i in curve.Mode==0?new[]{1,2,0,3}:[0,3])if(Distance(Screen(list[i]),new((float)x,(float)y))<=9)return i;
        return -1;
    }

    internal bool Hover(double x,double y)
    {
        if(pressed!=null||OverComment(x,y))return false;
        int id=Hit(x,y);
        if(Linking)
        {
            PointLink(x,y,id);Redraw?.Invoke();return true;
        }
        var over=HintAt(x,y)?.Link??(id<0?LinkAt(x,y,HighlightedEdge):null);
        TrackRelation(over,new((float)x,(float)y));
        if(over!=null)
        {
            PreviewHover(-1);LeaveChip();
            if(over==HighlightedEdge&&!MovingDots)Redraw?.Invoke();
            return true;
        }
        if(id>=0&&HighlightedEdge!=null){ClearRelationHover();Redraw?.Invoke();}
        bool chip=HoverChip(x,y);PreviewHover(id);
        if(chip)return true;
        return over!=null||HandleAt(x,y)>=0||Interactive(x,y);
    }
    internal void PointerGone()
    {
        if(pressed!=null)return;
        PreviewHover(-1);ClearRelationHover();pointer=null;toNode=-1;LeaveChip();Redraw?.Invoke();
    }
    void PointLink(double x,double y,int id)
    {
        pointer=World(x,y);
        if(id<0)id=centers.Keys.FirstOrDefault(n=>n!=Selected&&PortHit(n,x,y)>0,-1);
        toNode=id==Selected?-1:id;
        targetPort=toNode<0?0:PortHit(toNode,x,y);
    }
    internal void StartLink()
    {
        if(!Writable||Saving||preview!=null)return;
        if(Linking){Linking=false;ClearEdge();Notify();return;}
        if(SelectionCount==2)
        {
            int from=others.First(),to=Selected;ClearSelection();Select(from);
            _=FinishLink(to);return;
        }
        if(!HasTopic)return;
        var source=Selected;ClearSelection(false);Select(source);Linking=true;Error="";
        var src=centers[Selected];pointer=new((float)src.X+W*.5f+64,(float)src.Y-44);
        Notify();
    }
    async Task FinishLink(int target)
    {
        int source=Selected;
        var route=new MapRoute(startPort,targetPort);
        Linking=false;ClearEdge();
        if(source==target){Notify();return;}
        await Edit(new("link",source,target,Route:route));
        if(Error=="")
        {
            EdgeSelection=State.Links.LastOrDefault(e=>e.From==source&&e.To==target);
            SelectionVersion++;Notify();
            if(EdgeSelection is {} link)RenameLink?.Invoke(link);
        }
    }

    bool EdgePress(double x,double y,int id)
    {
        if(preview!=null||Saving)return false;
        if(Linking)
        {
            startedPort=id==Selected||PortHit(Selected,x,y)>0;
            if(startedPort)startPort=Nearest(Selected,World(x,y));
            PointLink(x,y,id);Redraw?.Invoke();return true;
        }
        handle=HandleAt(x,y);
        if(handle>=0)
        {
            pressedEdge=dragEdge=EdgeSelection;fit=false;return true;
        }
        pressedEdge=id<0?LinkAt(x,y):null;
        if(pressedEdge!=null)
        {
            ClearObject();EdgeSelection=pressedEdge;ResetSelection();ResetTarget();SelectionMode=false;
            SelectionVersion++;Notify();return true;
        }
        if(EdgeSelection!=null){ClearEdge();Notify();}
        return false;
    }

    void DragLink(double x,double y)
    {
        if(Linking){PointLink(x,y,Hit(x,y));Redraw?.Invoke();return;}
        if(handle<0||pressedEdge==null||PathFor(pressedEdge) is not {} path)return;
        var route=pressedEdge.Route??new();
        var p=World(x,y);
        route=handle switch
        {
            0=>route with{Start=Nearest(pressedEdge.From,p),First=null},
            1=>route with{First=new(p.X-path.A.X,p.Y-path.A.Y)},
            2=>route with{Second=new(p.X-path.D.X,p.Y-path.D.Y)},
            _=>route with{End=Nearest(pressedEdge.To,p),Second=null}
        };
        dragEdge=pressedEdge with{Route=route};Redraw?.Invoke();
    }
    void EndLink(double x,double y)
    {
        if(Linking)
        {
            PointLink(x,y,Hit(x,y));
            if(toNode>=0)_=FinishLink(toNode);
            else if(startedPort){startedPort=false;Redraw?.Invoke();}
            else {Linking=false;ClearEdge();Notify();}
            return;
        }
        var before=pressedEdge;var after=dragEdge;
        pressedEdge=dragEdge=null;
        int part=handle;handle=-1;
        if(before==null)return;
        if(part>=0&&after!=null&&after!=before)
            _=Edit(new("route",before.From,before.To,Route:after.Route));
        else if(part<0&&Writable)RenameLink?.Invoke(before);
        Redraw?.Invoke();
    }

    bool HideMinorLinks=>!exporting&&Options.SemanticZoom&&Scale*densityFactor<(Relations==RelationView.Selected?.18f:.4f)&&!Linking&&preview==null&&EdgeSelection==null;
    void DrawLinks(SKCanvas canvas,SKColor paper,SKColor ink,SKColor[] palette,bool controls,MapLink? onlyEdge=null)
    {
        if(HideMinorLinks)return;
        using var paint=new SKPaint{IsAntialias=true,StrokeCap=SKStrokeCap.Round,Typeface=regular.Value,TextSize=12};
        float k=exporting?1:Math.Clamp(1/Scale,.75f,2.1f);
        void Circle(SKPoint p,SKColor color,float radius,bool solid=false)
        {
            paint.Style=SKPaintStyle.Fill;paint.Color=solid?color:paper;
            canvas.DrawCircle(p,radius*k,paint);
            paint.Style=SKPaintStyle.Stroke;paint.Color=color;paint.StrokeWidth=1.6f*k;canvas.DrawCircle(p,radius*k,paint);
        }
        void Ports(int id,int fixedPort,SKColor color)
        {
            if(!centers.TryGetValue(id,out var center))return;
            for(int i=1;i<=4;i++)Circle(Port(id,i),color,4,i==fixedPort);
        }
        void Edge(Curve path,SKColor tone,string label,bool strong,bool handles,bool dashed,LinkDesign? appearance=null)
        {
            var design=appearance??LinkDesign.Default;
            var line=design.Stroke;
            if(!controls)
            {
                paint.Style=SKPaintStyle.Stroke;
                float stroke=(line.Width==0?1.7f:line.Width)*k;
                if(path.Trace!=null)
                {
                    paint.Color=paper;paint.StrokeWidth=stroke+3*k;
                    PaintCurve(canvas,path,paint,line with{Dash=0},k);
                }
                if(strong)
                {
                    paint.Color=palette[0].WithAlpha(88);paint.StrokeWidth=stroke+6*k;
                    PaintCurve(canvas,path,paint,line with{Dash=0},k);
                }
                paint.Color=tone;paint.StrokeWidth=stroke;
                PaintCurve(canvas,path,paint,appearance==null&&!dashed?line with{Dash=0}:line,k);
                return;
            }
            if(handles&&path.Mode==0)
            {
                paint.Style=SKPaintStyle.Stroke;paint.Color=tone.WithAlpha(155);paint.StrokeWidth=k;
                canvas.DrawLine(path.A,path.B,paint);canvas.DrawLine(path.C,path.D,paint);
                Circle(path.B,tone,5);Circle(path.C,tone,5);
            }
            Marker(canvas,path.A,path.Trace?[1]??path.At(.025f),line.Start,tone,k);
            Marker(canvas,path.D,path.Trace?[^2]??path.At(.975f),line.End,tone,k);
            if(label.Length==0)return;
            var pill=LinkLabel(path,label,design.Text,paint);
            if(path.Leader is {} leader)
            {
                paint.Style=SKPaintStyle.Stroke;paint.Color=tone;paint.StrokeWidth=k;
                canvas.DrawLine(leader,new SKPoint(pill.MidX,pill.MidY),paint);
            }
            label=design.Text.Transform(label);
            var foreground=Resolve(design.Text.Color,ink);
            paint.Style=SKPaintStyle.Fill;paint.Color=paper;canvas.DrawRoundRect(pill,6,6,paint);
            paint.Style=SKPaintStyle.Stroke;paint.Color=tone.WithAlpha(strong?(byte)225:(byte)110);
            paint.StrokeWidth=1;canvas.DrawRoundRect(pill,6,6,paint);
            paint.Style=SKPaintStyle.Fill;paint.Color=foreground;
            LabelLine(canvas,paint,design.Text,label,pill.Left+6,pill.Right-6,pill.MidY+paint.TextSize*.32f,2);
        }
        foreach(var link in ShownLinks)
        {
            if(onlyEdge!=null&&link!=onlyEdge)continue;
            if(effect is {Tool:"map_add_relation"}&&Phase<1&&link.From==AgentNode&&link.To==effect.Other)continue;
            bool selected=link==EdgeSelection&&!exporting;
            bool picked=!exporting&&pickedLinks.Contains(new(link.From,link.To));
            var shown=selected&&dragEdge!=null?dragEdge:link;
            if(PathFor(shown) is not {} path)continue;
            bool hot=selected||picked||onlyEdge==link;
            var automatic=!exporting&&!Transient&&(link.From==Selected||link.To==Selected)&&HasTopic?
                RelationTone(link,ink.Red>140):State.Design.ThemedLinks?NodeTone(Map.Nodes[link.From],palette,ink.Red>140):palette[2];
            var tone=Resolve(link.Design?.Stroke.Color??"",automatic.WithAlpha((byte)(exporting||hot||link.From==Selected||link.To==Selected?235:175)));
            if(onlyEdge!=null)tone=RelationTone(link,ink.Red>140);
            if(controls&&selected&&Writable)
            {
                Ports(link.From,shown.Route?.Start??0,tone);
                Ports(link.To,shown.Route?.End??0,tone);
            }
            Edge(path,tone,EditingLink==link||!hot&&Simplified(link.From)?"":link.Label,hot,selected&&Writable,!hot,link.Design);
        }
        if(preview!=null&&PathFor(preview) is {} proposal)Edge(proposal,palette[3],preview.Label,true,false,true);
        if(!Linking)return;
        if(controls)Ports(Selected,startPort,palette[0]);
        if(pointer is not {} mouse)return;
        if(toNode>=0&&centers.ContainsKey(toNode))
        {
            if(controls)Ports(toNode,targetPort,palette[0]);
            if(PathFor(new(Selected,toNode,"",Route:new(startPort,targetPort))) is {} ghost)
                Edge(ghost,palette[0],"",true,false,true);
        }
        else
        {
            int side=startPort==0?Nearest(Selected,mouse):startPort;
            var start=Port(Selected,side);
            var first=Offset(start,Direction(side),Math.Clamp(Distance(start,mouse)/2,32,115));
            var last=new SKPoint((mouse.X+first.X)/2,(mouse.Y+first.Y)/2);
            Edge(new(start,first,last,mouse),palette[0],"",true,false,true);
        }
    }

    internal void ResetEdge()
    {
        ClearEdge();Notify();
    }
    void AfterLinkChange(MapEdit edit)
    {
        if(edit.Action=="link"&&Relations==RelationView.Hidden)relationView=RelationView.Selected;
        if(edit.Action is "route" or "relabel" or "link-format")
        {
            EdgeSelection=State.Links.FirstOrDefault(e=>e.From==edit.Node&&e.To==edit.Target);
            SelectionVersion++;
        }
        else if(edit.Action!="link")ClearEdge();
    }
}
