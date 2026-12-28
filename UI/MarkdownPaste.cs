using System.Text.RegularExpressions;
using System.Windows.Documents;
using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using Block=System.Windows.Documents.Block;

namespace VibeCoder;

internal sealed partial class MarkdownView
{
    // Older visual pastes went through one WPF paragraph per source line. The
    // serializer then inserted a blank line after every row and escaped markup.
    // Only repair a uniform double-spaced fragment with a recognizable table.
    internal static string NoteMarkdown(string text)
    {
        if(!text.Contains('|')||!text.Contains("---"))return text;
        var normalized=text.ReplaceLineEndings("\n");
        var lines=normalized.Split('\n');
        if(lines.Length<5)return text;
        bool Row(int i)=>i>=0&&i<lines.Length&&lines[i].Trim() is {Length:>2} row&&row.StartsWith('|')&&row.EndsWith('|');
        bool Blank(int i)=>string.IsNullOrWhiteSpace(lines[i]);
        var skipped=new HashSet<int>();
        char fence='\0';
        for(int i=0;i<lines.Length;i++)
        {
            string line=lines[i].Trim();
            if(line.StartsWith("```")||line.StartsWith("~~~"))
            {
                if(fence=='\0')fence=line[0];else if(fence==line[0])fence='\0';
                continue;
            }
            if(fence!='\0'||!Row(i-2)||!Row(i+2)||!Blank(i-1)||!Blank(i+1)||
                !Regex.IsMatch(line,@"^\|(?:\s*:?-{3,}:?\s*\|)+$"))continue;
            skipped.Add(i-1);
            while(i+2<lines.Length&&Blank(i+1)&&Row(i+2)){skipped.Add(i+1);i+=2;}
        }
        if(skipped.Count==0)return text;
        if(!normalized.Contains("```")&&!normalized.Contains("~~~")&&Enumerable.Range(0,lines.Length/2).All(i=>Blank(2*i+1)))
        {
            var restored=string.Join("\n",lines.Where((_,i)=>i%2==0));
            if(restored.Contains(@"\*\*")||restored.Contains(@"\`\`\`"))
                restored=Regex.Replace(restored,@"\\([*`\[\]~\\])","$1");
            return restored;
        }
        return string.Join("\n",lines.Where((_,i)=>!skipped.Contains(i)));
    }

    internal bool PasteMarkdown(string text)
    {
        if(!VisualEditing||IsReadOnly||text.Length==0||CaretPosition.Paragraph?.Tag is CodeStyle)return false;
        string source=NoteMarkdown(text.Replace("\r\r\n","\r\n")).ReplaceLineEndings("\r\n");
        var parsed=Markdown.Parse(source,Pipeline);
        if(parsed.Count==0)return false;
        bool simple=parsed is [ParagraphBlock];
        if(simple&&!source.Contains('\n')&&!parsed.Descendants().Any(n=>n is EmphasisInline or CodeInline or LinkInline or AutolinkInline))
            return false;

        // Render before changing the selection. Move the resulting blocks into
        // the existing document so paste is a single undoable edit.
        var fragment=new FlowDocument();
        AddBlocks(fragment.Blocks,parsed);
        if(fragment.Blocks.Count==0)return false;
        using(DeclareChangeBlock())
        {
            if(!Selection.IsEmpty)Selection.Text="";
            var current=CaretPosition.Paragraph;
            if(simple&&current!=null&&fragment.Blocks.FirstBlock is Paragraph paragraph&&
                (!new TextRange(current.ContentStart,current.ContentEnd).IsEmpty||current.Parent!=Document))
            {
                var span=new Span(new Run(),CaretPosition);
                while(paragraph.Inlines.FirstInline is {} inline)
                {
                    paragraph.Inlines.Remove(inline);span.Inlines.Add(inline);
                }
                CaretPosition=span.ElementEnd.GetInsertionPosition(LogicalDirection.Forward)!;
            }
            else
            {
                RememberBlocks(source,parsed,fragment.Blocks);
                var rest=current==null?null:CaretPosition.InsertParagraphBreak().Paragraph;
                var blocks=rest?.SiblingBlocks??Document.Blocks;
                Block? last=null;
                while(fragment.Blocks.FirstBlock is {} block)
                {
                    fragment.Blocks.Remove(block);
                    if(rest==null)blocks.Add(block);else blocks.InsertBefore(rest,block);
                    last=block;
                }
                static bool Empty(Paragraph p)=>!p.Inlines.OfType<InlineUIContainer>().Any()&&new TextRange(p.ContentStart,p.ContentEnd).IsEmpty;
                if(current!=null&&rest!=null&&current.Parent==rest.Parent&&Empty(current))blocks.Remove(current);
                if(last is Paragraph tail&&rest!=null&&Empty(rest))
                {
                    blocks.Remove(rest);
                    CaretPosition=tail.ContentEnd;
                }
                else if(rest!=null)CaretPosition=rest.ContentStart.GetInsertionPosition(LogicalDirection.Forward)!;
            }
        }
        CaretPosition.Paragraph?.BringIntoView();
        return true;
    }
}
