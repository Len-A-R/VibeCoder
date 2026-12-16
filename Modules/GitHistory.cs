namespace VibeCoder;

internal record GitTarget(string Name,string Revision);
internal record GitLine(int From,int To,int Color,bool FromCommit);
internal record GitLabels(string Local,string Remote,string Details,bool IsHead,bool Compact)
{
    static readonly GitLabels Empty=new("","","",false,false);
    public static GitLabels Parse(string decorations)
    {
        if(decorations.Length==0)return Empty;
        List<string> local=[],remote=[],other=[];
        bool head=false;
        // Full ref names distinguish a local branch named origin/x from a remote-tracking ref.
        foreach(var name in decorations.Split(", ",StringSplitOptions.RemoveEmptyEntries))
        {
            if(name.StartsWith("HEAD -> refs/heads/")){head=true;local.Insert(0,name[19..]);}
            else if(name=="HEAD"){head=true;local.Insert(0,name);}
            else if(name.StartsWith("refs/heads/"))local.Add(name[11..]);
            else if(name.StartsWith("refs/remotes/"))remote.Add(name[13..]);
            else if(name.StartsWith("tag: refs/tags/"))other.Add("◆ "+name[15..]);
            else other.Add(name=="refs/stash"?"stash":name);
        }
        if(remote.Count>1)remote.RemoveAll(n=>n.EndsWith("/HEAD",StringComparison.Ordinal));
        var details=string.Join(", ",local.Concat(remote).Concat(other));
        bool compact=remote.Count==1&&local.Contains(remote[0][(remote[0].IndexOf('/')+1)..]);
        return new(string.Join(", ",local.Concat(other)),string.Join(", ",remote),details,head,compact);
    }
}

internal record GitCommit(string Hash,string[] Parents,DateTime Time,string Author,GitLabels Labels,string Subject)
{
    public string ShortHash {get;}=Hash[..8];
    public string Date {get;}=Time.ToString("dd.MM.yy  HH:mm");
    internal bool Matches(string query)
    {
        const StringComparison comparison=StringComparison.OrdinalIgnoreCase;
        return Subject.Contains(query,comparison)||Author.Contains(query,comparison)||ShortHash.Contains(query,comparison)||
            (query.Length>ShortHash.Length&&Hash.StartsWith(query,comparison))||
            Labels.Details.Contains(query,comparison)||Date.Contains(query,comparison)||
            (query.Contains(' ')&&Date.Replace("  "," ").Contains(query,comparison));
    }
    internal GitCommit WithoutLanes()=>new(Hash,Parents,Time,Author,Labels,Subject);
    public string Description=>$"{Subject}\n{Author}  ·  {Time:g}\n{Hash}"+(Labels.Details==""?"":"\n"+Labels.Details);
    public bool IsHead=>Labels.IsHead;
    public bool IsMerge=>Parents.Length>1;
    public int Lane {get;set;}
    public int Color {get;set;}
    public bool FromAbove {get;set;}
    public List<GitLine> Lines {get;}=[];
    public int Width {get;set;}=30;
}

// Each active lane ends at a parent that has not been visited yet.
// Keep the first parent's colour and join existing lanes at shared parents.
internal sealed class GitLanes
{
    readonly List<(string Hash,int Color)> lanes=[];
    int nextColor;
    public void Add(GitCommit row)
    {
        int position=lanes.FindIndex(l=>l.Hash==row.Hash);
        row.FromAbove=position>=0;
        row.Lane=position<0?lanes.Count:position;
        row.Color=position<0?nextColor++:lanes[position].Color;
        int previous=lanes.Count;
        if(position>=0)lanes.RemoveAt(position);
        int insert=row.Lane;
        foreach(var parent in row.Parents)
            if(!lanes.Any(l=>l.Hash==parent))
                lanes.Insert(insert++,(parent,parent==row.Parents[0]?row.Color:nextColor++));
        for(int i=0;i<previous;i++)
        {
            if(i==position)continue;
            int to=i<row.Lane?i:insert+i-row.Lane-1;
            row.Lines.Add(new(i,to,lanes[to].Color,false));
        }
        foreach(var parent in row.Parents)
        {
            var target=lanes.FindIndex(l=>l.Hash==parent);
            row.Lines.Add(new(row.Lane,target,lanes[target].Color,true));
        }
        row.Width=Math.Max(4,Math.Max(row.Lane+1,Math.Max(previous,lanes.Count)))*14+8;
    }
}

internal static class GitHistory
{
    public const int Batch=200;
    // A normal page includes one overlap and one look-ahead. For a live filter, read
    // the selected history once, to EOF, even when more than a page matches.
    internal static async Task<List<GitCommit>> Read(string folder,GitTarget? target,int skip,CancellationToken cancel,bool all=false)
    {
        cancel.ThrowIfCancellationRequested();
        List<string> args=["log","--topo-order","--decorate=full","--no-show-signature","--no-notes",
            "--format=%H%x00%P%x00%at%x00%an%x00%D%x00%s","--skip="+Math.Max(0,skip-1)];
        if(!all)args.Add("--max-count="+(Batch+(skip>0?2:1)));
        args.AddRange([target?.Revision??"--all","--"]);
        var result=new List<GitCommit>();
        using var process=System.Diagnostics.Process.Start(MainWindow.GitStartInfo(folder,args.ToArray()))!;
        // On Windows git.exe may launch another process that owns the redirected pipes.
        using var registration=cancel.Register(()=>{try{if(!process.HasExited)process.Kill(true);}catch(InvalidOperationException){}});
        var stderr=process.StandardError.ReadToEndAsync(cancel);
        while(await process.StandardOutput.ReadLineAsync(cancel) is {} line)
        {
            cancel.ThrowIfCancellationRequested();
            var fields=line.Split('\0',6);
            if(fields.Length!=6)throw new IOException("Некорректная запись в истории Git.");
            result.Add(new GitCommit(fields[0],fields[1].Split(' ',StringSplitOptions.RemoveEmptyEntries),
                DateTimeOffset.FromUnixTimeSeconds(long.Parse(fields[2])).LocalDateTime,fields[3],GitLabels.Parse(fields[4]),fields[5]));
        }
        await process.WaitForExitAsync(cancel);
        var error=await stderr;
        if(process.ExitCode!=0)throw new IOException(error.Contains("not a git repository")?
            "В выбранной папке нет репозитория Git.":error);
        return result;
    }

    internal static async Task<List<GitEntry>> Entries(string folder,string id,string prefix,CancellationToken cancel)
    {
        var records=(await MainWindow.GitRead(folder,cancel,"ls-tree","--full-tree","-z",id)).Split('\0');
        if(records[^1]!="")throw new IOException("Слишком много объектов в этом каталоге.");
        var result=new List<GitEntry>();
        foreach(var record in records)
        {
            if(record.Length==0)continue;
            var tab=record.IndexOf('\t');
            var metadata=record[..tab].Split(' ');
            var name=record[(tab+1)..];
            result.Add(new GitEntry(metadata[1],metadata[2],name,prefix+name));
        }
        return result.OrderByDescending(x=>x.Kind=="tree").ThenBy(x=>x.Name,StringComparer.OrdinalIgnoreCase).ToList();
    }

    internal static async Task<string> Snapshot(string folder,GitEntry entry,GitEncoding encoding,CancellationToken cancel)
    {
        if(entry.Kind!="blob")throw new IOException("Подмодуль Git  ·  "+entry.Hash);
        var size=await MainWindow.GitRead(folder,cancel,"cat-file","-s",entry.Hash);
        if(!long.TryParse(size.Trim(),out var length)||length>=1_000_000)
            throw new IOException("Просмотр доступен для файлов размером меньше 1 МБ.");
        var text=await MainWindow.GitProcess(folder,cancel,null,false,
            info=>info.StandardOutputEncoding=encoding.Charset,"cat-file","blob",entry.Hash);
        if(text.Contains('\0'))throw new IOException("Двоичный файл. Просмотр текста недоступен.");
        return text;
    }

    internal static async Task<List<GitFile>> Worktree(string root,string hash,CancellationToken cancel)
    {
        var tracked=await MainWindow.GitRead(root,cancel,"diff","--name-status","--no-renames","--no-relative",
            "--no-ext-diff","--no-textconv","-z",hash,"--");
        var others=await MainWindow.GitRead(root,cancel,"ls-files","--others","--exclude-standard","-z");
        if(tracked.Length>=1_000_000||others.Length>=1_000_000)throw new IOException("Слишком много файлов для сравнения.");
        var fields=tracked.Split('\0');
        var result=new List<GitFile>();
        for(int i=0;i+2<fields.Length;i+=2)result.Add(new(fields[i],fields[i+1]));
        var existing=result.Select(x=>x.Path).ToHashSet(StringComparer.Ordinal);
        foreach(var path in others.Split('\0',StringSplitOptions.RemoveEmptyEntries))
            if(!existing.Contains(path))result.Add(new("?",path));
        return result.OrderBy(x=>x.Path,StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static async Task<(string Message,List<GitFile> Files)> Details(string folder,string hash,CancellationToken cancel)
    {
        var raw=await MainWindow.GitRead(folder,cancel,"show","--no-ext-diff","--no-textconv","--no-show-signature",
            "--format=%B%x00","--root","--no-relative","--diff-merges=first-parent","--name-status","--no-renames","-z",hash,"--");
        var parts=raw.Split('\0');
        List<GitFile> files=[];
        for(int i=2;i+2<parts.Length;i+=2)
            files.Add(new(parts[i].Trim(),parts[i+1]));
        return (parts[0].TrimEnd()+(parts[^1]!=""?"\nСписок файлов показан не полностью.":""),files);
    }
}
internal record GitFile(string Code,string Path);
internal sealed record GitEntry(string Kind,string Hash,string Name,string Path);
