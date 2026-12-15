using System.Text.Json;
using System.Windows.Automation;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace VibeCoder;

public partial class MainWindow
{
    sealed record RepositoryView(string Filter,GitTarget? Target,GitPanel.DraftState? Draft);
    readonly Popup repositoryPopup=new(){AllowsTransparency=true,StaysOpen=false,Placement=PlacementMode.Bottom,VerticalOffset=4};
    CancellationTokenSource? discovery,summaryLoad;
    Task<List<GitRepository>>? catalogTask;
    internal IReadOnlyList<GitRepository> Repositories {get;private set;}=[];
    internal GitRepository? CurrentRepository {get;private set;}
    internal string GitScope {get;private set;}="";
    string SelectionKey=>"git-selected/"+Pref.Folder.ToUpperInvariant();
    string GitScopeKey=>SameFolder(GitScope,Pref.Folder)?Pref.Folder.ToUpperInvariant():
        Pref.Folder.ToUpperInvariant()+"|"+GitScope.ToUpperInvariant();
    string RepositoryViewKey=>"git-view/"+GitScopeKey;
    internal string RepositoryLabel=>CurrentRepository is {} r&&!SameFolder(r.Folder,Pref.Folder)?r.Name:"";

    void CancelDiscovery()
    {
        repositoryPopup.IsOpen=false;
        summaryLoad?.Cancel();summaryLoad?.Dispose();summaryLoad=null;
        discovery?.Cancel();discovery?.Dispose();discovery=null;
        catalogTask=null;
    }
    void ResetRepositories()
    {
        CancelDiscovery();
        Repositories=[];CurrentRepository=null;
        GitScope=Pref.Folder;
        if(HasProject&&Db.Get(SelectionKey) is {Length:>0} saved&&Results.InDirectory(saved,Pref.Folder)&&
            Path.Exists(Path.Combine(saved,".git")))GitScope=saved;
        UpdatePicker();
    }

    // Graph, sidebar and changes may all load together when AvalonDock restores a project.
    // They share one scan, but unloading one view cancels only its own wait.
    internal async Task<string> ResolveGitFolder(CancellationToken cancel)
    {
        if(catalogTask==null)
        {
            var project=Pref.Folder;
            discovery=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            var token=discovery.Token;
            catalogTask=Task.Run(()=>GitRepository.Discover(project,token),token);
        }
        var task=catalogTask;
        var found=await task.WaitAsync(cancel);
        cancel.ThrowIfCancellationRequested();
        if(task!=catalogTask||stopping)throw new OperationCanceledException();
        if(!ReferenceEquals(Repositories,found))
        {
            Repositories=found;
            var choice=found.FirstOrDefault(r=>SameFolder(GitScope,r.Folder))??
                Pref.Projects.Select(p=>found.FirstOrDefault(r=>SameFolder(r.Folder,p))).FirstOrDefault(r=>r!=null)??
                found.FirstOrDefault();
            if(CurrentRepository!=null&&choice!=CurrentRepository)
            {
                // A rescan may have removed the selected checkout. Invalidate the old
                // views before showing any files or accepting commands in the fallback.
                ChangeRepository(choice);
                cancel.ThrowIfCancellationRequested();
            }
            else SetRepository(choice);
        }
        return GitScope;
    }

    void SetRepository(GitRepository? choice)
    {
        CurrentRepository=choice;
        GitScope=choice?.Folder??Pref.Folder;
        Db.Set(SelectionKey,choice?.Folder??"");
        ConfigureAutoFetch();
        UpdatePicker();
    }

    void UpdatePicker()
    {
        RepositoryButton.Visibility=Pref.Category=="git"&&Repositories.Count>1?Visibility.Visible:Visibility.Collapsed;
        RepositoryButton.IsEnabled=!GitRunning;
        RepositoryName.Text=CurrentRepository?.Name??"";
        RepositoryButton.ToolTip=CurrentRepository?.Root;
        RepositoryNumber.Text=CurrentRepository==null?"":$"{Repositories.TakeWhile(r=>r!=CurrentRepository).Count()+1} из {Repositories.Count}";
        RepositoryButton.ContextMenu=CurrentRepository==null?null:RepositoryMenu(CurrentRepository);
        AutomationProperties.SetName(RepositoryButton,"Репозиторий "+RepositoryName.Text);
    }

    internal void SelectRepository(GitRepository repo)
    {
        if(GitRunning||LocalChanges?.IsBusy==true){Info("Дождитесь завершения операции Git.");return;}
        if(!Repositories.Contains(repo)||repo==CurrentRepository)return;
        if(!Path.Exists(Path.Combine(repo.Root,".git"))){Info("Репозиторий недоступен. Обновите список.");return;}
        ChangeRepository(repo);
    }

    void ChangeRepository(GitRepository? repo)
    {
        repositoryPopup.IsOpen=false;
        if(CurrentRepository!=null)
            Db.Set(RepositoryViewKey,JsonSerializer.Serialize(new RepositoryView(Search.Text,Graph?.Target,LocalChanges?.CaptureDraft())));
        StopGitList();
        SetRepository(repo);
        var saved=Db.Get(RepositoryViewKey) is {} json?JsonSerializer.Deserialize<RepositoryView>(json):null;
        Search.Text=saved?.Filter??"";
        Graph?.ChangeRepository(saved?.Target);
        LocalChanges?.ChangeRepository(saved?.Draft);
        UpdateNav();
        Info(repo==null?"Репозитории не найдены":"Git · "+repo.Name);
    }

    void RefreshRepositories()
    {
        if(GitRunning||LocalChanges?.IsBusy==true)return;
        CancelDiscovery();
        RepositoryButton.IsEnabled=false;
        RefreshGitList();
        LocalChanges?.Reload();
    }

    ContextMenu RepositoryMenu(GitRepository repo)
    {
        var menu=new ContextMenu();
        var open=new MenuItem{Header="Открыть как отдельный проект"};
        open.Click+=(_,_)=>{repositoryPopup.IsOpen=false;Switch(repo.Root);};
        menu.Items.Add(open);
        return menu;
    }

    void OpenRepositoryPicker(object sender,RoutedEventArgs e)
    {
        if(Repositories.Count<2||repositoryPopup.IsOpen)return;
        var frame=RepositoryFlyout(out var rows);
        repositoryPopup.Child=frame;repositoryPopup.PlacementTarget=RepositoryButton;
        repositoryPopup.Closed-=CloseRepositoryPicker;
        repositoryPopup.Closed+=CloseRepositoryPicker;
        repositoryPopup.IsOpen=true;
        rows.Children.OfType<Button>().FirstOrDefault(b=>Equals(b.Tag,CurrentRepository))?.Focus();
    }
    internal Border RepositoryFlyout(out StackPanel list)
    {
        var rows=CreateRepositoryList();
        list=rows;
        var panel=new DockPanel{Width=Math.Clamp(Sidebar.ActualWidth-34,322,420)};
        var caption=Text("Репозитории  ·  "+Repositories.Count,12,"Muted",true);
        caption.Margin=new Thickness(10,4,0,8);
        panel.Place(caption);
        panel.Children.Add(new ScrollViewer{Content=rows,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,MaxHeight=Math.Min(440,SystemParameters.WorkArea.Height*.54)});
        var frame=PanelBox(panel,"Paper",5);
        frame.PreviewKeyDown+=(_,key)=>{
            if(key.Key==Key.Escape){repositoryPopup.IsOpen=false;RepositoryButton.Focus();key.Handled=true;}
            if(key.Key is Key.Up or Key.Down)
            {
                var buttons=rows.Children.OfType<Button>().ToList();
                int at=buttons.FindIndex(b=>b.IsKeyboardFocusWithin);
                buttons[(at+(key.Key==Key.Down?1:-1)+buttons.Count)%buttons.Count].Focus();
                key.Handled=true;
            }
        };
        return frame;
    }
    void CloseRepositoryPicker(object? s,EventArgs e)
    {
        summaryLoad?.Cancel();summaryLoad?.Dispose();summaryLoad=null;
        repositoryPopup.Child=null;
    }

    internal StackPanel CreateRepositoryList()
    {
        summaryLoad?.Cancel();summaryLoad?.Dispose();
        summaryLoad=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        var token=summaryLoad.Token;
        var rows=new StackPanel();
        var pending=new List<(GitRepository Repo,Button Button,TextBlock Branch,TextBlock Count)>();
        foreach(var repo in Repositories)
        {
            bool active=repo==CurrentRepository;
            var button=Btn("",()=>{repositoryPopup.IsOpen=false;SelectRepository(repo);});
            button.Tag=repo;button.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            button.Padding=new Thickness(8,7,9,7);button.Margin=new Thickness(0,1,0,1);
            if(active)button.Background=Paint("Tint");
            button.ToolTip=repo.Root;
            button.ContextMenu=RepositoryMenu(repo);
            var line=new DockPanel();
            var icon=new Image{Source=TabIcon("branch"),Width=15,Height=15,Margin=new Thickness(0,0,8,0)};
            line.Place(icon,System.Windows.Controls.Dock.Left);
            var count=Text("…",12,"Muted",true);count.MinWidth=25;count.TextAlignment=TextAlignment.Right;
            line.Place(count,System.Windows.Controls.Dock.Right);
            var name=Text(repo.Name,13,active?"Brand":"Ink",true);
            name.TextWrapping=TextWrapping.NoWrap;name.TextTrimming=TextTrimming.CharacterEllipsis;
            name.Width=126;name.Margin=new Thickness(0,0,7,0);
            line.Place(name,System.Windows.Controls.Dock.Left);
            var branch=Text("",12,"Muted");
            branch.TextWrapping=TextWrapping.NoWrap;branch.TextTrimming=TextTrimming.CharacterEllipsis;
            line.Children.Add(branch);
            button.Content=line;rows.Children.Add(button);
            AutomationProperties.SetName(button,repo.Name);
            pending.Add((repo,button,branch,count));
        }
        _=FillRepositoryRows(pending,token);
        return rows;
    }

    async Task FillRepositoryRows(List<(GitRepository Repo,Button Button,TextBlock Branch,TextBlock Count)> items,CancellationToken cancel)
    {
        try
        {
            await Parallel.ForEachAsync(items,new ParallelOptions{MaxDegreeOfParallelism=2,CancellationToken=cancel},async (item,ct)=>{
                GitStatus? state=null;
                try{state=await ReadGitStatus(item.Repo.Folder,ct);}
                catch(Exception ex) when(ex is IOException or System.ComponentModel.Win32Exception or UnauthorizedAccessException){}
                await Dispatcher.InvokeAsync(()=>{
                    if(cancel.IsCancellationRequested)return;
                    var number=state==null?"—":GitRepository.ChangedFiles(state)+(state.Truncated?"+":"");
                    var label=state?.Branch??"Недоступен";
                    item.Branch.Text=label;item.Count.Text=number;
                    if(number!="0"&&state!=null)item.Count.Foreground=Paint("Brand");
                    item.Button.ToolTip=item.Repo.Root+"\n"+label+"   ·   Изменённых файлов: "+number;
                    AutomationProperties.SetName(item.Button,item.Repo.Name+" · "+label+" · "+number);
                });
            });
        }
        catch(OperationCanceledException){}
    }
}
