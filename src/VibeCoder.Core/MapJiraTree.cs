namespace VibeCoder;

public sealed record JiraBadge(string Key,string Status,int? Percent,bool Estimated,int Closed,int Children)
{
    public string ProgressText=>Percent==null?"без оценки":(Estimated?"≈":"")+Percent+"%";
    public string Caption=>Status+" · "+ProgressText+(Children>0?$" · закрыто {Closed}/{Children}":"");
}

public static class MapJiraTree
{
    static string Clean(string text,int limit)=>string.Join(" ",text.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries)).Short(limit);

    // Keep groups of mutually connected siblings together on alternating sides of a fresh mind map.
    static int[] Sides(int[] children,IEnumerable<MapLink> links)
    {
        var remaining=children.ToHashSet();
        var adjacent=children.ToDictionary(i=>i,_=>new List<int>());
        foreach(var edge in links)
            if(remaining.Contains(edge.From)&&remaining.Contains(edge.To))
            {adjacent[edge.From].Add(edge.To);adjacent[edge.To].Add(edge.From);}
        var groups=new List<List<int>>();
        foreach(var id in children)
        {
            if(!remaining.Remove(id))continue;
            var group=new List<int>{id};
            for(int i=0;i<group.Count;i++)
                foreach(var other in adjacent[group[i]])if(remaining.Remove(other))group.Add(other);
            groups.Add(group);
        }
        List<int> left=[],right=[];
        foreach(var group in groups.OrderByDescending(g=>g.Count))
            (right.Count<=left.Count?right:left).AddRange(group);
        return Enumerable.Range(0,Math.Max(left.Count,right.Count)).SelectMany(i=>
            new[]{i<right.Count?right[i]:-1,i<left.Count?left[i]:-1}).Where(i=>i>=0).ToArray();
    }

    public static MapState Merge(AnswerMap original,MapState current,JiraTree tree,int anchor=0)
    {
        if(tree.Items is not {Length:>0 and <=AnswerMap.Limit})throw new IOException("Проверьте размер дерева Jira.");
        var map=original.Original.Edited(current);
        if((uint)anchor>=map.Nodes.Count||map.Nodes[anchor].Omitted)throw new IOException("Выбранный узел недоступен.");
        var state=current.Copy();
        string key=tree.Items[0].Key;
        var ids=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
        var existing=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
        var descendants=new HashSet<int>();
        void Visit(int node)
        {
            if(!descendants.Add(node))return;
            foreach(var child in map.Nodes[node].Children)Visit(child);
        }
        Visit(anchor);
        foreach(var (node,binding) in current.Bindings())
            if(binding.Kind=="jira"&&descendants.Contains(node))existing.TryAdd(binding.Target,node);
        // A .vmap keeps the badge while project-specific bindings are stripped.
        foreach(int node in descendants)
            if(current.Styles.GetValueOrDefault(node)?.Details?.Issue is {} badge)existing.TryAdd(badge.Key,node);
        bool single=anchor==0&&map.Nodes.Count==1;
        bool useRoot=single&&!current.Bindings().Any(b=>b.Binding.Kind=="jira")&&!existing.ContainsKey(key);
        foreach(var item in tree.Items)
        {
            if(!Jira.IssueKey(item.Key)||ids.ContainsKey(item.Key)||item.Parent==""&&ids.Count!=0||
                item.Parent!=""&&!ids.ContainsKey(item.Parent))throw new IOException("Некорректная иерархия Jira.");
            int parent=item.Parent==""?anchor:ids[item.Parent];
            bool attachRoot=useRoot&&item.Key==key;
            int id=attachRoot?anchor:existing.GetValueOrDefault(item.Key,-1);
            bool added=id<0;
            if(added)
            {
                id=original.Original.Nodes.Count+state.Parents.Count;
                if(id>=AnswerMap.Limit)throw new IOException("Дерево Jira не помещается на карту. Изменения не сохранены.");
                state.Parents.Add(parent);
                state.AgentKeys[id]=Guid.NewGuid().ToString("N");
            }
            if(ids.Values.Contains(id))throw new IOException("Несколько задач дерева привязаны к одной теме. Разделите их перед обновлением.");
            ids[item.Key]=id;
            state.Folded.Remove(parent);state.Folded.Remove(id);
            var style=state.Styles.GetValueOrDefault(id)??new();
            var data=style.Details??new();
            var bindings=(data.Bindings??[]).ToList();
            int found=bindings.FindIndex(b=>b.Kind=="jira"&&b.Target.Equals(item.Key,StringComparison.OrdinalIgnoreCase));
            string summary=Clean(item.Title,195);
            if(found<0)bindings.Add(new(MapBinding.NewId(),"jira",item.Key,summary));
            else bindings[found]=bindings[found] with{Label=summary};
            string name=item.Key+" · "+summary;
            string title=added||attachRoot&&style.Title==""?name:style.Title;
            if(id==0)title=title.Short(97);
            if(data.Issue is {} old&&old.Key==item.Key&&found>=0)
            {
                var oldLabel=style.Details!.Bindings![found].Label;
                if(style.Title==item.Key+" · "+oldLabel)title=id==0?name.Short(97):name;
                if(!added&&item.Parent!=""&&map.Nodes[id].Parent!=parent&&map.Custom(id))
                    state.ParentOverrides[id]=parent;
            }
            var badge=new JiraBadge(item.Key,Clean(item.Status,88),item.Percent,item.Estimated,item.Closed,item.Children);
            state.Styles[id]=style with{Title=title,Color=added?item.Percent switch{100=>2,80=>3,50=>1,_=>6}:style.Color,
                Details=data with{Bindings=[..bindings],Issue=badge}};
        }
        state.Links.RemoveAll(l=>l.JiraRoot==key&&descendants.Contains(l.From)&&descendants.Contains(l.To));
        var taken=state.Links.Select(l=>(Math.Min(l.From,l.To),Math.Max(l.From,l.To))).ToHashSet();
        var generated=new List<MapLink>();
        foreach(var group in tree.Links.GroupBy(e=>string.CompareOrdinal(e.From,e.To)<0?(e.From,e.To):(e.To,e.From)))
        {
            var edge=group.First();
            int a=ids[edge.From],b=ids[edge.To];
            if(!taken.Add((Math.Min(a,b),Math.Max(a,b))))continue;
            string label=string.Join(" · ",group.Select(e=>(e.From==edge.From?"":"← ")+(e.Label switch{
                "blocks"=>"блокирует","clones"=>"клонирует","relates to"=>"связано с","duplicates"=>"дублирует",_=>e.Label})));
            generated.Add(new(a,b,Clean(label,97),JiraRoot:key));
        }
        if(single&&tree.Items.Length>4)
        {
            state.Arrangement="mind";
            state.ChildOrder[0]=Sides(tree.Items.Where(i=>i.Parent==key).Select(i=>ids[i.Key]).ToArray(),generated);
        }
        state.Links.AddRange(generated);
        original.Original.Validate(state);
        return state;
    }
}
