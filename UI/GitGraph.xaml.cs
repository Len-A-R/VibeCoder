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
    CancellationTokenSource? loading,details;
    GridLength? originalHistory;
    GridLength? hiddenDetails;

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
        InitializeMenu();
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
            Scope.MaxWidth=Math.Clamp(ActualWidth*.27,70,270);
            SearchBox.Width=Math.Clamp(ActualWidth*.23,104,300);
            Scope.Visibility=ActualWidth>=540?Visibility.Visible:Visibility.Collapsed;
            SyncBadge.MaxWidth=ActualWidth<640?0:450;
        };
        Loaded+=(_,_)=>Reload();
        Unloaded+=(_,_)=>{Stop(ref loading);Stop(ref details);ResetSearch();};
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
    // A map asked for a commit. The graph stays the same graph; the bar only adds the way back to the node.
    Func<GitCommit,Task<string>>? picking;
    string pickCaption="";
    internal bool Picking=>picking!=null;
    internal void StartPick(string node,Func<GitCommit,Task<string>> bind)
    {
        picking=bind;pickCaption="Выберите коммит для узла «"+node+"» и нажмите «Привязать» или дважды щёлкните его.";
        PickText.Text=pickCaption;PickText.Foreground=Paint("Ink");
        PickBar.Visibility=Visibility.Visible;
    }
    internal void EndPick(){picking=null;PickBar.Visibility=Visibility.Collapsed;}
    void PickCancelClick(object sender,RoutedEventArgs e)=>EndPick();
    void PickClick(object sender,RoutedEventArgs e)=>_=PickSelected();
    void CommitDoubleClick(object sender,System.Windows.Input.MouseButtonEventArgs e)
    {
        if(picking==null)return;
        for(var node=e.OriginalSource as DependencyObject;node!=null&&node!=Commits;node=node is Visual?VisualTreeHelper.GetParent(node):LogicalTreeHelper.GetParent(node))
            if(node is ListBoxItem){_=PickSelected();return;}
    }
    internal async Task PickSelected()
    {
        if(picking is not {} bind)return;
        if(Commits.SelectedItem is not GitCommit commit){PickText.Text="Сначала выберите коммит в списке.";PickText.Foreground=Paint("Error");return;}
        PickButton.IsEnabled=false;
        try
        {
            string error=await bind(commit);
            if(picking!=bind)return;
            if(error==""){EndPick();host.Info("Коммит "+commit.ShortHash+" привязан к узлу карты.");}
            else{PickText.Text=error;PickText.Foreground=Paint("Error");}
        }
        finally{PickButton.IsEnabled=true;}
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
        ResetSearch();filter="";Filter.Clear();
        Commits.SelectedIndex=-1;rows.Clear();
        Reload();
    }
    void AllClick(object sender,RoutedEventArgs e)=>ShowHistory(null);
    void MoreClick(object sender,RoutedEventArgs e)=>_=LoadHistory(true);
    void RefreshClick(object sender,RoutedEventArgs e){Reload();RefreshTree?.Invoke();}

    async Task LoadHistory(bool more)
    {
        var token=Start(ref loading);
        var target=Target;
        if(!more)
        {
            ResetSearch();
            SyncBadge.Visibility=Visibility.Collapsed;
            SyncBadge.DataContext=null;
            Commits.SelectedIndex=-1;
            Commits.ItemsSource=rows;
            rows.Clear();lanes=new();
            Enlarge(false);Details.Visibility=Visibility.Hidden;
        }
        Notice.Text=more?"":"Чтение истории…";More.IsEnabled=false;
        try
        {
            var scope=await host.ResolveGitFolder(token);
            if(token.IsCancellationRequested)return;
            folder=scope;
            if(!more)PrepareMenu();
            var prefix=host.RepositoryLabel;
            Scope.Text=(prefix==""?"":prefix+"   /   ")+(target?.Name??"Все коммиты");
            Scope.ToolTip=prefix==""?target?.Revision:folder;
            All.Visibility=target==null?Visibility.Collapsed:Visibility.Visible;
            var skip=rows.Count;
            var history=Task.Run(()=>GitHistory.Read(scope,target,skip,token),token);
            if(!more)await Task.WhenAll(history,LoadTracking(token),LoadCheckout(scope,token));
            var page=await history;
            if(token.IsCancellationRequested)return;
            // Repeat one commit across pages to detect refs that moved while browsing.
            if(more)
            {
                if(page.Count==0||page[0].Hash!=rows[^1].Hash){Reload();return;}
                page.RemoveAt(0);
            }
            foreach(var row in page.Take(GitHistory.Batch)){lanes.Add(row);rows.Add(row);}
            hasMore=page.Count>GitHistory.Batch;
            if(filter.Length!=0)ApplyFilter();
            else
            {
                More.Visibility=hasMore?Visibility.Visible:Visibility.Collapsed;
                Notice.Text=rows.Count==0?"В репозитории пока нет коммитов.":"";
                if(!more&&rows.Count>0)SelectDefault();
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
    void SelectDefault()
    {
        var first=Target==null?rows.Take(10).FirstOrDefault(c=>c.IsHead)??rows[0]:rows[0];
        Commits.SelectedItem=first;
        Commits.ScrollIntoView(first);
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
        SetListOnly(hide);
        ReadSelection();
    }
    void SetListOnly(bool hide)
    {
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

    void CommitSelected(object sender,SelectionChangedEventArgs e){if(!switchingResults)ReadSelection();}
    internal void CompareWorktree(GitCommit commit)
    {
        if(Commits.SelectedItem is not GitCommit row||row.Hash!=commit.Hash)return;
        if(hiddenDetails.HasValue)SetListOnly(false);
        ReadSelection(true);
    }
    async void ReadSelection(bool compare=false)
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
            if(token.IsCancellationRequested)return;
            Details.Show(repository,commit,result.Message,result.Files,token);
            if(compare)await Details.CompareWorktree();
        }
        catch(Exception ex){if(!token.IsCancellationRequested)Details.Clear(ex.Message);}
    }
}
