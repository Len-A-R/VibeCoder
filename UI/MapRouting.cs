using SkiaSharp;

namespace VibeCoder;

internal sealed partial class AnswerMapScene
{
    // Geometry belongs to the current projection, never to the saved map.
    Dictionary<int,MapPoint>? routedCenters;
    MapState? routedState;
    int routedSelection=-1;
    bool routedExport;
    readonly Dictionary<MapLink,Curve> routes=new();
    internal Curve? PathFor(MapLink link)
    {
        if(foldOpacity!=null)
            return foldOpacity.ContainsKey(link.From)||foldOpacity.ContainsKey(link.To)?null:BasicPath(link);
        if(link==dragEdge||link==preview||!ShowRelation(link)||pressed>=0&&dragged)return BasicPath(link);
        if(centers!=routedCenters||State!=routedState||SelectionVersion!=routedSelection||exporting!=routedExport)
        {
            routedCenters=centers;routedState=State;routedSelection=SelectionVersion;routedExport=exporting;
            routes.Clear();
            RouteLinks();
        }
        return routes.TryGetValue(link,out var path)?path:BasicPath(link);
    }

    sealed record Endpoint(MapLink Edge,bool Start,int Id,int Port,int Other);
    static bool Pinned(MapLink link)=>link.Route is {} r&&(r.First!=null||r.Second!=null||r.Start!=0||r.End!=0);
    static float Axis(SKPoint p,bool horizontal)=>horizontal?p.X:p.Y;
    static SKRect Pad(SKRect box,float d){box.Inflate(d,d);return box;}
    static SKPoint Between(SKPoint a,SKPoint b,float t)=>new(a.X+(b.X-a.X)*t,a.Y+(b.Y-a.Y)*t);
    static int Side(SKPoint a,SKPoint b)=>Math.Abs(a.X-b.X)>Math.Abs(a.Y-b.Y)?(a.X<b.X?2:4):(a.Y<b.Y?3:1);
    SKSize CaptionSize(MapLink link,SKPaint paint)
    {
        if(link.Label=="")return SKSize.Empty;
        var text=link.Design?.Text??LinkDesign.Default.Text;
        var title=text.Transform(link.Label);
        TextPaint(paint,text,title,12.5f,1,SKColors.Black);
        return new(Math.Max(54,paint.MeasureText(title)+18),paint.TextSize*1.35f+8);
    }

    bool TimelineLane(MapLink link)=>State.Arrangement=="timeline"&&link.JiraRoot==""&&
        Map.Nodes[link.From].Group>=0&&Map.Nodes[link.From].Group==Map.Nodes[link.To].Group&&
        State.BranchStructure(Map.Nodes[link.From].Parent,Map.Nodes)==0&&State.BranchStructure(Map.Nodes[link.To].Parent,Map.Nodes)==0;

    void RouteLinks()
    {
        var endpoints=new List<Endpoint>();
        var paths=new Dictionary<MapLink,Curve>();
        foreach(var link in ShownLinks)
        {
            if(BasicPath(link) is not {} p)continue;
            paths.Add(link,p);
            if(Pinned(link))continue;
            int first=Side(p.A,p.B),last=Side(p.D,p.C);
            if(TimelineLane(link)&&Routing!=RelationRouting.Curves&&link.Design?.Stroke.Shape is null or 4)
                first=last=State.Orientation().Direction switch{MapDirection.Left=>4,MapDirection.Up=>1,MapDirection.Down=>3,_=>2};
            else if(State.Arrangement=="outline"&&link.JiraRoot=="")first=last=State.Orientation(compact).Vertical?2:3;
            else if(first==last&&Box(link.From).Bottom+30<Box(link.To).Top&&(State.Arrangement is "tree" or "vertical")&&State.Orientation(compact).Vertical)
            {first=3;last=1;}
            endpoints.Add(new(link,true,link.From,first,link.To));
            endpoints.Add(new(link,false,link.To,last,link.From));
        }
        if(paths.Count==0)return;
        foreach(var group in endpoints.GroupBy(e=>(e.Id,e.Port)))
        {
            var (id,port)=group.Key;bool horizontal=port is 1 or 3;
            float center=Axis(Port(id,port),horizontal);
            var ordered=group.OrderBy(e=>Axis(Port(e.Other,port),horizontal)>=center)
                .ThenByDescending(e=>Axis(Port(e.Other,port),horizontal)).ThenBy(e=>e.Other).ToArray();
            var box=Box(id);
            float step=Math.Min(17,((horizontal?box.Width:box.Height)-16)/Math.Max(1,ordered.Length-1));
            for(int i=0;i<ordered.Length;i++)
            {
                var e=ordered[i];var old=paths[e.Edge];
                var pt=Port(id,port);
                if(horizontal)pt.X+=step*(i-(ordered.Length-1)/2f);else pt.Y+=step*(i-(ordered.Length-1)/2f);
                float len=Math.Clamp(Distance(old.A,old.D)*.42f,42,165);
                var handlePoint=Offset(pt,Direction(port),len);
                paths[e.Edge]=e.Start?old with{A=pt,B=handlePoint}:old with{C=handlePoint,D=pt};
            }
        }
        var router=new RelationRouter(centers.Keys.ToDictionary(id=>id,id=>Pad(Box(id),5)),paths.Count);
        using var paint=new SKPaint();
        foreach(var (link,initial) in paths.OrderByDescending(p=>Pinned(p.Key)).ThenBy(p=>Distance(p.Value.A,p.Value.D)))
        {
            var path=initial;
            bool rounded=link.Design?.Stroke.Shape==4||link.Design==null&&
                (Routing==RelationRouting.Rounded||Routing==RelationRouting.Auto&&
                    (State.Arrangement=="outline"||TimelineLane(link)||paths.Count>2||router.Obstructed(link,path)));
            var caption=CaptionSize(link,paint);
            if(!Pinned(link)&&rounded)path=router.Route(path,caption);
            if(link.Label!="")router.Caption(path,caption.Width,caption.Height);
            router.Reserve(path);
            routes[link]=path;
        }
    }

    // Prefer short orthogonal paths. Route shorter links first so long links
    // can go around their captions, sharing a lane only for disjoint intervals.
    sealed class RelationRouter(Dictionary<int,SKRect> nodes,int count)
    {
        readonly List<(SKPoint A,SKPoint B)> segments=[];
        readonly List<SKRect> obstacles=[..nodes.Values];
        readonly bool dense=count>160;
        internal bool Obstructed(MapLink link,Curve path)
        {
            for(int i=1;i<20;i++)
            {
                var p=path.At(i/20f);
                if(nodes.Any(pair=>pair.Key!=link.From&&pair.Key!=link.To&&pair.Value.Contains(p.X,p.Y)))return true;
            }
            return false;
        }
        static bool Cuts(SKPoint a,SKPoint b,SKRect rect)
        {
            if(Math.Max(a.X,b.X)<=rect.Left||Math.Min(a.X,b.X)>=rect.Right||
               Math.Max(a.Y,b.Y)<=rect.Top||Math.Min(a.Y,b.Y)>=rect.Bottom)return false;
            if(a.X==b.X||a.Y==b.Y)return true;
            float Cross(float x,float y)=>(b.X-a.X)*(y-a.Y)-(b.Y-a.Y)*(x-a.X);
            float first=Cross(rect.Left,rect.Top),last=Cross(rect.Right,rect.Bottom);
            if((first<0)!=(last<0))return true;
            return (first<0)!=(Cross(rect.Right,rect.Top)<0)||(first<0)!=(Cross(rect.Left,rect.Bottom)<0);
        }
        static bool Intersection(SKPoint a,SKPoint b,SKPoint p,SKPoint q,out float t)
        {
            float dx=b.X-a.X,dy=b.Y-a.Y,ex=q.X-p.X,ey=q.Y-p.Y;
            float cross=dx*ey-dy*ex;
            t=0;
            if(Math.Abs(cross)<.01f)return false;
            t=((p.X-a.X)*ey-(p.Y-a.Y)*ex)/cross;
            float u=((p.X-a.X)*dy-(p.Y-a.Y)*dx)/cross;
            return t>0&&t<1&&u>=0&&u<1;
        }
        float Cost(SKPoint a,SKPoint b)
        {
            float length=Distance(a,b);
            if(length<.1f)return 0;
            float score=length;
            foreach(var box in obstacles)if(Cuts(a,b,box))score+=1000000;
            bool h=a.Y==b.Y;
            foreach(var (p,q) in segments)
            {
                if(Intersection(a,b,p,q,out _))score+=85;
                else if(Math.Abs(Axis(p,!h)-Axis(a,!h))<9&&Math.Abs(Axis(q,!h)-Axis(a,!h))<9&&
                    Math.Max(Axis(p,h),Axis(q,h))>Math.Min(Axis(a,h),Axis(b,h))&&
                    Math.Min(Axis(p,h),Axis(q,h))<Math.Max(Axis(a,h),Axis(b,h)))score+=1900;
            }
            return score;
        }

        internal Curve Route(Curve curve,SKSize caption)
        {
            int from=Side(curve.A,curve.B),to=Side(curve.D,curve.C);
            var a=Offset(curve.A,Direction(from),14);var b=Offset(curve.D,Direction(to),14);
            float best=float.MaxValue;SKPoint[] chosen=[];
            void Try(params SKPoint[] points)
            {
                float cost=(points.Length-2)*18;
                for(int i=1;i<points.Length&&cost<best;i++)cost+=Cost(points[i-1],points[i]);
                if(cost<best){best=cost;chosen=points;}
            }
            void ViaX(float x)=>Try(a,new(x,a.Y),new(x,b.Y),b);
            void ViaY(float y)=>Try(a,new(a.X,y),new(b.X,y),b);
            bool same=from==to;
            if(!same)
            {
                if(a.Y==b.Y||a.X==b.X)Try(a,b);
                ViaX((a.X+b.X)/2);ViaY((a.Y+b.Y)/2);
            }
            int lanes=dense?6:Math.Min(28,count+3);
            float left=Math.Min(a.X,b.X),right=Math.Max(a.X,b.X),top=Math.Min(a.Y,b.Y),bottom=Math.Max(a.Y,b.Y);
            // Try local parallel lanes before considering a detour around all
            // columns. Centre the caption on a lane, clear of the two ports.
            float laneStart=same?Math.Max(18,(from is 2 or 4?caption.Width:caption.Height)/2+4):18;
            if(same)
            {
                for(int i=0;i<Math.Min(lanes,8);i++)
                {
                    float distance=laneStart+i*17;
                    if(from==2)ViaX(right+distance);
                    if(from==4)ViaX(left-distance);
                    if(from==1)ViaY(top-distance);
                    if(from==3)ViaY(bottom+distance);
                }
            }
            foreach(var box in nodes.Values)
            {
                if(box.Bottom>Math.Min(a.Y,b.Y)&&box.Top<Math.Max(a.Y,b.Y))
                {left=Math.Min(left,box.Left);right=Math.Max(right,box.Right);}
                if(box.Right>Math.Min(a.X,b.X)&&box.Left<Math.Max(a.X,b.X))
                {top=Math.Min(top,box.Top);bottom=Math.Max(bottom,box.Bottom);}
            }
            for(int i=0;i<lanes;i++)
            {
                float lane=laneStart+i*17;
                if(!same||from==2)ViaX(right+lane);
                if(!same||from==4)ViaX(left-lane);
                if(!same||from==1)ViaY(top-lane);
                if(!same||from==3)ViaY(bottom+lane);
            }
            if(best>=1000000&&!dense&&ObstaclePath(a,b) is {} bypass)Try(bypass);
            var corners=new List<SKPoint>{curve.A};
            foreach(var p in chosen.Append(curve.D))
            {
                if(Distance(corners[^1],p)<.1f)continue;
                if(corners.Count>1)
                {
                    var q=corners[^2];var r=corners[^1];
                    if(q.X==r.X&&r.X==p.X||q.Y==r.Y&&r.Y==p.Y)corners.RemoveAt(corners.Count-1);
                }
                corners.Add(p);
            }
            if(corners.Count<2)return curve;
            return curve with{Trace=Round(corners)};
        }

        // A sparse grid of obstacle borders is only needed when a simple dogleg is blocked.
        SKPoint[]? ObstaclePath(SKPoint a,SKPoint b)
        {
            var area=Pad(new(Math.Min(a.X,b.X),Math.Min(a.Y,b.Y),Math.Max(a.X,b.X),Math.Max(a.Y,b.Y)),300);
            var near=obstacles.Where(r=>r.IntersectsWith(area)).Take(100).ToArray();
            var xs=near.SelectMany(r=>new[]{r.Left-3,r.Right+3}).Append(a.X).Append(b.X).Distinct().Order().ToArray();
            var ys=near.SelectMany(r=>new[]{r.Top-3,r.Bottom+3}).Append(a.Y).Append(b.Y).Distinct().Order().ToArray();
            int start=Array.IndexOf(ys,a.Y)*xs.Length+Array.IndexOf(xs,a.X);
            int end=Array.IndexOf(ys,b.Y)*xs.Length+Array.IndexOf(xs,b.X);
            SKPoint Point(int id)=>new(xs[id%xs.Length],ys[id/xs.Length]);
            var open=new PriorityQueue<int,float>();open.Enqueue(start,0);
            var scores=new Dictionary<int,float>{{start,0}};
            var prev=new Dictionary<int,int>();
            while(open.TryDequeue(out int id,out _))
            {
                if(id==end)
                {
                    List<SKPoint> answer=[b];
                    while(prev.TryGetValue(id,out int parent)){answer.Add(Point(parent));id=parent;}
                    answer.Reverse();return answer.ToArray();
                }
                var p=Point(id);
                foreach(int next in new[]{id-1,id+1,id-xs.Length,id+xs.Length})
                {
                    if(next<0||next>=xs.Length*ys.Length)continue;
                    var q=Point(next);
                    if(p.X!=q.X&&p.Y!=q.Y||near.Any(r=>Cuts(p,q,r)))continue;
                    float score=scores[id]+Distance(p,q);
                    if(prev.TryGetValue(id,out int last)&&Point(last).X!=q.X&&Point(last).Y!=q.Y)score+=23;
                    if(scores.TryGetValue(next,out var old)&&old<=score)continue;
                    scores[next]=score;prev[next]=id;
                    open.Enqueue(next,score+Math.Abs(b.X-q.X)+Math.Abs(b.Y-q.Y));
                }
            }
            return null;
        }
        SKPoint[] Round(List<SKPoint> corners)
        {
            var trace=new List<SKPoint>{corners[0]};
            void Line(SKPoint end)
            {
                var start=trace[^1];float length=Distance(start,end);
                if(length>24)
                {
                    List<float> crossings=[];
                    foreach(var (p,q) in segments)
                        if(Intersection(start,end,p,q,out float t)&&length*t>9&&length*(1-t)>9)crossings.Add(t*length);
                    float last=-20;
                    foreach(float cut in crossings.Order())
                    {
                        if(cut-last<14)continue;
                        last=cut;
                        for(int i=0;i<=10;i++)
                        {
                            float t=i/10f;
                            var pos=Between(start,end,(cut+12*t-6)/length);
                            if(start.X==end.X)pos.X+=5*MathF.Sin(t*MathF.PI);
                            else pos.Y-=5*MathF.Sin(t*MathF.PI);
                            trace.Add(pos);
                        }
                    }
                }
                trace.Add(end);
            }
            for(int i=1;i<corners.Count-1;i++)
            {
                var p=corners[i-1];var q=corners[i];var r=corners[i+1];
                float radius=Math.Min(11,Math.Min(Distance(p,q),Distance(q,r))*.42f);
                var before=Between(q,p,radius/Distance(q,p));var after=Between(q,r,radius/Distance(q,r));
                Line(before);
                for(int n=1;n<=6;n++)
                {
                    float t=n/6f;
                    trace.Add(Between(Between(before,q,t),Between(q,after,t),t));
                }
            }
            Line(corners[^1]);
            return trace.ToArray();
        }
        internal void Caption(Curve curve,float w,float h)
        {
            float best=float.MaxValue;
            void Test(SKPoint p,float distance,float margin=4)
            {
                var box=SKRect.Create(p.X-w/2,p.Y-h/2,w,h);
                var padded=Pad(box,margin);
                if(obstacles.Any(r=>r.IntersectsWith(padded)))return;
                float cost=distance;
                foreach(var (a,b) in segments)if(Cuts(a,b,padded))cost+=80;
                if(cost<best){best=cost;curve.LabelBox=box;}
            }
            for(int n=0;n<=(dense?6:16)&&best>0;n++)
            {
                float delta=n*.028f;
                Test(curve.At(.5f+delta),n);
                if(n>0)Test(curve.At(.5f-delta),n);
            }
            // Slide the badge along its own path first. On cramped routes allow
            // an off-centre anchor, but keep the line inside the badge at all times.
            if(curve.LabelBox==null)
            {
                int samples=dense?6:16;
                for(int n=0;n<=samples;n++)
                {
                    float t=(float)n/samples;
                    var p=curve.At(.08f+t*.84f);
                    float cost=Math.Abs(t-.5f)*20;
                    foreach(int side in new[]{-1,1})
                    {
                        Test(new(p.X+w*.25f*side,p.Y),cost+3);
                        Test(new(p.X,p.Y+h*.25f*side),cost+3);
                        Test(new(p.X+(w/2-2)*side,p.Y),cost+6,1);
                        Test(new(p.X,p.Y+(h/2-2)*side),cost+6,1);
                    }
                }
            }
            if(curve.LabelBox is {} rect)obstacles.Add(Pad(rect,5));
            else curve.CaptionHidden=true; // still available in the link tooltip and editor
        }
        internal void Reserve(Curve curve)
        {
            var trace=curve.Trace??Enumerable.Range(0,17).Select(i=>curve.At(i/16f)).ToArray();
            for(int i=1;i<trace.Length;i++)
                if(Distance(trace[i-1],trace[i])>(dense?18:4))segments.Add((trace[i-1],trace[i]));
        }
    }
}
