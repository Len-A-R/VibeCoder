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
        foreach(var z in State.Zones)
        {
            var t=ZoneCaption(z);left=Math.Min(left,z.X-6);right=Math.Max(right,Math.Max(z.X+z.Width+6,t.Right));
            top=Math.Min(top,t.Top-6);bottom=Math.Max(bottom,z.Y+z.Height+6);
        }
        if(!State.HideLinks)
        {
            using var paint=new SKPaint{Typeface=regular.Value,TextSize=12.5f};
            foreach(var edge in State.Links)
            {
                if(PathFor(edge) is not {} curve)continue;
                foreach(var p in curve.Points)
                {
                    left=Math.Min(left,p.X-10);right=Math.Max(right,p.X+10);
                    top=Math.Min(top,p.Y-10);bottom=Math.Max(bottom,p.Y+10);
                }
                var m=LabelPoint(curve,edge.Label);float w=paint.MeasureText(edge.Label)*.5f+10;
                left=Math.Min(left,m.X-w);right=Math.Max(right,m.X+w);
                top=Math.Min(top,m.Y-14);bottom=Math.Max(bottom,m.Y+14);
            }
        }
        foreach(var item in State.Summaries)
        {
            var members=item.Members.Where(centers.ContainsKey).Select(Box).ToArray();
            if(members.Length<2)continue;
            double room=50+Math.Min(260,item.Title.Length*8+23);
            if(members.Average(p=>p.MidX)<centers[0].X)left=Math.Min(left,members.Min(p=>p.Left)-room);
            else right=Math.Max(right,members.Max(p=>p.Right)+room);
        }
        if(State.Styles.Values.Any(s=>s.Region!="")){top-=31;bottom+=12;left-=16;right+=16;}
    }
    internal sealed record Curve(SKPoint A,SKPoint B,SKPoint C,SKPoint D)
    {
        internal SKPoint At(float t)
        {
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
    internal Curve? PathFor(MapLink link)
    {
        if(!centers.TryGetValue(link.From,out var from)||!centers.TryGetValue(link.To,out var to))return null;
        var route=link.Route??new();
        int a=route.Start,b=route.End;
        bool side=Math.Abs(from.X-to.X)>(Card(link.From).Width+Card(link.To).Width)/2+4;
        int common=2;
        if(!side&&State.Summaries.Any(s=>s.Members.Contains(link.From)||s.Members.Contains(link.To)))
            common=(from.X+to.X)/2>=centers[0].X?4:2;
        if(a==0)a=side?from.X<to.X?2:4:common;
        if(b==0)b=side?from.X<to.X?4:2:common;
        var start=Port(link.From,a);var end=Port(link.To,b);
        float len=Math.Clamp(Distance(start,end)*.42f,42,165);
        if(a==b)len=Math.Max(90,len);
        var first=route.First is {} one?new SKPoint(start.X+(float)one.X,start.Y+(float)one.Y):
            Offset(start,Direction(a),len);
        var second=route.Second is {} two?new SKPoint(end.X+(float)two.X,end.Y+(float)two.Y):
            Offset(end,Direction(b),len);
        return new(start,first,second,end);
    }

    internal SKPoint LabelPoint(Curve curve,string text)
    {
        if(text=="")return curve.At(.5f);
        float dx=W/2+Math.Min(120,12+text.Length*4);
        foreach(float t in new[]{.5f,.41f,.59f,.32f,.68f,.24f,.76f,.16f,.84f})
        {
            var p=curve.At(t);
            if(!centers.Any(n=>Math.Abs(n.Value.X-p.X)<dx+(Card(n.Key).Width-W)/2&&Math.Abs(n.Value.Y-p.Y)<Card(n.Key).Height/2+16))return p;
        }
        return curve.At(.5f);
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
        EdgeSelection=HotEdge=pressedEdge=dragEdge=null;
        handle=-1;startedPort=false;
        pointer=null;startPort=targetPort=0;toNode=-1;
        SelectionVersion++;
    }

    internal MapLink? LinkAt(double x,double y)
    {
        if(State.HideLinks||preview!=null)return null;
        var cursor=World(x,y);
        float tolerance=6/Scale;
        foreach(var edge in State.Links.AsEnumerable().Reverse())
        {
            if(PathFor(edge) is not {} curve)continue;
            var middle=LabelPoint(curve,edge.Label);
            if(edge.Label!=""&&Math.Abs(cursor.X-middle.X)<Math.Min(120,edge.Label.Length*4+10)&&Math.Abs(cursor.Y-middle.Y)<12)return edge;
            var points=curve.Points;
            if(cursor.X<points.Min(p=>p.X)-tolerance||cursor.X>points.Max(p=>p.X)+tolerance||
               cursor.Y<points.Min(p=>p.Y)-tolerance||cursor.Y>points.Max(p=>p.Y)+tolerance)continue;
            var previous=curve.A;
            for(int i=1;i<=48;i++)
            {
                var current=curve.At(i/48f);
                if(SegmentDistance(cursor,previous,current)<=tolerance)return edge;
                previous=current;
            }
        }
        return null;
    }
    int HandleAt(double x,double y)
    {
        if(!Writable||EdgeSelection==null||PathFor(EdgeSelection) is not {} curve)return -1;
        var list=curve.Points;
        foreach(int i in new[]{1,2,0,3})if(Distance(Screen(list[i]),new((float)x,(float)y))<=9)return i;
        return -1;
    }

    internal bool Hover(double x,double y)
    {
        if(pressed!=null)return false;
        int id=Hit(x,y);
        if(Linking)
        {
            PointLink(x,y,id);Redraw?.Invoke();return true;
        }
        var over=id<0?LinkAt(x,y):null;
        if(HotEdge!=over){HotEdge=over;Redraw?.Invoke();}
        return over!=null||HandleAt(x,y)>=0||Interactive(x,y);
    }
    internal void PointerGone()
    {
        if(pressed!=null)return;
        HotEdge=null;pointer=null;toNode=-1;Redraw?.Invoke();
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
        ClearSelection();ClearEdge();Linking=true;Error="";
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
            EdgeSelection=pressedEdge;ResetSelection();SelectionMode=false;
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

    void DrawLinks(SKCanvas canvas,SKColor paper,SKColor ink,SKColor[] palette,bool controls)
    {
        if(State.HideLinks&&!Linking&&preview==null)return;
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
        void Edge(Curve path,SKColor tone,string label,bool strong,bool handles,bool dashed)
        {
            if(!controls)
            {
                paint.Style=SKPaintStyle.Stroke;paint.Color=tone;
                paint.StrokeWidth=(strong?2.45f:1.55f)*k;
                using var line=new SKPath();
                line.MoveTo(path.A);line.CubicTo(path.B,path.C,path.D);
                using var dash=SKPathEffect.CreateDash([6*k,4*k],0);
                if(dashed)paint.PathEffect=dash;
                canvas.DrawPath(line,paint);paint.PathEffect=null;
                return;
            }
            if(handles)
            {
                paint.Style=SKPaintStyle.Stroke;paint.Color=tone.WithAlpha(155);paint.StrokeWidth=k;
                canvas.DrawLine(path.A,path.B,paint);canvas.DrawLine(path.C,path.D,paint);
                Circle(path.B,tone,5);Circle(path.C,tone,5);
            }
            Circle(path.A,tone,3.8f,true);
            var prior=path.At(.975f);
            float len=Math.Max(.001f,Distance(prior,path.D));
            var dir=new SKPoint((prior.X-path.D.X)/len,(prior.Y-path.D.Y)/len);
            var tail=Offset(path.D,dir,12*k);var normal=new SKPoint(-dir.Y,dir.X);
            using var arrow=new SKPath();
            arrow.MoveTo(path.D);arrow.LineTo(Offset(tail,normal,5*k));arrow.LineTo(Offset(tail,normal,-5*k));arrow.Close();
            paint.Style=SKPaintStyle.Fill;paint.Color=tone;canvas.DrawPath(arrow,paint);
            if(label.Length==0)return;
            var middle=LabelPoint(path,label);paint.TextSize=12.5f;
            float w=paint.MeasureText(label)+14;
            var pill=SKRect.Create(middle.X-w/2,middle.Y-11,w,22);
            paint.Color=paper;canvas.DrawRoundRect(pill,6,6,paint);
            paint.Style=SKPaintStyle.Stroke;paint.Color=tone.WithAlpha(strong?(byte)225:(byte)110);
            paint.StrokeWidth=1;canvas.DrawRoundRect(pill,6,6,paint);
            paint.Style=SKPaintStyle.Fill;paint.Color=strong?tone:ink;
            canvas.DrawText(label,pill.Left+7,middle.Y+4,paint);
        }
        if(!State.HideLinks)
        foreach(var link in State.Links)
        {
            bool selected=link==EdgeSelection&&!exporting;
            var shown=selected&&dragEdge!=null?dragEdge:link;
            if(PathFor(shown) is not {} path)continue;
            bool hot=selected||link==HotEdge&&!exporting;
            var tone=hot?palette[0]:palette[2].WithAlpha((byte)(exporting||link.From==Selected||link.To==Selected?235:175));
            if(controls&&selected&&Writable)
            {
                Ports(link.From,shown.Route?.Start??0,tone);
                Ports(link.To,shown.Route?.End??0,tone);
            }
            Edge(path,tone,EditingLink==link?"":link.Label,hot,selected&&Writable,!hot);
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
        if(edit.Action is "route" or "relabel")
        {
            EdgeSelection=State.Links.FirstOrDefault(e=>e.From==edit.Node&&e.To==edit.Target);
            SelectionVersion++;
        }
        else if(edit.Action!="link")ClearEdge();
    }
}
