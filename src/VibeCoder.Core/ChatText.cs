using System.Text.RegularExpressions;
using System.Runtime.CompilerServices;
using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace VibeCoder;

public static partial class ChatText
{
    // Older builds stored all streamed public updates and the final reply in one entry.
    // A view-only offset must not change the stored message or the identity of the record.
    sealed record Boundary(int Start);
    static readonly ConditionalWeakTable<Entry,Boundary> recovered=new();
    internal static void Remember(Entry entry,int start)=>recovered.GetValue(entry,_=>new Boundary(start));
    internal static int Offset(Entry entry)
    {
        int start=entry.AnswerStart;
        if(start==0&&recovered.TryGetValue(entry,out var known))start=known.Start;
        return start>0&&start<entry.Text.Length?start:0;
    }

    [GeneratedRegex(""":{1,2}codex-file-citation\{(?:[^"{}\\\r\n]|\\.|"(?:[^"\\\r\n]|\\.)*")*\}""",
        RegexOptions.CultureInvariant|RegexOptions.NonBacktracking)]
    private static partial Regex FileCitation();

    static readonly MarkdownPipeline Locations=new MarkdownPipelineBuilder().UsePreciseSourceLocation().DisableHtml().Build();
    public static string Clean(string text)
    {
        if(!text.Contains(":codex-file-citation{",StringComparison.Ordinal))return text;
        var literal=Markdown.Parse(text,Locations).Descendants().Where(n=>n is CodeBlock or CodeInline)
            .Select(n=>n.Span).ToArray();
        return FileCitation().Replace(text,m=>literal.Any(s=>s.Start<=m.Index&&s.End>=m.Index)?m.Value:"").Trim();
    }
    internal static string Answer(Entry entry)
    {
        if(entry.Role!="Codex"&&entry.AnswerStart==0)return AsyncQuestions.Display(entry);
        int cut=Offset(entry);
        return Clean(AsyncQuestions.Display(cut==0?entry:entry with {Text=entry.Text[cut..]}));
    }
    internal static string Progress(Entry entry)
    {
        if(entry.Commentary)return Clean(entry.Text);
        int cut=Offset(entry);
        return cut>0?Clean(entry.Text[..cut].Trim()):"";
    }
    // Attach a preview to the leaf that mentions it. Extracted Markdown images
    // sit between blocks and belong after the preceding paragraph or heading.
    public static Dictionary<Block,List<T>> PictureBlocks<T>(MarkdownDocument document,
        IEnumerable<(T File,int Reference,int Removed)> pictures,int length)
    {
        Dictionary<Block,List<T>> result=[];
        var ordered=pictures.Where(p=>p.Reference>=0||p.Removed>=0)
            .OrderBy(p=>p.Reference>=0?p.Reference:p.Removed).ToArray();
        if(ordered.Length==0)return result;
        var leaves=document.Descendants<LeafBlock>().Where(b=>b.Inline!=null).ToArray();
        bool strip=ordered.Count(p=>p.Removed>=length)>1;
        int i=-1;
        foreach(var (file,reference,removed) in ordered)
        {
            int at=reference>=0?reference:removed-1;
            // Keep a trailing group of attachments together as a thumbnail strip.
            if(reference<0&&removed>=length&&strip)continue;
            while(i+1<leaves.Length&&leaves[i+1].Span.Start<=at)i++;
            if(reference>=0&&(i<0||at>leaves[i].Span.End))continue;
            Block anchor=i<0?document:leaves[i];
            if(!result.TryGetValue(anchor,out var list))result[anchor]=list=[];
            list.Add(file);
        }
        return result;
    }

    public static bool ImageReview(string text)=>text is "Просмотр снимков" or "Просмотр изображений"||
        text.StartsWith("Просмотр изображения · ",StringComparison.Ordinal)||
        text.StartsWith("Просмотр изображений · ",StringComparison.Ordinal)||
        text.StartsWith("Просмотр снимков\n",StringComparison.Ordinal);

    public static string ActionTitle(string text)
    {
        var line=text.AsSpan(0,Math.Min(text.Length,1024)).Trim();
        int shell=line.IndexOf(" -Command ",StringComparison.OrdinalIgnoreCase);
        if(shell>=0)line=line[(shell+10)..].TrimStart().TrimStart('"');
        int end=line.IndexOfAny('\r','\n');
        if(end>=0)line=line[..end];
        return line.ToString().Short(160);
    }

    public static double? TokenFraction(string usage)
    {
        var match=Regex.Match(usage,@"^\s*(\d+)\s*/\s*(\d+)\b");
        return match.Success&&long.TryParse(match.Groups[1].Value,out long count)&&
            long.TryParse(match.Groups[2].Value,out long size)&&size>0?Math.Min(1d,(double)count/size):null;
    }
}
