using VibeCoder;

internal static class TimelineSpacingChecks
{
    internal static void Run(Action<bool,string> check)
    {
        var map=AnswerMap.Project("Диалог",[],[]);
        var state=map.Initial();
        state.Arrangement="timeline";
        var sizes=new List<MapCard>{new(null,210,82)};
        int Add(int parent,int width=245,int height=96)
        {
            int id=sizes.Count;
            state.Parents.Add(parent);
            state.Styles[id]=new("Тема "+id);
            sizes.Add(new(null,width,height));
            return id;
        }
        var roots=new List<int>();
        for(int i=0;i<6;i++)
        {
            int stage=Add(0,320,170);
            roots.Add(stage);
            Add(stage);
            if(i%3==0)Add(stage,510,920);
            Add(stage);Add(stage);Add(stage);
            Add(stage,390,540);
        }
        var cards=sizes.ToArray();
        foreach(var direction in Enum.GetValues<MapDirection>())
        foreach(bool compact in new[]{false,true})
        foreach(bool overlap in new[]{false,true})
        {
            state.Design=state.Design with{Direction=direction,Compact=compact,Overlap=overlap};
            var axes=state.Orientation();
            var nodes=map.Edited(state).Nodes;
            var pos=map.Layout(state,false,cards);
            MapPoint Local(int id)=>axes.Local(pos[id].X,pos[id].Y);
            double Half(int id)=>(axes.Swap?cards[id].Width:cards[id].Height)/2;
            double Along(int id)=>(axes.Swap?cards[id].Height:cards[id].Width)/2;
            double max=0,min=double.MaxValue;
            foreach(int root in roots)
            {
                int prev=root;
                foreach(int child in nodes[root].Children)
                {
                    double gap=Math.Sign(Local(root).Y)*(Local(child).Y-Local(prev).Y)-Half(child)-Half(prev);
                    max=Math.Max(max,gap);min=Math.Min(min,gap);prev=child;
                }
            }
            if(direction==MapDirection.Auto&&!compact)Console.WriteLine($"Timeline gaps {min:F1}–{max:F1}");
            check(min>=8&&max<=28,$"timeline row gap {min:F1}–{max:F1}, {direction}, compact={compact}, overlap={overlap}");
            check(roots.Zip(roots.Skip(1)).All(pair=>Local(pair.First).X<Local(pair.Second).X)&&
                roots.All(id=>Math.Abs(Local(id).Y)>Half(id)+12)&&Local(roots[0]).X-Along(roots[0])>Along(0),
                "timeline markers stay in order and clear of cards");
            check(!pos.Keys.Any(i=>pos.Keys.Any(j=>i<j&&Math.Abs(pos[i].X-pos[j].X)<(cards[i].Width+cards[j].Width)/2+5&&
                Math.Abs(pos[i].Y-pos[j].Y)<(cards[i].Height+cards[j].Height)/2+5)),"timeline keeps adjacent stages separate");
            if(overlap)
            {
                int moved=nodes[roots[1]].Children[1];
                var drag=state.Copy();
                drag.Offsets[moved]=new(-48,-35);
                var manual=map.Layout(drag,false,cards);
                check(manual[moved]==new MapPoint(pos[moved].X-48,pos[moved].Y-35)&&
                    pos.All(p=>p.Key==moved||manual[p.Key]==p.Value),"manual offset does not move adjacent rows or columns");
            }
            var branch=nodes[roots[3]].Children;
            var prior=branch.Select(n=>Local(n).Y-Local(roots[3]).Y).ToArray();
            var folded=state.Copy();folded.Folded.Add(roots[1]);
            pos=map.Layout(folded,false,cards);
            check(prior.SequenceEqual(branch.Select(n=>Local(n).Y-Local(roots[3]).Y)),"folding another column leaves row distances unchanged");
        }
    }
}
