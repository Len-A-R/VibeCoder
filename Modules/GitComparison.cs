using System.Text;
using System.Text.RegularExpressions;
using static VibeCoder.MainWindow;

namespace VibeCoder;

internal sealed record DiffLine(int? Number,string Text,string Kind)
{
    internal List<CodeHighlight.Token>? Tokens;
}

internal readonly record struct DiffContext(int Before,int After)
{
    public const int Limit=999;
    public static readonly DiffContext Default=new(12,12);
    public bool Valid=>Before is >=0 and <=Limit&&After is >=0 and <=Limit;
}

internal sealed record DiffSource(string Root,string Path,string Before,string After,GitChange? Local=null,string? Commit=null);

internal sealed class GitComparison
{
    internal readonly List<DiffLine> Left=[],Right=[];
    internal readonly List<int> Blocks=[];
    internal string Patch {get;private init;}="";
    internal string Notice {get;private set;}="";
    internal int Added,Deleted;

    internal static async Task<GitComparison> Read(DiffSource source,DiffContext? context,CancellationToken cancel)
    {
        bool untracked=source.Local?.Group==GitGroup.Untracked;
        var extent=context is {} lines?Math.Max(lines.Before,lines.After):1_000_000;
        List<string> args=[source.Commit==null?"diff":"show","--no-ext-diff","--no-textconv","--no-color","--no-relative",
            "--output-indicator-old=-","--output-indicator-new=+","--output-indicator-context= ","--inter-hunk-context=0","-U"+extent];
        if(source.Commit!=null)
            args.AddRange(["--format=","--root","--diff-merges=first-parent","--no-show-signature","--no-renames",
                source.Commit,"--",":(top,literal)"+source.Path]);
        else if(untracked)args.AddRange(["--no-index","--","/dev/null",source.Path]);
        else if(source.Local is {} file)
        {
            if(file.Group==GitGroup.Staged)args.Add("--cached");
            if(file.Group==GitGroup.Conflict)args.Add("--ours");
            args.Add("--");
            if(file.From!=null)args.Add(":(top,literal)"+file.From);
            args.Add(":(top,literal)"+file.Path);
        }
        else throw new ArgumentException("Не задан источник сравнения.");
        var patch=await GitRun(source.Root,cancel,null,untracked,args.ToArray());
        var diff=Parse(patch,context);
        var language=Syntax(source.Path);
        if(language!="")
            await Task.WhenAll(Colorize(diff.Left,language,cancel),Colorize(diff.Right,language,cancel));
        return diff;
    }

    static async Task Colorize(List<DiffLine> lines,string language,CancellationToken cancel)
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

    internal static GitComparison Parse(string patch,DiffContext? context=null)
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
        return context is {} c&&c.Before!=c.After?result.TrimContext(c):result;
    }

    // Git's -U is symmetric. Keep the union of the requested windows in each hunk
    // and recompute line ranges, including empty sides of insertions and deletions.
    GitComparison TrimContext(DiffContext context)
    {
        var result=new GitComparison{Patch=Patch,Notice=Notice,Added=Added,Deleted=Deleted};
        for(int header=0;header<Left.Count;)
        {
            int begin=header+1,end=begin;
            while(end<Left.Count&&Left[end].Kind!="hunk")end++;
            var m=Regex.Match(Left[header].Text,@"^@@ -(\d+)(,0)?(?:,\d+)? \+(\d+)(,0)?");
            int old=int.Parse(m.Groups[1].Value)+(m.Groups[2].Success?1:0);
            int next=int.Parse(m.Groups[3].Value)+(m.Groups[4].Success?1:0);
            int position=begin;
            while(position<end)
            {
                int change=position;
                while(change<end&&Left[change].Kind=="context")change++;
                if(change==end)break;
                int start=Math.Max(position,change-context.Before);
                old+=start-position;next+=start-position;
                int finish=change;
                while(finish<end)
                {
                    while(finish<end&&Left[finish].Kind!="context")finish++;
                    int gap=finish;
                    while(gap<end&&Left[gap].Kind=="context")gap++;
                    if(gap==end||gap-finish>context.Before+context.After)
                    {
                        finish=Math.Min(end,finish+context.After);break;
                    }
                    finish=gap;
                }
                int leftCount=0,rightCount=0;
                for(int i=start;i<finish;i++)
                {
                    if(Left[i].Number!=null)leftCount++;
                    if(Right[i].Number!=null)rightCount++;
                }
                static string Range(int line,int count)=>count switch{0=>$"{line-1},0",1=>line.ToString(),_=>$"{line},{count}"};
                var heading=new DiffLine(null,$"@@ -{Range(old,leftCount)} +{Range(next,rightCount)} @@","hunk");
                result.Left.Add(heading);result.Right.Add(heading);
                for(int i=start;i<finish;i++)
                {
                    if(Left[i].Kind!="context"&&(i==start||Left[i-1].Kind=="context"))result.Blocks.Add(result.Left.Count);
                    result.Left.Add(Left[i]);result.Right.Add(Right[i]);
                }
                position=finish;old+=leftCount;next+=rightCount;
            }
            header=end;
        }
        return result;
    }
}
