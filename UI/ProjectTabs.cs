using System.Windows.Automation;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace VibeCoder;

public partial class MainWindow
{
    readonly Dictionary<string,(Border Tab,TextBlock Status)> projectHeaders=new(FolderComparer);
    bool Pinned(string path)=>Pref.PinnedProjects.Contains(path,FolderComparer);
    bool HasProject=>Pref.Folder.Length!=0;
    internal IEnumerable<string> WindowProjects=>Pref.OpenProjects;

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
                var name=FolderLabel(path);
                if(labels.TryGetValue(path,out var parent))name+="   ·   "+parent;
                var status=ProjectStatus(path);
                var item=new MenuItem{Header=name+status.Suffix,HeaderTemplate=MenuLabel,ToolTip=path,Tag=path,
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
        return menu;
    }

    IEnumerable<string> RecentPaths()=>Pref.Projects.Where(Directory.Exists).Select(LocalHistory.Normalize)
        .Except(Pref.OpenProjects,FolderComparer);
    static TextBlock ProjectSymbol(string glyph)
    {
        var icon=Text(glyph,13,"Muted");icon.FontFamily=new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
        return icon;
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
                var label=Text(path,13,"Muted");
                label.TextWrapping=TextWrapping.NoWrap;label.TextTrimming=TextTrimming.CharacterEllipsis;
                button.Content=label;button.HorizontalContentAlignment=HorizontalAlignment.Left;
                RecentProjects.Children.Add(button);
            }
        }
    }

    (string Mark,string Suffix) ProjectStatus(string path)
    {
        int running=0,waiting=0;
        foreach(var page in Pages)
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
            var title=parents.TryGetValue(path,out var hint)?hint+"  /  "+FolderLabel(path):FolderLabel(path);
            var row=new DockPanel{LastChildFill=true};
            var tab=new Border{Child=row,Tag=path,Height=36,CornerRadius=new CornerRadius(8),Margin=new Thickness(2,0,2,0),
                BorderThickness=new Thickness(0,0,0,2),BorderBrush=current?Paint("Brand"):Brushes.Transparent,
                Background=Paint(current?"Tint":"Rail")};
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
            if(pinned)
            {
                var pin=ProjectSymbol("\uE718");pin.Margin=new Thickness(0,0,6,0);
                content.Place(pin,System.Windows.Controls.Dock.Left);
            }
            var badge=Text("",13,"Brand",true);
            badge.Margin=new Thickness(7,0,2,0);
            content.Place(badge,System.Windows.Controls.Dock.Right);
            var name=Text(title,13,current?"Brand":"Muted",current);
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
        if(!list.Remove(path))return;
        if(Pinned(path))Pref.PinnedProjects.RemoveAll(p=>SameFolder(p,path));
        else Pref.PinnedProjects.Add(path);
        list.Insert(Pref.PinnedProjects.Count-(Pinned(path)?1:0),path);
        RenderProjects();Flush();
    }

    internal void CloseProject(string path)
    {
        var list=Pref.OpenProjects;
        int index=list.FindIndex(p=>SameFolder(p,path));
        if(index<0)return;
        var current=SameFolder(Pref.Folder,path);
        if(current)SaveProject();
        list.RemoveAt(index);Pref.PinnedProjects.RemoveAll(p=>SameFolder(p,path));
        if(current)
        {
            Pref.Folder=list.Count==0?"":list[Math.Min(index,list.Count-1)];
            LoadProject();
        }
        else RenderProjects();
        Flush();
        if(Pages.Any(d=>d.Busy&&SameFolder(d.Folder,path)))Info("Агент продолжает работу. Открыть диспетчер · Ctrl+M");
    }

    void ScrollProjects(object sender,MouseWheelEventArgs e)
    {
        ProjectScroll.ScrollToHorizontalOffset(ProjectScroll.HorizontalOffset-Math.Sign(e.Delta)*tabStep);
        e.Handled=true;
    }

    internal void MoveProject(string path,string neighbor,bool after)
    {
        var list=Pref.OpenProjects;
        if(path==neighbor||!list.Contains(neighbor)||!list.Remove(path))return;
        var split=list.Count(Pinned);
        var index=list.IndexOf(neighbor)+(after?1:0);
        list.Insert(Pinned(path)?Math.Min(index,split):Math.Max(index,split),path);
        RenderProjects();Flush();
    }

    sealed record ProjectDrag(MainWindow Source,string Folder);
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
            DragDrop.DoDragDrop(tab,new DataObject(typeof(ProjectDrag),new ProjectDrag(this,path)),DragDropEffects.Move);
        };
        tab.AllowDrop=true;
        tab.DragOver+=(_,e)=>{
            if(e.Data.GetData(typeof(ProjectDrag)) is not ProjectDrag drag||drag.Source!=this)return;
            e.Handled=true;e.Effects=DragDropEffects.Move;
            tab.BorderBrush=Paint("Brand");
        };
        tab.DragLeave+=(_,_)=>tab.BorderBrush=SameFolder(Pref.Folder,path)?Paint("Brand"):Brushes.Transparent;
        tab.Drop+=(_,e)=>{
            if(e.Data.GetData(typeof(ProjectDrag)) is not ProjectDrag drag||drag.Source!=this)return;
            e.Handled=true;e.Effects=DragDropEffects.Move;
            MoveProject(drag.Folder,path,e.GetPosition(tab).X>tab.ActualWidth/2);
        };
    }
}
