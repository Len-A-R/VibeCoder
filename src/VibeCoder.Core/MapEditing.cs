namespace VibeCoder;

public sealed partial class MapState
{
    // Document nodes occupy the prefix. User nodes follow, in creation order.
    // Copy every reference through the same translation when that prefix changes.
    internal void Import(MapState source,int oldBase,int newBase,Func<int,int?> resolve,HashSet<int>? remove=null)
    {
        if(source.ImportedImages!=null)(ImportedImages??=[]).UnionWith(source.ImportedImages);
        var ids=new Dictionary<int,int>();
        var detached=source.Summaries.Select(s=>s.Topic).Concat(source.Floating.Keys).ToHashSet();
        for(int i=0;i<oldBase;i++)if(resolve(i) is int target)ids[i]=target;
        for(int i=0;i<source.Parents.Count;i++)
        {
            int id=oldBase+i,parent=source.Parents[i];
            if(remove!=null&&(remove.Contains(id)||!ids.ContainsKey(parent)&&!source.ParentOverrides.ContainsKey(id)))continue;
            ids[id]=newBase+Parents.Count;
            Parents.Add(detached.Contains(id)?0:ids.GetValueOrDefault(parent,0));
        }
        foreach(var (id,protection) in source.Protection)
            if(ids.TryGetValue(id,out var locked))Protection[locked]=protection;
        var assigned=AgentKeys.Values.ToHashSet();
        foreach(var (id,key) in source.AgentKeys)
            if(ids.TryGetValue(id,out var mapped)&&assigned.Add(key))AgentKeys[mapped]=key;
        ImportHierarchy(source,ids);
        Scenarios=Scenarios.Import(source.Scenarios,ids);
        foreach(var (id,point) in source.Floating)if(ids.TryGetValue(id,out var floating))Floating[floating]=point;
        foreach(var (name,style) in source.Regions)Regions.TryAdd(name,style);
        foreach(var zone in source.Zones)
            if(!Zones.Any(z=>z.Id==zone.Id))Zones.Add(zone);
        Serial=Math.Max(Serial,source.Serial);
        foreach(var (id,after) in source.After)
            if(ids.TryGetValue(id,out var mapped)&&ids.TryGetValue(after,out var previous))After[mapped]=previous;
        foreach(var summary in source.Summaries)
        {
            var members=summary.Members.Where(ids.ContainsKey).Select(id=>ids[id]).ToArray();
            if(members.Length==0)continue;
            if(summary.Topic<0)Summaries.Add(summary with{Members=members});
            else if(ids.TryGetValue(summary.Topic,out int topic))Summaries.Add(summary with{Members=members,Topic=topic});
        }
        foreach(int id in source.Excluded)if(ids.TryGetValue(id,out int excluded))Excluded.Add(excluded);
        foreach(var (id,style) in source.Styles)
        {
            if(!ids.TryGetValue(id,out int target))continue;
            var data=style.Details;
            if(data?.Reference is {Kind:"node"} link)
            {
                var mapped=ids.TryGetValue(link.Node,out int related)&&target!=related?link with{Node=related}:null;
                Styles[target]=style with{Details=data with{Reference=mapped}};
            }
            else if(data?.Reference?.Kind=="source"&&source.Origins.ContainsKey(id)&&!Origins.ContainsKey(target))
                Styles[target]=style with{Details=data with{Reference=null}};
            else Styles[target]=style;
        }
        foreach(var (id,point) in source.Offsets)if(ids.TryGetValue(id,out int target))Offsets[target]=point;
        foreach(int id in source.Folded)if(ids.TryGetValue(id,out int target))Folded.Add(target);
        foreach(var link in source.Links)
            if(ids.TryGetValue(link.From,out var a)&&ids.TryGetValue(link.To,out var b))
                Links.Add(link with{From=a,To=b});
    }

    internal MapState Removed(int baseCount,int id)
    {
        var next=new MapState{HideLinks=HideLinks,Arrangement=Arrangement,Design=Design};
        next.Import(this,baseCount,baseCount,n=>n,[id]);
        return next;
    }
}

public sealed partial class AnswerMap
{
    readonly AnswerMap? original;
    public AnswerMap Original=>original??this;
    public bool Custom(int id)=>id>=Original.Nodes.Count;
    AnswerMap(AnswerMap source,MapState state)
    {
        original=source;Sources=source.Sources;Source=source.Source;Key=source.Key;
        foreach(var node in source.Nodes)
        {
            var title=state.Styles.GetValueOrDefault(node.Id)?.Title;
            var rich=string.IsNullOrEmpty(title)?node.Markup:ParseTitle(title);
            var copy=new MapNode(node.Id,node.Parent,node.Depth,node.Group,node.Start,node.Length,
                string.IsNullOrEmpty(title)?node.Title:rich?.Text??title,node.Text){SourceIndex=node.SourceIndex,Markup=rich,LegacyParent=node.LegacyParent,
                    Omitted=state.Excluded.Contains(node.Id)||node.Parent>=0&&Nodes[node.Parent].Omitted};
            Nodes.Add(copy);
            if(!copy.Omitted&&node.Parent>=0)Nodes[node.Parent].Children.Add(node.Id);
        }
        foreach(int parent in state.Parents)
        {
            var p=Nodes[parent];
            int id=Nodes.Count;
            var title=state.Styles[id].Title;
            var rich=ParseTitle(title);
            var origin=state.Origins.TryGetValue(id,out int index)?source.Nodes[index]:null;
            Nodes.Add(new(id,parent,p.Depth+1,parent==0?p.Children.Count:p.Group,origin?.Start??0,origin?.Length??0,rich?.Text??title,title)
                {SourceIndex=origin?.SourceIndex??-1,Omitted=p.Omitted,Markup=rich});
            if(!p.Omitted)
            {
                int at=state.After.TryGetValue(id,out var sibling)?p.Children.IndexOf(sibling):-1;
                if(at<0)p.Children.Add(id);else p.Children.Insert(at+1,id);
            }
        }
        if(state.ParentOverrides.Count!=0||state.ChildOrder.Count!=0)BuildHierarchy(state);
    }

    public AnswerMap Edited(MapState state)=>state.Styles.Count==0&&state.Parents.Count==0&&state.Excluded.Count==0&&
        state.ParentOverrides.Count==0&&state.ChildOrder.Count==0?Original:new(Original,state);

    MapState EditSelection(List<MapNode> nodes,MapState next,MapEdit edit)
    {
        if(edit.Selection is not {Length:>0 and <=Limit} selection||
           selection.Any(id=>(uint)id>=nodes.Count||nodes[id].Omitted))throw new IOException("Недоступный узел в выделении.");
        var ids=selection.ToHashSet();
        if(edit.Action=="delete-set")
        {
            if(ids.Contains(0))throw new IOException("Корень карты удалить нельзя.");
            // Source references remain stable. Only manual branches have to be compacted.
            foreach(var node in nodes.OrderBy(n=>n.Depth))
                if(ids.Contains(node.Parent))ids.Add(node.Id);
            var result=new MapState{HideLinks=next.HideLinks,Arrangement=next.Arrangement,Design=next.Design};
            result.Import(next,Nodes.Count,Nodes.Count,n=>ids.Contains(n)?null:n,ids);
            result.Excluded.UnionWith(next.Excluded);
            foreach(int id in ids)if(id<Nodes.Count&&(!ids.Contains(nodes[id].Parent)||nodes[id].Parent>=Nodes.Count||next.ParentOverrides.ContainsKey(id)))
                result.Excluded.Add(id);
            return result;
        }
        if(edit.Action=="group")
        {
            string target=edit.Label?.Trim()??"";
            foreach(string name in ids.Select(i=>next.Styles.GetValueOrDefault(i)?.Region??"").Where(s=>s!=""&&s!=target).Distinct())
            {
                if(next.Styles.Any(p=>p.Value.Region==name&&!ids.Contains(p.Key)))continue;
                if(next.Regions.Remove(name,out var format)&&target!="")next.Regions.TryAdd(target,format);
            }
        }
        foreach(int id in ids)
        {
            if(edit.Action=="move-set")
            {
                var old=next.Offsets.GetValueOrDefault(id);
                next.Offsets[id]=new(old.X+edit.X,old.Y+edit.Y);
            }
            else
            {
                var style=next.Styles.GetValueOrDefault(id)??new();
                next.Styles[id]=edit.Action=="icon-set"?style with{Icon=edit.Target}:edit.Action=="color-set"?style with{Color=edit.Target}:
                    style with{Region=edit.Label?.Trim()??""};
            }
        }
        return next;
    }

    internal void Validate(MapState state)
    {
        static void Require(bool ok)
        {
            if(!ok)throw new IOException("Некорректная правка карты. Проверьте узел и повторите действие.");
        }
        if(state.Parents==null||state.Styles==null||state.Offsets==null||state.Links==null||state.Folded==null||state.Excluded==null)
            throw new IOException("Неполные данные карты.");
        if(state.ParentOverrides==null||state.ChildOrder==null||state.Origins==null)throw new IOException("Повреждена иерархия.");
        ValidateExtras(state);
        ValidateDesign(state);
        Require(state.Excluded.All(id=>id>0&&id<Nodes.Count));
        int count=Nodes.Count+state.Parents.Count;
        Require(state.Protection!=null&&state.Protection.All(p=>(uint)p.Key<count&&Enum.IsDefined(p.Value)));
        MapScenarios.Validate(state.Scenarios,count);
        Require(state.AgentKeys!=null&&state.AgentKeys.All(p=>(uint)p.Key<count&&Guid.TryParseExact(p.Value,"N",out _))&&
            state.AgentKeys.Values.Distinct().Count()==state.AgentKeys.Count);
        Require(count<=Limit&&state.Links.Count<=Limit&&(state.Arrangement is "auto" or "tree" or "vertical" or "outline"||MapStructures.Special(state.Arrangement)));
        bool Valid(int id)=>(uint)id<count;
        Require(state.ParentOverrides.All(e=>e.Key>0&&Valid(e.Key)&&Valid(e.Value)&&(!state.Floating.ContainsKey(e.Key)||e.Value==0)&&!state.Summaries.Any(s=>s.Topic==e.Key))&&
            state.ChildOrder.All(e=>Valid(e.Key)&&e.Value!=null&&e.Value.Length<=count&&e.Value.All(Valid)&&e.Value.Distinct().Count()==e.Value.Length)&&
            state.ChildOrder.Sum(e=>e.Value.Length)<=Limit*2&&
            state.Origins.All(e=>e.Key>=Nodes.Count&&Valid(e.Key)&&(uint)e.Value<Nodes.Count&&Nodes[e.Value].SourceIndex>=0));
        var depth=new int[state.Parents.Count];
        for(int i=0;i<state.Parents.Count;i++)
        {
            int parent=state.Parents[i],id=Nodes.Count+i;
            Require(parent>=0&&parent<id);
            depth[i]=1+(parent<Nodes.Count?Nodes[parent].Depth:depth[parent-Nodes.Count]);
            if(depth[i]>64)throw new IOException("Слишком много уровней вложенности.");
            Require(!string.IsNullOrWhiteSpace(state.Styles.GetValueOrDefault(id)?.Title));
        }
        int size=0;
        var marks=new HashSet<string>();
        foreach(var (id,style) in state.Styles)
        {
            if(style?.Details is {} bound)
                Require((bound.Anchor is null or ""||marks.Add("a"+bound.Anchor))&&(bound.Bindings==null||bound.Bindings.All(b=>b!=null&&b.Id!=null&&marks.Add("b"+b.Id))));
            if(!Valid(id)||style==null||style.Title is not {Length:<=8000}||style.Title.Any(c=>char.IsControl(c)&&c is not ('\r' or '\n' or '\t'))||
                style.Region is not {Length:<=48}||style.Region.Any(char.IsControl)||style.Comment is not {Length:<=4000}||
                style.Color is <0 or >6||style.Icon is <0 or >5)
                throw new IOException("Проверьте заголовок, комментарий и оформление узла.");
            if(style.Details is {Reference:{} link} detail)
            {
                Require(detail.Url==""&&!detail.PendingUrl&&link.Kind switch{
                    "node"=>Valid(link.Node)&&link.Node!=id&&link.Key=="",
                    "source"=>(id<Nodes.Count&&Nodes[id].SourceIndex>=0||state.Origins.ContainsKey(id))&&link.Node==-1&&link.Key=="",
                    "file" or "folder"=>link.Node==-1&&Guid.TryParseExact(link.Key,"N",out _),
                    _=>false});
            }
            size+=style.Title.Length+style.Region.Length+style.Comment.Length+DetailSize(style.Details);
        }
        if(state.ParentOverrides.Count>0||state.ChildOrder.Count>0)_=Edited(state);
        if(size>250000)throw new IOException("Слишком большой объём заметок в карте.");
        Require(state.Adjustments!=null&&state.Adjustments.All(e=>Valid(e.Key)&&Math.Abs(e.Value.X)<=500000&&Math.Abs(e.Value.Y)<=500000));
        Require(state.Folded.All(Valid)&&state.Offsets.All(e=>Valid(e.Key)&&Math.Abs(e.Value.X)<=500000&&Math.Abs(e.Value.Y)<=500000));
        var pairs=new HashSet<(int,int)>();
        foreach(var link in state.Links)
            Require(link!=null&&(link.JiraRoot==""||Jira.IssueKey(link.JiraRoot))&&ValidRoute(link.Route)&&Valid(link.From)&&Valid(link.To)&&link.From!=link.To&&link.Label is {Length:<=100}&&
                !link.Label.Any(char.IsControl)&&pairs.Add((Math.Min(link.From,link.To),Math.Max(link.From,link.To))));
    }
}
