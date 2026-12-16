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
    public static async Task<List<GitCommit>> Read(string folder,GitTarget? target,int skip,CancellationToken cancel)
    {
        var raw=await MainWindow.GitRead(folder,cancel,"log","--topo-order","--decorate=full","--no-show-signature",
            "--format=%H%x00%P%x00%at%x00%an%x00%D%x00%s","-z","--skip="+Math.Max(0,skip-1),"--max-count="+(Batch+(skip>0?2:1)),
            target?.Revision??"--all","--");
        var fields=raw.Split('\0');
        var result=new List<GitCommit>();
        for(int i=0;i+6<fields.Length;i+=6)
        {
            result.Add(new(fields[i],fields[i+1].Split(' ',StringSplitOptions.RemoveEmptyEntries),
                DateTimeOffset.FromUnixTimeSeconds(long.Parse(fields[i+2])).LocalDateTime,fields[i+3],GitLabels.Parse(fields[i+4]),fields[i+5]));
        }
        if(fields[^1]!="")throw new IOException("Слишком большой объём данных в истории Git.");
        return result;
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
