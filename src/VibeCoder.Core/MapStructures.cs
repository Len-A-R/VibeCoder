namespace VibeCoder;

// All structures use the same node coordinates for drawing, hit testing and export.
public static class MapStructures
{
    const double W=AnswerMap.Width,H=AnswerMap.Height;
    public const double TableColumn=W+28,FishSlope=.52;
    public static double RowPitch(MapState state)=>H+(state.Styles.Values.Any(s=>s.Region!="")?46:22);
    public static bool Special(string mode)=>mode is "mind" or "two-sided" or "timeline" or "fishbone" or "table" or "grid";
    internal static Dictionary<int,MapPoint> Arrange(List<MapNode> nodes,MapState state)
    {
        var result=new Dictionary<int,MapPoint>();
        var children=nodes.Select(n=>state.Folded.Contains(n.Id)?Array.Empty<int>():n.Children.ToArray()).ToArray();
        // Timeline lanes are positioned from measured card bounds in BranchSpacing.
        // Seed only visible topics here so local structure overrides can be applied.
        if(state.Arrangement=="timeline")
        {
            void Seed(int id)
            {
                result[id]=state.Offsets.GetValueOrDefault(id);
                foreach(int child in children[id])Seed(child);
            }
            Seed(0);
            return result;
        }
        // A moved branch can be older than its parent. Measure children first.
        var bottomUp=nodes.OrderByDescending(n=>n.Depth).Select(n=>n.Id).ToArray();
        int[] leaves=new int[nodes.Count],levels=new int[nodes.Count];
        foreach(int i in bottomUp)
        {
            leaves[i]=Math.Max(1,children[i].Sum(c=>leaves[c]));
            levels[i]=children[i].Length==0?0:1+children[i].Max(c=>levels[c]);
        }
        var roots=children[0];
        var axes=state.Orientation();
        double column=axes.Column;
        double dy=RowPitch(state)-H+axes.Row;
        void Put(int id,double x,double y)
        {
            var d=state.Offsets.GetValueOrDefault(id);
            var p=axes.World(x,y);
            result[id]=new(p.X+d.X,p.Y+d.Y);
        }
        void Across(int id,double x,double start,int side)
        {
            Put(id,x,(start+(leaves[id]-1)*.5)*dy);
            foreach(int child in children[id])
            {
                Across(child,x+side*(column+58),start,side);
                start+=leaves[child];
            }
        }
        // A lane holds one primary topic and its descendants in reading order.
        int Lane(int id,double x,double y,int sign)
        {
            Put(id,x,y);
            int rows=1;
            foreach(int child in children[id])rows+=Lane(child,x+19,y+sign*dy*rows,sign);
            return rows;
        }

        Put(0,0,0);
        if(roots.Length==0)return result;
        switch(state.Arrangement)
        {
            case "mind":
                var left=new List<int>();var right=new List<int>();
                int l=0,r=0;
                foreach(int child in roots)
                {
                    var useRight=state.Design.Balance?r<=l:right.Count<=left.Count;
                    if(useRight){right.Add(child);r+=leaves[child];}
                    else {left.Add(child);l+=leaves[child];}
                }
                void Side(List<int> branch,int count,int sign)
                {
                    double start=-.5*(count-1);
                    foreach(int child in branch)
                    {
                        Across(child,sign*(column+68),start,sign);
                        start+=leaves[child];
                    }
                }
                if(state.Design.Order!=0)left.Reverse();
                int direction=state.Design.Order==2?-1:1;
                Side(right,r,direction);Side(left,l,-direction);
                break;
            case "two-sided":
                // A vertical trunk between paired child subtrees. Each pair reserves
                // the height of its taller subtree; single-child chains stay narrow.
                double[] lhs=new double[nodes.Count],rhs=new double[nodes.Count],heights=new double[nodes.Count];
                foreach(int i in bottomUp)
                {
                    var kids=children[i];
                    double h=dy+22;
                    lhs[i]=rhs[i]=column/2;
                    for(int j=0;j<kids.Length;j+=2)
                    {
                        int a=kids[j],b=j+1<kids.Length?kids[j+1]:a;
                        if(kids.Length==1){lhs[i]=lhs[a];rhs[i]=rhs[a];}
                        else
                        {
                            lhs[i]=Math.Max(lhs[i],lhs[a]+rhs[a]+32);
                            if(a!=b)rhs[i]=Math.Max(rhs[i],lhs[b]+rhs[b]+32);
                        }
                        h+=Math.Max(heights[a],heights[b]);
                    }
                    heights[i]=h;
                }
                void Pair(int id,double x,double y)
                {
                    var kids=children[id];
                    Put(id,x,y);y+=dy+22;
                    for(int j=0;j<kids.Length;j+=2)
                    {
                        int a=kids[j],b=j+1<kids.Length?kids[j+1]:a;
                        Pair(a,kids.Length==1?x:x-rhs[a]-32,y);
                        if(a!=b)Pair(b,x+lhs[b]+32,y);
                        y+=Math.Max(heights[a],heights[b]);
                    }
                }
                Pair(0,0,0);
                break;
            case "table":
                void Cells(int id,int first)
                {
                    Put(id,nodes[id].Depth*(column+28),(first+(leaves[id]-1)*.5)*dy);
                    foreach(int child in children[id]){Cells(child,first);first+=leaves[child];}
                }
                Cells(0,0);
                break;
            case "grid":
                int cols=Math.Min(4,(int)Math.Ceiling(Math.Sqrt(roots.Length)));
                if(roots.Length==3)cols=3;
                double pitch=column+58+19*roots.Max(c=>levels[c]),top=dy+26;
                for(int start=0;start<roots.Length;start+=cols)
                {
                    int rows=0;
                    for(int col=0;col<cols&&start+col<roots.Length;col++)
                        rows=Math.Max(rows,Lane(roots[start+col],(col-(cols-1)*.5)*pitch,top,1));
                    top+=rows*dy+42;
                }
                break;
            case "fishbone":
                double baseX=-column/2-52;
                for(int i=0;i<roots.Length;i+=2)
                {
                    double next=baseX;
                    for(int k=0;k<2&&i+k<roots.Length;k++)
                    {
                        int topic=roots[i+k],sign=k==0?-1:1;
                        double reach=dy*(children[topic].Length==0?1:leaves[topic]+1);
                        Put(topic,baseX-reach*FishSlope,sign*reach);
                        int first=1;
                        foreach(int child in children[topic])
                        {
                            double center=(first+(leaves[child]-1)*.5)*dy;
                            double x=baseX-center*FishSlope-column/2-34;
                            Across(child,x,sign>0?first:-(first+leaves[child]-1),-1);
                            first+=leaves[child];
                        }
                        next=Math.Min(next,baseX-reach*FishSlope-column-60-Math.Max(0,levels[topic]-1)*(column+58));
                    }
                    baseX=next;
                }
                break;
        }
        return result;
    }
}
