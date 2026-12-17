namespace VibeCoder;

public sealed partial class MapState
{
    // Document nodes occupy the prefix. User nodes follow, in creation order.
    // Copy every reference through the same translation when that prefix changes.
    internal void Import(MapState source,int oldBase,int newBase,Func<int,int?> resolve,int? remove=null)
    {
        var ids=new Dictionary<int,int>();
        for(int i=0;i<oldBase;i++)if(resolve(i) is int target)ids[i]=target;
        for(int i=0;i<source.Parents.Count;i++)
        {
            int id=oldBase+i,parent=source.Parents[i];
            if(id==remove||remove.HasValue&&!ids.ContainsKey(parent))continue;
            ids[id]=newBase+Parents.Count;
            Parents.Add(ids.GetValueOrDefault(parent,0));
        }
        foreach(var (id,style) in source.Styles)if(ids.TryGetValue(id,out int target))Styles[target]=style;
        foreach(var (id,point) in source.Offsets)if(ids.TryGetValue(id,out int target))Offsets[target]=point;
        foreach(int id in source.Folded)if(ids.TryGetValue(id,out int target))Folded.Add(target);
        foreach(var link in source.Links)
            if(ids.TryGetValue(link.From,out var a)&&ids.TryGetValue(link.To,out var b))
                Links.Add(link with{From=a,To=b});
    }

    internal MapState Removed(int baseCount,int id)
    {
        var next=new MapState{HideLinks=HideLinks,Arrangement=Arrangement};
        next.Import(this,baseCount,baseCount,n=>n,id);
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
            var copy=new MapNode(node.Id,node.Parent,node.Depth,node.Group,node.Start,node.Length,
                string.IsNullOrEmpty(title)?node.Title:title,node.Text){SourceIndex=node.SourceIndex};
            copy.Children.AddRange(node.Children);Nodes.Add(copy);
        }
        foreach(int parent in state.Parents)
        {
            var p=Nodes[parent];
            int id=Nodes.Count;
            var title=state.Styles[id].Title;
            Nodes.Add(new(id,parent,p.Depth+1,parent==0?p.Children.Count:p.Group,0,0,title,title){SourceIndex=-1});
            p.Children.Add(id);
        }
    }

    public AnswerMap Edited(MapState state)=>state.Styles.Count==0&&state.Parents.Count==0?Original:new(Original,state);

    internal void Validate(MapState state)
    {
        static void Require(bool ok)
        {
            if(!ok)throw new IOException("Некорректная правка карты. Проверьте узел и повторите действие.");
        }
        if(state.Parents==null||state.Styles==null||state.Offsets==null||state.Links==null||state.Folded==null)
            throw new IOException("Неполные данные карты.");
        int count=Nodes.Count+state.Parents.Count;
        Require(count<=Limit&&state.Links.Count<=Limit&&state.Arrangement is "auto" or "tree" or "vertical" or "outline");
        bool Valid(int id)=>(uint)id<count;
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
        foreach(var (id,style) in state.Styles)
        {
            if(!Valid(id)||style==null||style.Title is not {Length:<=160}||style.Title.Any(char.IsControl)||
                style.Region is not {Length:<=48}||style.Region.Any(char.IsControl)||style.Comment is not {Length:<=4000}||
                style.Color is <0 or >6||style.Icon is <0 or >5)
                throw new IOException("Проверьте заголовок, комментарий и оформление узла.");
            size+=style.Title.Length+style.Region.Length+style.Comment.Length;
        }
        if(size>250000)throw new IOException("Слишком большой объём заметок в карте.");
        Require(state.Folded.All(Valid)&&state.Offsets.All(e=>Valid(e.Key)&&Math.Abs(e.Value.X)<=500000&&Math.Abs(e.Value.Y)<=500000));
        var pairs=new HashSet<(int,int)>();
        foreach(var link in state.Links)
            Require(link!=null&&Valid(link.From)&&Valid(link.To)&&link.From!=link.To&&link.Label is {Length:<=100}&&
                !link.Label.Any(char.IsControl)&&pairs.Add((Math.Min(link.From,link.To),Math.Max(link.From,link.To))));
    }
}
