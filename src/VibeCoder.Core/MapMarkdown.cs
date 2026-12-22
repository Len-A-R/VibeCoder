using Markdig;
using Markdig.Syntax;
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
public sealed record TopicMarkdown(string Source,string Text,TopicRun[] Runs);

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
        return ParseTitle(Regex.Replace(source[from..(to+1)].Trim(),@"\s+"," "));
    }

    // Only inline Markdown is interpreted here. A title like "1. Plan" must never
    // create list items or alter the topology of a manually edited map.
    public static TopicMarkdown? ParseTitle(string title)
    {
        if(title.IndexOfAny(['*','_','~','+','=','`','[','<','&','\\',':'])<0)return null;
        if(Markdown.Parse("x "+title,Pipeline).FirstOrDefault() is not ParagraphBlock {Inline:{} root})return null;
        var runs=new List<TopicRun>();
        var output=new StringBuilder();
        void Append(string text,TopicMark mark,string? url)
        {
            if(output.Length==0&&text.StartsWith("x ",StringComparison.Ordinal))text=text[2..];
            if(text.Length==0)return;
            output.Append(text);runs.Add(new(text,mark,url));
        }
        void Visit(ContainerInline container,TopicMark mark,string? url)
        {
            foreach(var inline in container)
                switch(inline)
                {
                    case LiteralInline s:Append(s.Content.ToString(),mark,url);break;
                    case HtmlEntityInline entity:Append(entity.Transcoded.ToString(),mark,url);break;
                    case CodeInline code:Append(code.Content,mark|TopicMark.Code,url);break;
                    case LineBreakInline:Append(" ",mark,url);break;
                    case EmphasisInline em:
                        var extra=em.DelimiterChar switch{
                            '~'=>TopicMark.Strike,'+'=>TopicMark.Underline,'='=>TopicMark.Highlight,
                            _=>(em.DelimiterCount>=2?TopicMark.Bold:0)|(em.DelimiterCount%2==1?TopicMark.Italic:0)};
                        Visit(em,mark|extra,url);break;
                    case LinkInline link:Visit(link,mark|TopicMark.Underline,link.Url);break;
                    case AutolinkInline auto:Append(auto.Url,mark|TopicMark.Underline,auto.Url);break;
                    case ContainerInline nested:Visit(nested,mark,url);break;
                }
        }
        Visit(root,0,null);
        var plain=output.ToString();
        return string.IsNullOrWhiteSpace(plain)||plain==title&&runs.All(x=>x.Mark==0)?null:new(title,plain,runs.ToArray());
    }
}
