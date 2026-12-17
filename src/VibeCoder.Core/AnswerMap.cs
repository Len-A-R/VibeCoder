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
}

public sealed record MapLink(int From,int To,string Label);
public readonly record struct MapPoint(double X,double Y);
public sealed record MapEdit(string Action,int Node=0,int Target=0,string Label="",double X=0,double Y=0);

public sealed class MapState
{
    public int Revision {get;set;}
    public HashSet<int> Folded {get;set;}=[];
    public Dictionary<int,MapPoint> Offsets {get;set;}=[];
    public List<MapLink> Links {get;set;}=[];
    public bool HideLinks {get;set;}
    public MapState Copy()=>new(){Revision=Revision,Folded=[..Folded],Offsets=new(Offsets),Links=[..Links],HideLinks=HideLinks};
}

public sealed class AnswerMap
{
    static readonly MarkdownPipeline Pipeline=new MarkdownPipelineBuilder().UsePipeTables().UseTaskLists()
        .UseEmphasisExtras().UseAutoLinks().UsePreciseSourceLocation().DisableHtml().Build();
    public const int Limit=2000;
    public const double Width=182,Height=54;
    public List<MapNode> Nodes {get;}=[];
    public string Source {get;}
    public string Key {get;}
    public static string KeyFor(DateTime at,string text)=>Convert.ToHexString(SHA256.HashData(
        Encoding.UTF8.GetBytes("map1/"+at.ToUniversalTime().Ticks+"/"+text)));

    public AnswerMap(string source,DateTime at,string agent)
    {
        if(string.IsNullOrWhiteSpace(source))throw new IOException("В ответе нет текста для карты.");
        if(source.Length>1_000_000)throw new IOException("Ответ слишком большой для карты. Выберите более короткий ответ.");
        Source=source;Key=KeyFor(at,source);
        var doc=Markdown.Parse(source,Pipeline);
        var first=doc.FirstOrDefault();
        bool rootHeading=first is HeadingBlock h&&doc.OfType<HeadingBlock>().Skip(1).All(x=>x.Level>h.Level);
        if(rootHeading)Add(-1,first!,Plain((LeafBlock)first!));
        else Nodes.Add(new(0,-1,0,-1,0,source.Length,"Ответ · "+agent,"Ответ · "+agent));
        Walk(rootHeading?doc.Skip(1):doc,0);
        if(Nodes.Count==1&&!rootHeading)Add(0,doc,source);
    }

    int Add(int parent,Block block,string text,string? label=null)
    {
        if(Nodes.Count>=Limit)throw new IOException($"В ответе больше {Limit} узлов. Построение карты остановлено.");
        int id=Nodes.Count;
        var p=parent<0?null:Nodes[parent];
        int start=Math.Clamp(block.Span.Start,0,Source.Length);
        int end=Math.Clamp(block.Span.End+1,start,Source.Length);
        if(end<=start&&id>0){start=0;end=Source.Length;}
        var title=Regex.Replace((label??text).Trim(),@"\s+"," ");
        if(title=="")title="Фрагмент";
        Nodes.Add(new(id,parent,(p?.Depth??-1)+1,parent==0?p!.Children.Count:p?.Group??-1,
            start,end-start,title.Short(108),text.Trim()));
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
        foreach(var block in blocks)
        {
            int current=levels.Count>0?levels.Peek().Node:parent;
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
                            Walk(item.Skip(1),Add(current,line,Plain(line)));
                        else Walk(item,current);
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
                    if(text.Length>0)Add(current,leaf,text);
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
        if((uint)edit.Node>=Nodes.Count)throw new IOException("Узел недоступен.");
        var copy=state.Copy();
        int id=edit.Node;
        switch(edit.Action)
        {
            case "fold" when Nodes[id].Children.Count>0:
                if(!copy.Folded.Add(id))copy.Folded.Remove(id);
                break;
            case "move" when Math.Abs(edit.X)<=500000&&Math.Abs(edit.Y)<=500000:
                copy.Offsets[id]=new(edit.X,edit.Y);break;
            case "layout":copy.Offsets.Clear();break;
            case "toggle":copy.HideLinks=!copy.HideLinks;break;
            case "expand":copy.Folded.Clear();break;
            case "link" when (uint)edit.Target<Nodes.Count&&edit.Target!=id:
                if(edit.Label==null||edit.Label.Length>100||edit.Label.Any(char.IsControl))throw new IOException("Подпись связи должна быть короче 101 символа.");
                if(copy.Links.Any(x=>x.From==id&&x.To==edit.Target||x.From==edit.Target&&x.To==id))
                    throw new IOException("Эти узлы уже связаны.");
                if(copy.Links.Count>=Limit)throw new IOException("Достигнут предел числа связей.");
                copy.Links.Add(new(id,edit.Target,edit.Label.Trim()));copy.HideLinks=false;break;
            case "unlink":
                if(copy.Links.RemoveAll(x=>x.From==id&&x.To==edit.Target)==0)throw new IOException("Связь уже удалена.");
                break;
            default:throw new IOException("Недопустимое изменение карты.");
        }
        copy.Revision++;
        return copy;
    }

    // A horizontal tree bounds the canvas width by nesting depth, even for long answers.
    public Dictionary<int,MapPoint> Layout(MapState state,bool compact=false)
    {
        var centers=new Dictionary<int,MapPoint>();
        double row=0;
        double Place(MapNode node)
        {
            var delta=state.Offsets.GetValueOrDefault(node.Id);
            if(compact)
            {
                var top=row;
                centers[node.Id]=new(node.Depth*30+delta.X,row+delta.Y);
                row+=Height+12;
                if(!state.Folded.Contains(node.Id))foreach(int child in node.Children)Place(Nodes[child]);
                return top;
            }
            double y;
            if(node.Children.Count==0||state.Folded.Contains(node.Id))
            {
                y=row;row+=Height+12;
            }
            else
            {
                double first=Place(Nodes[node.Children[0]]),last=first;
                foreach(int child in node.Children.Skip(1))last=Place(Nodes[child]);
                y=(first+last)/2;
            }
            centers[node.Id]=new(node.Depth*(Width+44)+delta.X,y+delta.Y);
            return y;
        }
        Place(Nodes[0]);return centers;
    }
}
