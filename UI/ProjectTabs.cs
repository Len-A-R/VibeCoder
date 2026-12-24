using System.Windows.Automation;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace VibeCoder;

public partial class MainWindow
{
    readonly Dictionary<string,(Border Tab,TextBlock Status)> projectHeaders=new(FolderComparer);
    bool Pinned(string path)=>Pref.PinnedProjects.Contains(path,FolderComparer);
    bool HasProject=>Pref.Folder.Length!=0;
    internal IEnumerable<string> WindowProjects=>Pref.OpenProjects.Where(ownedProjects.Contains);

    void InitializeProjects(string? folder)
    {
        static List<string> Existing(IEnumerable<string> paths)=>paths.Where(Directory.Exists)
            .Select(LocalHistory.Normalize).Distinct(FolderComparer).ToList();
        Pref.OpenProjects=Existing(Pref.OpenProjects);
        Pref.PinnedProjects=Existing(Pref.PinnedProjects).Where(p=>Pref.OpenProjects.Contains(p,FolderComparer)).ToList();
        if(folder!=null)Pref.Folder=Path.GetFullPath(folder);
        if(!Directory.Exists(Pref.Folder))
            Pref.Folder=Pref.OpenProjects.FirstOrDefault()??(Pref.Folder==""?"":Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        Pref.Folder=LocalHistory.Normalize(Pref.Folder);
        if(HasProject)RememberProject(Pref.Folder);
    }

    void RememberProject(string path)
    {
        ownedProjects.Add(path);
        if(!Pref.OpenProjects.Contains(path,FolderComparer))Pref.OpenProjects.Add(path);
        Pref.Projects.RemoveAll(p=>SameFolder(p,path));
        Pref.Projects.Insert(0,path);
    }

    void AddProject(object sender,RoutedEventArgs e)=>PickProject();
    void Projects(object sender,RoutedEventArgs e)
    {
        var menu=ProjectMenu();
        menu.PlacementTarget=ProjectMenuButton;menu.Placement=PlacementMode.Bottom;menu.IsOpen=true;
    }
    internal ContextMenu ProjectMenu()
    {
        var menu=new ContextMenu{MaxHeight=Math.Min(565,SystemParameters.WorkArea.Height*.88),VerticalOffset=4};
        void Group(string label,IEnumerable<string> paths)
        {
            var list=paths.ToArray();
            if(list.Length==0)return;
            if(menu.Items.Count>0)menu.Items.Add(new Separator());
            menu.Items.Add(new MenuItem{Header=label,IsEnabled=false,FontWeight=FontWeights.SemiBold});
            var labels=ParentHints(list);
            foreach(var path in list)
            {
                var name=ProjectLabel(path);
                if(labels.TryGetValue(path,out var parent))name+="   ·   "+parent;
                var status=ProjectStatus(path);
                var location=session.OwnerOf(path) is {} owner&&owner!=this?"   ·   другое окно":"";
                var item=new MenuItem{Header=name+status.Suffix+location,HeaderTemplate=MenuLabel,ToolTip=path,Tag=path,
                    IsChecked=SameFolder(Pref.Folder,path),Icon=ProjectSymbol(Pinned(path)?"\uE718":"\uE838")};
                item.Click+=(_,_)=>Switch(path);
                menu.Items.Add(item);
            }
        }
        Group("Открытые",Pref.OpenProjects);
        Group("Недавние",RecentPaths());
        if(menu.Items.Count>0)menu.Items.Add(new Separator());
        var add=new MenuItem{Header="Открыть папку…",InputGestureText="Ctrl+Shift+O",Icon=ProjectSymbol("\uE710")};
        add.Click+=AddProject;menu.Items.Add(add);
        AddRepositoryCommands(menu);
        return menu;
    }

    IEnumerable<string> RecentPaths()=>Pref.Projects.Where(Directory.Exists).Select(LocalHistory.Normalize)
        .Except(Pref.OpenProjects,FolderComparer);
    static TextBlock ProjectSymbol(string glyph)
    {
        var icon=Text(glyph,13,"Muted");icon.FontFamily=new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
        return icon;
    }

    static string TabAccentKey(string path)=>"project-accent/"+LocalHistory.Normalize(path).ToUpperInvariant();

    MenuItem TabAccentMenu(string path,string? selected)
    {
        static Border Swatch(string hex)=>new()
        {
            Width=14,Height=14,CornerRadius=new CornerRadius(5),
            Background=new SolidColorBrush(ThemeAccent.Parse(hex)),BorderThickness=new Thickness(1),BorderBrush=Paint("Edge")
        };
        var menu=new MenuItem{Header="Акцентный цвет",Icon=Swatch(selected??Pref.AccentColor)};
        void Change(string? hex)
        {
            if(stopping||!ownedProjects.Contains(path)||hex==selected)return;
            Db.Set(TabAccentKey(path),hex??"");
            RenderProjects();
        }
        var reset=new MenuItem{Header="Как в настройках",IsChecked=selected==null};
        reset.Click+=(_,_)=>Change(null);
        menu.Items.Add(reset);
        menu.Items.Add(new Separator());
        foreach(var (hex,name) in ThemeAccent.Presets)
        {
            var choice=new MenuItem{Header=name,Icon=Swatch(hex),IsChecked=hex==selected,Tag=hex};
            choice.Click+=(_,_)=>Change(hex);
            menu.Items.Add(choice);
        }
        var custom=selected!=null&&!ThemeAccent.Presets.Any(p=>p.Hex==selected);
        var other=new MenuItem{Header="Свой цвет…",Icon=ProjectSymbol("\uE790"),IsChecked=custom,InputGestureText=custom?selected:""};
        other.Click+=(_,_)=>{
            if(ThemeAccent.Pick(ThemeAccent.Parse(selected??Pref.AccentColor)) is {} color)
                Change($"#{color.R:X2}{color.G:X2}{color.B:X2}");
        };
        menu.Items.Add(new Separator());
        menu.Items.Add(other);
        return menu;
    }

    void RestoreTabBorder(Border tab,string path)
    {
        if(SameFolder(Pref.Folder,path))tab.SetResourceReference(Border.BorderBrushProperty,"Brand");
        else tab.BorderBrush=Brushes.Transparent;
    }

    void SetProjectVisibility()
    {
        Workspace.Visibility=HasProject?Visibility.Visible:Visibility.Collapsed;
        AgentTools.Visibility=LayoutsButton.Visibility=Workspace.Visibility;
        StartProjects.Visibility=HasProject?Visibility.Collapsed:Visibility.Visible;
        if(!HasProject)
        {
            Title="VibeCoder";FolderText.Text="";FolderText.ToolTip=null;
            RecentProjects.Children.Clear();
            foreach(var path in RecentPaths().Take(5))
            {
                var button=Btn("",()=>Switch(path),"",path);
                var label=Text(ProjectLabel(path),13,"Muted");
                label.TextWrapping=TextWrapping.NoWrap;label.TextTrimming=TextTrimming.CharacterEllipsis;
                button.Content=label;button.HorizontalContentAlignment=HorizontalAlignment.Left;
                RecentProjects.Children.Add(button);
            }
        }
    }

    (string Mark,string Suffix) ProjectStatus(string path)
    {
        int running=0,waiting=0;
        foreach(var page in Conversations)
        {
            if(page.Kind!=Kind.Chat||(!page.Busy&&!page.Waiting&&page.Status!="Нужен ответ")||!SameFolder(page.Folder,path))continue;
            if(page.Waiting||page.Status=="Нужен ответ")waiting++;
            else running++;
        }
        if(waiting>0)return ("?","   ·   Ждут ответа: "+waiting);
        return running>0?("●","   ·   В работе: "+running):("","");
    }

    void UpdateProjectStatus()
    {
        foreach(var (path,(tab,badge)) in projectHeaders)
        {
            var state=ProjectStatus(path);
            badge.Text=state.Mark;
            badge.Foreground=Paint(state.Mark=="?"?"Warning":"SyntaxFunction");
            badge.Visibility=state.Mark==""?Visibility.Collapsed:Visibility.Visible;
            tab.ToolTip=path+state.Suffix;
        }
    }

    internal void RenderProjects()
    {
        ProjectTabs.Children.Clear();projectHeaders.Clear();
        var paths=WindowProjects.ToList();
        var parents=ParentHints(paths);
        foreach(var path in paths)
        {
            bool current=SameFolder(path,Pref.Folder),pinned=Pinned(path);
            var accent=Db.Get(TabAccentKey(path)) is {Length:7} hex?hex:null;
            var title=parents.TryGetValue(path,out var hint)?hint+"  /  "+ProjectLabel(path):ProjectLabel(path);
            var row=new DockPanel{LastChildFill=true};
            var tab=new Border{Child=row,Tag=path,Height=36,CornerRadius=new CornerRadius(8),Margin=new Thickness(2,0,2,0),
                BorderThickness=new Thickness(0,0,0,2)};
            if(accent!=null)ThemeAccent.Create(ThemeAccent.Parse(accent),Pref.Dark).Apply(tab.Resources);
            RestoreTabBorder(tab,path);
            tab.SetResourceReference(Border.BackgroundProperty,current?"Tint":"Rail");
            var close=Btn("\uE711",()=>CloseProject(path),"","Закрыть проект");
            close.FontFamily=new FontFamily("Segoe Fluent Icons");close.FontSize=10;
            close.Padding=new Thickness(4);close.Width=24;close.Height=26;close.Margin=new Thickness(0,0,3,0);
            close.Visibility=pinned?Visibility.Collapsed:current?Visibility.Visible:Visibility.Hidden;
            close.Foreground=Paint("Muted");
            AutomationProperties.SetName(close,"Закрыть проект "+title);
            row.Place(close,System.Windows.Controls.Dock.Right);
            var activate=Btn("",()=>Switch(path));
            activate.Padding=new Thickness(10,4,pinned?10:1,4);
            var content=new DockPanel();
            if(accent!=null&&!current)
            {
                var marker=new Border{Width=3,Height=14,CornerRadius=new CornerRadius(1.5),Margin=new Thickness(0,0,6,0)};
                marker.SetResourceReference(Border.BackgroundProperty,"Brand");
                content.Place(marker,System.Windows.Controls.Dock.Left);
            }
            if(pinned)
            {
                var pin=ProjectSymbol("\uE718");pin.Margin=new Thickness(0,0,6,0);
                content.Place(pin,System.Windows.Controls.Dock.Left);
            }
            var badge=Text("",13,"Brand",true);
            badge.Margin=new Thickness(7,0,2,0);
            content.Place(badge,System.Windows.Controls.Dock.Right);
            var name=Text(title,13,current||accent!=null?"Brand":"Muted",current);
            name.TextWrapping=TextWrapping.NoWrap;name.TextTrimming=TextTrimming.CharacterEllipsis;
            name.MaxWidth=160;name.MinWidth=20;
            content.Children.Add(name);activate.Content=content;row.Children.Add(activate);
            AutomationProperties.SetName(activate,"Проект "+title);
            tab.MouseEnter+=(_,_)=>{if(!current)tab.Background=Paint("Hover");if(!pinned)close.Visibility=Visibility.Visible;};
            tab.MouseLeave+=(_,_)=>{if(!current){tab.Background=Paint("Rail");if(!pinned)close.Visibility=Visibility.Hidden;}};
            tab.MouseDown+=(_,e)=>{if(e.ChangedButton==MouseButton.Middle){e.Handled=true;CloseProject(path);}};
            var menu=new ContextMenu();
            void ActionItem(string label,Action call)
            {
                var item=new MenuItem{Header=label};item.Click+=(_,_)=>call();menu.Items.Add(item);
            }
            ActionItem(pinned?"Открепить":"Закрепить",()=>PinProject(path));
            ActionItem("Переименовать…",()=>RenameProject(path));
            ActionItem("Изменить папку…",()=>ChangeProjectFolder(path));
            menu.Items.Add(TabAccentMenu(path,accent));
            ActionItem("В отдельное окно",()=>DetachProject(path));
            if(this!=session.Main)ActionItem("Вернуть в главное окно",()=>TransferProject(path,session.Main));
            else if(session.Windows.Count>1)
                foreach(var window in session.Windows.Skip(1).ToArray())
                    ActionItem("Перенести в окно · "+ProjectLabel(window.Pref.Folder),()=>TransferProject(path,window));
            ActionItem("Копировать путь",()=>Clipboard.SetText(path));
            ActionItem("Закрыть проект",()=>CloseProject(path));
            tab.ContextMenu=menu;
            AttachProjectDrag(tab,activate,path);
            projectHeaders[path]=(tab,badge);
            ProjectTabs.Children.Add(tab);
        }
        UpdateProjectStatus();
        FitToolbar(WindowBar.ActualWidth);
        FitProjects();
        RevealProject();
    }

    void ProjectAreaResized(object sender,SizeChangedEventArgs e)
    {
        FitProjects();
        RevealProject();
    }
    double tabStep=110;
    void FitProjects()
    {
        int count=projectHeaders.Count;
        if(count==0||ProjectArea.ActualWidth<=0)return;
        var space=Math.Max(96,ProjectArea.ActualWidth-ProjectBar.Margin.Left-
            ProjectMenuButton.ActualWidth-AddProjectButton.ActualWidth-2);
        int fit=Math.Max(1,(int)(space/104));
        tabStep=Math.Floor(space/Math.Min(count,fit));
        ProjectScroll.MaxWidth=fit<count?fit*tabStep:space;
        foreach(var (tab,_) in projectHeaders.Values)
        {
            tab.Width=fit<count?tabStep-4:double.NaN;
            tab.MaxWidth=tabStep-4;
        }
    }

    void RevealProject()
    {
        Dispatcher.InvokeAsync(()=>{
            if(!stopping&&projectHeaders.TryGetValue(Pref.Folder,out var active))active.Tab.BringIntoView();
        },System.Windows.Threading.DispatcherPriority.Loaded);
    }

    internal void PinProject(string path)
    {
        var list=Pref.OpenProjects;
        if(!ownedProjects.Contains(path)||!list.Remove(path))return;
        var wasPinned=Pinned(path);
        if(wasPinned)Pref.PinnedProjects.RemoveAll(p=>SameFolder(p,path));
        list.Insert(Pref.PinnedProjects.Count,path);
        if(!wasPinned)Pref.PinnedProjects.Add(path);
        RenderProjects();Flush();
    }

    internal void CloseProject(string path)
    {
        if(!ownedProjects.Contains(path))return;
        ReleaseProject(path,true);
        Flush();
        if(!HasProject&&this!=session.Main){Close();return;}
        if(Conversations.Any(d=>d.Busy&&SameFolder(d.Folder,path)))Info("Агент продолжает работу. Открыть диспетчер · Ctrl+M");
    }

    void ScrollProjects(object sender,MouseWheelEventArgs e)
    {
        ProjectScroll.ScrollToHorizontalOffset(ProjectScroll.HorizontalOffset-Math.Sign(e.Delta)*tabStep);
        e.Handled=true;
    }

    internal void MoveProject(string path,string neighbor,bool after)
    {
        var list=Pref.OpenProjects;
        if(path==neighbor||!ownedProjects.Contains(path)||!ownedProjects.Contains(neighbor)||!list.Remove(path))return;
        var split=list.Count(Pinned);
        var index=list.IndexOf(neighbor)+(after?1:0);
        list.Insert(Pinned(path)?Math.Min(index,split):Math.Max(index,split),path);
        RenderProjects();Flush();
    }

    void AttachProjectDrag(Border tab,Button button,string path)
    {
        Point? start=null;
        button.PreviewMouseLeftButtonDown+=(_,e)=>start=e.GetPosition(ProjectTabs);
        button.PreviewMouseLeftButtonUp+=(_,_)=>start=null;
        button.PreviewMouseMove+=(_,e)=>{
            if(e.LeftButton!=MouseButtonState.Pressed||start==null)return;
            var delta=e.GetPosition(ProjectTabs)-start.Value;
            if(Math.Abs(delta.X)<SystemParameters.MinimumHorizontalDragDistance&&
                Math.Abs(delta.Y)<SystemParameters.MinimumVerticalDragDistance)return;
            start=null;button.ReleaseMouseCapture();
            DragProject(tab,path);
        };
        EnableProjectDrop(tab,path);
    }
}
