using System.Diagnostics;
using System.Text;

namespace VibeCoder;

internal static class GitClient
{
    internal enum GitGroup { Conflict, Staged, Working, Untracked }
    internal record GitChange(GitGroup Group,char Code,string Path,string? From=null);
    internal sealed record MergeMessage(string Parents,string Subject,string Body)
    {
        public string Text=>Body.Length==0?Subject:Subject+"\n\n"+Body;
    }
    internal record GitStatus(string Branch,List<GitChange> Changes,bool Truncated,string Head,string Tracking,string Index,MergeMessage? Merge=null);

    // MERGE_MSG can survive other Git operations. Only use it with a live MERGE_HEAD
    // from this worktree, including when .git is a pointer to a separate directory.
    internal static MergeMessage? ReadMergeMessage(string directory)
    {
        string Read(string name)
        {
            var file=new FileInfo(Path.Combine(directory,name));
            if(!file.Exists||file.Length>1024*1024||file.Attributes.HasFlag(FileAttributes.ReparsePoint))return "";
            return File.ReadAllText(file.FullName,Encoding.UTF8).ReplaceLineEndings("\n").TrimEnd();
        }
        try
        {
            var parents=Read("MERGE_HEAD");
            if(parents=="")return null;
            var text=Read("MERGE_MSG").TrimStart('\n');
            int split=text.IndexOf('\n');
            return split<0?new(parents,text,""):new(parents,text[..split],text[(split+1)..].TrimStart('\n'));
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException){return null;}
    }

    internal static async Task<GitStatus> ReadGitStatus(string folder,CancellationToken cancel,string? gitDir=null)
    {
        var output=await GitRead(folder,cancel,"status","--porcelain=v2","--branch","-z","--untracked-files=all","--",".");
        var records=output.Split('\0');
        var branch="HEAD";var head="";var upstream="";var ahead="";
        var index=new StringBuilder();
        var changes=new List<GitChange>();
        // Only consume complete NUL-terminated records. GitRead limits the size of its output.
        for(int i=0;i<records.Length-1;i++)
        {
            var line=records[i];
            if(line.StartsWith("# branch.oid ")){head=line[13..];continue;}
            if(line.StartsWith("# branch.upstream ")){upstream=line[18..];continue;}
            if(line.StartsWith("# branch.ab ")){ahead=line[12..].Replace("+","↑").Replace("-","↓");continue;}
            if(line.StartsWith("# branch.head ")){branch=line[14..];continue;}
            if(line.StartsWith("? ")){changes.Add(new(GitGroup.Untracked,'?',line[2..]));continue;}
            // Porcelain v2 has a fixed number of fields before the unescaped path.
            int count=line[0] switch{'1'=>9,'2'=>10,'u'=>11,_=>0};
            if(count==0)continue;
            var parts=line.Split(' ',count);
            var path=parts[^1];
            var xy=parts[1];
            if(line[0]=='u'){changes.Add(new(GitGroup.Conflict,'U',path));continue;}
            string? from=null;
            if(line[0]=='2')
            {
                if(++i>=records.Length-1)break;
                from=records[i];
            }
            if(xy[0]!='.')
            {
                changes.Add(new(GitGroup.Staged,xy[0],path,xy[0] is 'R' or 'C'?from:null));
                index.Append(parts[4]).Append(' ').Append(parts[7]).Append(' ').Append(path).Append('\0');
            }
            if(xy[1]!='.')changes.Add(new(GitGroup.Working,xy[1],path,xy[1] is 'R' or 'C'?from:null));
        }
        return new(branch=="(detached)"?"HEAD без ветки":branch,changes,records[^1].Length>0,
            head=="(initial)"?"":head,(upstream+"  "+ahead).Trim(),index.ToString(),gitDir==null?null:ReadMergeMessage(gitDir));
    }

    internal static Task<string> GitRead(string folder,CancellationToken cancel,params string[] command)=>
        GitRun(folder,cancel,null,false,command);

    internal static Task<string> GitRun(string folder,CancellationToken cancel,string? input,bool diffExit,params string[] command)=>
        GitProcess(folder,cancel,input,diffExit,null,command);

    internal static ProcessStartInfo GitStartInfo(string folder,params string[] command)=>GitStartInfo(GitConfig.Current,folder,command);
    static ProcessStartInfo GitStartInfo(GitConfig config,string folder,string[] command)
    {
        var info=new ProcessStartInfo(config.Program)
        {
            WorkingDirectory=folder,CreateNoWindow=true,UseShellExecute=false,
            RedirectStandardOutput=true,RedirectStandardError=true,
            StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8
        };
        config.Apply(info);
        foreach(var arg in new[]{"--no-pager","--no-optional-locks","-c","core.quotepath=false","-c","color.ui=false"}.Concat(command))
            info.ArgumentList.Add(arg);
        return info;
    }

    internal static Task<string> GitProcess(string folder,CancellationToken cancel,string? input,bool diffExit,
        Action<ProcessStartInfo>? configure,params string[] command)=>
        RunConfigured(GitConfig.Current,folder,cancel,input,diffExit,configure,command);

    internal static Task<string> GitWith(GitConfig config,string folder,CancellationToken cancel,params string[] command)=>
        RunConfigured(config,folder,cancel,null,false,null,command);

    static async Task<string> RunConfigured(GitConfig config,string folder,CancellationToken cancel,string? input,bool diffExit,
        Action<ProcessStartInfo>? configure,string[] command)
    {
        cancel.ThrowIfCancellationRequested();
        var info=GitStartInfo(config,folder,command);
        if(input!=null){info.RedirectStandardInput=true;info.StandardInputEncoding=new UTF8Encoding(false);}
        configure?.Invoke(info);
        using var process=Process.Start(info)!;
        using var registration=cancel.Register(()=>{try{if(!process.HasExited)process.Kill(true);}catch(InvalidOperationException){}});
        var stderr=process.StandardError.ReadToEndAsync(cancel);
        var write=WriteInput();
        async Task WriteInput()
        {
            if(input==null)return;
            using var stream=process.StandardInput;
            await stream.WriteAsync(input.AsMemory(),cancel);
        }
        var output=new StringBuilder();var chunk=new char[4096];
        int n;
        while((n=await process.StandardOutput.ReadAsync(chunk.AsMemory(),cancel))!=0)
            if(output.Length<1_000_000)output.Append(chunk,0,n);
        await process.WaitForExitAsync(cancel);
        var error=await stderr;
        try{await write;}catch(IOException) when(process.ExitCode!=0){}
        if(process.ExitCode!=0&&!(diffExit&&process.ExitCode==1))throw new IOException(error.Contains("not a git repository")?"В выбранной папке нет репозитория Git.":error);
        if(output.Length>=1_000_000)output.AppendLine("\nПоказан первый миллион символов.");
        return output.ToString();
    }
}
