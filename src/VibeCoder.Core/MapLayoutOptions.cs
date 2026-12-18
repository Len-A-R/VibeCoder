namespace VibeCoder;

public sealed partial class AnswerMap
{
    static void ApplyStructures(Dictionary<int,MapPoint> points,MapState state,List<MapNode> nodes,HashSet<int>? scope=null)
    {
        // Structure overrides are local to one subtree. Process the ancestors first.
        foreach(int id in state.Styles.Where(p=>p.Key!=0&&p.Value.Design?.Structure>0&&points.ContainsKey(p.Key)&&(scope==null||scope.Contains(p.Key)))
            .Select(p=>p.Key).OrderBy(n=>nodes[n].Depth))
        {
            int layout=state.Format(id).Structure;
            double unit=MapStructures.RowPitch(state),row=0;
            bool vertical=layout is 3 or 4;
            double Place(int current,int level,int sign)
            {
                double first=0,last=0;
                bool leaf=true;
                foreach(int child in nodes[current].Children)
                    if(points.ContainsKey(child))
                    {
                        last=Place(child,level+1,sign);
                        if(leaf)first=last;
                        leaf=false;
                    }
                double pos=leaf?row++:(first+last)/2;
                var origin=points[id];var d=state.Offsets.GetValueOrDefault(current);
                points[current]=vertical?new(origin.X+pos*(Width+34)+d.X,origin.Y+level*sign*(Height+58)+d.Y)
                    :new(origin.X+level*sign*(Width+54)+d.X,origin.Y+pos*unit+d.Y);
                return pos;
            }
            int[] children=nodes[id].Children.Where(points.ContainsKey).ToArray();
            if(layout==5)
            {
                void List(int current,int level)
                {
                    var p=points[id];var d=state.Offsets.GetValueOrDefault(current);
                    points[current]=new(p.X+level*32+d.X,p.Y+(++row)*unit+d.Y);
                    foreach(int c in nodes[current].Children)if(points.ContainsKey(c))List(c,level+1);
                }
                foreach(int child in children)List(child,1);
                continue;
            }
            int direction=layout is 2 or 4?-1:1;
            foreach(int side in layout==6?new[]{1,-1}:[direction])
            {
                row=0;
                var branch=children.Where((_,i)=>layout!=6||i%2==(side==1?0:1)).ToArray();
                foreach(int c in branch)Place(c,1,side);
                double delta=(row-1)*(vertical?Width+34:unit)/2;
                void Shift(int n)
                {
                    var p=points[n];
                    points[n]=vertical?p with{X=p.X-delta}:p with{Y=p.Y-delta};
                    foreach(int c in nodes[n].Children)if(points.ContainsKey(c))Shift(c);
                }
                foreach(int c in branch)Shift(c);
            }
        }
    }

    static Dictionary<int,MapPoint> PositionTopics(Dictionary<int,MapPoint> points,MapState state,List<MapNode> nodes)
    {
        var settings=state.Design;
        ApplyStructures(points,state,nodes);
        if(settings.Compact)
        {
            var root=points[0];
            foreach(int id in points.Keys.ToArray())
            {
                var p=points[id];var offset=state.Offsets.GetValueOrDefault(id);
                points[id]=new(root.X+(p.X-root.X-offset.X)*.91+offset.X,root.Y+(p.Y-root.Y-offset.Y)*.93+offset.Y);
            }
        }
        MapCard.Space(points,state,nodes);
        if(state.Floating.Count>0||state.Summaries.Count>0)
            PlaceAttachments(points,nodes,state);
        if(!settings.Overlap||state.Styles.Values.Any(s=>s.Design?.Structure>0))
        {
            double uniform=MapCard.UniformWidth(nodes,state);
            var placed=new List<(double Left,double Top,double Right,double Bottom)>();
            foreach(int id in points.Keys.OrderBy(i=>nodes[i].Depth).ThenBy(i=>points[i].Y).ToArray())
            {
                var c=MapCard.For(nodes[id],state,uniform);
                var p=points[id];double left=p.X-c.Width/2,right=p.X+c.Width/2,top=p.Y-c.Height/2;
                foreach(var other in placed.Where(o=>o.Right>left-6&&o.Left<right+6).OrderBy(o=>o.Top))
                    if(other.Bottom>top-6&&other.Top<top+c.Height+6)top=other.Bottom+6;
                points[id]=new(p.X,top+c.Height/2);
                placed.Add((left,top,right,top+c.Height));
            }
        }
        return points;
    }

    static void PlaceAttachments(Dictionary<int,MapPoint> points,List<MapNode> nodes,MapState state)
    {
        double uniform=MapCard.UniformWidth(nodes,state);
        var cards=nodes.Select(n=>MapCard.For(n,state,uniform)).ToArray();
        double[] heights=new double[nodes.Count];
        for(int i=nodes.Count-1;i>=0;i--)
            heights[i]=Math.Max(cards[i].Height+18,state.Folded.Contains(i)?0:nodes[i].Children.Sum(c=>heights[c]));
        var attached=new HashSet<int>();
        void Branch(int id,double x,double y,int sign)
        {
            attached.Add(id);
            var d=state.Offsets.GetValueOrDefault(id);
            points[id]=new(x+d.X,y+d.Y);
            if(state.Folded.Contains(id))return;
            if(state.Summaries.Any(s=>s.Topic==id)){x+=d.X;y+=d.Y;}
            double cursor=y-nodes[id].Children.Sum(c=>heights[c])/2;
            foreach(int child in nodes[id].Children)
            {
                Branch(child,x+sign*((cards[id].Width+cards[child].Width)/2+54),cursor+heights[child]/2,sign);
                cursor+=heights[child];
            }
        }
        foreach(var (id,p) in state.Floating)Branch(id,p.X,p.Y,1);
        ApplyStructures(points,state,nodes,attached);
        // Summaries may themselves include subtopics of an earlier summary.
        var remaining=state.Summaries.ToList();
        while(remaining.Count>0)
        {
            int before=remaining.Count;
            foreach(var summary in remaining.ToArray())
            {
                var layout=SummaryPosition(summary,points,id=>cards[id],nodes);
                if(layout==null)continue;
                remaining.Remove(summary);
                var (box,dir,_,_)=layout.Value;
                double x=box.X+box.Width/2,y=box.Y+box.Height/2;
                // Keep a newly inserted summary outside occupied branches, even with one parent.
                foreach(var (id,p) in points)
                {
                    if(Math.Abs(p.Y-y)>=(heights[summary.Topic]+cards[id].Height)/2)continue;
                    double edge=p.X+dir*((cards[id].Width+box.Width)/2+42);
                    if(dir*(edge-x)>0)x=edge;
                }
                attached.Clear();
                Branch(summary.Topic,x,y,dir);
                ApplyStructures(points,state,nodes,attached);
            }
            if(before==remaining.Count)break;
        }
    }

    public static (CardBox Box,int Side,double Top,double Bottom)? SummaryPosition(MapSummary summary,
        Dictionary<int,MapPoint> points,Func<int,MapCard> card,IReadOnlyList<MapNode> nodes)
    {
        var parents=summary.Members.Where(points.ContainsKey).ToArray();
        if(parents.Length==0)return null;
        int side=parents.Average(id=>points[id].X)<points[0].X?-1:1;
        // The bracket encloses all visible descendants. A collapsed subtree contributes only its root.
        var ids=new HashSet<int>();
        void Visit(int id)
        {
            if(!points.ContainsKey(id)||!ids.Add(id))return;
            foreach(int child in nodes[id].Children)if(child!=summary.Topic)Visit(child);
        }
        foreach(int parent in parents)Visit(parent);
        double edge=side<0?ids.Min(i=>points[i].X-card(i).Width/2):ids.Max(i=>points[i].X+card(i).Width/2);
        double top=ids.Min(i=>points[i].Y-card(i).Height/2),bottom=ids.Max(i=>points[i].Y+card(i).Height/2);
        var topic=card(summary.Topic);
        double w=topic.Width,h=topic.Height;
        return (new(edge+side*42-(side<0?w:0),(top+bottom-h)/2,w,h),side,top,bottom);
    }
}
