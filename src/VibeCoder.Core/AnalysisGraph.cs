namespace VibeCoder;

// A view over the same journal. Hidden evidence is still reachable via Reasons.
public sealed class AnalysisGraph
{
    public readonly AnswerMap Map;
    public readonly MapState State=new();
    public readonly Dictionary<string,Finding> All;
    public readonly List<Finding> Nodes=[];
    public readonly Dictionary<string,int> Index=[];
    public readonly Dictionary<string,Finding[]> Groups=[];
    public AnalysisGraph(AnalysisFrame frame,int step,AnalysisMode mode)
    {
        All=frame.At(step);
        var tasks=All.Values.Where(n=>n.Kind=="task").ToArray();
        var root=tasks.Length==1?tasks[0]:new Finding("root","","task","Анализ диалога",default);
        Map=AnswerMap.Project(root.Title,[],[]);
        int Add(Finding n,int parent)
        {
            int id=Nodes.Count;
            Nodes.Add(n);Index[n.Id]=id;
            if(id!=0)State.Parents.Add(parent);
            var color=n.Kind switch{"conflict"=>3,"fact"=>1,"hypothesis"=>4,"conclusion" or "reply"=>2,_=>0};
            int icon=n.Status is "Ошибка" or "Опровергнуто"?2:n.Kind switch{
                "fact" or "check"=>1,"conflict"=>2,"question" or "hypothesis" or "open"=>3,"conclusion"=>4,_=>5};
            State.Styles[id]=new MapStyle(n.Title,n.Note,color,icon,Details:new(Tag:n.Caption[2..]));
            return id;
        }
        Add(root,0);
        var groups=All.Values.Where(n=>n.Kind=="action").GroupBy(n=>(n.Run,n.Parent,n.Title)).ToDictionary(g=>g.Key,g=>g.ToArray());
        foreach(var n in All.Values)
        {
            if(n.Id==root.Id||!n.Visible(mode))continue;
            string key=n.Parent;
            while(key!=""&&!Index.ContainsKey(key)&&All.TryGetValue(key,out var ancestor))key=ancestor.Parent;
            int parent=Index.GetValueOrDefault(key,Index.GetValueOrDefault(n.Run));
            if(n.Kind=="action"&&groups[(n.Run,n.Parent,n.Title)] is {Length:>1} items)
            {
                if(n!=items[0]){Index[n.Id]=Index[items[0].Id];continue;}
                Add(n with{Title=n.Title+" × "+items.Length,Status=items[^1].Status},parent);
                Groups[n.Id]=items;
            }
            else Add(n,parent);
        }
        foreach(var n in Nodes)
            foreach(var e in n.Links??[])
                if(Index.TryGetValue(e.Target,out var other)&&Index[n.Id]!=other)
                    State.Links.Add(new(Index[n.Id],other,e.Label,true));
    }
}
