namespace VibeCoder;

internal record GitTarget(string Name,string Revision);
internal record GitLine(int From,int To,int Color,bool FromCommit);
internal record GitLabels(string Local,string Remote,string Details,bool IsHead,bool Compact)
{
    public static GitLabels Parse(string decorations)
    {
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
    public int Position {get;init;}
    public string ShortHash=>Hash[..8];
    public string Date=>Time.ToString("dd.MM.yy  HH:mm");
    public string Description=>$"{Subject}\n{Author}  ·  {Time:g}\n{Hash}"+(Labels.Details==""?"":"\n"+Labels.Details);
    public bool IsHead=>Labels.IsHead;
    public bool IsMerge=>Parents.Length>1;
    public int Lane {get;set;}
    public int Color {get;set;}
    public bool FromAbove {get;set;}
    public List<GitLine> Lines {get;}=[];
    public int Width {get;set;}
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
    // Stream one record per subject, retaining only this page and one look-ahead match.
    // Position is the offset in the unfiltered log so "More" can check for moved refs.
    public static async Task<List<GitCommit>> Read(string folder,GitTarget? target,int skip,string filter,CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        int position=Math.Max(0,skip-1),limit=Batch+(skip>0?2:1);
        List<string> args=["log","--topo-order","--decorate=full","--no-show-signature","--no-notes",
            "--format=%H%x00%P%x00%at%x00%an%x00%D%x00%s","--skip="+position];
        if(filter.Length==0)args.Add("--max-count="+limit);
        args.AddRange([target?.Revision??"--all","--"]);
        var info=MainWindow.GitStartInfo(folder,args.ToArray());
        var words=filter.Split(' ',StringSplitOptions.RemoveEmptyEntries);
        var result=new List<GitCommit>();
        using var process=System.Diagnostics.Process.Start(info)!;
        var stderr=process.StandardError.ReadToEndAsync();
        try
        {
            while(await process.StandardOutput.ReadLineAsync(cancel) is {} line)
            {
                cancel.ThrowIfCancellationRequested();
                int index=position++;
                var fields=line.Split('\0',6);
                if(fields.Length!=6)throw new IOException("Некорректная запись в истории Git.");
                if(words.Length>0&&!words.All(word=>fields[0].Contains(word,StringComparison.OrdinalIgnoreCase)||
                    fields[3].Contains(word,StringComparison.OrdinalIgnoreCase)||fields[4].Contains(word,StringComparison.OrdinalIgnoreCase)||
                    fields[5].Contains(word,StringComparison.OrdinalIgnoreCase)))continue;
                result.Add(new GitCommit(fields[0],fields[1].Split(' ',StringSplitOptions.RemoveEmptyEntries),
                    DateTimeOffset.FromUnixTimeSeconds(long.Parse(fields[2])).LocalDateTime,fields[3],GitLabels.Parse(fields[4]),fields[5])
                    {Position=index});
                if(result.Count==limit)break;
            }
        }
        finally
        {
            if(!process.HasExited&&(cancel.IsCancellationRequested||result.Count==limit&&filter.Length>0))
                try{process.Kill();}catch(InvalidOperationException){}
        }
        await process.WaitForExitAsync(cancel);
        var error=await stderr;
        if(process.ExitCode!=0&&result.Count<limit)throw new IOException(error.Contains("not a git repository")?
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
