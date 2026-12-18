namespace VibeCoder;

public sealed partial class MapState
{
    // Source IDs are also used by links, comments, and the original answer.
    // Keep them stable when the display tree has a different order or parent.
    public Dictionary<int,int> ParentOverrides {get;set;}=[];
    public Dictionary<int,int[]> ChildOrder {get;set;}=[];
    public Dictionary<int,int> Origins {get;set;}=[];

    internal void ImportHierarchy(MapState source,Dictionary<int,int> ids)
    {
        foreach(var (id,d) in source.Adjustments)if(ids.TryGetValue(id,out var moved))Adjustments[moved]=d;
        foreach(var (id,parent) in source.ParentOverrides)
            if(ids.TryGetValue(id,out int node)&&node!=0)
                ParentOverrides[node]=ids.GetValueOrDefault(parent,0);
        foreach(var (id,order) in source.ChildOrder)
            if(ids.TryGetValue(id,out int node))ChildOrder[node]=order.Where(ids.ContainsKey).Select(i=>ids[i]).ToArray();
        foreach(var (id,origin) in source.Origins)
            if(ids.TryGetValue(id,out int node)&&ids.TryGetValue(origin,out int mapped))Origins[node]=mapped;
    }
}

public sealed partial class AnswerMap
{
    public static int[] TopLevel(List<MapNode> nodes,IEnumerable<int> selected)
    {
        var set=selected.ToHashSet();
        bool Outermost(int id)
        {
            for(int p=nodes[id].Parent;p>=0;p=nodes[p].Parent)if(set.Contains(p))return false;
            return true;
        }
        var roots=new List<int>();
        void Visit(int id)
        {
            if(set.Contains(id)&&Outermost(id)){roots.Add(id);return;}
            foreach(int child in nodes[id].Children)Visit(child);
        }
        Visit(0);return roots.ToArray();
    }

    static void MoveBranches(MapState state,List<MapNode> nodes,MapEdit edit)
    {
        int parent=edit.Target;
        var ids=edit.Selection??[edit.Node];
        if((uint)parent>=nodes.Count||nodes[parent].Omitted||ids.Length==0||ids.Any(i=>i<=0||i>=nodes.Count||nodes[i].Omitted))
            throw new IOException("Выберите ветви и доступного родителя.");
        var roots=TopLevel(nodes,ids);
        if(roots.Any(id=>state.Summaries.Any(s=>s.Topic==id)))
            throw new IOException("Сводка привязана к скобке. Переносите её дочерние ветви.");
        for(int p=parent;p>=0;p=nodes[p].Parent)
            if(roots.Contains(p))throw new IOException("Ветвь нельзя поместить внутрь самой себя.");
        var order=nodes[parent].Children.Except(roots).ToList();
        int slot=order.Count;
        if(edit.Label is "before" or "after")
        {
            slot=order.IndexOf(edit.Item);
            if(slot<0)throw new IOException("Соседняя ветвь больше недоступна.");
            if(edit.Label=="after")slot++;
        }
        foreach(int old in roots.Select(id=>nodes[id].Parent).Distinct())
            if(old!=parent)state.ChildOrder[old]=nodes[old].Children.Except(roots).ToArray();
        order.InsertRange(slot,roots);
        state.ChildOrder[parent]=order.ToArray();
        foreach(int id in roots)
        {
            state.ParentOverrides[id]=parent;
            state.After.Remove(id);state.Floating.Remove(id);state.Offsets.Remove(id);state.Adjustments.Remove(id);
        }
        for(int p=parent;p>=0;p=nodes[p].Parent)state.Folded.Remove(p);
    }

    void BuildHierarchy(MapState state)
    {
        int count=Nodes.Count;
        foreach(var n in Nodes)n.Children.Clear();
        for(int id=1;id<count;id++)
        {
            int parent=state.ParentOverrides.GetValueOrDefault(id,Nodes[id].Parent);
            if(parent<0||parent>=count||parent==id)throw new IOException("Недопустимый родитель узла.");
            Nodes[id]=Nodes[id] with{Parent=parent};
            var list=Nodes[parent].Children;
            int at=state.After.TryGetValue(id,out int previous)?list.IndexOf(previous):-1;
            if(at<0)list.Add(id);else list.Insert(at+1,id);
        }
        foreach(var (parent,order) in state.ChildOrder)
        {
            if((uint)parent>=count||order==null||order.Length>count)throw new IOException("Недопустимый порядок ветвей.");
            var list=Nodes[parent].Children;
            var rank=order.Select((id,i)=>(id,i)).ToDictionary(x=>x.id,x=>x.i);
            var sorted=list.OrderBy(i=>rank.GetValueOrDefault(i,int.MaxValue)).ToArray();
            list.Clear();list.AddRange(sorted);
        }
        int visited=0;
        void Visit(int id,int depth,int group,bool hidden)
        {
            if(depth>64)throw new IOException("Слишком много уровней вложенности.");
            visited++;
            var node=Nodes[id]=Nodes[id] with{Depth=depth,Group=group,Omitted=hidden};
            int n=0;
            foreach(int child in node.Children)Visit(child,depth+1,id==0?n++:group,hidden||state.Excluded.Contains(child));
            node.Children.RemoveAll(i=>Nodes[i].Omitted);
        }
        Visit(0,0,-1,false);
        if(visited!=count)throw new IOException("Перенос создаёт цикл в дереве.");
        // A summary is placed after its members. Its own descendants cannot be members.
        foreach(var summary in state.Summaries)
            foreach(int member in summary.Members)
                for(int p=member;p>0;p=Nodes[p].Parent)
                    if(p==summary.Topic)throw new IOException("Сводка не может включать свою ветвь.");
    }
}
