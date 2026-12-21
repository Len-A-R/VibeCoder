using System.Text.Json;

namespace VibeCoder;

internal static partial class SelfTest
{
    static void CheckSummaryLayouts()
    {
        var map=AnswerMap.Project("Алгоритм расчёта потребностей",[],[]);
        var state=map.Initial();
        var sample=Environment.GetEnvironmentVariable("VIBECODER_TEST_SUMMARY");
        if(!string.IsNullOrEmpty(sample))
        {
            state=JsonSerializer.Deserialize<MapState>(File.ReadAllText(sample))!;
            map.Validate(state);
        }
        else
        {
            int Add(int parent,string name)
            {
                state=map.Apply(state,new("create",parent,Style:new(name)));
                return state.Parents.Count;
            }
            var roots=Enumerable.Range(1,8).Select(n=>Add(0,"Этап "+n)).ToArray();
            var children=roots.Select(r=>Enumerable.Range(1,5).Select(i=>Add(r,"Задача "+i)).ToArray()).ToArray();
            foreach(int id in children[7])
                state=map.Apply(state,new("bind",id,Binding:new(MapBinding.NewId(),"code","Source/Supply/OrderList.pas",First:600,Last:640)));
            state=map.Apply(state,new("summary",Selection:children[5][1..4],Label:"Проверьте и количество, и срок"));
            state=map.Apply(state,new("summary",Selection:children[7][..3],Label:"Предварительная заявка"));
        }
        var issues=new List<string>();
        foreach(var (mode,title,_) in AnswerMapPane.Structures)
        {
            var s=state.Copy();s.Arrangement=mode;
            var scene=new AnswerMapScene(map,s,false,_=>throw new NotSupportedException());
            scene.Resize(1450,820);scene.Frame();
            var nodes=scene.Map.Nodes;
            for(int i=0;i<s.Summaries.Count;i++)
            {
                var topic=s.Summaries[i].Topic;
                if(scene.Bracket(i) is not {} brace){issues.Add($"{mode} {topic} hidden");continue;}
                var rect=brace.Box;
                double edge=brace.Side>0?rect.Left:rect.Right;
                var members=new HashSet<int>();
                void Include(int id)
                {
                    if(!scene.Visible(id)||!members.Add(id))return;
                    foreach(int child in nodes[id].Children)Include(child);
                }
                foreach(int m in s.Summaries[i].Members)Include(m);
                double outer=members.Max(id=>brace.Side>0?scene.Box(id).Right:-scene.Box(id).Left);
                double gap=edge*brace.Side-outer;
                if(Math.Abs(gap-42)>.1||Math.Abs(rect.MidY-(brace.Top+brace.Bottom)/2)>.1)
                    issues.Add($"{mode} {topic} offset {gap:0.0}");
                foreach(var n in nodes.Where(n=>n.Id!=topic&&scene.Visible(n.Id)))
                {
                    var b=scene.Box(n.Id);
                    if(b.IntersectsWith(rect))issues.Add($"{mode} {topic} label over {n.Id}");
                    if(b.Bottom>brace.Top&&b.Top<brace.Bottom&&b.Left<Math.Max(edge,edge-26*brace.Side)&&b.Right>Math.Min(edge,edge-26*brace.Side))
                        issues.Add($"{mode} {topic} bracket over {n.Id}");
                }
            }
            File.WriteAllBytes(Path.Combine(Out,"summary-"+mode+".png"),AnswerMapScene.Export(map,s,"png"));
            var errors=issues.Where(e=>e.StartsWith(mode+" ")).ToArray();
            Check(errors.Length==0,title+" · сводок "+s.Summaries.Count+" "+string.Join(", ",errors));
        }
        Check(issues.Count==0,issues.Count==0?"brackets and titles clear of adjacent cards":string.Join(", ",issues));
    }
}
