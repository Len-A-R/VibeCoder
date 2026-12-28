using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using Markdig.Extensions.Tables;

namespace VibeCoder;

// Offsets are in the displayed Markdown of one reply, never in the prompt or the transcript.
public sealed record MapNode(int Id,int Parent,int Depth,int Group,int Start,int Length,string Title,string Text)
{
    public List<int> Children {get;}=[];
    public int SourceIndex {get;init;}
    public int? LegacyParent {get;init;}
    public TopicMarkdown? Markup {get;init;}
    public string EditTitle=>Markup?.Source??Title;
    public bool Omitted {get;init;}
}

// Ports are automatic (0), top, right, bottom or left. Handles are relative to their port.
public sealed record MapRoute(int Start=0,int End=0,MapPoint? First=null,MapPoint? Second=null);
public sealed record MapLink(int From,int To,string Label,bool Ai=false,MapRoute? Route=null,LinkDesign? Design=null,string JiraRoot="");
public readonly record struct MapPoint(double X,double Y);
public sealed record MapStyle(string Title="",string Comment="",int Color=0,int Icon=0,string Region="",MapDetails? Details=null,TopicDesign? Design=null);
public sealed record MapAsset(string Id,string Name,string Kind,double Aspect=1);
// Native file handles and paths stay on the device that owns the bookmark.
public sealed record MapReference(string Kind,int Node=-1,string Key="");
public sealed record MapDetails(string Tag="",string Zone="",int Minutes=0,int Progress=-1,string Checklist="",string Url="",
    string Sticker="",string Illustration="",string Formula="",MapAsset[]? Media=null,MapArt[]? Art=null,bool PendingUrl=false,MapReference? Reference=null,
    MapBinding[]? Bindings=null,string Anchor="",JiraBadge? Issue=null);
public sealed record MapSummary(int[] Members,string Title,int Topic=-1);
public sealed record MapEdit(string Action,int Node=0,int Target=0,string Label="",double X=0,double Y=0,
    MapStyle? Style=null,MapState? Snapshot=null,int? Expected=null,int[]? Selection=null,MapRoute? Route=null,MapZone? Zone=null,int Item=0,
    MapDesign? Design=null,TopicDesign? Topic=null,LinkDesign? Link=null,MapFragment? Fragment=null,MapObjectEdit? Objects=null,
    MapBinding? Binding=null,MapScenarios? Scenarios=null,MapAuthor? Author=null,MapLink[]? ProposedLinks=null);

public sealed partial class MapState
{
    public int Revision {get;set;}
    // Remember imported references even when the user moves or deletes their pictures.
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public HashSet<string>? ImportedImages {get;set;}
    public Dictionary<int,string> AgentKeys {get;set;}=[];
    public HashSet<int> Folded {get;set;}=[];
    public HashSet<int> Excluded {get;set;}=[];
    public Dictionary<int,MapPoint> Offsets {get;set;}=[];
    public List<MapLink> Links {get;set;}=[];
    public bool HideLinks {get;set;}
    public List<int> Parents {get;set;}=[];
    public int Serial {get;set;}
    public Dictionary<int,int> After {get;set;}=[];
    public List<MapSummary> Summaries {get;set;}=[];
    public List<MapZone> Zones {get;set;}=[];
    public Dictionary<int,MapStyle> Styles {get;set;}=[];
    public string Arrangement {get;set;}="auto";
    public MapDesign Design {get;set;}=new();
    public Dictionary<string,TopicDesign> Regions {get;set;}=[];
    public Dictionary<int,MapPoint> Floating {get;set;}=[];
    public MapState Copy()=>new(){Revision=Revision,ImportedImages=ImportedImages==null?null:new(ImportedImages),Protection=new(Protection),Scenarios=Scenarios,AgentKeys=new(AgentKeys),Folded=[..Folded],Excluded=[..Excluded],Offsets=new(Offsets),Links=[..Links],HideLinks=HideLinks,
        Adjustments=new(Adjustments),ParentOverrides=new(ParentOverrides),ChildOrder=new(ChildOrder),Origins=new(Origins),
        Parents=[..Parents],Styles=new(Styles),Arrangement=Arrangement,Design=Design,Floating=new(Floating),Regions=new(Regions),Serial=Serial,After=new(After),Summaries=[..Summaries],Zones=[..Zones]};
}

public sealed record MapSource(string Text,DateTime At,int Index=0)
{
    public string Key {get;}=AnswerMap.KeyFor(At,Text);
    public string Caption=>At.ToLocalTime().ToString("dd.MM HH:mm")+"  ·  "+
        Text.TrimStart(' ','#','\r','\n').Split('\n',2)[0].Trim().Short(85);
}

public sealed partial class AnswerMap
{
    public const int SourceLimit=12;
    public const int SuggestionLimit=10;
    public MapSource[] Sources {get;}
    public string[]? Keys=>Sources.Length>1?Sources.Select(s=>s.Key).ToArray():null;
    public string Excerpt(MapNode n)=>n.Parent<0||n.SourceIndex<0?n.Title:Sources[n.SourceIndex].Text.Substring(n.Start,n.Length).Short(4000);
    public static string KeyForSet(string[] keys)=>keys.Length==1?keys[0]:
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("set1/"+string.Join("/",keys))));

    public static AnswerMap Create(MapSource[] sources,string agent)
    {
        if(sources.Length is <1 or >SourceLimit||sources.DistinctBy(x=>x.Key).Count()!=sources.Length)
            throw new IOException($"Выберите от 1 до {SourceLimit} разных ответов.");
        if(sources.Sum(x=>(long)x.Text.Length)>1_000_000)
            throw new IOException("Суммарный размер ответов превышает миллион символов.");
        return sources.Length==1?new AnswerMap(sources[0],agent):new AnswerMap(sources,agent);
    }

    public static AnswerMap Project(string title,MapSource[] sources,string[] labels)
    {
        if(sources.Length!=labels.Length||sources.Sum(x=>(long)x.Text.Length)>1_000_000)
            throw new IOException("Объём карты ограничен миллионом символов.");
        return new AnswerMap(sources,"",title,labels);
    }

    AnswerMap(MapSource[] sources,string agent,string? name=null,string[]? labels=null)
    {
        Sources=sources;Source="";Key=KeyForSet(sources.Select(s=>s.Key).ToArray());
        var title=name??"Общая карта · "+sources.Length;
        Nodes.Add(new(0,-1,0,-1,0,0,title,title){SourceIndex=-1});
        for(int i=0;i<sources.Length;i++)
        {
            var part=new AnswerMap(sources[i],agent);
            int start=Nodes.Count;
            if(start+part.Nodes.Count>Limit)throw new IOException($"В общей карте больше {Limit} узлов. Выберите меньше ответов.");
            foreach(var n in part.Nodes)
            {
                int parent=n.Id==0?0:start+n.Parent;
                var label=n.Id==0?"№"+(i+1)+" · "+(n.Length==part.Source.Length&&n.Title=="Ответ · "+agent?
                    sources[i].At.ToLocalTime().ToString("HH:mm"):n.Title):n.Title;
                if(n.Id==0&&labels!=null)label=labels[i];
                var copy=new MapNode(start+n.Id,parent,n.Depth+1,i,n.Start,n.Length,label,
                    n.Id==0&&labels!=null?label:n.Text){SourceIndex=i,LegacyParent=n.LegacyParent+start,Markup=n.Id==0?null:n.Markup};
                Nodes.Add(copy);Nodes[parent].Children.Add(copy.Id);
            }
        }
    }
    static readonly MarkdownPipeline Pipeline=new MarkdownPipelineBuilder().UsePipeTables().UseTaskLists()
        .UseEmphasisExtras().UseAutoLinks().UsePreciseSourceLocation().DisableHtml().Build();
    public const int Limit=2000;
    public const double Width=182,Height=54;
    public List<MapNode> Nodes {get;}=[];
    public string Source {get;}
    public string Key {get;}
    public static string KeyFor(DateTime at,string text)=>Convert.ToHexString(SHA256.HashData(
        Encoding.UTF8.GetBytes("map1/"+at.ToUniversalTime().Ticks+"/"+text)));

    public AnswerMap(string source,DateTime at,string agent):this(new MapSource(source,at),agent){}
    AnswerMap(MapSource input,string agent)
    {
        Sources=[input];
        var source=input.Text;
        if(string.IsNullOrWhiteSpace(source))throw new IOException("В ответе нет текста для карты.");
        if(source.Length>1_000_000)throw new IOException("Ответ слишком большой для карты. Выберите более короткий ответ.");
        Source=source;Key=input.Key;
        var doc=Markdown.Parse(source,Pipeline);
        references.Scan(doc);
        var first=doc.FirstOrDefault();
        bool rootHeading=first is HeadingBlock h&&doc.OfType<HeadingBlock>().Skip(1).All(x=>x.Level>h.Level);
        if(rootHeading)Add(-1,first!,Plain((LeafBlock)first!));
        else Nodes.Add(new(0,-1,0,-1,0,source.Length,"Ответ · "+agent,"Ответ · "+agent));
        Walk(rootHeading?doc.Skip(1):doc,0);
        if(Nodes.Count==1&&!rootHeading)Add(0,doc,source);
    }

    readonly SourceLinkContext references=new();
    int Add(int parent,Block block,string text,string? label=null,int? legacyParent=null)
    {
        if(Nodes.Count>=Limit)throw new IOException($"В ответе больше {Limit} узлов. Построение карты остановлено.");
        int id=Nodes.Count;
        var p=parent<0?null:Nodes[parent];
        int start=Math.Clamp(block.Span.Start,0,Source.Length);
        int end=Math.Clamp(block.Span.End+1,start,Source.Length);
        if(end<=start&&id>0){start=0;end=Source.Length;}
        var title=Regex.Replace((label??text).Trim(),@"\s+"," ");
        if(title=="")title="Фрагмент";
        var rich=label==null?CaptionForBlock(Source,block):null;
        if(block is HeadingBlock)references.NextSection();
        if(rich!=null)
        {
            for(int i=0;i<rich.Runs.Length;i++)
            {
                var run=rich.Runs[i];
                var link=run.Url!=null?SourceLink.Parse(run.Url,run.Text):
                    run.Mark.HasFlag(TopicMark.Code)?SourceLink.FromText(run.Text):null;
                if(link!=null)rich.Runs[i]=run with{ProjectLink=references.Resolve(link)};
            }
        }
        Nodes.Add(new(id,parent,(p?.Depth??-1)+1,parent==0?p!.Children.Count:p?.Group??-1,
            start,end-start,rich?.Text??title,text.Trim()){LegacyParent=legacyParent,Markup=rich});
        p?.Children.Add(id);
        return id;
    }

    static string Plain(LeafBlock leaf)
    {
        if(leaf.Inline==null)return leaf.Lines.ToString();
        var result=new StringBuilder();
        foreach(var part in leaf.Inline.Descendants())
            switch(part)
            {
                case LiteralInline s:result.Append(s.Content.ToString());break;
                case CodeInline code:result.Append(code.Content);break;
                case AutolinkInline url:result.Append(url.Url);break;
                case HtmlEntityInline entity:result.Append(entity.Transcoded.ToString());break;
                case LineBreakInline:result.Append(' ');break;
            }
        return result.ToString().Trim();
    }

    void Walk(IEnumerable<Block> blocks,int parent)
    {
        var levels=new Stack<(int Level,int Node)>();
        int? introduction=null;
        foreach(var block in blocks)
        {
            int current=levels.Count>0?levels.Peek().Node:parent;
            int? preceding=introduction;introduction=null;
            switch(block)
            {
                case HeadingBlock h:
                    while(levels.Count>0&&levels.Peek().Level>=h.Level)levels.Pop();
                    levels.Push((h.Level,Add(levels.Count>0?levels.Peek().Node:parent,h,Plain(h))));
                    break;
                case ListBlock list:
                    foreach(var item in list.OfType<ListItemBlock>())
                    {
                        if(item.FirstOrDefault() is ParagraphBlock line)
                            Walk(item.Skip(1),Add(preceding??current,line,Plain(line),legacyParent:preceding.HasValue?current:null));
                        else Walk(item,preceding??current);
                    }
                    break;
                case Table table:
                    int group=current;
                    foreach(var row in table.OfType<TableRow>())
                    {
                        var cells=row.OfType<TableCell>().Select(c=>string.Join(" ",c.OfType<LeafBlock>().Select(Plain)));
                        int id=Add(group,row,string.Join(" · ",cells));
                        if(row.IsHeader)group=id;
                    }
                    break;
                case CodeBlock code:
                    var language=(code as FencedCodeBlock)?.Info;
                    Add(current,code,code.Lines.ToString(),"Код"+(string.IsNullOrEmpty(language)?"":" · "+language));
                    break;
                case LeafBlock leaf when leaf.Inline!=null:
                    var text=Plain(leaf);
                    if(text.Length>0)
                    {
                        int topic=Add(current,leaf,text);
                        if(leaf is ParagraphBlock)introduction=topic;
                    }
                    break;
                case ContainerBlock nested:Walk(nested,current);break;
            }
        }
    }

    public MapState Initial()
    {
        var result=new MapState();
        if(Nodes.Count>24)
            foreach(var n in Nodes.Where(n=>n.Children.Count>0&&n.Depth>=(Nodes[0].Children.Count>6?1:2)))
                result.Folded.Add(n.Id);
        return result;
    }

    public MapState Apply(MapState state,MapEdit edit)
    {
        if(edit.Expected!=null&&edit.Expected!=state.Revision)
            throw new IOException("Карта изменилась на другом устройстве. Обновите карту.");
        var original=Original;
        var nodes=original.Edited(state).Nodes;
        if((uint)edit.Node>=nodes.Count||nodes[edit.Node].Omitted)throw new IOException("Узел недоступен.");
        var copy=state.Copy();
        int id=edit.Node;
        void AddLink(int from,int to,string label,bool ai,MapRoute? route=null)
        {
            if((uint)from>=nodes.Count||(uint)to>=nodes.Count||from==to||nodes[from].Omitted||nodes[to].Omitted)
                throw new IOException("Недопустимые узлы связи.");
            if(label==null||label.Length>100||label.Any(char.IsControl))throw new IOException("Подпись связи должна быть короче 101 символа.");
            if(copy.Links.Any(x=>x.From==from&&x.To==to||x.From==to&&x.To==from))
                throw new IOException("Эти узлы уже связаны.");
            if(copy.Links.Count>=Limit)throw new IOException("Достигнут предел числа связей.");
            copy.Links.Add(new(from,to,label.Trim(),ai,route));
            copy.HideLinks=false;
        }
        switch(edit.Action)
        {
            case "protect":
                foreach(int item in edit.Selection??[id])
                {
                    if((uint)item>=nodes.Count||nodes[item].Omitted||!Enum.IsDefined((MapProtection)edit.Item))
                        throw new IOException("Недопустимый режим защиты.");
                    if(edit.Item==0)copy.Protection.Remove(item);else copy.Protection[item]=(MapProtection)edit.Item;
                }
                break;
            case "scenarios" when edit.Scenarios!=null:
                copy.Scenarios=edit.Scenarios;break;
            case "group" or "move-set" or "delete-set" or "color-set" or "icon-set":
                copy=original.EditSelection(nodes,copy,edit);break;
            case "position-set" or "delete-objects":copy=original.EditObjects(copy,nodes,edit);break;
            case "paste":original.PasteBranches(copy,nodes,edit);break;
            case "reparent":MoveBranches(copy,nodes,edit);break;
            case "detach" when id>0:
                MoveBranches(copy,nodes,new("reparent",id,0));
                copy.Floating[id]=new(edit.X,edit.Y);break;
            case "include":copy.Excluded.Clear();break;
            case "appearance" or "format" or "branch-shape" or "format-level" or "link-format" or "region-format" or "reset-style" or "theme":
                EditDesign(copy,nodes,edit);break;
            case "child" or "sibling" or "floating":
                if(nodes.Count>=Limit)throw new IOException("Достигнут предел числа узлов.");
                var used=nodes.Select(n=>n.Title.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
                string name;
                do
                {
                    if(copy.Serial>=int.MaxValue-1)copy.Serial=0;
                    name="Новый узел "+(++copy.Serial);
                }while(used.Contains(name));
                int parent=edit.Action=="floating"?0:edit.Action=="sibling"&&id>0?nodes[id].Parent:id;
                if(edit.Action=="floating")copy.Floating[nodes.Count]=new(edit.X,edit.Y);
                else if(id!=parent)
                {
                    copy.After[nodes.Count]=id;
                    if(copy.ChildOrder.ContainsKey(parent))
                    {
                        var order=nodes[parent].Children.ToList();
                        order.Insert(order.IndexOf(id)+1,nodes.Count);copy.ChildOrder[parent]=order.ToArray();
                    }
                }
                copy.Parents.Add(parent);copy.Styles[nodes.Count]=new(name);
                for(int p=parent;p>=0;p=nodes[p].Parent)copy.Folded.Remove(p);
                break;
            case "attach" when copy.Floating.ContainsKey(id)&&edit.Target>=0&&edit.Target<id&&!nodes[edit.Target].Omitted:
                copy.Parents[id-original.Nodes.Count]=edit.Target;
                copy.Floating.Remove(id);copy.After.Remove(id);copy.Offsets.Remove(id);copy.Folded.Remove(edit.Target);break;
            case "draw-zone" or "change-zone" or "drop-zone":
                ApplyZone(copy,edit);break;
            case "place-art" or "remove-art":
                ApplyArt(copy,nodes,edit);break;
            case "summary":copy=original.ApplySummary(copy,nodes,edit);break;
            case "metadata":
                ApplyDetails(copy,nodes,edit);break;
            case "bind" or "rebind" or "unbind" or "anchor":
                ApplyBinding(copy,edit);break;
            case "create" when edit.Style!=null:
                if(nodes.Count>=Limit)throw new IOException("Достигнут предел числа узлов.");
                copy.Parents.Add(id);copy.Styles[nodes.Count]=edit.Style;
                for(int p=id;p>=0;p=nodes[p].Parent)copy.Folded.Remove(p);
                break;
            case "style" when edit.Style!=null:
                // Bindings and the anchor change only through their own edits, so a stale form cannot drop them.
                var kept=KeepBindings(edit.Style,copy.Styles.GetValueOrDefault(id)?.Details);
                if(kept==new MapStyle())copy.Styles.Remove(id);
                else copy.Styles[id]=kept;
                int summaryIndex=copy.Summaries.FindIndex(s=>s.Topic==id);
                if(summaryIndex>=0)copy.Summaries[summaryIndex]=copy.Summaries[summaryIndex] with{Title=edit.Style.Title};
                break;
            case "delete" when id>=original.Nodes.Count:
                copy=original.EditSelection(nodes,copy,new("delete-set",Selection:[id]));break;
            case "arrange":
                copy.Arrangement=edit.Label;copy.Offsets.Clear();copy.Adjustments.Clear();break;
            case "restore" when edit.Snapshot!=null&&edit.Expected!=null:
                original.Validate(edit.Snapshot);copy=edit.Snapshot.Copy();break;
            case "fold" when nodes[id].Children.Count>0:
                if(!copy.Folded.Add(id))copy.Folded.Remove(id);
                break;
            case "move" when Math.Abs(edit.X)<=500000&&Math.Abs(edit.Y)<=500000:
                copy.Offsets[id]=new(edit.X,edit.Y);break;
            case "layout":copy.Offsets.Clear();copy.Adjustments.Clear();break;
            case "toggle":copy.HideLinks=!copy.HideLinks;break;
            case "expand":copy.Folded.Clear();break;
            case "link" or "accept":
                AddLink(id,edit.Target,edit.Label,edit.Action=="accept",edit.Route);
                break;
            case "accept-all" when edit.ProposedLinks is {Length:>0 and <=SuggestionLimit} proposals:
                foreach(var proposal in proposals)
                {
                    if(proposal==null||string.IsNullOrWhiteSpace(proposal.Label))throw new IOException("Проверьте предложенные связи.");
                    AddLink(proposal.From,proposal.To,proposal.Label,true);
                }
                break;
            case "route" or "relabel":
                int index=copy.Links.FindIndex(x=>x.From==id&&x.To==edit.Target);
                if(index<0)throw new IOException("Связь уже удалена.");
                var link=copy.Links[index];
                copy.Links[index]=edit.Action=="route"?link with{Route=edit.Route}:link with{Label=edit.Label?.Trim()??""};
                break;
            case "unlink":
                if(copy.Links.RemoveAll(x=>x.From==id&&x.To==edit.Target)==0)throw new IOException("Связь уже удалена.");
                break;
            default:throw new IOException("Недопустимое изменение карты.");
        }
        if(edit.Action!="restore")
            for(int i=state.Parents.Count;i<copy.Parents.Count;i++)
                copy.AgentKeys.TryAdd(original.Nodes.Count+i,MapBinding.NewId());
        original.Validate(copy);
        copy.Revision=checked(state.Revision+1);
        return copy;
    }

    // A horizontal tree bounds the canvas width by nesting depth, even for long answers.
    public Dictionary<int,MapPoint> Layout(MapState state,bool compact=false,MapCard[]? measured=null,Func<MapLink,double>? labelSpan=null)
    {
        var nodes=Edited(state).Nodes;
        if(state.Floating.Count>0||state.Summaries.Count>0)
        {
            var detached=state.Summaries.Select(s=>s.Topic).Concat(state.Floating.Keys).ToHashSet();
            nodes=[..nodes];
            var r=nodes[0];
            nodes[0]=new(0,r.Parent,r.Depth,r.Group,r.Start,r.Length,r.Title,r.Text){SourceIndex=r.SourceIndex};
            nodes[0].Children.AddRange(r.Children.Where(c=>!detached.Contains(c)));
        }
        if(MapStructures.Special(state.Arrangement))return PositionTopics(MapStructures.Arrange(nodes,state),state,nodes,false,measured,labelSpan);
        compact=state.Arrangement=="outline"||compact&&state.Arrangement=="auto";
        var axes=state.Orientation(compact);
        bool vertical=axes.Vertical;
        var centers=new Dictionary<int,MapPoint>();
        double row=0;
        bool regions=state.Styles.Values.Any(s=>s.Region!="");
        double gutter=regions?42:12;
        double Place(MapNode node)
        {
            var delta=state.Offsets.GetValueOrDefault(node.Id);
            if(compact)
            {
                var top=row;
                var point=axes.World(node.Depth*30,row);
                centers[node.Id]=new(point.X+delta.X,point.Y+delta.Y);
                row+=axes.Row+gutter;
                if(!state.Folded.Contains(node.Id))foreach(int child in node.Children)Place(nodes[child]);
                return top;
            }
            double y;
            if(node.Children.Count==0||state.Folded.Contains(node.Id))
            {
                y=row;row+=vertical?Width+24:Height+gutter;
            }
            else
            {
                double first=Place(nodes[node.Children[0]]),last=first;
                foreach(int child in node.Children.Skip(1))last=Place(nodes[child]);
                y=(first+last)/2;
            }
            double depth=node.Depth*(axes.Reverse?-1:1);
            centers[node.Id]=vertical?new(y+delta.X,depth*(Height+64)+delta.Y):
                new(depth*(Width+44)+delta.X,y+delta.Y);
            return y;
        }
        Place(nodes[0]);return PositionTopics(centers,state,nodes,compact,measured);
    }
}
