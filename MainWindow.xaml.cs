using System.ComponentModel;
using System.Text;
using System.Text.Json;
using System.Windows.Input;
using System.Windows.Threading;
using AvalonDock.Layout;
using AvalonDock.Serializer.Xml;
using AvalonDock.Themes;
using Microsoft.Win32;

namespace VibeCoder;

public partial class MainWindow : Window
{
    internal readonly Preferences Pref;
    internal readonly Store Db;
    internal readonly List<PageState> Pages;
    readonly bool testing;
    readonly CancellationTokenSource lifetime=new();
    readonly Dictionary<string,LayoutDocument> open=[];
    internal Tray? TrayIcon;
    readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromMilliseconds(400)};
    readonly Dictionary<string,List<ModelInfo>> catalogs=[];
    readonly Dictionary<string,Task<List<ModelInfo>>> lookups=[];
    readonly PageState guide=new(){Id="home",Kind=Kind.Guide,Title="Начало"};
    readonly PageState monitor=new(){Id="monitor",Kind=Kind.Monitor,Title="Диспетчер агентов"};
    bool stopping,resetting,navPending;
    internal static readonly string[] Agents=["Codex","Claude","Kimi"];
    internal PageState? CurrentPage=>(Dock.ActiveContent as FrameworkElement)?.DataContext as PageState;
    internal string LayoutPrefix=>"layout/"+Pref.Folder.ToUpperInvariant()+"/";
    IEnumerable<PageState> ProjectPages=>Pages.Where(d=>SameFolder(d.Folder,Pref.Folder));
    public MainWindow(string? folder=null,bool testing=false):this(folder,testing,null){}
    MainWindow(string? folder,bool testing,ProjectSession? shared)
    {
        this.testing=testing;
        session=shared??new ProjectSession();
        Db=session.Db;
        Pages=session.Pages;
        if(shared==null)
        {
            Pref=JsonSerializer.Deserialize<Preferences>(Db.Get("settings")??"{}")!;
            InitializeProjects(folder);
            ownedProjects.UnionWith(Pref.OpenProjects);
            App.Theme(Pref.Dark,Pref.AccentColor);
        }
        else
        {
            Pref=shared.Main.Pref.ForFolder(folder!);
            Pref.Active="";Pref.Rail=264;Pref.RailHidden=false;Pref.Category="chats";Pref.Maximized=false;
        }
        InitializeComponent();
        InitializeRibbonIcon();
        CreateDock();
        EnableProjectDrop(WindowBar);
        EnableProjectDrop(StartProjects);
        Width=Pref.Width;Height=Pref.Height;
        session.Windows.Add(this);
        timer.Tick+=(_,_)=>{timer.Stop();Flush();};
        Loaded+=(_,_)=>{
            InitializeTray();
            StateChanged+=(_,_)=>TrayIcon?.RememberState();
            Closed+=(_,_)=>TrayIcon?.Dispose();
            ApplyTheme();BuildCategories();LoadProject(true);InitializeLimits();
            if(shared==null&&!testing)_=RestoreDeviceAccess();
            if(shared==null&&!testing&&Environment.GetCommandLineArgs().Contains("--import-history"))_=ImportLocalHistory();
        };
    }

    void WindowBarResized(object sender,SizeChangedEventArgs e)
    {
        if(AgentTools==null)return;
        FitToolbar(e.NewSize.Width);
    }
    void FitToolbar(double space)
    {
        BrandLabel.Visibility=space<1150?Visibility.Collapsed:Visibility.Visible;
        RevealProject();
    }

    void MinimizeWindow(object sender,RoutedEventArgs e)=>SystemCommands.MinimizeWindow(this);
    void ToggleMaximized(object sender,RoutedEventArgs e)
    {
        if(WindowState==WindowState.Maximized)SystemCommands.RestoreWindow(this);
        else SystemCommands.MaximizeWindow(this);
    }
    void CloseWindow(object sender,RoutedEventArgs e)
    {
        if(this!=session.Main||TrayIcon==null){SystemCommands.CloseWindow(this);return;}
        if(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))ExitSession();
        else TrayIcon.Hide();
    }

    internal void ApplyTheme()
    {
        App.Theme(Pref.Dark,Pref.AccentColor);
        tabIcons.Clear();
        Dock.Theme=Pref.Dark?new Vs2013DarkTheme():new Vs2013LightTheme();
        foreach(var (id,tab) in open)
        {
            if(Lookup(id) is {} page)RefreshHeader(tab,page);
            if(tab.Content is FileManagerView files)files.RefreshAppearance();
        }
    }
    internal PageState Add(PageState page)
    {
        if(page.Folder=="")page.Folder=Pref.Folder;
        Observe(page);Pages.Add(page);Changed(page);return page;
    }
    internal void Info(string text)
    {
        Notice.Text=text;Notice.ToolTip=text;
    }
    void QueueNav()
    {
        if(navPending||stopping)return;
        navPending=true;
        Dispatcher.InvokeAsync(()=>{navPending=false;if(!stopping)UpdateNav();},DispatcherPriority.Background);
    }
    void ActiveChanged(object? s,EventArgs e)
    {
        if(resetting||stopping||!IsLoaded)return;
        Pref.Active=CurrentPage?.Id??"";
        QueueNav();
    }
    void UpdateProject()
    {
        ConfigureAutoFetch();
        RememberProject(Pref.Folder);
        FolderText.ToolTip=FolderText.Text=Pref.Folder;
        UpdateProjectTitle();
        RenderProjects();
    }

    internal void Rename(PageState d)
    {
        if(Ask(this,"Название вкладки",d.Title) is {Length:>0} name)d.Title=name;
    }
    void SearchChanged(object sender,TextChangedEventArgs e)
    {
        if(!IsLoaded)return;
        Placeholder.Visibility=Search.Text==""?Visibility.Visible:Visibility.Collapsed;
        ClearFilter.Visibility=Search.Text==""?Visibility.Collapsed:Visibility.Visible;
        QueueNav();
    }
    void ClearSearch(object s,RoutedEventArgs e)=>Search.Clear();
    internal void PickProject()
    {
        var picker=new OpenFolderDialog{Title="Рабочая папка VibeCoder",InitialDirectory=HasProject?Pref.Folder:Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)};
        if(picker.ShowDialog(this)==true)Switch(picker.FolderName);
    }
    internal void Switch(string path)
    {
        if(!Directory.Exists(path)){Info("Папка недоступна: "+path);return;}
        path=LocalHistory.Normalize(Path.GetFullPath(path));
        if(session.OwnerOf(path) is {} owner&&owner!=this){owner.Switch(path);owner.ShowProjectWindow();return;}
        if(SameFolder(path,Pref.Folder))return;
        SaveProject();Flush();Pref.Folder=path;
        LoadProject();Flush();
    }
    void Home(object s,RoutedEventArgs e)=>Open(guide);
    void Monitor(object s,RoutedEventArgs e)
    {
        if(!HasProject&&Conversations.FirstOrDefault(d=>d.Busy&&Directory.Exists(d.Folder)) is {} running)Switch(running.Folder);
        if(HasProject)Open(monitor);else Info("Нет работающих агентов");
    }
    void NewNote(object s,RoutedEventArgs e)=>Note();
    void Launch(object sender,RoutedEventArgs e)=>Chat((string)((Button)sender).Tag);
    internal PageState Chat(string agent,string draft="",string? ticket=null,bool direct=false,string? groupId=null)
    {
        if(ChatAgent.SelectedIndex>0&&ChatAgent.SelectedItem as string!=agent)ChatAgent.SelectedIndex=0;
        Pref.ChatGroups[LocalHistory.Normalize(Pref.Folder)]=true;
        var target=groupId??Catalog.Current(Pref.Folder);
        var group=Catalog.Find(Pref.Folder,target);
        var inherited=target==""&&CurrentPage is {} previous&&Catalog.GroupOf(previous)==ChatFolder.Loose?previous.Ticket:"";
        var page=Add(new PageState{Kind=Kind.Chat,Agent=agent,Direct=direct,Title="Новый диалог",Draft=draft,
            Ticket=ticket??group?.Ticket??inherited,Status="Готов"});
        if(target!="")
        {
            Catalog.Move(page,target);
            SaveCatalog();
        }
        else if(Catalog.Collapsed(Pref.Folder,null))
        {
            Catalog.Collapse(Pref.Folder,null,false);
            SaveCatalog();
        }
        chatSection=ChatSection.Dialogs;
        RevealList("chats");Open(page);return page;
    }
    internal PageState Note(string body="",string? ticket=null,string title="Новая заметка")
    {
        var d=Add(new PageState{Kind=Kind.Note,Title=title,Body=body,Ticket=ticket??CurrentPage?.Ticket??""});
        RevealList("notes");Open(d);
        if(body=="")Dispatcher.InvokeAsync(()=>{
            if(!stopping&&IsActive&&CurrentPage==d&&open.TryGetValue(d.Id,out var tab)&&
               tab.Content is FrameworkElement {Tag:TextBox {IsVisible:true,IsLoaded:true} field}&&Window.GetWindow(field)==this)
            {
                field.Focus();field.SelectAll();
            }
        },DispatcherPriority.ContextIdle);
        return d;
    }
    void Library(object s,RoutedEventArgs e)=>Open(ProjectPages.FirstOrDefault(x=>x.Kind==Kind.Library)??
        Add(new PageState{Kind=Kind.Library,Title="Инструкции и шаблоны"}));
    static ChatGallery? FindGallery(DependencyObject? element)
    {
        while(element is Visual v)
        {
            if(v is ChatGallery gallery)return gallery;
            element=VisualTreeHelper.GetParent(v);
        }
        return null;
    }
    void Hotkey(object s,KeyEventArgs e)
    {
        if(e.OriginalSource is DependencyObject focused&&FindGallery(focused)!=null)return;
        if(e.Key is Key.D1 or Key.D2&&Keyboard.Modifiers==ModifierKeys.Control)
            for(var parent=e.OriginalSource as Visual;parent!=null;parent=VisualTreeHelper.GetParent(parent) as Visual)
                if(parent is AnswerMapPane)return;
        if(Keyboard.Modifiers==(ModifierKeys.Control|ModifierKeys.Alt)&&(e.Key==Key.System?e.SystemKey:e.Key)==Key.S&&Dock.ActiveContent is ChatPane pane)
        {
            if(!e.IsRepeat)pane.ToggleSide();
            e.Handled=true;return;
        }
        if(Keyboard.Modifiers==ModifierKeys.Control&&Dock.ActiveContent is ChatPane {Workspace:{IsKeyboardFocusWithin:true} workspace})
        {
            if(e.Key==Key.W&&workspace.Current is {} tab){workspace.Close(tab);e.Handled=true;return;}
            if(e.Key==Key.T){workspace.NewTab();e.Handled=true;return;}
        }
        if(Keyboard.Modifiers==(ModifierKeys.Control|ModifierKeys.Shift)&&e.Key==Key.O)
        {PickProject();e.Handled=true;return;}
        if(!HasProject)
        {
            if(Keyboard.Modifiers==ModifierKeys.Control&&e.Key==Key.M){Monitor(s,e);e.Handled=true;}
            return;
        }
        if(Keyboard.Modifiers==(ModifierKeys.Control|ModifierKeys.Shift)&&e.Key==Key.F)
        {
            if(!e.IsRepeat)NewFileManager(s,e);
            e.Handled=true;return;
        }
        if(Keyboard.Modifiers==ModifierKeys.Control&&Dock.ActiveContent is FileManagerView files&&(e.Key==Key.T||e.Key==Key.W&&files.Active.TabCount>1))
        {
            files.TabCommand(e.Key==Key.T);e.Handled=true;return;
        }
        if(Keyboard.Modifiers==(ModifierKeys.Control|ModifierKeys.Shift)&&e.Key is Key.E or Key.G)
        {
            if(e.Key==Key.G&&Graph?.Commits.IsKeyboardFocusWithin==true&&Graph.Commits.SelectedItem is GitCommit)return;
            SelectCategory(e.Key==Key.E?"files":"git",false);e.Handled=true;return;
        }
        if(Keyboard.Modifiers!=ModifierKeys.Control)return;
        if(e.OriginalSource is TextBox {Tag:MarkdownEditor} or MarkdownView {IsReadOnly:false}&&e.Key==Key.B)return;
        switch(e.Key)
        {
            case Key.D1:Chat("Codex");break;
            case Key.D2:Chat("Claude");break;
            case Key.D3:Chat("Kimi");break;
            case Key.N:Note();break;
            case Key.O:PickResult();break;
            case Key.B:ToggleSidebar(s,new());break;
            case Key.M:Monitor(s,e);break;
            case Key.W:if(CurrentPage!=null&&open.TryGetValue(CurrentPage.Id,out var tab))tab.Close();break;
            case Key.K:SelectCategory("search",false);Search.Focus();Search.SelectAll();break;
            default:return;
        }
        e.Handled=true;
    }
    void ClosingApp(object? s,CancelEventArgs e)
    {
        if(stopping)return;
        if(!exitConfirmed&&this==session.Main&&TrayIcon is {} tray&&!Dispatcher.HasShutdownStarted&&!App.EndingSession)
        {
            e.Cancel=true;
            bool exit=Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
            Dispatcher.InvokeAsync(()=>{if(!stopping){if(exit)ExitSession();else tray.Hide();}});
            return;
        }
        bool last=session.Windows.Count==1;
        if(last&&!exitConfirmed&&Conversations.Any(d=>d.Busy)&&!ConfirmAgentShutdown())
        {e.Cancel=true;return;}
        try
        {
            SaveProject();
            Pref.Maximized=WindowState==WindowState.Maximized;
            Pref.Width=RestoreBounds.Width;Pref.Height=RestoreBounds.Height;
            if(!double.IsFinite(Pref.Width)||Pref.Width<940)Pref.Width=1320;
            if(!double.IsFinite(Pref.Height)||Pref.Height<620)Pref.Height=840;
            if(last)foreach(var d in Conversations.Where(d=>d.Busy))
            {
                d.Status="Прерван"; if(d.Live!="")d.Add(d.Agent,d.Live); d.Stop?.Cancel();
            }
            Flush();
        }
        catch(Exception ex){e.Cancel=true;MessageBox.Show(this,ex.Message,"Ошибка сохранения");return;}
        stopping=true;timer.Stop();limitsTimer.Stop();autoFetch.Stop();StopExplorer();StopGitList();CancelDiscovery();lifetime.Cancel();
        FinishWindow(last);
    }
}
