using System.Text;
using System.Text.RegularExpressions;
using static VibeCoder.MainWindow;

namespace VibeCoder;

internal sealed record DiffLine(int? Number,string Text,string Kind)
{
    internal List<CodeHighlight.Token>? Tokens;
}

internal sealed record DiffSource(string Root,string Path,string Before,string After,GitChange? Local=null,string? Commit=null,string? WorktreeBase=null)
{
    internal string EncodingKey=>GitEncoding.Key(Root,Path);
}

internal sealed record GitEncoding(string Label,int CodePage)
{
    internal static readonly GitEncoding[] All=[new("UTF-8",65001),new("WIN-1251",1251),new("DOS-866",866),
        new("KOI8-R",20866),new("WIN-1252",1252),new("ISO-8859-1",28591)];
    static GitEncoding()=>Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    internal static string Key(string folder,string path)=>"git/codepage/"+folder.ToUpperInvariant()+"/"+path;
    public override string ToString()=>Label;
    internal Encoding Charset=>Encoding.GetEncoding(CodePage);

    // Git writes path metadata in UTF-8 but copies the original file bytes into each hunk.
    internal string DecodePatch(string data)
    {
        int hunk=data.IndexOf("\n@@ ",StringComparison.Ordinal);
        if(hunk<0)return Encoding.UTF8.GetString(Encoding.Latin1.GetBytes(data));
        var bytes=Encoding.Latin1.GetBytes(data);
        return Encoding.UTF8.GetString(bytes,0,hunk)+Charset.GetString(bytes,hunk,bytes.Length-hunk);
    }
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
        var diff=Parse(patch);
        var language=Syntax(source.Path);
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
