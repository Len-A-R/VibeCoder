namespace VibeCoder;

// Folder keeps the project's path restriction if a subdirectory of a checkout is open.
// Root is the actual working tree used for repository-wide commands.
internal sealed record GitRepository(string Folder,string Root,string Name)
{
    internal static async Task<List<GitRepository>> Discover(string project,CancellationToken cancel)
    {
        project=Path.TrimEndingDirectorySeparator(Path.GetFullPath(project));
        static bool Marker(string path)=>Path.Exists(Path.Combine(path,".git"));
        static async Task<string> RootOf(string path,CancellationToken token)
        {
            var top=await MainWindow.GitRead(path,token,"rev-parse","--show-toplevel");
            return Path.TrimEndingDirectorySeparator(Path.GetFullPath(top.TrimEnd('\r','\n')));
        }

        for(var dir=new DirectoryInfo(project);dir!=null;dir=dir.Parent)
        {
            cancel.ThrowIfCancellationRequested();
            if(!Marker(dir.FullName))continue;
            var top=await RootOf(project,cancel);
            return [new(project,top,new DirectoryInfo(top).Name)];
        }

        var pending=new Queue<string>();
        pending.Enqueue(project);
        var options=new EnumerationOptions{IgnoreInaccessible=true,AttributesToSkip=FileAttributes.System|FileAttributes.ReparsePoint};
        var found=new List<GitRepository>();
        while(pending.TryDequeue(out var parent))
        {
            cancel.ThrowIfCancellationRequested();
            try
            {
                foreach(var path in Directory.EnumerateDirectories(parent,"*",options))
                {
                    cancel.ThrowIfCancellationRequested();
                    var name=Path.GetFileName(path);
                    if(name.Equals(".git",StringComparison.OrdinalIgnoreCase)||name.Equals(".agent-work",StringComparison.OrdinalIgnoreCase))continue;
                    if(!Marker(path)){pending.Enqueue(path);continue;}
                    // Stop at repository boundaries. Nested submodules belong to that repository.
                    try
                    {
                        var root=await RootOf(path,cancel);
                        if(MainWindow.SameFolder(root,path))
                            found.Add(new(path,root,Path.GetRelativePath(project,path).Replace('\\','/')));
                    }
                    catch(IOException){/* A broken .git file must not hide sibling repositories. */}
                }
            }
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){}
        }
        return found.OrderBy(r=>r.Name,StringComparer.OrdinalIgnoreCase).ToList();
    }

    internal static int ChangedFiles(MainWindow.GitStatus status)=>
        status.Changes.Select(f=>f.Path).Distinct(StringComparer.Ordinal).Count();
}
