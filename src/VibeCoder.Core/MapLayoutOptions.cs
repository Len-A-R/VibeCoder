namespace VibeCoder;

public sealed partial class AnswerMap
{
    static Dictionary<int,MapPoint> PositionTopics(Dictionary<int,MapPoint> points,MapState state,List<MapNode> nodes)
    {
        var settings=state.Design;
        // Structure overrides are local to one subtree. Process the ancestors first.
        foreach(int id in state.Styles.Where(p=>p.Key!=0&&p.Value.Design?.Structure>0&&points.ContainsKey(p.Key))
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
        foreach(var (id,location) in state.Floating)
        {
            if(!points.TryGetValue(id,out var p))continue;
            var offset=state.Offsets.GetValueOrDefault(id);
            double dx=location.X+offset.X-p.X,dy=location.Y+offset.Y-p.Y;
            void Move(int n)
            {
                points[n]=new(points[n].X+dx,points[n].Y+dy);
                foreach(int child in nodes[n].Children)if(points.ContainsKey(child))Move(child);
            }
            Move(id);
        }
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
}
