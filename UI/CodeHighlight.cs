using System.Diagnostics;
using System.Windows.Documents;
using TextMateSharp.Grammars;
using TextMateSharp.Registry;

namespace VibeCoder;

internal static class CodeHighlight
{
    // One background worker owns the grammar registry. Only WPF Run creation touches the UI.
    static readonly TaskScheduler Worker=new ConcurrentExclusiveSchedulerPair(TaskScheduler.Default,1).ExclusiveScheduler;
    static readonly Lazy<RegistryOptions> Options=new(()=>new RegistryOptions(ThemeName.LightPlus));
    static readonly Lazy<Registry> Grammars=new(()=>new Registry(Options.Value));

    internal readonly record struct Token(int Start,int End,string Style);

    internal static string Language(string? hint,string source)
    {
        var tag=(hint??"").Trim().Trim('{','}').TrimStart('.').ToLowerInvariant();
        if(tag.StartsWith("language-"))tag=tag[9..];
        if(tag.Length==0)return Guess(source);
        return tag switch
        {
            "none" or "plain" or "plaintext" or "txt" or "text" or "nohighlight"=>"",
            "delphi" or "pas" or "objectpascal" or "dpr" or "dpk" or "pascalabc"=>"pascal",
            "cs" or "c#" or "c-sharp" or "dotnet"=>"csharp",
            "tsql" or "t-sql" or "mssql" or "postgres" or "pgsql" or "postgresql" or "mysql" or "sqlite" or "plsql" or "plpgsql"=>"sql",
            "py" or "python3"=>"python",
            "js" or "mjs" or "node"=>"javascript","ts"=>"typescript","jsx"=>"javascriptreact","tsx"=>"typescriptreact",
            "bash" or "sh" or "zsh" or "shell"=>"shellscript","ps1" or "pwsh" or "ps"=>"powershell",
            "cmd" or "batch"=>"bat","c++" or "cc" or "cxx" or "hpp"=>"cpp",
            "golang"=>"go","rs"=>"rust","rb"=>"ruby","fs" or "f#"=>"fsharp",
            "xaml" or "svg" or "csproj"=>"xml","htm"=>"html","yml"=>"yaml","md"=>"markdown",
            "patch"=>"diff","docker"=>"dockerfile",_=>tag
        };
    }

    // Only guess on unlabelled blocks with an identifiable first line.
    static string Guess(string code)
    {
        foreach(var raw in code.AsSpan().EnumerateLines())
        {
            var line=raw.TrimStart();
            if(line.IsEmpty||line.StartsWith("//")||line.StartsWith("--"))continue;
            var text=line[..Math.Min(100,line.Length)].ToString().ToLowerInvariant();
            return text switch
            {
                _ when text.StartsWith("select ")||text.StartsWith("insert into ")||text.StartsWith("update ")||
                    text.StartsWith("create table ")||text.StartsWith("delete from ")||text.StartsWith("alter table ")=>"sql",
                _ when text=="begin"||text.StartsWith("unit ")||text.StartsWith("uses ")||text.StartsWith("procedure ")||
                    text.StartsWith("program ")||text.StartsWith("writeln(")||text.Contains(" := ")=>"pascal",
                _ when text.StartsWith("using system")||text.StartsWith("namespace ")||text.StartsWith("console.writeline(")||
                    text.StartsWith("public static void ")||text.StartsWith("var ")&&text.Contains(" = new ")=>"csharp",
                _ when text.StartsWith("def ")||text.StartsWith("from ")&&text.Contains(" import ")||
                    text.StartsWith("print(")||text.StartsWith("import sys")=>"python",
                _ when text.StartsWith("console.log(")||text.StartsWith("const ")||text.StartsWith("let ")=>"javascript",
                _ when text.StartsWith("#!/bin/")=>"shellscript",
                _ when text.StartsWith("<?xml")=>"xml",
                _ when text.StartsWith("<!doctype html")=>"html",
                _ when text.StartsWith("{\"")||text=="{"&&code.AsSpan().TrimStart()[1..].TrimStart().StartsWith("\"")=>"json",
                _=>""
            };
        }
        return "";
    }

    static string? Style(List<string> scopes)
    {
        for(int i=scopes.Count-1;i>=1;i--)
        {
            var s=scopes[i];
            if(s.StartsWith("comment."))return "SyntaxComment";
            if(s.StartsWith("support.type.property-name")||s.StartsWith("entity.other.attribute-name"))return "SyntaxProperty";
            if(s.StartsWith("string.")||s.StartsWith("markup.inserted"))return "SyntaxString";
            if(s.StartsWith("constant.numeric"))return "SyntaxNumber";
            if(s.StartsWith("constant.")||s.StartsWith("markup.deleted"))return "SyntaxConstant";
            if(s.StartsWith("entity.name.function")||s.StartsWith("support.function"))return "SyntaxFunction";
            if(s.StartsWith("entity.name.type")||s.StartsWith("entity.name.class")||
                s.StartsWith("support.type")||s.StartsWith("support.class"))return "SyntaxType";
            if(s.StartsWith("keyword.operator"))return null;
            if(s.StartsWith("keyword.")||s.StartsWith("storage.")||s.StartsWith("entity.name.tag"))return "SyntaxKeyword";
            if(s.StartsWith("variable.parameter")||s.StartsWith("variable.language")||s.StartsWith("variable.other.readwrite"))return "SyntaxProperty";
        }
        return null;
    }

    static List<Token> Parse(string language,string source,CancellationToken cancel)
    {
        if(cancel.IsCancellationRequested)return [];
        var scope=Options.Value.GetScopeByLanguageId(language);
        if(string.IsNullOrEmpty(scope))return [];
        var grammar=Grammars.Value.LoadGrammar(scope);
        if(grammar==null)return [];
        var result=new List<Token>();
        IStateStack? stack=null;
        int offset=0;
        var clock=Stopwatch.StartNew();
        while(offset<source.Length)
        {
            if(cancel.IsCancellationRequested||clock.ElapsedMilliseconds>1800)return [];
            var end=source.IndexOf('\n',offset);
            if(end<0)end=source.Length;
            int length=end-offset;
            if(length>0&&source[end-1]=='\r')length--;
            if(length>12000)return [];
            // TextMate compiles patterns lazily. Its timeout returns an incomplete token array.
            var input=new LineText(source.AsMemory(offset,length));
            var line=grammar.TokenizeLine(input,stack,TimeSpan.FromMilliseconds(300));
            if(length>0&&line.Tokens.Length>0&&line.Tokens[^1].EndIndex<length&&!cancel.IsCancellationRequested)
                line=grammar.TokenizeLine(input,stack,TimeSpan.FromMilliseconds(600));
            stack=line.RuleStack;
            foreach(var token in line.Tokens)
            {
                if(Style(token.Scopes) is not {} style)continue;
                // TextMate may append a synthetic newline. Retain the exact source between tokens.
                int start=offset+Math.Clamp(token.StartIndex,0,length);
                int stop=offset+Math.Clamp(token.EndIndex,0,length);
                if(stop<=start)continue;
                if(result.Count>0)
                {
                    var previous=result[^1];
                    if(start<previous.End)continue;
                    if(start==previous.End&&previous.Style==style)
                    {
                        result[^1]=previous with {End=stop};
                        continue;
                    }
                }
                result.Add(new Token(start,stop,style));
                if(result.Count>5000)return [];
            }
            offset=end+1;
        }
        return result;
    }

    internal static async Task<List<Token>> Tokens(string text,string? hint,CancellationToken cancel)
    {
        if(text.Length==0||text.Length>100_000)return [];
        var language=Language(hint,text);
        if(language.Length==0)return [];
        try
        {
            return await Task.Factory.StartNew(()=>Parse(language,text,cancel),CancellationToken.None,
                TaskCreationOptions.DenyChildAttach,Worker);
        }
        catch(Exception ex) when(ex is not OutOfMemoryException)
        {
            // A grammar failure must never blank the rest of the response.
            Debug.WriteLine($"Highlighting {language}: {ex.Message}");
            return [];
        }
    }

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
