using System.Collections.ObjectModel;
using System.Windows.Input;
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
    CancellationTokenSource? loading,details;
    GridLength? originalHistory;
    GridLength? hiddenDetails;
    string filter="";
    string? unfilteredSelection;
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
        Details.Initialize(host,lifetime);
        UpdateLayoutButtons();
        Details.ToggleSize+=()=>Enlarge(originalHistory==null);
        Commits.ItemsSource=rows;
        SizeChanged+=(_,_)=>{
            DateColumn.Visibility=ActualWidth>=520?Visibility.Visible:Visibility.Collapsed;
            AuthorColumn.Visibility=ActualWidth>=680?Visibility.Visible:Visibility.Collapsed;
            HashColumn.Visibility=ActualWidth>=410?Visibility.Visible:Visibility.Collapsed;
            Pair.Visibility=ActualWidth>=850?Visibility.Visible:Visibility.Collapsed;
            Pair.MaxWidth=Math.Clamp(ActualWidth-790,100,310);
            Scope.MaxWidth=Math.Clamp(ActualWidth*.22,70,270);
            SearchBox.Width=Math.Clamp(ActualWidth*.23,104,300);
            Scope.Visibility=ActualWidth>=540?Visibility.Visible:Visibility.Collapsed;
            SyncBadge.MaxWidth=ActualWidth<640?0:450;
        };
        Loaded+=(_,_)=>Reload();
        Unloaded+=(_,_)=>{Stop(ref loading);Stop(ref details);};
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
        Stop(ref loading);Stop(ref details);
        Target=target;
        filter="";unfilteredSelection=null;Filter.Clear();
        Commits.SelectedIndex=-1;rows.Clear();
        Reload();
    }
    void AllClick(object sender,RoutedEventArgs e)=>ShowHistory(null);
    void MoreClick(object sender,RoutedEventArgs e)=>_=LoadHistory(true);
    void RefreshClick(object sender,RoutedEventArgs e){Reload();RefreshTree?.Invoke();}

    void ClearClick(object sender,RoutedEventArgs e){Filter.Clear();Filter.Focus();}
    void FilterKey(object sender,KeyEventArgs e)
    {
        if(e.Key==Key.Escape&&Filter.Text.Length!=0){Filter.Clear();e.Handled=true;}
    }
    void FilterChanged(object sender,TextChangedEventArgs e)
    {
        ClearFilter.Visibility=Filter.Text.Length>0?Visibility.Visible:Visibility.Collapsed;
        Placeholder.Visibility=Filter.Text.Length==0?Visibility.Visible:Visibility.Collapsed;
        string value=Filter.Text.Trim();
        if(value==filter)return;
        if(filter.Length==0)unfilteredSelection=(Commits.SelectedItem as GitCommit)?.Hash;
        filter=value;
        if(IsLoaded)_=LoadHistory(false,true);
    }

    async Task LoadHistory(bool more,bool typing=false)
    {
        var token=Start(ref loading);
        var query=filter;
        var target=Target;
        Scope.Text=Target?.Name??"Все коммиты";
        Scope.ToolTip=Target?.Revision;
        All.Visibility=Target==null?Visibility.Collapsed:Visibility.Visible;
        if(!more)
        {
            if(!typing)
            {
                SyncBadge.Visibility=Visibility.Collapsed;
                SyncBadge.DataContext=null;
            }
            Commits.SelectedIndex=-1;
            rows.Clear();lanes=new();
            Enlarge(false);Details.Visibility=Visibility.Hidden;
        }
        Notice.Text=more?"":query.Length==0?"Чтение истории…":"Поиск коммитов…";More.IsEnabled=false;
        try
        {
            if(typing&&query.Length>0)await Task.Delay(180,token);
            var scope=await host.ResolveGitFolder(token);
            if(token.IsCancellationRequested)return;
            folder=scope;
            if(host.RepositoryLabel!="")
            {
                Scope.Text=host.RepositoryLabel+"   /   "+(Target?.Name??"Все коммиты");
                Scope.ToolTip=folder;
            }
            var skip=more&&rows.Count>0?rows[^1].Position+1:0;
            var history=Task.Run(()=>GitHistory.Read(scope,target,skip,query,token),token);
            if(!more&&(!typing||SyncBadge.DataContext==null))await Task.WhenAll(history,LoadTracking(token));
            var page=await history;
            if(token.IsCancellationRequested)return;
            // Repeat one commit across pages to detect refs that moved while browsing.
            if(more)
            {
                if(page.Count==0||page[0].Hash!=rows[^1].Hash){Reload();return;}
                page.RemoveAt(0);
            }
            foreach(var row in page.Take(GitHistory.Batch))
            {
                if(query.Length==0)lanes.Add(row);
                else row.Width=30; // Filtered neighbours need not have any ancestry in common.
                rows.Add(row);
            }
            More.Visibility=page.Count>GitHistory.Batch?Visibility.Visible:Visibility.Collapsed;
            Notice.Text=rows.Count!=0?"":query.Length>0?"Коммиты не найдены.":"В репозитории пока нет коммитов.";
            if(!more&&rows.Count>0)
            {
                var previous=query.Length==0?rows.FirstOrDefault(c=>c.Hash==unfilteredSelection):null;
                if(query.Length==0)unfilteredSelection=null;
                var first=previous??(Target==null?rows.Take(10).FirstOrDefault(c=>c.IsHead)??rows[0]:rows[0]);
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

    void UpdateLayoutButtons()
    {
        foreach(var button in new[]{ListOnly,WithDetails})
        {
            bool active=button==ListOnly?hiddenDetails.HasValue:!hiddenDetails.HasValue&&!originalHistory.HasValue;
            button.Background=active?Paint("Tint"):Brushes.Transparent;
            button.Foreground=Paint(active?"Brand":"Muted");
        }
    }
    void LayoutClick(object sender,RoutedEventArgs e)
    {
        Enlarge(false);
        bool hide=sender==ListOnly;
        if(hide==hiddenDetails.HasValue)return;
        if(hide)
        {
            hiddenDetails=DetailRow.Height;
            DetailRow.MinHeight=0;DetailRow.Height=new GridLength(0);
            DividerRow.Height=new GridLength(0);
        }
        else
        {
            DetailRow.Height=hiddenDetails!.Value;DetailRow.MinHeight=110;
            hiddenDetails=null;DividerRow.Height=new GridLength(5);
        }
        Divider.Visibility=hide?Visibility.Collapsed:Visibility.Visible;
        UpdateLayoutButtons();
        ReadSelection();
    }
    void Enlarge(bool expand)
    {
        if(expand==originalHistory.HasValue)return;
        if(expand)
        {
            originalHistory=HistoryRow.Height;
            HistoryRow.MinHeight=0;HistoryRow.Height=new GridLength(0);DividerRow.Height=new GridLength(0);
        }
        else
        {
            HistoryRow.Height=originalHistory!.Value;HistoryRow.MinHeight=52;DividerRow.Height=new GridLength(5);
            originalHistory=null;
        }
        Details.Enlarge.Content=expand?"\uE73F":"\uE740";
        Details.Enlarge.ToolTip=expand?"Вернуть граф":"Развернуть сведения о коммите";
        UpdateLayoutButtons();
    }

    void CommitSelected(object sender,SelectionChangedEventArgs e)=>ReadSelection();
    async void ReadSelection()
    {
        Stop(ref details);
        Details.Clear("Чтение коммита…");
        if(hiddenDetails.HasValue||Commits.SelectedItem is not GitCommit commit)
        {
            Details.Visibility=Visibility.Collapsed;
            return;
        }
        var token=Start(ref details);
        Details.Visibility=Visibility.Visible;
        // The file paths in --no-relative diffs are relative to the worktree root.
        var repository=host.CurrentRepository?.Root??folder;
        try
        {
            var result=await GitHistory.Details(repository,commit.Hash,token);
            if(!token.IsCancellationRequested)Details.Show(repository,commit,result.Message,result.Files,token);
        }
        catch(Exception ex){if(!token.IsCancellationRequested)Details.Clear(ex.Message);}
    }
}
