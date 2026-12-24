using AvalonDock.Layout;
using AvalonDock.Serializer.Xml;
using System.Text;

namespace VibeCoder;

public partial class MainWindow
{
    internal AvalonDock.DockingManager Dock {get;private set;}=null!;
    string? dockFolder;
    int openRequest;

    // A WPF Border rounds its own fill only. Keep opaque editors inside the same curve.
    void ClipPaneContent(object sender,SizeChangedEventArgs e)
    {
        if(sender is not Grid {Parent:Border frame} panel)return;
        var radius=Math.Max(0,frame.CornerRadius.TopLeft-frame.BorderThickness.Left);
        panel.Clip=new RectangleGeometry(new Rect(e.NewSize),radius,radius);
    }

    void CreateDock()
    {
        if(dockFolder!=null&&SameFolder(dockFolder,Pref.Folder))return;
        RestoreDocumentPane();
        // Floating documents can only target the manager that created them.
        // Never reuse a manager for a different project.
        if(Dock!=null)
        {
            Dock.ActiveContentChanged-=ActiveChanged;
            open.Clear();
            Dock.Layout=new LayoutRoot();
            DockHost.Child=null;
        }
        dockFolder=Pref.Folder;
        Dock=(AvalonDock.DockingManager)((DataTemplate)FindResource("ProjectDock")).LoadContent();
        Dock.Theme=Pref.Dark?new AvalonDock.Themes.Vs2013DarkTheme():new AvalonDock.Themes.Vs2013LightTheme();
        Dock.ActiveContentChanged+=ActiveChanged;
        Dock.ContentDocking+=CheckDockOwner;
        DockHost.Child=Dock;
        WatchDocumentPaneLayout();
    }

    internal void CheckDockOwner(object? sender,AvalonDock.ContentDockingEventArgs e)
    {
        // Even special tabs such as "git" may exist in several windows. Match the
        // document object, not just its ID, before AvalonDock mutates either pane.
        if(sender!=Dock||e.Content is not LayoutDocument doc||doc.ContentId==null||
            !open.TryGetValue(doc.ContentId,out var own)||!ReferenceEquals(own,doc)||
            doc.Content is not FrameworkElement {DataContext:PageState page}||
            page.Folder!=""&&!SameFolder(page.Folder,Pref.Folder))e.Cancel=true;
    }

    internal PageState? Lookup(string id)=>id switch
    {
        "home"=>guide,"monitor"=>monitor,"git"=>git,"git-graph"=>graphPage,_ when id?.StartsWith("board-")==true=>LookupBoard(id),_=>Pages.Find(x=>x.Id==id&&SameFolder(x.Folder,Pref.Folder)&&!Catalog.Trash.Contains(id))
    };
    FrameworkElement View(PageState page)
    {
        FrameworkElement view=page.Kind switch
        {
            Kind.Chat=>new ChatPane(this,page),
            Kind.ProjectMap=>BoardDocument(page),
            Kind.Note or Kind.Library=>Editor(page),
            Kind.Issue=>Issue(page),
            Kind.Monitor=>MonitorView(),
            Kind.Git=>GitView(),
            Kind.GitGraph=>GraphView(),
            Kind.ProjectFile=>ProjectFileView(page),
            Kind.FileManager=>new FileManagerView(this,page),
            Kind.Result when page.Result!=null=>new ResultPane(this,page,page.Result,false),
            _=>Welcome()
        };
        view.DataContext=page;
        view.SetResourceReference(TextBlock.ForegroundProperty,"Ink");
        return view;
    }
    void RefreshHeader(LayoutDocument tab,PageState page)
    {
        var (symbol,type)=TabType(page);
        tab.IconSource=TabIcon(symbol);
        tab.Title=page.Caption;
        var title=page.Kind switch{Kind.Issue=>page.Ticket+" · "+page.Title,Kind.ProjectFile=>page.FilePath,_=>page.Title};
        tab.ToolTip=title==type?type:type+" · "+title;
    }

    void Register(LayoutDocument tab,PageState page)
    {
        tab.ContentId=page.Id;
        RefreshHeader(tab,page);
        tab.Closed+=(_,_)=>{
            if(tab.Content is FileManagerView files)files.Stop();
            if(open.GetValueOrDefault(page.Id)==tab)open.Remove(page.Id);
            if(page.Busy||page.SideChats.Any(c=>c.Busy))Info(page.Agent+" продолжает работать. Диалог доступен слева.");
        };
        open[page.Id]=tab;
    }
    LayoutDocument Tab(PageState page)
    {
        var tab=new LayoutDocument{Content=View(page)};
        Register(tab,page);return tab;
    }
    internal void Open(PageState page)
    {
        if(Catalog.Trash.Contains((page.MainChat??page).Id))
        {
            Info("Диалог находится в корзине. Восстановите его в разделе «Диалоги».");return;
        }
        if(page.MainChat is {} ownerChat)
        {
            var tabForChat=ownerChat.SideTabs.FirstOrDefault(t=>t.Chat==page);
            if(tabForChat==null)return;
            tabForChat.Closed=false;
            ownerChat.ActiveSide=tabForChat.Id;
            ownerChat.SideOpen=true;
            Open(ownerChat);
            if(open.GetValueOrDefault(ownerChat.Id)?.Content is ChatPane parent)parent.Workspace?.Select(tabForChat);
            return;
        }
        openRequest++;
        if(page.Folder!=""&&!SameFolder(page.Folder,Pref.Folder))
        {
            if(!Directory.Exists(page.Folder))
            {
                if(page.ReadOnlyHistory)
                {
                    var archive=Dialog(this,page.Title,820,650);
                    archive.Content=View(page);
                    if(testing){archive.WindowStartupLocation=WindowStartupLocation.Manual;archive.Left=-12000;}
                    archive.Show();
                }
                else Info("Папка недоступна: "+page.Folder);
                return;
            }
            var owner=session.OwnerOf(page.Folder)??this;
            owner.Switch(page.Folder);
            if(owner!=this)owner.ShowProjectWindow();
            owner.OpenRestored(page);
            return;
        }
        if(!open.TryGetValue(page.Id,out var tab))
        {
            var pane=Dock.Layout.Descendents().OfType<LayoutDocumentPane>()
                .FirstOrDefault(x=>x.SelectedContent?.IsActive==true)??
                Dock.Layout.Descendents().OfType<LayoutDocumentPane>().FirstOrDefault();
            if(pane==null){Arrange([page],false);return;}
            tab=Tab(page);
            pane.Children.Add(tab);
        }
        tab.IsSelected=true;tab.IsActive=true;Dock.ActiveContent=tab.Content;
        if(tab.Content is ChatPane chat)chat.FocusInput();
        QueueNav();
    }
    internal void Arrange(List<PageState> docs,bool split,bool vertical=false,int count=2)
    {
        resetting=true;
        try
        {
            RestoreDocumentPane();
            if(docs.Count==0)docs.Add(guide);
            open.Clear();
            var group=new LayoutDocumentPaneGroup {Orientation=vertical?Orientation.Vertical:Orientation.Horizontal};
            var total=split?Math.Clamp(count,1,docs.Count):1;
            var panes=Enumerable.Range(0,total).Select(_=>new LayoutDocumentPane()).ToArray();
            foreach(var pane in panes)group.Children.Add(pane);
            for(int i=0;i<docs.Count;i++)panes[i<total?i:0].Children.Add(Tab(docs[i]));
            Dock.Layout=new LayoutRoot{RootPanel=new LayoutPanel(group)};
        WatchDocumentPaneLayout();
            foreach(var pane in panes)pane.SelectedContentIndex=0;
            Open(docs[0]);
        }
        finally {resetting=false;}
    }
    internal void SaveLayout(string name)
    {
        var maximized=maximizedDocumentPane;
        if(maximized!=null)RestoreDocumentPane();
        using var buffer=new MemoryStream();
        new XmlLayoutSerializer(Dock).Serialize(buffer);
        Db.Set(LayoutPrefix+name,Convert.ToBase64String(buffer.ToArray()));
        Db.Set("side/"+LayoutPrefix+name,(Pref.RailHidden?"0":Sidebar.ActualWidth.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        if(maximized!=null)MaximizeDocumentPane(maximized);
    }
    internal bool Restore(string name)
    {
        var data=Db.Get(LayoutPrefix+name);
        if(data==null)return false;
        RestoreDocumentPane();
        resetting=true;
        try
        {
            var xml=new XmlLayoutSerializer(Dock);
            using var buffer=new MemoryStream(Convert.FromBase64String(data));
            open.Clear();
            xml.LayoutSerializationCallback+=(_,e)=>{
                var page=Lookup(e.Model.ContentId);
                if(page!=null)e.Content=View(page);
                else e.Cancel=true;
            };
            xml.Deserialize(buffer);
            WatchDocumentPaneLayout();
            foreach(var tab in Dock.Layout.Descendents().OfType<LayoutDocument>().ToList())
            {
                var page=Lookup(tab.ContentId);
                if(page==null)continue;
                if(tab.Content is not FrameworkElement el || el.DataContext!=page)tab.Content=View(page);
                Register(tab,page);
            }
            if(double.TryParse(Db.Get("side/"+LayoutPrefix+name),System.Globalization.CultureInfo.InvariantCulture,out var rail))
            {
                Pref.RailHidden=rail<10;
                if(rail>=190)Pref.Rail=rail;
                SetSidebar();
            }
            if(open.Count==0)Open(guide);
            QueueNav();return true;
        }
        catch(Exception ex){Info("Не удалось восстановить раскладку. "+ex.Message);return false;}
        finally {resetting=false;}
    }
    void Layouts(object sender,RoutedEventArgs e)
    {
        var items=new List<(string,Action)>();
        void Split(bool dual,bool vertical=false,int count=2)
        {
            var docs=open.Values.Select(x=>Lookup(x.ContentId)!).Where(x=>x!=null)
                .OrderByDescending(x=>x==CurrentPage).ToList();
            if(dual&&docs.Count<count){Info($"Для этой раскладки откройте хотя бы {count} вкладки.");return;}
            Arrange(docs,dual,vertical,count);
        }
        items.Add(("Все вкладки в одной группе",()=>Split(false)));
        items.Add(("Две колонки",()=>Split(true)));
        items.Add(("Две строки",()=>Split(true,true)));
        items.Add(("Три колонки",()=>Split(true,false,3)));
        items.Add(("Три строки",()=>Split(true,true,3)));
        if(CurrentPage is {} active && open.TryGetValue(active.Id,out var tab))
        {
            items.Add(("В отдельное окно",()=>tab.Float()));
            if(active.Kind is Kind.Note or Kind.Chat)items.Add(("Переименовать вкладку",()=>Rename(active)));
        }
        items.Add(("-",()=>{}));
        items.Add(("Сохранить раскладку…",()=>{
            if(Ask(this,"Имя раскладки") is not {Length:>0} name||name=="~")return;
            if(Db.Get(LayoutPrefix+name)!=null&&MessageBox.Show(this,"Заменить раскладку «"+name+"»?","VibeCoder",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
            Flush();SaveLayout(name);Info("Раскладка сохранена");
        }));
        foreach(var name in Db.Layouts(LayoutPrefix).Where(x=>x!="~"))
            items.Add(("Открыть  ·  "+name,()=>{if(!Restore(name))Arrange([guide],false);}));
        Popup((Button)sender,items);
    }
}
