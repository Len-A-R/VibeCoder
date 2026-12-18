using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;

namespace VibeCoder;

internal sealed record CommitHeader(GitCommit Commit,string Subject,string Body)
{
    public string Initial=>Commit.Author.Length==0?"•":Commit.Author[..1].ToUpperInvariant();
    public string Stamp=>Commit.Time.ToString("dd.MM.yyyy  HH:mm");
    public string ParentLabel=>Commit.Parents.Length==0?"Первый коммит":"Родители   "+string.Join("   ",Commit.Parents.Select(h=>h[..8]));
}

internal sealed class CommitChange(GitFile file,ImageSource icon,InlineDiff request) : ObservableObject
{
    public GitFile File=>file;
    public ImageSource Icon=>icon;
    public InlineDiff Request=>request;
    bool expanded;
    public bool Expanded {get=>expanded;set=>SetProperty(ref expanded,value);}
}

internal partial class GitCommitDetails : UserControl
{
    MainWindow host=null!;
    readonly List<CommitChange> files=[];
    readonly List<CommitChange> localFiles=[];
    bool local;
    internal IReadOnlyList<CommitChange> Files=>files;
    internal CommitHeader? Header {get;private set;}
    internal event Action? ToggleSize;
    bool changingAll;
    int expandedCount;

    public GitCommitDetails()
    {
        InitializeComponent();
        TreeEncoding.ItemsSource=GitEncoding.All;
        SelectTab(CommitTab);
        SizeChanged+=(_,_)=>Count.Visibility=ActualWidth<548?Visibility.Collapsed:Visibility.Visible;
    }
    internal void Initialize(MainWindow owner,CancellationToken cancel)
    {
        host=owner;lifetime=cancel;
        Diff.Initialize(host,cancel);
        InitializeMenus();
    }

    internal void Clear(string message)
    {
        Header=null;
        ResetTree();
        Overview.ItemsSource=null;
        if(local)SelectTab(ChangesTab);
        FileList.ItemsSource=null;
        localFiles.Clear();LocalTab.Visibility=Visibility.Collapsed;
        files.Clear();expandedCount=0;Count.Text="";
        Diff.Message("");
        State.Text=message;
        UpdateAction();
    }
    internal void Show(string folder,GitCommit commit,string message,List<GitFile> changed,CancellationToken cancel)
    {
        var parts=message.Split('\n',2);
        Header=new CommitHeader(commit,parts[0].TrimEnd(),parts.Length==2?parts[1].Trim():"");
        repository=folder;commitToken=cancel;
        string left=commit.Parents.Length==0?"До первого коммита":commit.Parents[0][..8]+(commit.IsMerge?" · первый родитель":"");
        foreach(var file in changed)
        {
            var source=new DiffSource(folder,file.Path,left,commit.ShortHash,Commit:commit.Hash);
            var icon=host.TabIcon(MainWindow.Syntax(file.Path)==""?"document":"code");
            var row=new CommitChange(file,icon,new InlineDiff(host,source,cancel));
            row.PropertyChanged+=(_,_)=>{
                expandedCount+=row.Expanded?1:-1;
                if(!changingAll)UpdateAction();
            };
            files.Add(row);
        }
        State.Text="";
        Count.Text="Файлы  ·  "+files.Count;
        Overview.ItemsSource=new object[]{Header}.Concat(files).ToArray();
        Overview.ScrollIntoView(Header);
        FileList.ItemsSource=files;
        UpdateAction();
        if(Changes.Visibility==Visibility.Visible)SelectFirst();
        if(Snapshot.Visibility==Visibility.Visible)OpenTree();
    }
    internal async Task CompareWorktree()
    {
        var commit=Header!.Commit;
        var token=commitToken;
        var changed=await GitHistory.Worktree(repository,commit.Hash,token);
        if(token.IsCancellationRequested)return;
        foreach(var file in changed)
        {
            var source=new DiffSource(repository,file.Path,commit.ShortHash,"Рабочая папка",
                Local:file.Code=="?"?new GitClient.GitChange(GitClient.GitGroup.Untracked,'?',file.Path):null,
                WorktreeBase:commit.Hash);
            var icon=host.TabIcon(MainWindow.Syntax(file.Path)==""?"document":"code");
            localFiles.Add(new CommitChange(file,icon,new InlineDiff(host,source,token)));
        }
        LocalTab.Visibility=Visibility.Visible;
        LocalTab.ToolTip=commit.ShortHash+" → Рабочая папка";
        SelectTab(LocalTab);
    }

    void UpdateAction()
    {
        ToggleAll.IsEnabled=files.Count>0;
        ToggleAll.Content=expandedCount>0&&expandedCount==files.Count?"Свернуть все":"Развернуть все";
    }
    void ToggleAllClick(object sender,RoutedEventArgs e)
    {
        bool expand=expandedCount<files.Count;
        changingAll=true;
        foreach(var item in files)item.Expanded=expand;
        changingAll=false;UpdateAction();
    }
    void ToggleFile(object sender,RoutedEventArgs e)
    {
        var button=(ToggleButton)sender;
        if(button.IsChecked!=true)return;
        Dispatcher.InvokeAsync(()=>{
            if(button.IsVisible&&button.IsChecked==true&&button.Parent is FrameworkElement row)
                row.BringIntoView(new Rect(0,0,row.ActualWidth,Math.Min(270,Math.Max(28,Overview.ActualHeight-12))));
        },DispatcherPriority.Loaded);
    }
    void SelectFirst()
    {
        var list=local?localFiles:files;
        if(list.Count==0)Diff.Message(local?"Рабочая папка совпадает с коммитом.":"Нет изменений в файлах.");
        else if(FileList.SelectedIndex<0)FileList.SelectedItem=list.FirstOrDefault(x=>x.Expanded)??list[0];
    }
    void TabClick(object sender,RoutedEventArgs e)=>SelectTab((Button)sender);
    void SelectTab(Button tab)
    {
        if(local!=(tab==LocalTab))
        {
            local=tab==LocalTab;
            var list=local?localFiles:files;
            FileList.ItemsSource=list;
            Count.Text="Файлы  ·  "+list.Count;
        }
        foreach(var b in new[]{CommitTab,ChangesTab,LocalTab,TreeTab})
        {
            b.Foreground=Paint(b==tab?"Brand":"Muted");
            b.Background=b==tab?Paint("Tint"):Brushes.Transparent;
        }
        Overview.Visibility=ToggleAll.Visibility=tab==CommitTab?Visibility.Visible:Visibility.Collapsed;
        Changes.Visibility=tab==ChangesTab||local?Visibility.Visible:Visibility.Collapsed;
        Snapshot.Visibility=tab==TreeTab?Visibility.Visible:Visibility.Collapsed;
        if((tab==ChangesTab||local)&&Header!=null)SelectFirst();
        if(tab==TreeTab&&Header!=null)OpenTree();
    }
    void FileSelected(object sender,SelectionChangedEventArgs e)
    {
        if(FileList.SelectedItem is CommitChange row)Diff.Display(row.Request.Source);
        else Diff.Message("");
    }
    void EnlargeClick(object sender,RoutedEventArgs e)=>ToggleSize?.Invoke();
}
