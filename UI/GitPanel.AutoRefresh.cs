using System.Windows.Threading;
using static VibeCoder.MainWindow;

namespace VibeCoder;

internal partial class GitPanel
{
    readonly DispatcherTimer pulse=new(DispatcherPriority.Background){Interval=TimeSpan.FromMilliseconds(250)};
    readonly List<FileSystemWatcher> watchers=[];
    CancellationTokenSource? checking;
    Window? owner;
    long lastCheck,lastEdit;
    int pending;
    const int FilesChanged=1,PreviewChanged=2,RefsChanged=4;
    volatile string? previewPath;
    bool watchFailed;
    internal event Action<GitStatus,bool>? StatusChanged;

    void Watch(string[] directories)
    {
        StopWatching();
        if(!IsVisible||lifetime.IsCancellationRequested)return;
        // A linked worktree may keep its index and shared refs outside the working directory.
        var paths=directories.Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        foreach(var path in paths)
        {
            if(path!=paths[0]&&path.StartsWith(Path.TrimEndingDirectorySeparator(paths[0])+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
                continue;
            try
            {
                var watcher=new FileSystemWatcher(path)
                {
                    IncludeSubdirectories=true,
                    NotifyFilter=NotifyFilters.FileName|NotifyFilters.DirectoryName|NotifyFilters.LastWrite|NotifyFilters.Size
                };
                watchers.Add(watcher);
                void FileEvent(object sender,FileSystemEventArgs e)
                {
                    var name=e.Name??"";
                    var meta=path!=paths[0];
                    if(name.StartsWith(".git\\",StringComparison.OrdinalIgnoreCase)){name=name[5..];meta=true;}
                    if(meta)
                    {
                        if(name.EndsWith(".lock",StringComparison.OrdinalIgnoreCase))return;
                        if(name is "index" or "MERGE_HEAD" or "MERGE_MSG")Schedule(FilesChanged);
                        else if(name is "HEAD" or "packed-refs" or "config"||name.StartsWith("refs\\",StringComparison.OrdinalIgnoreCase))
                            Schedule(RefsChanged);
                        return;
                    }
                    var selected=previewPath;
                    bool touched=string.Equals(e.FullPath,selected,StringComparison.OrdinalIgnoreCase)||
                        e is RenamedEventArgs moved&&string.Equals(moved.OldFullPath,selected,StringComparison.OrdinalIgnoreCase);
                    Schedule(touched?PreviewChanged:FilesChanged);
                }
                watcher.Created+=FileEvent;watcher.Deleted+=FileEvent;
                watcher.Renamed+=FileEvent;watcher.Changed+=FileEvent;
                watcher.Error+=(_,_)=>Schedule(PreviewChanged|RefsChanged);
                watcher.EnableRaisingEvents=true;
            }
            catch(Exception ex) when(ex is IOException or ArgumentException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
            {watchFailed=true;}
        }
        owner=Window.GetWindow(this);
        if(owner!=null)owner.Activated+=Activated;
        lastCheck=Environment.TickCount64;
        pulse.Start();
    }

    void Activated(object? sender,EventArgs e)=>Schedule(PreviewChanged);
    void StopWatching()
    {
        pulse.Stop();
        if(owner!=null)owner.Activated-=Activated;
        owner=null;
        foreach(var watcher in watchers)watcher.Dispose();
        watchers.Clear();watchFailed=false;
        Stop(ref checking);
        Interlocked.Exchange(ref pending,0);
    }

    // Watcher callbacks run off the UI thread. Merge bursts without queuing a dispatcher call per file.
    void Schedule(int what)
    {
        Interlocked.Exchange(ref lastEdit,Environment.TickCount64);
        Interlocked.Or(ref pending,what);
    }
    async void AutoCheck(object? sender,EventArgs e)
    {
        if(lifetime.IsCancellationRequested||!IsVisible){StopWatching();return;}
        if(busy||host.GitRunning||loading!=null||checking!=null)return;
        var now=Environment.TickCount64;
        bool fallback=now-lastCheck>=(watchFailed?2500:20000);
        if(!fallback&&(Volatile.Read(ref pending)==0||now-lastCheck<2000&&now-Interlocked.Read(ref lastEdit)<350))return;
        int reason=Interlocked.Exchange(ref pending,0);
        lastCheck=now;
        if(status==null){Reload();return;}
        var token=Begin(ref checking);
        try
        {
            var next=await Task.Run(()=>ReadGitStatus(root,token,gitDir),token);
            if(token.IsCancellationRequested)return;
            if(busy||host.GitRunning){Schedule(reason|PreviewChanged);return;}
            bool refs=next.Head!=status.Head||next.Branch!=status.Branch||next.Tracking!=status.Tracking||(reason&RefsChanged)!=0;
            bool list=next.Truncated!=status.Truncated||!next.Changes.SequenceEqual(status.Changes);
            bool content=next.Index!=status.Index||next.Head!=status.Head||fallback||(reason&PreviewChanged)!=0;
            SetStatus(next);
            if(list)BuildTrees(Selection,true);
            else if(content&&Selection!=null)Display(Selection,true);
            if(list||refs)StatusChanged?.Invoke(next,refs);
            UpdateButtons();
        }
        catch(Exception ex) when(ex is IOException or OperationCanceledException or System.ComponentModel.Win32Exception)
        {
            if(!token.IsCancellationRequested)Schedule(reason|PreviewChanged);
        }
        finally{if(!token.IsCancellationRequested)Stop(ref checking);}
    }

    void SetStatus(GitStatus next)
    {
        status=next;
        Branch.Text=(host.RepositoryLabel==""?"":host.RepositoryLabel+"   /   ")+status.Branch+(status.Tracking==""?"":"   ·   "+status.Tracking);
        Branch.ToolTip=root+"\n"+Branch.Text;
        if(Amend.IsChecked==true&&(amendHead!=status.Head||next.Merge!=null))RestoreDraft();
        UpdateMergeDraft(next.Merge);
        if(next.Truncated)Warn("Список файлов неполный. Операции со всем индексом отключены.");
    }
}
