using System.Windows.Automation;
using System.Windows.Input;
using static VibeCoder.MainWindow;

namespace VibeCoder;

internal partial class GitPanel : UserControl
{
    readonly MainWindow host;
    readonly CancellationToken lifetime;
    string root="",gitDir="";
    internal string Repository=>root;
    GitStatus? status;
    GitChange? requested;
    internal GitChange? Selection {get;private set;}
    internal event Action? SelectionChanged,Changed;
    readonly Dictionary<GitChange,TreeViewItem> nodes=[];
    readonly HashSet<string> folded=[];
    CancellationTokenSource? loading;
    bool building,busy,retaining;
    internal bool IsBusy=>busy;
    internal bool Idle=>!busy&&loading==null&&status!=null;
    internal void UpdateAvailability()=>UpdateButtons();
    internal GitPanel(MainWindow owner,CancellationToken cancel)
    {
        host=owner;lifetime=cancel;
        InitializeComponent();
        Diff.Initialize(owner,cancel);
        pulse.Tick+=AutoCheck;
        Loaded+=(_,_)=>{if(loading==null)Reload();};
        IsVisibleChanged+=(_,_)=>{
            if(!IsVisible)StopWatching();
            else if(IsLoaded&&loading==null&&!pulse.IsEnabled)Reload();
        };
        Unloaded+=(_,_)=>{StopWatching();Stop(ref loading);Diff.Cancel();};
        Message("Чтение изменений…");
        UpdateButtons();
    }
    static void Stop(ref CancellationTokenSource? work)
    {
        work?.Cancel();work?.Dispose();work=null;
    }
    CancellationToken Begin(ref CancellationTokenSource? work)
    {
        Stop(ref work);
        work=CancellationTokenSource.CreateLinkedTokenSource(lifetime);
        return work.Token;
    }
    internal void Select(GitChange? change)
    {
        requested=change;
        if(!IsLoaded)return;
        if(Filter.Text!="")Filter.Clear();
        if(change!=null&&nodes.TryGetValue(change,out var node)){Choose(node);if(loading==null)requested=null;}
        else Reload();
    }
    void RefreshClick(object sender,RoutedEventArgs e)
    {
        Reload();Changed?.Invoke();
    }
    internal void ChangeRepository(DraftState? saved)
    {
        StopWatching();Stop(ref loading);Diff.Cancel();
        root="";status=null;Selection=null;requested=null;
        folded.Clear();
        if(Amend.IsChecked==true)RestoreDraft();
        Branch.Text="";Warn("");BuildTrees(null);
        Message("Чтение изменений…");
        RestoreDraftState(saved??new("","","",null,false));
    }
    internal async void Reload()
    {
        if(busy||!IsLoaded)return;
        StopWatching();
        var token=Begin(ref loading);
        Diff.Cancel();
        UpdateButtons();
        try
        {
            var folder=await host.ResolveGitFolder(token);
            if(token.IsCancellationRequested)return;
            var directories=(await GitRead(folder,token,"rev-parse","--path-format=absolute","--show-toplevel",
                "--absolute-git-dir","--git-common-dir")).Split(['\r','\n'],StringSplitOptions.RemoveEmptyEntries);
            if(token.IsCancellationRequested)return;
            root=Path.GetFullPath(directories[0]);
            if(host.CurrentRepository==null||!SameFolder(root,host.CurrentRepository.Root))
                throw new IOException("Репозиторий изменился. Обновите список в панели «Контроль версий».");
            gitDir=directories[1];
            Watch(directories);
            var snapshot=await Task.Run(()=>ReadGitStatus(root,token,gitDir),token);
            if(token.IsCancellationRequested)return;
            Warn("");SetStatus(snapshot);
            BuildTrees(requested??Selection);
            requested=null;
        }
        catch(Exception ex)
        {
            if(token.IsCancellationRequested)return;
            status=null;Branch.Text="";
            BuildTrees(null);Message(ex.Message.Trim());
        }
        finally{if(!token.IsCancellationRequested){Stop(ref loading);UpdateButtons();}}
    }

    void FilterChanged(object sender,TextChangedEventArgs e)
    {
        if(!IsInitialized)return;
        FilterHint.Visibility=Filter.Text==""?Visibility.Visible:Visibility.Collapsed;
        BuildTrees(Selection);
    }
    void BuildTrees(GitChange? desired,bool preserve=false)
    {
        building=true;
        try
        {
            nodes.Clear();Working.Items.Clear();Staged.Items.Clear();
            var term=Filter.Text.Trim();
            var files=status?.Changes.Where(f=>f.Path.Contains(term,StringComparison.OrdinalIgnoreCase)||
                f.From?.Contains(term,StringComparison.OrdinalIgnoreCase)==true).ToArray()??[];
            var working=files.Where(f=>f.Group!=GitGroup.Staged).ToList();
            var staged=files.Where(f=>f.Group==GitGroup.Staged).ToList();
            WorkingCount.Text="Вне индекса · "+working.Count;
            var total=status?.Changes.Count(f=>f.Group==GitGroup.Staged)??0;
            StagedCount.Text="В индексе · "+staged.Count+(total!=staged.Count?"/"+total:"");
            Commit.ToolTip=$"В коммит войдут все файлы в индексе ({total}), включая скрытые фильтром.";
            NoWorking.Text=term==""?"Нет изменений":"Нет совпадений";
            NoStaged.Text=term==""?"Индекс пуст":"Нет совпадений";
            NoWorking.Visibility=working.Count==0?Visibility.Visible:Visibility.Collapsed;
            NoStaged.Visibility=staged.Count==0?Visibility.Visible:Visibility.Collapsed;
            Fill(Working.Items,working,0,"working/");
            Fill(Staged.Items,staged,0,"staged/");
        }
        finally{building=false;}
        TreeViewItem? next=desired==null?null:nodes.GetValueOrDefault(desired);
        next??=nodes.FirstOrDefault(x=>x.Key.Path==desired?.Path).Value??nodes.Values.FirstOrDefault();
        if(next!=null)
        {
            retaining=preserve&&Equals(next.Tag,Selection);
            try{Choose(next);}finally{retaining=false;}
        }
        else
        {
            Selection=null;SelectionChanged?.Invoke();
            Message(status?.Changes.Count>0?"Нет совпадений":"Рабочая папка чиста",status!=null&&status.Changes.Count==0);
        }
        UpdateButtons();
    }
    void Fill(ItemCollection items,List<GitChange> files,int offset,string prefix)
    {
        var groups=files.GroupBy(f=>f.Path[offset..].Split('/',2)[0],StringComparer.Ordinal)
            .OrderByDescending(g=>g.First().Path.Length>offset+g.Key.Length).ThenBy(g=>g.Key,StringComparer.OrdinalIgnoreCase);
        foreach(var group in groups)
        {
            var file=group.First();
            bool dir=file.Path.Length>offset+group.Key.Length;
            var key=prefix+group.Key;
            var node=new TreeViewItem{Style=(Style)host.FindResource("FileNode"),ToolTip=dir?file.Path[..(offset+group.Key.Length)]:file.From==null?file.Path:file.From+" → "+file.Path};
            var row=new DockPanel{Background=Brushes.Transparent,Cursor=Cursors.Hand};
            if(dir)
            {
                var children=group.ToList();
                node.Tag=children;
                node.Expanded+=(_,e)=>{if(e.OriginalSource==node)folded.Remove(key);};
                node.Collapsed+=(_,e)=>{if(e.OriginalSource==node)folded.Add(key);};
                Fill(node.Items,children,offset+group.Key.Length+1,key+"/");
                ItemMenu(node,children,file.Path[..(offset+group.Key.Length)]+"/",true);
                node.IsExpanded=Filter.Text!=""||!folded.Contains(key);
                row.MouseLeftButtonDown+=(_,e)=>{
                    e.Handled=true;node.IsSelected=true;node.Focus();
                    if(e.ClickCount==1)node.IsExpanded=!node.IsExpanded;
                };
            }
            else
            {
                node.Tag=file;nodes[file]=node;
                ItemMenu(node,[file],file.Path,false);
                var (code,color)=file.Code switch
                {
                    '?' or 'A'=>("+","Green"),'D'=>("−","Error"),'U'=>("!","Error"),
                    'M'=>("M","Warning"),_=>(file.Code.ToString(),"Brand")
                };
                var badge=Text(code,11,"Paper",true);badge.TextAlignment=TextAlignment.Center;
                row.Place(new Border{Child=badge,Background=Paint(color),Width=15,Height=15,CornerRadius=new CornerRadius(3),Margin=new Thickness(0,0,4,0)},Dock.Left);
                node.MouseDoubleClick+=(_,e)=>{
                    if(e.ChangedButton!=MouseButton.Left)return;
                    e.Handled=true;
                    if(file.Group==GitGroup.Conflict)host.ResolveConflict(root,file.Path);
                    else ChangeIndex([file],file.Group==GitGroup.Staged);
                };
            }
            row.Place(new Image{Source=host.TabIcon(dir?"folder":Syntax(file.Path)!=""?"code":"document"),Width=14,Height=14,Margin=new Thickness(0,0,5,0)},Dock.Left);
            var label=Text(group.Key,12.5);label.TextWrapping=TextWrapping.NoWrap;label.TextTrimming=TextTrimming.CharacterEllipsis;
            row.Children.Add(label);node.Header=row;
            AutomationProperties.SetName(node,group.Key);
            items.Add(node);
        }
    }

    void FoldClick(object sender,RoutedEventArgs e)
    {
        var folders=Working.Items.Cast<TreeViewItem>().Concat(Staged.Items.Cast<TreeViewItem>()).Where(i=>i.HasItems).ToArray();
        bool expand=!folders.Any(n=>n.IsExpanded);
        foreach(var node in folders)node.IsExpanded=expand;
    }

    void Choose(TreeViewItem node)
    {
        for(var parent=ItemsControl.ItemsControlFromItemContainer(node);parent is TreeViewItem dir;parent=ItemsControl.ItemsControlFromItemContainer(parent))
            dir.IsExpanded=true;
        if(node.IsSelected)Display((GitChange)node.Tag);
        else node.IsSelected=true;
        node.BringIntoView();
    }

    void TreeSelected(object sender,RoutedPropertyChangedEventArgs<object> e)
    {
        if(building||e.NewValue is not TreeViewItem item)return;
        var other=sender==Working?Staged:Working;
        if(other.SelectedItem is TreeViewItem previous)previous.IsSelected=false;
        if(item.Tag is GitChange file)Display(file,retaining);
        else
        {
            Selection=null;
            Message("Выберите файл для сравнения");
            SelectionChanged?.Invoke();
        }
        UpdateButtons();
    }
}
