using static VibeCoder.MainWindow;

namespace VibeCoder;

internal record GitTracking(string Local,string Remote,int Ahead,int Behind)
{
    public string Caption=>$"{Local}  ↔  {Remote}";
    public string Hint=>$"{Caption}\nОпережение: {Ahead}   ·   Отставание: {Behind}\nПо последним полученным данным Git (Fetch).";
    public string? Badge=>(Ahead,Behind) switch
    {
        (0,0)=>null,(0,_)=>"↓"+Behind,(_,0)=>"↑"+Ahead,_=>$"↑{Ahead}  ↓{Behind}"
    };

    internal static GitTracking? Parse(string name,string upstream,string track)
    {
        if(!upstream.StartsWith("refs/remotes/",StringComparison.Ordinal)||track=="gone")return null;
        int ahead=0,behind=0;
        foreach(var part in track.Split(", ",StringSplitOptions.RemoveEmptyEntries))
        {
            var fields=part.Split(' ',2);
            if(fields.Length!=2||!int.TryParse(fields[1],out int count))return null;
            if(fields[0]=="ahead")ahead=count;
            else if(fields[0]=="behind")behind=count;
            else return null;
        }
        return new(name,upstream[13..],ahead,behind);
    }

    // One Git traversal for all local branches, including commits outside the displayed page.
    internal static Task<string> ReadRefs(string folder,CancellationToken cancel,bool localsOnly)
    {
        List<string> args=["for-each-ref","--sort=-creatordate",
            "--format=%(refname)%00%(symref)%00%(upstream)%00%(upstream:track,nobracket)%00%(HEAD)","refs/heads"];
        if(!localsOnly)args.AddRange(["refs/remotes","refs/tags"]);
        return GitProcess(folder,cancel,null,false,info=>{
            info.Environment["LC_ALL"]="C";
            info.Environment["LANGUAGE"]="C";
        },args.ToArray());
    }

    internal static async Task<GitTracking?> ForGraph(string folder,GitTarget? target,CancellationToken cancel)
    {
        if(target!=null&&!target.Revision.StartsWith("refs/heads/")&&!target.Revision.StartsWith("refs/remotes/"))return null;
        var raw=await ReadRefs(folder,cancel,true);
        GitTracking? match=null;
        foreach(var line in raw.Split('\n',StringSplitOptions.RemoveEmptyEntries))
        {
            var fields=line.TrimEnd('\r').Split('\0');
            if(fields.Length!=5||fields[1]!=""||!fields[0].StartsWith("refs/heads/"))continue;
            var current=fields[4]=="*";
            if(target==null&&!current)continue;
            if(target!=null&&target.Revision!=fields[0]&&target.Revision!=fields[2])continue;
            var candidate=Parse(fields[0][11..],fields[2],fields[3]);
            if(current||target?.Revision==fields[0])return candidate;
            match??=candidate;
        }
        return match;
    }
}
