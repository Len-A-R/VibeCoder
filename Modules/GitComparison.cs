using System.Text;
using System.Text.RegularExpressions;
using static VibeCoder.MainWindow;

namespace VibeCoder;

internal sealed record DiffLine(int? Number,string Text,string Kind)
{
    internal List<CodeHighlight.Token>? Tokens;
    // Character ranges that differ from the line on the other side, sorted and not overlapping.
    internal List<(int Start,int End)>? Changes;
}

internal sealed class GitComparison
{
    internal readonly List<DiffLine> Left=[],Right=[];
    internal readonly List<int> Blocks=[];
    internal string Patch {get;private init;}="";
    internal string Notice {get;private set;}="";
    internal int Added,Deleted;

    internal static async Task<GitComparison> Read(DiffSource source,int? context,GitEncoding encoding,CancellationToken cancel)
    {
        if(source.Pair!=null)
        {
            var result=Parse(source.Pair.Patch(context,cancel,encoding.CodePage));
            return await Highlight(result,source.Path,cancel);
        }
        bool untracked=source.Local?.Group==GitGroup.Untracked;
        var extent=context??1_000_000;
        List<string> args=[source.Commit==null?"diff":"show","--no-ext-diff","--no-textconv","--no-color","--no-relative",
            "--output-indicator-old=-","--output-indicator-new=+","--output-indicator-context= ","--inter-hunk-context=0","-U"+extent];
        if(source.Commit!=null)
            args.AddRange(["--format=","--root","--diff-merges=first-parent","--no-show-signature","--no-renames",
                source.Commit,"--",":(top,literal)"+source.Path]);
        else if(untracked)args.AddRange(["--no-index","--","/dev/null",source.Path]);
        else if(source.WorktreeBase!=null)args.AddRange(["--no-renames",source.WorktreeBase,"--",":(top,literal)"+source.Path]);
        else if(source.Local is {} file)
        {
            if(file.Group==GitGroup.Staged)args.Add("--cached");
            if(file.Group==GitGroup.Conflict)args.Add("--ours");
            args.Add("--");
            if(file.From!=null)args.Add(":(top,literal)"+file.From);
            args.Add(":(top,literal)"+file.Path);
        }
        else throw new ArgumentException("Не задан источник сравнения.");
        var patch=encoding.CodePage==65001?await GitRun(source.Root,cancel,null,untracked,args.ToArray()):
            encoding.DecodePatch(await GitProcess(source.Root,cancel,null,untracked,
                info=>info.StandardOutputEncoding=Encoding.Latin1,args.ToArray()));
        return await Highlight(Parse(patch),source.Path,cancel);
    }

    static async Task<GitComparison> Highlight(GitComparison diff,string path,CancellationToken cancel)
    {
        var language=Syntax(path);
        if(language!="")
            await Task.WhenAll(Colorize(diff.Left,language,cancel),Colorize(diff.Right,language,cancel));
        return diff;
    }

    internal static async Task Colorize(List<DiffLine> lines,string language,CancellationToken cancel)
    {
        var source=new StringBuilder();
        foreach(var line in lines)
        {
            if(line.Number!=null)source.Append(line.Text).Append('\n');
            if(source.Length>100_000)return;
        }
        var tokens=await CodeHighlight.Tokens(source.ToString(),language,cancel);
        int start=0,i=0;
        foreach(var line in lines)
        {
            if(line.Number==null)continue;
            int end=start+line.Text.Length;
            while(i<tokens.Count&&tokens[i].Start<end)
            {
                var t=tokens[i++];
                (line.Tokens??=[]).Add(new(t.Start-start,t.End-start,t.Style));
            }
            start=end+1;
        }
    }

    internal static GitComparison Parse(string patch)
    {
        var result=new GitComparison{Patch=patch};
        var removed=new List<DiffLine>();var added=new List<DiffLine>();
        var gap=new DiffLine(null,"","gap");
        int oldNo=0,newNo=0;
        bool inside=false;
        void Flush()
        {
            if(removed.Count+added.Count==0)return;
            result.Blocks.Add(result.Left.Count);
            result.Deleted+=removed.Count;result.Added+=added.Count;
            for(int i=0;i<Math.Min(removed.Count,added.Count);i++)
                LineChanges.Mark(removed[i],added[i]);
            for(int i=0;i<Math.Max(removed.Count,added.Count);i++)
            {
                result.Left.Add(i<removed.Count?removed[i]:gap);
                result.Right.Add(i<added.Count?added[i]:gap);
            }
            removed.Clear();added.Clear();
        }
        foreach(var raw in patch.Split('\n'))
        {
            var line=raw.TrimEnd('\r');
            if(line.StartsWith("@@ "))
            {
                Flush();
                var m=Regex.Match(line,@"^@@ -(\d+)(?:,\d+)? \+(\d+)(?:,\d+)? @@");
                if(!m.Success)continue;
                oldNo=int.Parse(m.Groups[1].Value);newNo=int.Parse(m.Groups[2].Value);inside=true;
                var hunk=new DiffLine(null,line,"hunk");
                result.Left.Add(hunk);result.Right.Add(hunk);
                continue;
            }
            if(line.StartsWith("diff --git ")){Flush();inside=false;}
            if(!inside||line.Length==0)continue;
            switch(line[0])
            {
                case '-':removed.Add(new(oldNo++,line[1..],"old"));break;
                case '+':added.Add(new(newNo++,line[1..],"new"));break;
                case ' ':
                    Flush();result.Left.Add(new(oldNo++,line[1..],"context"));
                    result.Right.Add(new(newNo++,line[1..],"context"));break;
            }
        }
        Flush();
        if(result.Left.Count==0)
            result.Notice=patch.Contains("Binary files ")?"Двоичный файл. Построчное сравнение недоступно.":
                patch==""?"Нет текстовых изменений.":patch.Trim();
        return result;
    }
}

// Finds the words that differ between a removed line and the added line shown opposite it.
internal static class LineChanges
{
    const int MaxCells=250_000;

    internal static void Mark(DiffLine before,DiffLine after)
    {
        if(before.Text==after.Text||before.Text.Length+after.Text.Length>20_000)return;
        var a=Split(before.Text);var b=Split(after.Text);
        // Common start and end are cheap to skip and keep the table small.
        int head=0;
        while(head<a.Count&&head<b.Count&&Same(before.Text,a[head],after.Text,b[head]))head++;
        int tail=0;
        while(tail<a.Count-head&&tail<b.Count-head&&Same(before.Text,a[^(tail+1)],after.Text,b[^(tail+1)]))tail++;
        var keepA=new bool[a.Count];var keepB=new bool[b.Count];
        for(int i=0;i<head;i++)keepA[i]=keepB[i]=true;
        for(int i=1;i<=tail;i++)keepA[^i]=keepB[^i]=true;
        int n=a.Count-head-tail,m=b.Count-head-tail;
        if(n>0&&m>0&&(long)n*m<=MaxCells)
        {
            var table=new int[n+1,m+1];
            for(int i=n-1;i>=0;i--)
                for(int j=m-1;j>=0;j--)
                    table[i,j]=Same(before.Text,a[head+i],after.Text,b[head+j])?table[i+1,j+1]+1:Math.Max(table[i+1,j],table[i,j+1]);
            for(int i=0,j=0;i<n&&j<m;)
            {
                if(Same(before.Text,a[head+i],after.Text,b[head+j])){keepA[head+i]=keepB[head+j]=true;i++;j++;}
                else if(table[i+1,j]>=table[i,j+1])i++;
                else j++;
            }
        }
        // Lines with little in common are simply different: the line colour already says so.
        int common=Visible(before.Text,a,keepA,true);
        if(common*10<Math.Max(Visible(before.Text,a,keepA,false),Visible(after.Text,b,keepB,false))*3)return;
        before.Changes=Ranges(before.Text,a,keepA);
        after.Changes=Ranges(after.Text,b,keepB);
    }

    // Words, runs of spaces and single punctuation characters.
    static List<(int Start,int End)> Split(string text)
    {
        var parts=new List<(int,int)>();
        for(int i=0;i<text.Length;)
        {
            int start=i;
            if(char.IsLetterOrDigit(text[i])||text[i]=='_')while(i<text.Length&&(char.IsLetterOrDigit(text[i])||text[i]=='_'))i++;
            else if(char.IsWhiteSpace(text[i]))while(i<text.Length&&char.IsWhiteSpace(text[i]))i++;
            else i+=char.IsHighSurrogate(text[i])&&i+1<text.Length?2:1;
            parts.Add((start,i));
        }
        return parts;
    }
    static bool Same(string x,(int Start,int End) p,string y,(int Start,int End) q)=>
        x.AsSpan(p.Start,p.End-p.Start).SequenceEqual(y.AsSpan(q.Start,q.End-q.Start));
    static int Visible(string text,List<(int Start,int End)> parts,bool[] keep,bool kept)
    {
        int count=0;
        for(int i=0;i<parts.Count;i++)
            if(!kept||keep[i])
                for(int c=parts[i].Start;c<parts[i].End;c++)
                    if(!char.IsWhiteSpace(text[c]))count++;
        return count;
    }
    static List<(int Start,int End)>? Ranges(string text,List<(int Start,int End)> parts,bool[] keep)
    {
        var ranges=new List<(int Start,int End)>();
        for(int i=0;i<parts.Count;i++)
        {
            if(keep[i])
            {
                // A single space between two changed words belongs to the change.
                bool bridge=ranges.Count>0&&ranges[^1].End==parts[i].Start&&i+1<parts.Count&&!keep[i+1]&&
                    text.AsSpan(parts[i].Start,parts[i].End-parts[i].Start).IsWhiteSpace();
                if(!bridge)continue;
            }
            if(ranges.Count>0&&ranges[^1].End==parts[i].Start)ranges[^1]=(ranges[^1].Start,parts[i].End);
            else ranges.Add(parts[i]);
        }
        return ranges.Count>0?ranges:null;
    }
}
