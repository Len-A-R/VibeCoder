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

        Bounds Pack(int id,bool attached)
        {
            var own=Box(id);
            var children=nodes[id].Children.Where(points.ContainsKey).ToArray();
            if(children.Length==0)return own;
            var layout=state.BranchStructure(id,nodes);
            var mode=attached?"tree":state.Arrangement;
            bool list=layout==5||layout==0&&(!attached&&outline||mode is "grid" or "two-sided"||id!=0&&mode=="timeline");
            bool vertical=layout is 3 or 4||layout==0&&(mode=="vertical"||id==0&&mode=="timeline");
            var placed=new List<Bounds>(children.Length+1){own};
            var bounds=own;
            foreach(int child in children)
            {
                var branch=Pack(child,attached);
                var card=Box(child);
                double dx=0,dy=0;
                // Keep the requested direction at the joint. A reversing branch can
                // use an adjacent lane instead of crossing the parent card.
                if(!list)
                {
                    if(vertical)
                        dy=points[child].Y>=points[id].Y?Math.Max(0,own.Bottom+gap-card.Top):Math.Min(0,own.Top-gap-card.Bottom);
                    else
                        dx=points[child].X>=points[id].X?Math.Max(0,own.Right+gap-card.Left):Math.Min(0,own.Left-gap-card.Right);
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

        public void Place(int root,int side=0)
        {
            var area=Pack(root,root!=0);
            if(root!=0)
            {
                // Place detached trees as units. Summaries can only move outward.
                double dx=side<0?-Clearance(new(-area.Right,area.Top,-area.Left,area.Bottom),
                    occupied.Select(b=>new Bounds(-b.Right,b.Top,-b.Left,b.Bottom)).ToList(),true,true)
                    :Clearance(area,occupied,true,side>0);
                ShiftBranch(root,dx,0);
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
