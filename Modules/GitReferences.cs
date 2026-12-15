namespace VibeCoder;

public partial class MainWindow
{
    sealed record GitRefs(List<GitTarget> Branches,List<GitTarget> Remotes,List<GitTarget> Tags,
        List<GitTarget> Stashes,string[] Servers,List<string> Modules,bool Truncated,
        Dictionary<string,string> Upstreams,Dictionary<string,GitTracking> Tracking,bool Rebasing,bool Merging);

    static async Task<GitRefs> ReadGitRefs(string folder,CancellationToken cancel)
    {
        var upstreams=new Dictionary<string,string>();
        var tracking=new Dictionary<string,GitTracking>();
        var raw=await GitTracking.ReadRefs(folder,cancel,false);
        List<GitTarget> branches=[],remotes=[],tags=[],stashes=[];
        foreach(var line in raw.Split('\n',StringSplitOptions.RemoveEmptyEntries))
        {
            var fields=line.TrimEnd('\r').Split('\0');
            if(fields.Length!=5||fields[1]!="")continue;
            var name=fields[0];
            if(name.StartsWith("refs/heads/"))
            {
                branches.Add(new(name[11..],name));
                if(fields[2]!="")upstreams[name[11..]]=fields[2];
                if(GitTracking.Parse(name[11..],fields[2],fields[3]) is {} info)
                    tracking[info.Local]=info;
            }
            if(name.StartsWith("refs/remotes/"))remotes.Add(new(name[13..],name));
            if(name.StartsWith("refs/tags/"))tags.Add(new(name[10..],name));
        }
        var servers=(await GitRead(folder,cancel,"remote")).Split(['\r','\n'],StringSplitOptions.RemoveEmptyEntries);
        var stash=await GitRead(folder,cancel,"stash","list","--format=%H%x00%gd%x00%gs");
        foreach(var line in stash.Split('\n',StringSplitOptions.RemoveEmptyEntries))
        {
            var fields=line.Split('\0',3);
            if(fields.Length==3)stashes.Add(new(fields[1]+"  "+fields[2],fields[0]));
        }

        List<string> modules=[];
        var root=(await GitRead(folder,cancel,"rev-parse","--show-toplevel")).TrimEnd('\r','\n');
        var file=Path.Combine(root,".gitmodules");
        if(File.Exists(file))
        {
            var config=await GitRead(root,cancel,"config","--file",file,"--no-includes","-z","--list");
            foreach(var pair in config.Split('\0'))
            {
                var parts=pair.Split('\n',2);
                if(parts.Length!=2||!parts[0].StartsWith("submodule.")||!parts[0].EndsWith(".path"))continue;
                var full=Path.GetFullPath(parts[1],root);
                if(full.StartsWith(Path.TrimEndingDirectorySeparator(Path.GetFullPath(root))+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
                    modules.Add(full);
            }
        }
        var gitPath=(await GitRead(root,cancel,"rev-parse","--absolute-git-dir")).TrimEnd('\r','\n');
        return new(branches,remotes,tags,stashes,servers,modules,raw.Length>=1_000_000||stash.Length>=1_000_000,upstreams,tracking,
            Directory.Exists(Path.Combine(gitPath,"rebase-merge"))||Directory.Exists(Path.Combine(gitPath,"rebase-apply")),
            File.Exists(Path.Combine(gitPath,"MERGE_HEAD")));
    }
}
