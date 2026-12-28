namespace VibeCoder;

public sealed partial class AnswerMap
{
    // Local layouts can turn a branch back towards its own ancestors. Pack the visible
    // subtrees from the leaves up, translating descendants together without editing offsets.
    sealed class BranchSpacing(Dictionary<int,MapPoint> points,List<MapNode> nodes,MapState state,MapCard[] cards,bool outline)
    {
        readonly record struct Bounds(double Left,double Top,double Right,double Bottom)
        {
            internal Bounds Shift(double dx,double dy)=>new(Left+dx,Top+dy,Right+dx,Bottom+dy);
            internal Bounds Include(Bounds b)=>new(Math.Min(Left,b.Left),Math.Min(Top,b.Top),
                Math.Max(Right,b.Right),Math.Max(Bottom,b.Bottom));
            internal Bounds Transpose()=>new(Top,Left,Bottom,Right);
        }

        readonly double gap=state.Design.Compact?10:18;
        readonly List<Bounds> occupied=[];
        Bounds Box(int id)
        {
            var p=points[id];var c=cards[id];
            double w=c.Width/2,h=c.Height/2;
            double border=Math.Max(2,state.Format(id).BorderWidth*.5);
            double header=0;
            if(state.Styles.GetValueOrDefault(id)?.Region is {Length:>0} region)
            {
                border+=8;
                var text=state.Regions.GetValueOrDefault(region)?.Text;
                header=(text is {Size:>0}?text.Size:12)*1.6+4;
            }
            return new(p.X-w-border,p.Y-h-border-header,p.X+w+border,p.Y+h+border);
        }

        void ShiftBranch(int id,double x,double y)
        {
            if(x==0&&y==0)return;
            var p=points[id];
            points[id]=new(p.X+x,p.Y+y);
            foreach(int child in nodes[id].Children)
                if(points.ContainsKey(child))ShiftBranch(child,x,y);
        }

        // Forbidden translations along one axis. Their union lets a branch use the
        // nearest free interval, even if several other branches share this column.
        double Clearance(Bounds box,List<Bounds> obstacles,bool horizontal,bool positiveOnly=false)
        {
            if(horizontal)box=box.Transpose();
            List<(double Start,double End)>? ranges=null;
            bool blocked=false;
            foreach(var item in obstacles)
            {
                var other=horizontal?item.Transpose():item;
                if(other.Right+gap<=box.Left||box.Right+gap<=other.Left)continue;
                double start=other.Top-gap-box.Bottom,end=other.Bottom+gap-box.Top;
                if(start<0&&end>0)blocked=true;
                (ranges??=[]).Add((start,end));
            }
            if(!blocked)return 0;
            ranges!.Sort();
            double a=double.PositiveInfinity,b=double.NegativeInfinity;
            foreach(var (start,end) in ranges)
            {
                if(start>=b)
                {
                    if(b>0)break;
                    a=start;
                }
                b=Math.Max(b,end);
            }
            return positiveOnly||b<=-a?b:a;
        }

        // The initial outline walks every descendant in order. A local structure
        // can subsequently move all those rows onto another axis. Repack the list
        // from the final subtree bounds, including wide cards and group headers.
        Bounds PackList(int id,Bounds own,int[] children,Dictionary<int,Bounds> subtrees,bool horizontal,bool reverse,bool local)
        {
            double Start(Bounds b)=>horizontal?(reverse?-b.Right:b.Left):(reverse?-b.Bottom:b.Top);
            double End(Bounds b)=>horizontal?(reverse?-b.Left:b.Right):(reverse?-b.Top:b.Bottom);
            double sign=reverse?-1:1;
            var bounds=own;
            double cursor=End(own);
            double indent=(local?32:30)*(state.Design.Compact?(horizontal?.93:.91):1);
            foreach(int child in children)
            {
                var branch=subtrees[child];
                var offset=state.Offsets.GetValueOrDefault(child);
                double extra=sign*(horizontal?offset.X:offset.Y);
                double along=sign*(cursor+gap+Math.Max(0,extra)-Start(branch));
                double dx=horizontal?along:points[id].X-cards[id].Width/2+indent+offset.X+cards[child].Width/2-points[child].X;
                double dy=horizontal?points[id].Y-cards[id].Height/2+indent+offset.Y+cards[child].Height/2-points[child].Y:along;
                ShiftBranch(child,dx,dy);
                var moved=branch.Shift(dx,dy);
                bounds=bounds.Include(moved);
                cursor=End(moved);
            }
            return bounds;
        }

        Bounds Pack(int id,bool attached)
        {
            var own=Box(id);
            var children=nodes[id].Children.Where(points.ContainsKey).ToArray();
            if(children.Length==0)return own;
            var layout=state.BranchStructure(id,nodes);
            var mode=attached?"tree":state.Arrangement;
            bool list=layout==5||layout==0&&(!attached&&outline||mode is "grid" or "two-sided"||id!=0&&mode=="timeline");
            var axes=state.Orientation(outline);
            bool vertical=layout is 3 or 4||layout==0&&!attached&&
                (list?axes.Swap:mode=="timeline"?!axes.Vertical:axes.Vertical);
            var placed=new List<Bounds>(children.Length+1){own};
            var bounds=own;
            bool lanes=!list&&(layout>0||mode is not ("timeline" or "fishbone"));
            var subtrees=children.ToDictionary(child=>child,child=>Pack(child,attached));
            if(layout==5||layout==0&&!attached&&outline)
                return PackList(id,own,children,subtrees,layout==0&&axes.Swap,layout==0&&axes.Reverse,layout==5);
            bool Positive(int child)=>vertical?points[child].Y>=points[id].Y:points[child].X>=points[id].X;
            double Along(int child)=>vertical?points[child].X:points[child].Y;
            // Each side keeps its original order. Make room for a change of axis
            // before shifting the whole row back towards the parent.
            var shifts=new Dictionary<int,double>();
            if(lanes)
            {
                foreach(var side in children.GroupBy(Positive))
                {
                    var ordered=side.OrderBy(Along).ToArray();
                    double end=double.NegativeInfinity;
                    foreach(int child in ordered)
                    {
                        var b=vertical?subtrees[child].Transpose():subtrees[child];
                        shifts[child]=Math.Max(0,end+gap-b.Top);
                        end=b.Bottom+shifts[child];
                    }
                    double center=shifts[ordered[^1]]/2;
                    foreach(int child in ordered)shifts[child]-=center;
                }
            }
            foreach(int child in children)
            {
                var branch=subtrees[child];
                var card=Box(child);
                double dx=0,dy=0;
                if(!list)
                {
                    var parent=vertical?own.Transpose():own;
                    var direct=vertical?card.Transpose():card;
                    var extent=vertical?branch.Transpose():branch;
                    // If the branch reverses through the parent, leave the subtree
                    // on its requested side and find a free perpendicular lane.
                    bool forward=Positive(child);
                    bool reverses=forward?extent.Left<parent.Left:extent.Right>parent.Right;
                    var edge=lanes&&!reverses?extent:direct;
                    double space=lanes?gap+18:gap;
                    double outward=forward?Math.Max(0,parent.Right+space-edge.Left):Math.Min(0,parent.Left-space-edge.Right);
                    double across=shifts.GetValueOrDefault(child);
                    (dx,dy)=vertical?(across,outward):(outward,across);
                }
                var moved=branch.Shift(dx,dy);
                if(vertical)dx+=Clearance(moved,placed,true);
                else dy+=Clearance(moved,placed,false,list);
                ShiftBranch(child,dx,dy);
                moved=branch.Shift(dx,dy);
                placed.Add(moved);bounds=bounds.Include(moved);
            }
            return bounds;
        }

        // A summary belongs beside its members. Only open a gap if the brace, the
        // caption or a visible child actually meets a neighbouring column.
        public void PlaceSummary(MapSummary summary,HashSet<int> branch,int side,double tip,double top,double bottom)
        {
            Bounds Outward(Bounds b)=>side>0?b:new(-b.Right,b.Top,-b.Left,b.Bottom);
            var area=Outward(Pack(summary.Topic,true));
            double end=side*tip;
            var brace=new Bounds(end-26,top,end,bottom);
            // Leave the selected branches, ancestors and detached islands in place.
            var fixedIds=new HashSet<int>();
            void Hold(int id)
            {
                if(!points.ContainsKey(id)||!fixedIds.Add(id))return;
                foreach(int child in nodes[id].Children)Hold(child);
            }
            foreach(int id in state.Floating.Keys)Hold(id);
            foreach(int member in summary.Members)Hold(member);
            foreach(int member in summary.Members)
                for(int p=nodes[member].Parent;p>=0;p=nodes[p].Parent)
                    if(!fixedIds.Add(p))break;

            var moving=points.Where(pair=>!branch.Contains(pair.Key)&&!fixedIds.Contains(pair.Key)&&
                pair.Value.X*side>end-SummaryGap).Select(pair=>pair.Key).ToHashSet();
            // The column boundary may pass between a previous brace and its text.
            // Keep each such caption and its children with the referenced topics.
            foreach(var prior in state.Summaries)
            {
                if(prior.Topic==summary.Topic||!points.ContainsKey(prior.Topic))continue;
                bool move=prior.Members.Where(points.ContainsKey).All(moving.Contains);
                void Assign(int id)
                {
                    if(!points.ContainsKey(id))return;
                    if(move)moving.Add(id);else moving.Remove(id);
                    foreach(int child in nodes[id].Children)Assign(child);
                }
                Assign(prior.Topic);
            }
            // Multiple summaries of the same rows can require separate caption slots.
            var obstacles=new List<Bounds>();
            foreach(int id in points.Keys)
                if(!branch.Contains(id)&&!moving.Contains(id))obstacles.Add(Outward(Box(id)));
            double extra=Clearance(area,obstacles,true,true);
            if(extra>0)
            {
                ShiftBranch(summary.Topic,side*extra,0);
                area=area.Shift(extra,0);
            }
            double shift=0;
            foreach(int id in moving)
            {
                var box=Outward(Box(id));
                // The gap also covers the short connector from the brace to the label.
                if(box.Top<area.Bottom+gap&&box.Bottom>area.Top-gap&&box.Right>brace.Left)
                    shift=Math.Max(shift,area.Right+gap-box.Left);
                if(box.Top<brace.Bottom+gap&&box.Bottom>brace.Top-gap&&box.Right>brace.Left)
                    shift=Math.Max(shift,brace.Right+gap-box.Left);
            }
            if(shift<=0)return;
            foreach(int id in moving)
            {
                var point=points[id];
                points[id]=point with{X=point.X+side*shift};
            }
        }

        // Each side of the time axis has its own occupied extent. In particular,
        // rows in different stages do not share the tallest card at a given depth.
        void PlaceTimeline(Func<MapLink,double>? labelSpan)
        {
            var axes=state.Orientation();
            Bounds Local(Bounds b)
            {
                var a=axes.Local(b.Left,b.Top);
                var z=axes.Local(b.Right,b.Bottom);
                return new(Math.Min(a.X,z.X),Math.Min(a.Y,z.Y),Math.Max(a.X,z.X),Math.Max(a.Y,z.Y));
            }
            bool free=state.Design.Overlap;
            var home=free?state.Offsets.GetValueOrDefault(0):default;
            double baseline=axes.Local(points[0].X-home.X,points[0].Y-home.Y).Y;
            double first=Local(Box(0).Shift(-home.X,-home.Y)).Right+gap+20;
            // Only neighbouring stages on the same side share a caption gutter.
            // Use every visible internal link so hovering and selecting cannot reflow the map.
            var margins=new Dictionary<int,double>();
            if(labelSpan!=null)
                foreach(var group in state.Links.Where(l=>l.Label!=""&&points.ContainsKey(l.From)&&points.ContainsKey(l.To)&&
                    nodes[l.From].Group>=0&&nodes[l.From].Group==nodes[l.To].Group).GroupBy(l=>nodes[l.From].Group))
                {
                    double span=group.Max(labelSpan);
                    if(span>0)margins[group.Key]=Math.Min(260,span+30+Math.Min(4,group.Count()-1)*17);
                }
            double[] ends=[first,first];
            double previous=double.NegativeInfinity;
            int side=0;
            foreach(int stage in nodes[0].Children.Where(points.ContainsKey))
            {
                int sign=side==0?-1:1;
                double cursor=baseline+sign*(gap+16);
                double left=0,right=0;
                void Stack(int id,double indent)
                {
                    bool custom=state.Format(id).Structure!=0;
                    var bounds=Local(custom?Pack(id,false):Box(id));
                    var delta=state.Offsets.GetValueOrDefault(id);
                    var offset=free?default:axes.Local(delta.X,delta.Y);
                    double x=indent+offset.X;
                    double y=cursor+sign*Math.Max(0,sign*offset.Y);
                    var shift=axes.World(x-bounds.Left,y-(sign<0?bounds.Bottom:bounds.Top));
                    cursor=y+sign*(bounds.Bottom-bounds.Top+gap);
                    left=Math.Min(left,x);
                    right=Math.Max(right,x+bounds.Right-bounds.Left);
                    if(custom)
                    {
                        ShiftBranch(id,shift.X,shift.Y);
                        return;
                    }
                    var point=points[id];
                    points[id]=new(point.X+shift.X,point.Y+shift.Y);
                    foreach(int child in nodes[id].Children)
                        if(points.ContainsKey(child))Stack(child,indent+(state.Design.Compact?22:30));
                }
                Stack(stage,0);
                double anchor=axes.Local(points[stage].X,points[stage].Y).X;
                double start=Math.Max(ends[side]-left,previous+axes.Column/2+gap-anchor);
                var move=axes.World(start,0);
                ShiftBranch(stage,move.X,move.Y);
                ends[side]=start+right+Math.Max(gap+20,margins.GetValueOrDefault(nodes[stage].Group));
                previous=start+anchor;
                side=1-side;
            }
            // In free placement a drag changes only the moved card. Local
            // structures already applied their own descendants' offsets in Pack.
            if(free)
                foreach(var (id,delta) in state.Offsets)
                    if(id!=0&&points.TryGetValue(id,out var p)&&state.BranchStructure(nodes[id].Parent,nodes)==0)
                        points[id]=new(p.X+delta.X,p.Y+delta.Y);
        }

        public void Place(int root,Func<MapLink,double>? labelSpan=null)
        {
            if(root==0&&state.Arrangement=="timeline")PlaceTimeline(labelSpan);
            else
            {
                var area=Pack(root,root!=0);
                if(root!=0)ShiftBranch(root,Clearance(area,occupied,true),0);
            }
            void Reserve(int id)
            {
                occupied.Add(Box(id));
                foreach(int child in nodes[id].Children)if(points.ContainsKey(child))Reserve(child);
            }
            Reserve(root);
        }
    }
}
