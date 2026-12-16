using static VibeCoder.MainWindow;

namespace VibeCoder;

internal sealed record GitTool(string Path="",string Arguments="")
{
    internal string Command(bool merge)
    {
        GitConfig.RequireFile(Path,"Внешняя программа",true);
        if(!System.IO.Path.GetExtension(Path).Equals(".exe",StringComparison.OrdinalIgnoreCase))
            throw new IOException("Выберите исполняемый файл .exe.");
        var args=Arguments.Split(' ',StringSplitOptions.RemoveEmptyEntries);
        if(!args.Contains("$LOCAL")||!args.Contains("$REMOTE")||merge&&!args.Contains("$MERGED"))
            throw new IOException("Нужны аргументы $LOCAL и $REMOTE"+(merge?", а также $MERGED.":"."));
        string Argument(string arg)
        {
            if(arg is "$LOCAL" or "$REMOTE"||merge&&arg is "$BASE" or "$MERGED")return "\""+arg+"\"";
            if(arg.Contains('$')||arg.Any(char.IsControl))throw new IOException("Неизвестная переменная внешнего инструмента.");
            return GitConfig.Quote(arg);
        }
        // Git interprets *.cmd via its shell. Only known placeholders may expand.
        return GitConfig.Quote(Path.Replace('\\','/'))+" "+string.Join(" ",args.Select(Argument));
    }

    internal async Task Compare(DiffSource source,CancellationToken cancel)
    {
        List<string> args=["-c","difftool.vibecoder.cmd="+Command(false),"difftool","--tool=vibecoder","--no-prompt","--trust-exit-code"];
        bool untracked=source.Local?.Group==GitGroup.Untracked;
        if(untracked)args.AddRange(["--no-index","--","/dev/null",source.Path]);
        else
        {
            if(source.Commit!=null)
            {
                string parents=(await GitRead(source.Root,cancel,"show","-s","--format=%P","--no-show-signature",source.Commit,"--")).Trim();
                string before=parents.Length==0?(await GitRun(source.Root,cancel,"",false,"hash-object","-t","tree","--stdin")).Trim():parents.Split(' ')[0];
                args.AddRange([before,source.Commit]);
            }
            else if(source.WorktreeBase!=null)args.Add(source.WorktreeBase);
            else if(source.Local?.Group==GitGroup.Staged)args.Add("--cached");
            else if(source.Local?.Group==GitGroup.Conflict)args.Add("--ours");
            args.Add("--");
            if(source.Local?.From is {} old)args.Add(":(top,literal)"+old);
            args.Add(":(top,literal)"+source.Path);
        }
        await GitRun(source.Root,cancel,null,untracked,args.ToArray());
    }

    internal async Task Resolve(string root,string path,CancellationToken cancel)
    {
        var stages=await GitRead(root,cancel,"ls-files","-u","-z","--",":(top,literal)"+path);
        if(stages.Length==0)throw new IOException("Файл больше не содержит конфликта.");
        await GitRun(root,cancel,"",false,"-c","mergetool.vibecoder.cmd="+Command(true),
            "-c","mergetool.vibecoder.trustExitCode=true","-c","mergetool.keepBackup=true",
            "mergetool","--no-prompt","--tool=vibecoder","--",":(top,literal)"+path);
    }
}
