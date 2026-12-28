using Markdig;
using Markdig.Syntax;
using Markdig.Extensions.Tables;
using Markdig.Extensions.TaskLists;
using Markdig.Syntax.Inlines;
using System.Text;
using System.Text.RegularExpressions;

namespace VibeCoder;

[Flags]
public enum TopicMark { None=0,Bold=1,Italic=2,Code=4,Strike=8,Underline=16,Highlight=32 }
public sealed record TopicRun(string Text,TopicMark Mark=0,string? Url=null)
{
    [System.Text.Json.Serialization.JsonIgnore] public SourceLink? ProjectLink {get;init;}
}
// Cell ranges refer to the formatted runs. Text remains a searchable plain-text fallback.
public readonly record struct TopicCell(int Start,int Count);
public sealed record TopicTableRow(bool Header,TopicCell[] Cells);
public enum TopicAlignment { Left,Center,Right }
public sealed record TopicTable(int Start,int End,TopicTableRow[] Rows,TopicAlignment[] Alignment);
public sealed record TopicMarkdown(string Source,string Text,TopicRun[] Runs)
{
    public TopicTable[] Tables {get;init;}=[];
}

public sealed partial class AnswerMap
{
    static TopicMarkdown? CaptionForBlock(string source,Block block)
    {
        if(block is Markdig.Extensions.Tables.TableRow row)
        {
            var cells=row.OfType<Markdig.Extensions.Tables.TableCell>().Select(cell=>
                string.Join(" ",cell.OfType<LeafBlock>().Select(leaf=>CaptionForBlock(source,leaf)?.Source??Plain(leaf))));
            return ParseTitle(string.Join(" · ",cells));
        }
        if(block is not LeafBlock {Inline:{FirstChild:{} first,LastChild:{} last}})return null;
        int from=first.Span.Start,to=last.Span.End;
        if(from<0||to<from||to>=source.Length)return null;
        return ParseTitle(source[from..(to+1)].Trim());
    }

    // Blocks change only the contents of the card. They never create map nodes.
    public static TopicMarkdown? ParseTitle(string title)
    {
        if(title.IndexOfAny(['*','_','~','+','=','`','[','<','&','\\',':','#','>','-','\r','\n'])<0)return null;
        var source=title.ReplaceLineEndings("\n");
        var runs=new List<TopicRun>();
        var tables=new List<TopicTable>();
        var output=new StringBuilder();
        void Append(string text,TopicMark mark=0,string? url=null)
        {
            if(text.Length==0)return;
            output.Append(text);runs.Add(new(text,mark,url));
        }
        void Visit(ContainerInline container,TopicMark mark,string? url=null)
        {
            foreach(var inline in container)
                switch(inline)
                {
                    case LiteralInline s:
                        var literal=s.Content.ToString();
                        if(literal.Contains('<'))literal=Regex.Replace(literal,@"<br[ \t]*/?>","\n",RegexOptions.IgnoreCase);
                        Append(literal,mark,url);break;
                    case HtmlEntityInline entity:Append(entity.Transcoded.ToString(),mark,url);break;
                    case CodeInline code:Append(code.Content,mark|TopicMark.Code,url);break;
                    case LineBreakInline:Append("\n");break;
                    case TaskList task:Append(task.Checked?"[x] ":"[ ] ",mark|TopicMark.Bold);break;
                    case EmphasisInline em:
                        var extra=em.DelimiterChar switch{
                            '~'=>TopicMark.Strike,'+'=>TopicMark.Underline,'='=>TopicMark.Highlight,
                            _=>(em.DelimiterCount>=2?TopicMark.Bold:0)|(em.DelimiterCount%2==1?TopicMark.Italic:0)};
                        Visit(em,mark|extra,url);break;
                    case LinkInline link:Visit(link,mark|TopicMark.Underline,link.Url);break;
                    case AutolinkInline auto:Append(auto.Url,mark|TopicMark.Underline,auto.Url);break;
                    case ContainerInline nested:Visit(nested,mark,url);break;
                    default:Append(inline.ToString()??"",mark,url);break;
                }
        }
        int end=0;
        void Begin(Block block,string indent)
        {
            if(output.Length>0)
            {
                int gap=block.Span.Start>end&&block.Span.Start<=source.Length?
                    source.AsSpan(end,block.Span.Start-end).Count('\n'):1;
                Append(new string('\n',Math.Max(1,gap)));
            }
            Append(indent);
            end=Math.Clamp(block.Span.End+1,0,source.Length);
        }
        void Blocks(IEnumerable<Block> blocks,string indent="",string marker="",TopicMark mark=0)
        {
            foreach(var block in blocks)
            {
                switch(block)
                {
                    case ListBlock list:
                        if(!int.TryParse(list.OrderedStart,out int number))number=1;
                        foreach(var item in list.OfType<ListItemBlock>())
                        {
                            var bullet=list.IsOrdered?$"{number++}. ":
                                item.FirstOrDefault() is ParagraphBlock line&&line.Inline?.FirstChild is TaskList?"":"• ";
                            Blocks(item,indent,bullet,mark);
                        }
                        break;
                    case QuoteBlock quote:Blocks(quote,indent+"│ ",marker,mark|TopicMark.Italic);break;
                    case Table table:
                        Begin(table,indent+marker);
                        int start=runs.Count;
                        var rows=new List<TopicTableRow>();
                        foreach(var row in table.OfType<TableRow>())
                        {
                            if(rows.Count!=0)Append("\n");
                            var cells=new List<TopicCell>();
                            foreach(var cell in row.OfType<TableCell>())
                            {
                                if(cells.Count!=0)Append("  |  ");
                                int offset=runs.Count;
                                foreach(var leaf in cell.OfType<LeafBlock>())
                                    if(leaf.Inline!=null)Visit(leaf.Inline,row.IsHeader?mark|TopicMark.Bold:mark);
                                cells.Add(new(offset,runs.Count-offset));
                            }
                            rows.Add(new(row.IsHeader,cells.ToArray()));
                        }
                        var alignment=table.ColumnDefinitions.Select(column=>column.Alignment switch{
                            TableColumnAlign.Center=>TopicAlignment.Center,TableColumnAlign.Right=>TopicAlignment.Right,
                            _=>TopicAlignment.Left}).ToArray();
                        if(rows.Count>0)tables.Add(new(start,runs.Count,rows.ToArray(),alignment));
                        break;
                    case ThematicBreakBlock:Begin(block,indent+marker);Append("────────");break;
                    case CodeBlock code:
                        Begin(block,indent+marker);Append(code.Lines.ToString().ReplaceLineEndings("\n").TrimEnd('\n'),mark|TopicMark.Code);break;
                    case LeafBlock leaf when leaf.Inline!=null:
                        Begin(block,indent+marker);
                        Visit(leaf.Inline,block is HeadingBlock?mark|TopicMark.Bold:mark);
                        break;
                    case ContainerBlock children:Blocks(children,indent,marker,mark);break;
                }
                if(marker!=""){indent+="    ";marker="";}
            }
        }
        Blocks(Markdown.Parse(source,Pipeline));
        var plain=output.ToString();
        return string.IsNullOrWhiteSpace(plain)||plain==title&&!plain.Contains('\n')&&runs.All(x=>x.Mark==0)?null:new(title,plain,runs.ToArray()){Tables=tables.ToArray()};
    }
}
