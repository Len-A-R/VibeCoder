using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Documents;
using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using W=System.Windows.Documents;
using Block=System.Windows.Documents.Block;
using Inline=System.Windows.Documents.Inline;

namespace VibeCoder;

// The active FlowDocument is never reconstructed as the user types. Only the backing Markdown changes.
internal sealed partial class MarkdownView
{
    internal sealed record CodeStyle(string Language);
    sealed record ImageReference(string Title,string Url,int Offset=-1);
    sealed record LinkReference(string Url,bool Image);
    readonly Dictionary<Block,(string Original,string Canonical)> originals=[];
    internal bool VisualEditing {get;private set;}
    static readonly string Backtick=new((char)96,1);

    internal void LoadEditable(string source)
    {
        VisualEditing=true;
        IsReadOnly=false;IsUndoEnabled=false;
        IsReadOnlyCaretVisible=true;CaretBrush=Paint("Ink");
        originals.Clear();
        ShowMarkdown(source);
        RememberBlocks(source,Markdown.Parse(source,Pipeline),Document.Blocks);
        IsUndoEnabled=true;
    }

    void RememberBlocks(string source,MarkdownDocument parsed,BlockCollection blocks)
    {
        if(parsed.Count!=blocks.Count)return;
        int index=0;
        foreach(Block block in blocks)
        {
            var md=parsed[index++];
            if(md.Span.Start>=0&&md.Span.End<source.Length&&md.Span.Length>0)
                originals[block]=(source.Substring(md.Span.Start,md.Span.Length),WriteBlock(block));
        }
    }

    internal string ToMarkdown()
    {
        var lines=new List<string>();
        foreach(Block block in Document.Blocks)
        {
            var value=WriteBlock(block);
            if(originals.TryGetValue(block,out var old)&&old.Canonical==value)value=old.Original;
            lines.Add(value);
        }
        return string.Join("\r\n\r\n",lines);
    }

    static string Marker(string text,string marker)
    {
        var trimmed=text.Trim();
        if(trimmed.Length==0)return text;
        int offset=text.Length-text.TrimStart().Length;
        return text[..offset]+marker+trimmed+marker+text[(offset+trimmed.Length)..];
    }
    static string CodeMarker(string value,bool block)
    {
        string fence=block?Backtick+Backtick+Backtick:Backtick;
        while(value.Contains(fence,StringComparison.Ordinal))fence+=Backtick;
        return fence;
    }
    static string ImageMarkup(ImageReference image)=>"!["+image.Title+"]("+image.Url+")";
    static string WriteInlines(InlineCollection list,bool strike=false,bool highlight=false)
    {
        var output=new StringBuilder();
        var group=new StringBuilder();
        (bool Bold,bool Italic,bool Strike,bool Highlight,bool Code) style=default;
        void Flush()
        {
            if(group.Length==0)return;
            var text=group.ToString();group.Clear();
            if(style.Code)text=Marker(text,CodeMarker(text,false));
            else
            {
                text=text.Replace(@"\",@"\\").Replace("*",@"\*").Replace(Backtick,@"\"+Backtick)
                    .Replace("[",@"\[").Replace("]",@"\]").Replace("~~",@"\~\~");
                if(style.Bold)text=Marker(text,"**");
                if(style.Italic)text=Marker(text,"*");
                if(style.Strike)text=Marker(text,"~~");
                if(style.Highlight)text=Marker(text,"==");
            }
            output.Append(text);
        }
        foreach(Inline inline in list)
        {
            if(inline.Tag is ImageReference lost){Flush();output.Append(ImageMarkup(lost));continue;}
            if(inline is InlineUIContainer {Child:Image {Tag:string url} picture})
            {
                Flush();
                output.Append(ImageMarkup(new ImageReference(System.Windows.Automation.AutomationProperties.GetName(picture),url)));
                continue;
            }
            bool through=strike||inline.TextDecorations?.Any(x=>x.Location==TextDecorationLocation.Strikethrough)==true;
            bool marked=highlight||inline.Background==Paint("Tint");
            if(inline is Run run)
            {
                var current=(run.FontWeight.ToOpenTypeWeight()>=700,run.FontStyle==FontStyles.Italic,through,marked,
                    run.FontFamily.Source==Mono.Source);
                if(style!=current){Flush();style=current;}
                group.Append(run.Text);continue;
            }
            Flush();
            if(inline is LineBreak){output.Append("  \r\n");continue;}
            if(inline is not Span span)continue;
            var content=WriteInlines(span.Inlines,through,marked);
            var link=span.Tag as LinkReference;
            var href=link?.Url??(span as Hyperlink)?.NavigateUri?.OriginalString;
            if(href!=null)
            {
                if(link?.Image==true)output.Append('!');
                output.Append('[').Append(content).Append("](").Append(href.Replace(" ","%20")).Append(')');
            }
            else output.Append(content);
        }
        Flush();return output.ToString();
    }

    static string WriteBlocks(BlockCollection blocks)=>string.Join("\r\n\r\n",blocks.Cast<Block>().Select(WriteBlock));
    static string Quote(string text)=>"> "+text.ReplaceLineEndings("\r\n> ");
    static string WriteBlock(Block block)
    {
        switch(block)
        {
            case Paragraph p:
                var plain=new TextRange(p.ContentStart,p.ContentEnd).Text;
                if(p.Tag is CodeStyle code)
                {
                    var fence=CodeMarker(plain,true);
                    return fence+code.Language+"\r\n"+plain+"\r\n"+fence;
                }
                if(p.Tag is "rule"&&plain.Length==0)return "---";
                var text=WriteInlines(p.Inlines);
                if(p.Tag is int level)return new string('#',Math.Clamp(level,1,6))+" "+text;
                if(p.Tag is "quote")return Quote(text);
                if(text.StartsWith("☐")||text.StartsWith("☑"))
                    return (p.Parent is ListItem?"":"- ")+(text[0]=='☑'?"[x] ":"[ ] ")+text[1..].TrimStart();
                return text;
            case Section section:return Quote(WriteBlocks(section.Blocks));
            case W.List list:
                int number=list.StartIndex;
                var entries=new List<string>();
                foreach(ListItem item in list.ListItems)
                {
                    var prefix=list.MarkerStyle==TextMarkerStyle.Decimal?number++ +". ":"- ";
                    var lines=item.Blocks.Cast<Block>().Select(WriteBlock);
                    entries.Add(prefix+string.Join("\r\n",lines).ReplaceLineEndings("\r\n"+new string(' ',prefix.Length)));
                }
                return string.Join("\r\n",entries);
            case W.Table table:
                var rows=new List<string>();
                foreach(var row in table.RowGroups.Cast<TableRowGroup>().SelectMany(g=>g.Rows.Cast<TableRow>()))
                {
                    var cells=row.Cells.Cast<TableCell>().Select(c=>WriteBlocks(c.Blocks).Replace("|",@"\|").ReplaceLineEndings(" ")).ToList();
                    rows.Add("| "+string.Join(" | ",cells)+" |");
                    if(rows.Count==1)rows.Add("| "+string.Join(" | ",cells.Select(_=>"---"))+" |");
                }
                return string.Join("\r\n",rows);
            default:return new TextRange(block.ContentStart,block.ContentEnd).Text;
        }
    }
}
