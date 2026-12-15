using System.Collections.ObjectModel;
using System.Windows.Media;

namespace VibeCoder;

internal sealed class CommitLines : FrameworkElement
{
    static readonly Pen[] pens=MakePens();
    static Pen[] MakePens()
    {
        var colors=new[]{"#2497D2","#DD8850","#9574D8","#1AA582","#D35489","#6B9E39","#647EDD","#D19D26"};
        return colors.Select(c=>{
            var p=new Pen(new SolidColorBrush((Color)ColorConverter.ConvertFromString(c)),2);
            p.Freeze();return p;
        }).ToArray();
    }
    public CommitLines()=>DataContextChanged+=(_,_)=>InvalidateVisual();
    protected override void OnRender(DrawingContext dc)
    {
        if(DataContext is not GitCommit row)return;
        static double X(int lane)=>14+14*lane;
        var mid=ActualHeight/2;
        var center=new Point(X(row.Lane),mid);
        var pen=pens[row.Color%pens.Length];
        if(row.FromAbove)dc.DrawLine(pen,new Point(center.X,0),center);
        foreach(var line in row.Lines)
        {
            var a=new Point(X(line.From),line.FromCommit?mid:0);
            var b=new Point(X(line.To),ActualHeight);
            var stroke=pens[line.Color%pens.Length];
            if(line.From==line.To){dc.DrawLine(stroke,a,b);continue;}
            var path=new StreamGeometry();
            using(var g=path.Open())
            {
                g.BeginFigure(a,false,false);
                var bend=(a.Y+b.Y)/2;
                g.BezierTo(new Point(a.X,bend),new Point(b.X,bend),b,true,false);
            }
            path.Freeze();
            dc.DrawGeometry(null,stroke,path);
        }
        dc.DrawEllipse(row.IsMerge?Paint("Paper"):pen.Brush,pen,center,4,4);
        if(row.IsHead)dc.DrawEllipse(null,pen,center,7.5,7.5);
    }
}

internal partial class GitGraph : UserControl
{
    readonly MainWindow host;
    string folder="";
    readonly CancellationToken lifetime;
    readonly ObservableCollection<GitCommit> rows=[];
    GitLanes lanes=new();
    CancellationTokenSource? loading,details,patch;
    string description="";
    internal GitTarget? Target {get;private set;}
    internal event Action? RefreshTree;
    internal event Action? TargetChanged;
    public TextBlock DateHeader=>DateColumn;
    public TextBlock HashHeader=>HashColumn;
    public TextBlock AuthorHeader=>AuthorColumn;

    internal GitGraph(MainWindow host,CancellationToken lifetime)
    {
        this.host=host;this.lifetime=lifetime;
        InitializeComponent();
        Commits.ItemsSource=rows;
        SizeChanged+=(_,_)=>{
            DateColumn.Visibility=ActualWidth>=520?Visibility.Visible:Visibility.Collapsed;
            AuthorColumn.Visibility=ActualWidth>=680?Visibility.Visible:Visibility.Collapsed;
            HashColumn.Visibility=ActualWidth>=410?Visibility.Visible:Visibility.Collapsed;
            Pair.Visibility=ActualWidth>=550?Visibility.Visible:Visibility.Collapsed;
            Pair.MaxWidth=Math.Clamp(ActualWidth-515,110,310);
        };
        Loaded+=(_,_)=>Reload();
        Unloaded+=(_,_)=>{Stop(ref loading);Stop(ref details);Stop(ref patch);};
    }
    static void Stop(ref CancellationTokenSource? source)
    {
        source?.Cancel();source?.Dispose();source=null;
    }
    CancellationToken Start(ref CancellationTokenSource? source)
    {
        Stop(ref source);
        source=CancellationTokenSource.CreateLinkedTokenSource(lifetime);
        return source.Token;
    }
    internal void ShowHistory(GitTarget? target)
    {
        if(Target==target&&loading!=null&&rows.Count==0)return;
        Target=target;
        TargetChanged?.Invoke();
        Reload();
    }
    internal void Reload()
    {
        if(IsLoaded)_=LoadHistory(false);
    }
    internal void ChangeRepository(GitTarget? target)
    {
        Stop(ref loading);Stop(ref details);Stop(ref patch);
        Target=target;
        Commits.SelectedIndex=-1;rows.Clear();
        Reload();
    }
    void AllClick(object sender,RoutedEventArgs e)=>ShowHistory(null);
    void MoreClick(object sender,RoutedEventArgs e)=>_=LoadHistory(true);
    void RefreshClick(object sender,RoutedEventArgs e){Reload();RefreshTree?.Invoke();}

    async Task LoadHistory(bool more)
    {
        var token=Start(ref loading);
        Scope.Text=Target?.Name??"Все коммиты";
        Scope.ToolTip=Target?.Revision;
        All.Visibility=Target==null?Visibility.Collapsed:Visibility.Visible;
        if(!more)
        {
            SyncBadge.Visibility=Visibility.Collapsed;
            SyncBadge.DataContext=null;
            Commits.SelectedIndex=-1;
            rows.Clear();lanes=new();
            Details.Visibility=Visibility.Hidden;
        }
        Notice.Text=more?"":"Чтение истории…";More.IsEnabled=false;
        try
        {
            var scope=await host.ResolveGitFolder(token);
            if(token.IsCancellationRequested)return;
            folder=scope;
            if(host.RepositoryLabel!="")
            {
                Scope.Text=host.RepositoryLabel+"   /   "+(Target?.Name??"Все коммиты");
                Scope.ToolTip=folder;
            }
            var history=GitHistory.Read(folder,Target,rows.Count,token);
            if(!more)await Task.WhenAll(history,LoadTracking(token));
            var page=await history;
            if(token.IsCancellationRequested)return;
            // Repeat one commit across pages to detect refs that moved while browsing.
            if(more)
            {
                if(page.Count==0||page[0].Hash!=rows[^1].Hash){Reload();return;}
                page.RemoveAt(0);
            }
            foreach(var row in page.Take(GitHistory.Batch)){lanes.Add(row);rows.Add(row);}
            More.Visibility=page.Count>GitHistory.Batch?Visibility.Visible:Visibility.Collapsed;
            Notice.Text=rows.Count==0?"В репозитории пока нет коммитов.":"";
            if(!more&&rows.Count>0)
            {
                var first=Target==null?rows.Take(10).FirstOrDefault(c=>c.IsHead)??rows[0]:rows[0];
                Commits.SelectedItem=first;
                Commits.ScrollIntoView(first);
            }
        }
        catch(Exception ex)
        {
            if(token.IsCancellationRequested)return;
            Notice.Text=ex.Message.Trim().Short();
            if(!more)More.Visibility=Visibility.Collapsed;
        }
        finally{if(!token.IsCancellationRequested){More.IsEnabled=true;Stop(ref loading);}}
    }
    async Task LoadTracking(CancellationToken token)
    {
        try
        {
            var tracking=await GitTracking.ForGraph(folder,Target,token);
            if(token.IsCancellationRequested||tracking==null)return;
            SyncBadge.DataContext=tracking;
            SyncBadge.Visibility=Visibility.Visible;
            Ahead.Foreground=Paint(tracking.Ahead==0?"Muted":"Green");
            Behind.Foreground=Paint(tracking.Behind==0?"Muted":"Warning");
        }
        catch(IOException){/* A missing upstream must not hide the commit history. */}
    }

    async void CommitSelected(object sender,SelectionChangedEventArgs e)
    {
        Stop(ref details);Stop(ref patch);
        Files.ItemsSource=null;
        if(Commits.SelectedItem is not GitCommit commit)return;
        var token=Start(ref details);
        Details.Visibility=Visibility.Visible;
        FilesLabel.Text="Файлы коммита";
        Identity.Text=$"{commit.ShortHash}   ·   {commit.Author}   ·   {commit.Time:g}";
        Identity.ToolTip=commit.Description;
        description="Загрузка…";
        ShowBody(description,false);
        try
        {
            var result=await GitHistory.Details(folder,commit.Hash,token);
            if(token.IsCancellationRequested)return;
            FilesLabel.Text="Файлы  ·  "+result.Files.Count;
            description=result.Message+"\n\n"+(commit.Labels.Details==""?"":commit.Labels.Details+"\n")+commit.Hash;
            if(commit.Parents.Length>0)description+="\nРодители   "+string.Join("   ",commit.Parents.Select(p=>p[..8]));
            ShowBody(description,false);
            Files.ItemsSource=result.Files;
        }
        catch(Exception ex){if(!token.IsCancellationRequested)ShowBody(ex.Message,false);}
    }
    void SummaryClick(object sender,RoutedEventArgs e)=>Files.SelectedIndex=-1;
    void ShowBody(string text,bool diff)
    {
        Summary.Visibility=diff?Visibility.Visible:Visibility.Collapsed;
        Body.FontFamily=diff?new FontFamily("Consolas"):FontFamily;
        Body.TextWrapping=diff?TextWrapping.NoWrap:TextWrapping.Wrap;
        Body.HorizontalScrollBarVisibility=diff?ScrollBarVisibility.Auto:ScrollBarVisibility.Disabled;
        Body.Text=text;Body.ScrollToHome();
    }
    async void FileSelected(object sender,SelectionChangedEventArgs e)
    {
        Stop(ref patch);
        if(Files.SelectedItem is not GitFile file||Commits.SelectedItem is not GitCommit commit)
        {ShowBody(description,false);return;}
        var token=Start(ref patch);
        ShowBody("Загрузка…",true);
        try
        {
            var diff=await MainWindow.GitRead(folder,token,"show","--format=","--diff-merges=first-parent","--no-show-signature",
                "--no-ext-diff","--no-textconv","--no-renames",commit.Hash,"--",":(top,literal)"+file.Path);
            if(!token.IsCancellationRequested)ShowBody(diff,true);
        }
        catch(Exception ex){if(!token.IsCancellationRequested)ShowBody(ex.Message,true);}
    }
}
