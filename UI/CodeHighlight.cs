using System.Windows.Documents;

namespace VibeCoder;

internal static partial class CodeHighlight
{
    public static async Task Apply(Paragraph paragraph,string text,string? hint,CancellationToken cancel)
    {
        var tokens=await Tokens(text,hint,cancel);
        if(tokens.Count==0||cancel.IsCancellationRequested)return;
        var runs=new List<Run>();
        int cursor=0;
        foreach(var token in tokens)
        {
            if(token.Start>cursor)runs.Add(new Run(text[cursor..token.Start]));
            runs.Add(new Run(text[token.Start..token.End]){Foreground=Paint(token.Style)});
            cursor=token.End;
        }
        if(cursor<text.Length)runs.Add(new Run(text[cursor..]));
        paragraph.Inlines.Clear();
        paragraph.Inlines.AddRange(runs);
    }
}
