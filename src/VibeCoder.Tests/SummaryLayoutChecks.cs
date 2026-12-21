using VibeCoder;

internal static class SummaryLayoutChecks
{
    internal static void Run(Action<bool,string> check)
    {
        var map=AnswerMap.Project("Алгоритм расчёта",[],[]);
        var state=map.Initial();
        int Topic(int parent,string name)
        {
            state=map.Apply(state,new("create",parent,Style:new(name)));
            return state.Parents.Count;
        }
        var roots=Enumerable.Range(1,8).Select(i=>Topic(0,"Этап "+i)).ToArray();
        var rows=roots.Select(r=>Enumerable.Range(1,5).Select(i=>Topic(r,"Проверка "+i)).ToArray()).ToArray();
        state=map.Apply(state,new("summary",Selection:rows[5][1..4],Label:"Проверьте и количество, и срок"));
        state=map.Apply(state,new("summary",Selection:rows[7][..3],Label:"Предварительная заявка"));
        int caption=state.Summaries[0].Topic;
        var errors=new List<string>();
        foreach(string mode in new[]{"timeline","grid","vertical","two-sided","fishbone","mind","table","tree","outline","auto"})
        {
            for(int flags=0;flags<16;flags++)
            {
                var s=state.Copy();s.Arrangement=mode;
                s.Design=s.Design with{Overlap=(flags&1)==0,Compact=(flags&2)!=0};
                if((flags&4)!=0)
                {
                    s=map.Apply(s,new("child",caption));
                    s=map.Apply(s,new("metadata",rows[5][1],Style:new(Details:new(Checklist:"Проверить срок\nУточнить количество"))));
                }
                if((flags&8)!=0)
                {
                    s.Summaries.Reverse();
                    s=map.Apply(s,new("fold",roots[6]));
                    s=map.Apply(s,new("summary",Selection:rows[1][..3],Label:"Уточнить сроки поставки"));
                }
                var nodes=map.Edited(s).Nodes;
                var cards=MapCard.Measure(nodes,s);
                var pos=map.Layout(s,mode=="auto"&&(flags&2)!=0,cards);
                foreach(var summary in s.Summaries)
                {
                    var (box,side,top,bottom)=AnswerMap.SummaryPosition(summary,pos,id=>cards[id],nodes)!.Value;
                    var p=pos[summary.Topic];
                    double x=box.X+box.Width/2,y=(top+bottom)/2;
                    if(Math.Abs(p.X-x)>.01||Math.Abs(p.Y-y)>.01)
                        errors.Add($"{mode} {flags} label {summary.Topic} drifts {p.X-x:0.0} / {p.Y-y:0.0}");
                    var tip=side==1?box.X:box.Right;
                    foreach(var (id,q) in pos)
                    {
                        if(id==summary.Topic)continue;
                        double left=q.X-cards[id].Width/2,right=q.X+cards[id].Width/2;
                        double high=q.Y-cards[id].Height/2,low=q.Y+cards[id].Height/2;
                        if(low>top&&high<bottom&&left<Math.Max(tip,tip-side*26)&&right>Math.Min(tip,tip-side*26))
                            errors.Add($"{mode} {flags} bracket crosses {id}");
                        if(left<p.X+box.Width/2&&right>p.X-box.Width/2&&high<p.Y+box.Height/2&&low>p.Y-box.Height/2)
                            errors.Add($"{mode} {flags} label overlaps {id}");
                    }
                }
                if(mode=="timeline"&&!roots.Select(i=>pos[i].X).SequenceEqual(roots.Select(i=>pos[i].X).Order()))
                    errors.Add($"timeline {flags} changed order");
            }
            Console.WriteLine(mode+" failures: "+errors.Count(t=>t.StartsWith(mode+" ")));
        }
        check(errors.Count==0,errors.Count==0?"adjacent braces and captions in 160 layouts":string.Join(", ",errors.Take(10)));
    }
}
