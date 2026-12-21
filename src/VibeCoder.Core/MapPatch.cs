using System.Collections.Immutable;
using System.Text.Json;

namespace VibeCoder;

[Flags]
public enum MapProtection { None=0,Content=1,Style=2,Position=4,Node=7,Branch=15 }
public sealed record MapPartChange(string Key,string? Before,string? After);
public sealed partial class MapState
{
    public Dictionary<int,MapProtection> Protection {get;set;}=[];
    public string Identity(int id)=>AgentKeys.GetValueOrDefault(id)??"n"+id;
    public MapProtection Guard(IReadOnlyList<MapNode> nodes,int node)
    {
        if((uint)node>=nodes.Count)return MapProtection.None;
        for(int p=nodes[node].Parent;p>=0;p=nodes[p].Parent)
            if(Protection.GetValueOrDefault(p)==MapProtection.Branch)return MapProtection.Branch;
        return Protection.GetValueOrDefault(node);
    }
}

// Store only changed cells. References use topic identities so removing an older branch
// cannot accidentally redirect a relation or a later user edit to its neighbour.
public sealed record MapPatch(int BaseCount,MapPartChange[] Changes)
{
    sealed record Body(string Title,string Comment,MapDetails? Details,string? Reference);
    sealed record Format(int Color,int Icon,string Region,TopicDesign? Design);
    sealed record Position(string? Parent,string? Override,string? After,int? Origin,MapPoint? Offset,
        MapPoint? Floating,MapPoint? Adjustment);
    sealed record Summary(string Title,string[] Members);
    static string? Encode(object? value)=>value==null?null:JsonSerializer.Serialize(value);
    static T? Get<T>(Dictionary<string,object> rows,string key)
    {
        if(!rows.TryGetValue(key,out var value))return default;
        if(value is JsonElement raw)return raw.Deserialize<T>();
        return (T)value;
    }
    static Dictionary<string,object> Cells(MapState s,int count)
    {
        var rows=new Dictionary<string,object>();
        string Key(int i)=>s.Identity(i);
        string? Find(Dictionary<int,int> d,int id)=>d.TryGetValue(id,out var value)?Key(value):null;
        MapPoint? Point(Dictionary<int,MapPoint> d,int id)=>d.TryGetValue(id,out var p)?p:null;
        for(int id=0;id<count+s.Parents.Count;id++)
        {
            string key=Key(id);
            rows["p:"+key]=new Position(id>=count?Key(s.Parents[id-count]):null,Find(s.ParentOverrides,id),Find(s.After,id),
                s.Origins.TryGetValue(id,out int origin)?origin:null,Point(s.Offsets,id),Point(s.Floating,id),Point(s.Adjustments,id));
            if(s.Styles.TryGetValue(id,out var style))
            {
                var details=style.Details;
                string? reference=null;
                if(details?.Reference is {Kind:"node"} link)
                {
                    reference=Key(link.Node);details=details with{Reference=link with{Node=0}};
                }
                if(style.Title!=""||style.Comment!=""||details!=null)rows["c:"+key]=new Body(style.Title,style.Comment,details,reference);
                if(style.Color!=0||style.Icon!=0||style.Region!=""||style.Design!=null)
                    rows["f:"+key]=new Format(style.Color,style.Icon,style.Region,style.Design);
            }
            if(s.Protection.TryGetValue(id,out var guard))rows["g:"+key]=guard;
            if(s.ChildOrder.TryGetValue(id,out var children))rows["o:"+key]=children.Select(Key).ToArray();
            if(s.Folded.Contains(id))rows["h:"+key]=true;
            if(s.Excluded.Contains(id))rows["x:"+key]=true;
        }
        foreach(var l in s.Links)rows["l:"+Key(l.From)+":"+Key(l.To)]=l with{From=0,To=0};
        foreach(var z in s.Zones)rows["z:"+z.Id]=z;
        foreach(var r in s.Regions)rows["r:"+r.Key]=r.Value;
        foreach(var t in s.Summaries)rows["s:"+Key(t.Topic)]=new Summary(t.Title,t.Members.Select(Key).ToArray());
        foreach(var target in s.Scenarios.Targets)rows["t:"+target.Key]=Key(target.Value);
        rows["scenarios"]=s.Scenarios.Items;
        rows["layout"]=s.Arrangement;rows["design"]=s.Design;rows["hidden"]=s.HideLinks;
        return rows;
    }
    public static MapPatch Between(AnswerMap original,MapState before,MapState after)
    {
        int count=original.Original.Nodes.Count;
        var a=Cells(before,count);var b=Cells(after,count);
        var changes=new List<MapPartChange>();
        foreach(string key in a.Keys.Union(b.Keys))
        {
            object? old=a.GetValueOrDefault(key),next=b.GetValueOrDefault(key);
            if(Equals(old,next))continue;
            string? first=Encode(old),last=Encode(next);
            if(first!=last)changes.Add(new(key,first,last));
        }
        return new(count,[..changes]);
    }
    public IEnumerable<string> Topics()=>Changes.SelectMany(c=>c.Key.Split(':') switch{
        ["l",var a,var b]=>new[]{a,b},["p" or "c" or "f" or "g" or "o" or "h" or "s" or "x",var key]=>[key],_=>Array.Empty<string>()}).Distinct();
    public IEnumerable<string> Dependencies()
    {
        foreach(string key in Topics())yield return key;
        foreach(var change in Changes)
        {
            if(change.After==null)continue;
            if(change.Key.StartsWith("p:")&&JsonSerializer.Deserialize<Position>(change.After) is {} p)
            {
                if(p.Parent!=null)yield return p.Parent;
                if(p.Override!=null)yield return p.Override;
                if(p.After!=null)yield return p.After;
            }
            if(change.Key.StartsWith("s:"))
                foreach(string id in JsonSerializer.Deserialize<Summary>(change.After)!.Members)yield return id;
        }
    }
    public static MapState Apply(AnswerMap original,MapState basis,IEnumerable<MapPatch> patches,bool reverse=false)
    {
        int count=original.Original.Nodes.Count;
        var cells=Cells(basis,count);
        foreach(var patch in patches)
        {
            if(patch.BaseCount!=count)throw new IOException("Источники карты изменились.");
            foreach(var change in patch.Changes)
            {
                string? expected=reverse?change.After:change.Before;
                string? next=reverse?change.Before:change.After;
                if(Encode(cells.GetValueOrDefault(change.Key))!=expected)
                    throw new IOException("Объект изменён позже или зависит от другой операции. Его правки сохранены.");
                if(next==null)cells.Remove(change.Key);else cells[change.Key]=JsonSerializer.Deserialize<JsonElement>(next);
            }
        }
        var state=new MapState{Revision=basis.Revision,Serial=basis.Serial,Design=Get<MapDesign>(cells,"design")!,
            Arrangement=Get<string>(cells,"layout")!,HideLinks=Get<bool>(cells,"hidden")};
        var keys=cells.Keys.Where(k=>k.StartsWith("p:")).Select(k=>k[2..]).ToList();
        var ids=keys.Select((key,index)=>(key,index)).ToDictionary(x=>x.key,x=>x.index);
        int Node(string key)=>ids.TryGetValue(key,out var id)?id:throw new IOException("Связанный узел изменён. Сначала разрешите зависимые правки.");
        foreach(string name in cells.Keys)
            if(name.Length>2&&name[1]==':'&&"cfgohsx".Contains(name[0]))_=Node(name[2..]);
        foreach(string key in keys)
        {
            int id=Node(key);
            if(id<count&&key!=basis.Identity(id))throw new IOException("Базовый узел изменился.");
            if(Guid.TryParseExact(key,"N",out _))state.AgentKeys[id]=key;
            var p=Get<Position>(cells,"p:"+key)!;
            if(id>=count)
            {
                int parent=Node(p.Parent!);
                state.Parents.Add(parent<id?parent:0);
                if(parent>=id)state.ParentOverrides[id]=parent;
            }
            if(p.Override!=null)state.ParentOverrides[id]=Node(p.Override);
            if(p.After!=null)state.After[id]=Node(p.After);
            if(p.Origin!=null)state.Origins[id]=p.Origin.Value;
            if(p.Offset!=null)state.Offsets[id]=p.Offset.Value;
            if(p.Floating!=null)state.Floating[id]=p.Floating.Value;
            if(p.Adjustment!=null)state.Adjustments[id]=p.Adjustment.Value;
            var c=Get<Body>(cells,"c:"+key);var f=Get<Format>(cells,"f:"+key);
            if(c!=null||f!=null)
            {
                var details=c?.Details;
                if(c?.Reference!=null&&details?.Reference is {} link)details=details with{Reference=link with{Node=Node(c.Reference)}};
                state.Styles[id]=new(c?.Title??"",c?.Comment??"",f?.Color??0,f?.Icon??0,f?.Region??"",details,f?.Design);
            }
            if(cells.ContainsKey("g:"+key))state.Protection[id]=Get<MapProtection>(cells,"g:"+key);
            if(cells.ContainsKey("h:"+key))state.Folded.Add(id);
            if(cells.ContainsKey("x:"+key))state.Excluded.Add(id);
            if(Get<string[]>(cells,"o:"+key) is {} order)state.ChildOrder[id]=order.Select(Node).ToArray();
            if(Get<Summary>(cells,"s:"+key) is {} summary)state.Summaries.Add(new(summary.Members.Select(Node).ToArray(),summary.Title,id));
        }
        var targets=ImmutableDictionary.CreateBuilder<Guid,int>();
        foreach(string name in cells.Keys)
        {
            if(name.StartsWith("l:"))
            {
                var parts=name.Split(':');
                state.Links.Add(Get<MapLink>(cells,name)! with{From=Node(parts[1]),To=Node(parts[2])});
            }
            if(name.StartsWith("r:"))state.Regions[name[2..]]=Get<TopicDesign>(cells,name)!;
            if(name.StartsWith("z:"))state.Zones.Add(Get<MapZone>(cells,name)!);
            if(name.StartsWith("t:"))targets.Add(Guid.Parse(name[2..]),Node(Get<string>(cells,name)!));
        }
        state.Scenarios=new(targets.ToImmutable(),Get<ImmutableArray<MapScenario>>(cells,"scenarios"));
        original.Original.Validate(state);return state;
    }
}
