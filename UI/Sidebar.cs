using System.Windows.Automation;
using System.Windows.Controls.Primitives;

namespace VibeCoder;

public partial class MainWindow
{
    const string BranchIcon="M6,3 V15 M9,18 A3,3 0 1 1 3,18 A3,3 0 1 1 9,18 Z M21,6 A3,3 0 1 1 15,6 A3,3 0 1 1 21,6 Z M18,9 Q18,17 9,18";
    static readonly (string Id,string Title,string Geometry)[] Sections=
    [
        ("chats","Диалоги","M6,4 H18 Q21,4 21,7 V14 Q21,17 18,17 H11 L5,21 V17 Q3,17 3,14 V7 Q3,4 6,4 Z M7,9 H17 M7,13 H13"),
        ("files","Проводник","M9,3 H18 L22,7 V17 H16 M17,3 V8 H22 M3,7 H12 L16,11 V21 H3 Z M11,7 V12 H16"),
        ("git","Контроль версий",BranchIcon),
        ("notes","Заметки","M6,3 H18 Q20,3 20,5 V15 L14,21 H6 Q4,21 4,19 V5 Q4,3 6,3 Z M14,21 V16 Q14,15 15,15 H20 M8,8 H16 M8,12 H13"),
        ("results","Результаты","M4,4 H20 Q22,4 22,6 V18 Q22,20 20,20 H4 Q2,20 2,18 V6 Q2,4 4,4 Z M3,17 L9,10 L14,15 L17,12 L22,17 M15,8 H17"),
        ("jira","Задачи Jira","M10,4 H6 Q3,4 3,7 V18 Q3,21 6,21 H17 Q20,21 20,18 V12 M7,11 L11,15 L21,4"),
        ("star","Избранное","M12,2 L15,8.5 L22,9.3 L16.8,14 L18.2,21 L12,17.4 L5.8,21 L7.2,14 L2,9.3 L9,8.5 Z"),
        ("busy","В работе","M2,12 H7 L10,4 L14,20 L17,12 H22"),
        ("folders","Проекты","M2,7 Q2,5 4,5 H9 L11,7 H20 Q22,7 22,9 V18 Q22,20 20,20 H4 Q2,20 2,18 Z M2,10 H22"),
        ("search","Общий поиск","M17,10 A7,7 0 1 1 3,10 A7,7 0 1 1 17,10 M15,15 L21,21")
    ];
    readonly Dictionary<string,Button> categories=[];
    void BuildCategories()
    {
        if(!Sections.Any(x=>x.Id==Pref.Category))Pref.Category="chats";
        Pref.ChatGroups=new(Pref.ChatGroups,StringComparer.OrdinalIgnoreCase);
        AllChats.IsChecked=Pref.AllChatProjects;
        ChatAgent.ItemsSource=new string[]{"Все агенты","Codex","Claude","Kimi"};
        ChatAgent.SelectedIndex=0;
        foreach(var (id,title,geometry) in Sections)
        {
            var shortcut=id switch{"search"=>"  ·  Ctrl+K","files"=>"  ·  Ctrl+Shift+E","git"=>" (Git)  ·  Ctrl+Shift+G",_=>""};
            var b=Btn("",()=>SelectCategory(id),"",title+shortcut);
            b.Margin=new Thickness(1,2,1,2);b.Height=41;b.Padding=new Thickness(7);b.Tag=id;
            AutomationProperties.SetName(b,title);
            b.Content=new System.Windows.Shapes.Path{Data=Geometry.Parse(geometry),Width=19,Height=19,
                Stretch=Stretch.Uniform,StrokeThickness=1.65,StrokeLineJoin=PenLineJoin.Round,
                StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round};
            Categories.Children.Add(b);categories[id]=b;
        }
    }

    void SetSidebar()
    {
        Sidebar.MinWidth=Pref.RailHidden?0:205;
        Sidebar.Width=new GridLength(Pref.RailHidden?0:Math.Clamp(Pref.Rail,205,440));
        SidebarBody.Visibility=Divider.Visibility=Pref.RailHidden?Visibility.Collapsed:Visibility.Visible;
        Gutter.Width=new GridLength(Pref.RailHidden?0:7);
        Fold.ToolTip=(Pref.RailHidden?"Развернуть":"Свернуть")+" боковую панель  ·  Ctrl+B";
        Fold.Content=Pref.RailHidden?"\uE700":"\uE76B";
        QueueNav();
    }
    void ToggleSidebar(object s,RoutedEventArgs e)
    {
        if(!Pref.RailHidden&&Sidebar.ActualWidth>=205)Pref.Rail=Sidebar.ActualWidth;
        Pref.RailHidden=!Pref.RailHidden;SetSidebar();timer.Start();
        if(!Pref.RailHidden&&Pref.Category=="git")OpenGraph();
    }
    void RevealList(string category)
    {
        if(!Pref.RailHidden)SelectCategory(category,false);
    }
    internal void SelectCategory(string id,bool toggle=true)
    {
        if(!categories.ContainsKey(id))return;
        if(toggle&&Pref.Category==id&&!Pref.RailHidden){ToggleSidebar(this,new());return;}
        Pref.Category=id;
        if(Pref.RailHidden){Pref.RailHidden=false;SetSidebar();}
        Search.Clear();ListScroll.ScrollToHome();
        UpdateNav();timer.Start();
        if(id=="git")OpenGraph();
        if(id=="search")Search.Focus();
    }
    void HideToTray(object s,RoutedEventArgs e)=>TrayIcon?.Hide();
    void ListTabs(object s,RoutedEventArgs e)
    {
        var menu=TabMenu();
        menu.PlacementTarget=(Button)s;menu.Placement=PlacementMode.Bottom;menu.IsOpen=true;
    }

    internal ContextMenu TabMenu()
    {
        var menu=new ContextMenu{MaxHeight=520,VerticalOffset=4};
        foreach(var (id,tab) in open)
        {
            if(Lookup(id) is not {} page)continue;
            var title=page.Kind==Kind.Issue?page.Ticket+" · "+page.Title:page.Title;
            var item=new MenuItem{Header=title,HeaderTemplate=MenuLabel,ToolTip=tab.ToolTip,
                Icon=new Image{Source=tab.IconSource,Width=16,Height=16}};
            item.Click+=(_,_)=>Open(page);
            menu.Items.Add(item);
        }
        return menu;
    }
    void CategoryCommand(object sender,RoutedEventArgs e)
    {
        switch(Pref.Category)
        {
            case "chats":Popup((Button)sender,Agents.Select(a=>(a,(Action)(()=>Chat(a)))));break;
            case "notes":Note();break;
            case "results":PickResult();break;
            case "jira":SyncJira(JiraButton,e);break;
            case "busy":Monitor(sender,e);break;
            case "folders":PickProject();break;
            case "files":RefreshExplorer();break;
            case "git":
                RefreshGitList();
                if(open.GetValueOrDefault("git")?.Content is GitPanel panel)panel.Reload();
                break;
            case "search":Search.Focus();break;
        }
    }

    void UpdateNav()
    {
        var active=Pages.Count(x=>x.Busy);
        var waiting=Pages.Count(x=>x.Waiting);
        TrayIcon?.Update(active,waiting);
        Count.Text=active==0?"  Агенты":$"  Агенты  ·  {active}";
        if(open.TryGetValue("monitor",out var watch)&&watch.Content is FrameworkElement element)PopulateMonitor((StackPanel)element.Tag);
        var cat=Pref.Category;
        foreach(var (key,b) in categories)
        {
            bool current=key==cat&&!Pref.RailHidden;
            b.Background=Paint(current?"Tint":"Rail");
            ((System.Windows.Shapes.Path)b.Content).Stroke=Paint(key=="busy"&&waiting>0?"Warning":current?"Brand":"Muted");
        }
        if(cat!="git"||Pref.RailHidden)StopGitList();
        if(Pref.RailHidden){StopExplorer();return;}
        ListTitle.Text=Sections.First(x=>x.Id==cat).Title;
        ListTitle.FontSize=cat=="git"?16:18;
        Placeholder.Text=cat=="search"?"Во всех проектах":cat=="jira"?"Ключ или текст задачи":"Поиск по списку";
        JiraBar.Visibility=cat=="jira"?Visibility.Visible:Visibility.Collapsed;
        HistoryBar.Visibility=cat=="chats"?Visibility.Visible:Visibility.Collapsed;
        ChatGroupsButton.Visibility=HistoryBar.Visibility;
        ExplorerTree.Visibility=cat=="files"?Visibility.Visible:Visibility.Collapsed;
        CollapseFiles.Visibility=cat=="files"?Visibility.Visible:Visibility.Collapsed;
        GitTree.Visibility=cat=="git"?Visibility.Visible:Visibility.Collapsed;
        GitToolbar.Visibility=GitTree.Visibility;
        ListScroll.Visibility=cat is "files" or "git"?Visibility.Collapsed:Visibility.Visible;
        if(cat=="files")Placeholder.Text="Найти файл или папку";
        if(cat=="git")Placeholder.Text="Ветки, теги и файлы";
        ClearFilter.Visibility=Search.Text.Length>0?Visibility.Visible:Visibility.Collapsed;
        JiraButton.Visibility=cat=="jira"?Visibility.Visible:Visibility.Collapsed;
        ImportButton.Visibility=cat=="chats"?Visibility.Visible:Visibility.Collapsed;
        LibraryButton.Visibility=cat=="notes"?Visibility.Visible:Visibility.Collapsed;
        GitButton.Visibility=cat is "folders" or "git"?Visibility.Visible:Visibility.Collapsed;
        GitButton.Content="Локальные изменения";
        GitButton.ToolTip="Показать изменения во всём репозитории";
        CategoryAction.Visibility=cat is "star" or "search"?Visibility.Collapsed:Visibility.Visible;
        (CategoryAction.Content,CategoryAction.ToolTip)=cat switch
        {
            "chats"=>("\uE710","Новый диалог"),"notes"=>("\uE710","Новая заметка"),"jira"=>("\uE72C","Обновить Jira"),
            "files"=>("\uE72C","Обновить дерево"),"git"=>("\uE72C","Обновить дерево и граф Git"),
            "results"=>("\uE8B7","Открыть результат · Ctrl+O"),"folders"=>("\uE8B7","Открыть папку"),_=>("\uE8A7","Диспетчер агентов")
        };
        Navigation.Children.Clear();
        var term=Search.Text.Trim();
        if(cat=="files"){ShowExplorer(term);return;}
        StopExplorer();
        if(cat=="git"){ShowGitList(term);return;}
        if(cat=="jira")ShowJiraList(term);
        else if(cat=="folders")
        {
            foreach(var path in Pref.Projects.Where(x=>x.Contains(term,StringComparison.OrdinalIgnoreCase)))
                Navigation.Children.Add(Row(new DirectoryInfo(path).Name,path,Text("\uE8B7",16,"Muted"),path==Pref.Folder,()=>Switch(path),path));
        }
        else
        {
            IEnumerable<PageState> docs=cat switch
            {
                "chats"=>Pages.Where(x=>x.Kind==Kind.Chat&&
                    (ChatAgent.SelectedIndex<=0||x.Agent==ChatAgent.SelectedItem as string)),
                "notes"=>ProjectPages.Where(x=>x.Kind==Kind.Note),
                "results"=>ProjectPages.Where(x=>x.Kind==Kind.Result),
                "star"=>ProjectPages.Where(x=>x.Pinned),
                "busy"=>Pages.Where(x=>x.Busy||x.Waiting),
                _=>term.Length==0?[]:Pages
            };
            if(term.Length>0)
            {
                if(dirty.Count>0)Flush();
                var ids=Db.Search(term);
                docs=docs.Where(x=>ids.Contains(x.Id)||x.Title.Contains(term,StringComparison.OrdinalIgnoreCase));
            }
            docs=docs.OrderByDescending(x=>x.Waiting).ThenByDescending(x=>x.Updated);
            var items=docs.ToList();
            if(cat=="chats")ShowChatGroups(items,term);
            else foreach(var d in items)Navigation.Children.Add(DocumentRow(d));
        }
        if(Navigation.Children.Count==0)
        {
            var hint=Text(term!=""?"Совпадений нет":cat switch
            {
                "results"=>"Здесь появятся результаты, открытые во вкладках. Нажмите Ctrl+O, чтобы выбрать файл.",
                "notes"=>"Создайте первую заметку кнопкой «＋».",
                "chats"=>"Выберите агента на верхней панели, чтобы начать диалог.",
                "busy"=>"Сейчас все агенты свободны.",
                "jira"=>Pref.Jira==""?"Подключите Jira, чтобы видеть здесь свои задачи.":"Обновите список задач Jira.",
                "star"=>"Добавляйте диалоги, заметки и задачи через меню правой кнопки мыши.",
                _=>"Введите текст для поиска по диалогам, заметкам и задачам."
            },13,"Muted");
            hint.LineHeight=20;hint.Margin=new Thickness(10,11,8,12);Navigation.Children.Add(hint);
        }
        JiraButton.Content=Pref.Jira==""?"Подключить Jira":"Обновить задачи Jira";
    }

    Button DocumentRow(PageState d)
    {
        FrameworkElement icon;
        if(d.Kind==Kind.Chat)
        {
            icon=Logo(d.Agent,18);
            if(d.Agent=="Kimi"&&Pref.Dark)icon=new Border{Child=icon,Background=Brushes.White,CornerRadius=new CornerRadius(4),Height=18};
        }
        else
        {
            var path=Sections.First(x=>x.Id==(d.Kind==Kind.Issue?"jira":d.Kind==Kind.Result?"results":"notes")).Geometry;
            icon=new System.Windows.Shapes.Path{Data=Geometry.Parse(path),Stroke=Paint(d.Kind==Kind.Issue?"Brand":"Muted"),
                Stretch=Stretch.Uniform,Width=16,Height=16,StrokeThickness=1.4,StrokeLineJoin=PenLineJoin.Round};
        }
        var subtitle=d.Subtitle;
        if(d.Kind==Kind.Chat&&Pref.Category=="search")
            subtitle=d.Agent+" · "+Path.GetFileName(d.Folder)+" · "+(d.Archived?"Архив":d.Updated.ToString("dd.MM.yy"));
        var b=Row(d.Title,subtitle,icon,d==CurrentPage,()=>{
            if(!FolderComparer.Equals(LocalHistory.Normalize(d.Folder),LocalHistory.Normalize(Pref.Folder)))
            {
                if(!Directory.Exists(d.Folder)){if(d.Imported)Open(d);Info("Папка недоступна: "+d.Folder);return;}
                Switch(d.Folder);
            }
            Open(d);
        },d.Title+"\n"+d.Folder,d.Waiting?"Warning":d.Busy?"Green":"Muted");
        var menu=new ContextMenu();
        AddItem(d.Pinned?"Убрать из избранного":"В избранное",()=>d.Pinned=!d.Pinned);
        if(d.Kind!=Kind.Issue)AddItem("Переименовать",()=>Rename(d));
        if(d.Busy)AddItem("Остановить",()=>d.Stop?.Cancel());
        void AddItem(string name,Action act)
        {
            var item=new MenuItem{Header=name};item.Click+=(_,_)=>act();menu.Items.Add(item);
        }
        b.ContextMenu=menu;b.Tag=d;return b;
    }

    static Button Row(string title,string caption,FrameworkElement icon,bool selected,Action action,string tooltip,string color="Muted")
    {
        var button=Btn("",action,"",tooltip);
        button.Padding=new Thickness(9,9,7,9);button.Margin=new Thickness(0,1,0,1);
        button.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        if(selected)button.Background=Paint("Paper");
        var row=new DockPanel();
        if(icon is TextBlock glyph)glyph.FontFamily=new FontFamily("Segoe Fluent Icons");
        icon.Width=18;icon.VerticalAlignment=VerticalAlignment.Center;
        icon.Margin=new Thickness(0,0,10,0);row.Place(icon,System.Windows.Controls.Dock.Left);
        var labels=new StackPanel();
        var label=Text(title,13.5,selected?"Brand":"Ink",selected);
        label.TextWrapping=TextWrapping.NoWrap;label.TextTrimming=TextTrimming.CharacterEllipsis;
        labels.Children.Add(label);
        var sub=Text(caption,11.8,color);
        sub.TextWrapping=TextWrapping.NoWrap;sub.TextTrimming=TextTrimming.CharacterEllipsis;
        sub.Margin=new Thickness(0,3,0,0);labels.Children.Add(sub);
        row.Children.Add(labels);button.Content=row;
        return button;
    }
}
