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
    readonly HashSet<PageState> dirty=[];
    readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromMilliseconds(400)};
    readonly Dictionary<string,List<ModelInfo>> catalogs=[];
    readonly Dictionary<string,Task<List<ModelInfo>>> lookups=[];
    readonly PageState guide=new(){Id="home",Kind=Kind.Guide,Title="Начало"};
    readonly PageState monitor=new(){Id="monitor",Kind=Kind.Monitor,Title="Диспетчер агентов"};
    bool stopping,resetting,navPending;
    internal static readonly string[] Agents=["Codex","Claude","Kimi"];
    internal PageState? CurrentPage=>(Dock.ActiveContent as FrameworkElement)?.DataContext as PageState;
    internal string LayoutPrefix=>"layout/"+Pref.Folder.ToUpperInvariant()+"/";
    IEnumerable<PageState> ProjectPages=>Pages.Where(d=>d.Folder.Equals(Pref.Folder,StringComparison.OrdinalIgnoreCase));
    public MainWindow(string? folder=null,bool testing=false)
    {
        this.testing=testing;
        Db=new Store(App.DataDir);
        Pref=JsonSerializer.Deserialize<Preferences>(Db.Get("settings")??"{}")!;
        if(folder!=null)Pref.Folder=Path.GetFullPath(folder);
        if(!Directory.Exists(Pref.Folder))Pref.Folder=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        App.Theme(Pref.Dark,Pref.AccentColor);
        InitializeComponent();
        Width=Pref.Width;
        Height=Pref.Height;
        Pages=Db.Load();
        foreach(var page in Pages)Observe(page);
        timer.Tick+=(_,_)=>{timer.Stop();Flush();};
        Loaded+=(_,_)=>{
            if(!testing)TrayIcon=new Tray(this);
            TrayIcon?.RememberState();
            StateChanged+=(_,_)=>TrayIcon?.RememberState();
            Closed+=(_,_)=>TrayIcon?.Dispose();
            ApplyTheme();BuildCategories();SetSidebar();UpdateProject();
            if(!Restore("~"))Open(guide);
            if(open.TryGetValue(Pref.Active,out var doc))doc.IsActive=true;
            if(Pref.Category=="git"&&!Pref.RailHidden&&!open.ContainsKey(graphPage.Id))OpenGraph();
            UpdateNav();
            if(!testing&&Environment.GetCommandLineArgs().Contains("--import-history"))_=ImportLocalHistory();
        };
    }

    void WindowBarResized(object sender,SizeChangedEventArgs e)
    {
        var labels=e.NewSize.Width<1060?Visibility.Collapsed:Visibility.Visible;
        CodexLabel.Visibility=ClaudeLabel.Visibility=KimiLabel.Visibility=labels;
    }

    void MinimizeWindow(object sender,RoutedEventArgs e)=>SystemCommands.MinimizeWindow(this);
    void ToggleMaximized(object sender,RoutedEventArgs e)
    {
        if(WindowState==WindowState.Maximized)SystemCommands.RestoreWindow(this);
        else SystemCommands.MaximizeWindow(this);
    }
    void CloseWindow(object sender,RoutedEventArgs e)=>SystemCommands.CloseWindow(this);

    internal void ApplyTheme()
    {
        App.Theme(Pref.Dark,Pref.AccentColor);
        tabIcons.Clear();
        Dock.Theme=Pref.Dark?new Vs2013DarkTheme():new Vs2013LightTheme();
        foreach(var (id,tab) in open)
            if(Lookup(id) is {} page)RefreshHeader(tab,page);
    }
    void Observe(PageState page)
    {
        page.PropertyChanged+=(_,args)=>{
            if(args.PropertyName is "Live" or "Activity" or "Subtitle" or "Caption" or "Busy" or "Waiting")return;
            Changed(page);
        };
        page.History.CollectionChanged+=(_,_)=>{
            if(page.Imported)page.Updated=DateTime.Now;
            Changed(page);
        };
    }
    internal PageState Add(PageState page)
    {
        if(page.Folder=="")page.Folder=Pref.Folder;
        Observe(page);Pages.Add(page);Changed(page);return page;
    }
    internal void Changed(PageState page)
    {
        if(stopping)return;
        if(!page.Imported)page.Updated=DateTime.Now;
        page.Refresh();
        if(open.TryGetValue(page.Id,out var doc))RefreshHeader(doc,page);
        if(page.Kind is Kind.Chat or Kind.Note or Kind.Issue or Kind.Library or Kind.Result or Kind.ProjectFile)dirty.Add(page);
        timer.Start();
        QueueNav();
    }
    internal void Flush()
    {
        if(dirty.Count>0)Db.SaveBatch(dirty);
        dirty.Clear();
        Db.Set("settings",JsonSerializer.Serialize(Pref));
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
        Pref.Projects.RemoveAll(x=>x.Equals(Pref.Folder,StringComparison.OrdinalIgnoreCase));
        Pref.Projects.Insert(0,Pref.Folder);
        var dir=new DirectoryInfo(Pref.Folder);
        ProjectTitle.Text=dir.Name;
        FolderText.ToolTip=ProjectTitle.ToolTip=FolderText.Text=Pref.Folder;
        Title=dir.Name+"   —   VibeCoder";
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
    void Projects(object s,RoutedEventArgs e)
    {
        var entries=new List<(string,Action)>{("Открыть папку…",PickProject)};
        entries.AddRange(Pref.Projects.Where(Directory.Exists).Select(x=>(x,(Action)(()=>Switch(x)))));
        Popup((Button)s,entries);
    }
    internal void PickProject()
    {
        var picker=new OpenFolderDialog{Title="Рабочая папка VibeCoder",InitialDirectory=Pref.Folder};
        if(picker.ShowDialog(this)==true)Switch(picker.FolderName);
    }
    internal void Switch(string path)
    {
        if(!Directory.Exists(path)){Info("Папка недоступна: "+path);return;}
        if(path.Equals(Pref.Folder,StringComparison.OrdinalIgnoreCase))return;
        SaveLayout("~");Flush();Pref.Folder=path;
        Search.Clear();UpdateProject();
        if(!Restore("~"))Arrange([guide],false);
        if(Pref.Category=="git"&&!Pref.RailHidden)OpenGraph();
        UpdateNav();Flush();
    }
    void Home(object s,RoutedEventArgs e)=>Open(guide);
    void Monitor(object s,RoutedEventArgs e)=>Open(monitor);
    void NewNote(object s,RoutedEventArgs e)=>Note();
    void Launch(object sender,RoutedEventArgs e)=>Chat((string)((Button)sender).Tag);
    internal PageState Chat(string agent,string draft="",string? ticket=null,bool direct=false)
    {
        if(ChatAgent.SelectedIndex>0&&ChatAgent.SelectedItem as string!=agent)ChatAgent.SelectedIndex=0;
        Pref.ChatGroups[LocalHistory.Normalize(Pref.Folder)]=true;
        var page=Add(new PageState{Kind=Kind.Chat,Agent=agent,Direct=direct,Title="Новый диалог",Draft=draft,
            Ticket=ticket??CurrentPage?.Ticket??"",Status="Готов"});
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
    void Hotkey(object s,KeyEventArgs e)
    {
        if(Keyboard.Modifiers==(ModifierKeys.Control|ModifierKeys.Shift)&&e.Key is Key.E or Key.G)
        {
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
            case Key.M:Open(monitor);break;
            case Key.W:if(CurrentPage!=null&&open.TryGetValue(CurrentPage.Id,out var tab))tab.Close();break;
            case Key.K:SelectCategory("search",false);Search.Focus();Search.SelectAll();break;
            default:return;
        }
        e.Handled=true;
    }
    void ClosingApp(object? s,CancelEventArgs e)
    {
        if(stopping)return;
        if(Pages.Any(d=>d.Busy)&&MessageBox.Show(this,"Остановить работающих агентов и выйти?","VibeCoder",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)
        {e.Cancel=true;return;}
        try
        {
            SaveLayout("~");
            if(!Pref.RailHidden)Pref.Rail=Sidebar.ActualWidth;
            Pref.Maximized=WindowState==WindowState.Maximized;
            Pref.Width=RestoreBounds.Width;Pref.Height=RestoreBounds.Height;
            if(!double.IsFinite(Pref.Width)||Pref.Width<940)Pref.Width=1320;
            if(!double.IsFinite(Pref.Height)||Pref.Height<620)Pref.Height=840;
            foreach(var d in Pages.Where(d=>d.Busy))
            {
                d.Status="Прерван"; if(d.Live!="")d.Add(d.Agent,d.Live); d.Stop?.Cancel();
            }
            Flush();
        }
        catch(Exception ex){e.Cancel=true;MessageBox.Show(this,ex.Message,"Ошибка сохранения");return;}
        stopping=true;timer.Stop();autoFetch.Stop();StopExplorer();lifetime.Cancel();Db.Dispose();
    }
}
