namespace VibeCoder;

public sealed record BranchTopic(int Parent,MapStyle Style,bool Folded,int Origin=-1);
public sealed record MapFragment(string SourceKey,BranchTopic[] Topics,MapLink[] Links,MapSummary[] Summaries,Dictionary<string,TopicDesign> Regions)
{
    public MapFragment Unbound()=>this with{Topics=Topics?.Select(t=>t?.Style?.Details is {} d&&(d.Bindings!=null||d.Anchor!="")?
        t with{Style=t.Style with{Details=d with{Bindings=null,Anchor=""}}}:t!).ToArray()!};
}

public sealed partial class AnswerMap
{
    // Fragments use local indices in parent-first order. No chat transcript is included.
    public MapFragment CopyBranches(MapState state,int[] selected)
    {
        var nodes=Edited(state).Nodes;
        if(selected.Length==0||selected.Any(i=>(uint)i>=nodes.Count||nodes[i].Omitted))throw new IOException("Выберите ветвь.");
        var ids=new Dictionary<int,int>();
        var topics=new List<BranchTopic>();
        void Visit(int id,int parent)
        {
            if(!ids.TryAdd(id,topics.Count))return;
            int local=topics.Count;
            var node=nodes[id];
            var style=state.Styles.GetValueOrDefault(id)??new();
            if(node.EditTitle.Length>8000)throw new IOException("Название узла слишком длинное для вставки.");
            int origin=node.SourceIndex<0?-1:state.Origins.GetValueOrDefault(id,id);
            topics.Add(new(parent,style with{Title=node.EditTitle},state.Folded.Contains(id),origin));
            foreach(int child in node.Children)Visit(child,local);
        }
        foreach(int id in TopLevel(nodes,selected))Visit(id,-1);
        var summaries=new List<MapSummary>();
        foreach(var summary in state.Summaries.OrderBy(s=>s.Topic))
        {
            if(!summary.Members.All(ids.ContainsKey))continue;
            Visit(summary.Topic,-1);
            int topic=ids[summary.Topic];
            var members=summary.Members.Select(i=>ids[i]).ToArray();
            if(members.All(m=>m<topic))summaries.Add(new(members,summary.Title,topic));
        }
        for(int i=0;i<topics.Count;i++)
        {
            var t=topics[i];
            if(t.Style.Details is {Reference:{Kind:"node"} link} data)
            {
                var mapped=ids.TryGetValue(link.Node,out int other)?link with{Node=other}:null;
                topics[i]=t with{Style=t.Style with{Details=data with{Reference=mapped}}};
            }
        }
        var groups=topics.Select(t=>t.Style.Region).ToHashSet();
        return new(Original.Key,topics.ToArray(),state.Links.Where(l=>ids.ContainsKey(l.From)&&ids.ContainsKey(l.To))
            .Select(l=>l with{From=ids[l.From],To=ids[l.To]}).ToArray(),summaries.ToArray(),
            state.Regions.Where(p=>groups.Contains(p.Key)).ToDictionary());
    }

    void PasteBranches(MapState state,List<MapNode> nodes,MapEdit edit)
    {
        if(edit.Fragment is not {Topics:{Length:>0} topics,Links:{} links,Summaries:{} summaries,Regions:{} regions} piece||
            nodes.Count+topics.Length>Limit||links.Length>Limit||summaries.Length>256||regions.Count>Limit)
            throw new IOException("Ветви не помещаются на карту или повреждены.");
        int start=nodes.Count;
        int Resolve(int i)=>(uint)i<topics.Length?start+i:throw new IOException("Повреждён фрагмент карты.");
        var reserved=state.Styles.Values.Select(s=>s.Region).ToHashSet();
        var groupNames=new Dictionary<string,string>();
        string Group(string name)
        {
            if(name=="")return "";
            if(groupNames.TryGetValue(name,out var found))return found;
            string dest=name;
            for(int i=2;!reserved.Add(dest);i++)dest=name[..Math.Min(40,name.Length)]+" ("+i+")";
            if(regions.TryGetValue(name,out var format))state.Regions[dest]=format;
            groupNames[name]=dest;return dest;
        }
        var marks=state.Bindings().Select(x=>x.Binding.Id).ToHashSet();
        var detached=new HashSet<int>();
        foreach(var s in summaries)
        {
            if(s==null||s.Members==null)throw new IOException("Повреждённая сводка.");
            detached.Add(s.Topic);
            state.Summaries.Add(s with{Members=s.Members.Select(Resolve).ToArray(),Topic=Resolve(s.Topic)});
        }
        for(int i=0;i<topics.Length;i++)
        {
            var topic=topics[i];
            if(topic?.Style?.Region==null||topic.Parent< -1||topic.Parent>=i)throw new IOException("Повреждённая ветвь.");
            int id=start+i;
            int parent=detached.Contains(i)?0:topic.Parent<0?edit.Node:Resolve(topic.Parent);
            state.Parents.Add(parent);
            var style=topic.Style with{Region=Group(topic.Style.Region)};
            bool local=piece.SourceKey==Key&&(uint)topic.Origin<Nodes.Count&&Nodes[topic.Origin].SourceIndex>=0;
            if(local)state.Origins[id]=topic.Origin;
            if(style.Details is {Reference:{} link} data)
            {
                if(link.Kind=="node")style=style with{Details=data with{Reference=link with{Node=Resolve(link.Node)}}};
                if(link.Kind=="source"&&!local)style=style with{Details=data with{Reference=null}};
            }
            if(style.Details is {} bound&&(bound.Bindings!=null||bound.Anchor!=""))style=style with{Details=FreshBindings(bound,state,marks)};
            state.Styles[id]=style;
            if(topic.Folded)state.Folded.Add(id);
        }
        foreach(var link in links)
        {
            if(link==null)throw new IOException("Повреждённая связь.");
            state.Links.Add(link with{From=Resolve(link.From),To=Resolve(link.To)});
        }
        for(int p=edit.Node;p>=0;p=nodes[p].Parent)state.Folded.Remove(p);
    }
}
