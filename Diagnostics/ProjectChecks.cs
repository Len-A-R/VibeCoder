using AvalonDock.Layout;
using System.Windows.Threading;

namespace VibeCoder;

internal static partial class SelfTest
{
    static Border ProjectHeader(MainWindow window,string path)=>window.ProjectTabs.Children
        .OfType<Border>().Single(tab=>MainWindow.SameFolder((string)tab.Tag,path));

    static MenuItem AccentOption(MainWindow window,string path,string? color)=>ProjectHeader(window,path)
        .ContextMenu.Items.OfType<MenuItem>().Single(m=>m.Header as string=="Акцентный цвет")
        .Items.OfType<MenuItem>().Single(m=>color==null?m.Header as string=="Как в настройках":m.Tag as string==color);

    sealed class ProjectAgent : IAgent
    {
        internal readonly TaskCompletionSource Release=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task Run(Turn turn)
        {
            await Release.Task.WaitAsync(turn.Cancel);
            turn.Append("Готово в "+turn.Settings.Folder);
        }
    }

    static async Task ProjectChecks(MainWindow w,CancellationToken cancel)
    {
        async Task Layout()
        {
            await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
            w.UpdateLayout();
            await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
        }
        var dir=Path.Combine(App.DataDir,"workspaces");
        string Project(string path)=>Directory.CreateDirectory(Path.Combine(dir,path)).FullName;
        var a=Project("VibeCoder.UI");var b=Project("OKP/9.2.0");var c=Project("TaskMan");
        await GitClient.GitRead(b,cancel,"init","-q","-b","develop");
        w.Switch(a);await Layout();
        var note=w.Note("Сохранить порядок вкладок","", "План интерфейса");
        var chat=w.Chat("Codex","Проверить вкладки проектов","",true);
        chat.Title="Навигация по проектам";
        w.Arrange([chat,note],true);
        w.Open(chat);w.SelectCategory("chats",false);
        w.Search.Text="навигация";
        w.Sidebar.Width=new GridLength(308);
        await Layout();
        w.Open(chat);await Layout();
        Check(w.CurrentPage==chat,"active chat before leaving split workspace");
        w.Switch(b);await Layout();
        Check(w.Pref.Category=="chats"&&w.Search.Text==""&&w.CurrentPage?.Kind==Kind.Guide,"fresh project opens without inherited filters or documents");
        var issue=w.Note("Данные для демонстрации","","Сценарии TaskMan");
        w.SelectCategory("git",false);
        w.Open(w.Lookup("git")!);await Layout();
        var local=(GitPanel)w.Dock.ActiveContent;
        local.Subject.Text="Обновить список заданий";
        local.Description.Text="Черновик";
        w.Open(issue);await Layout();
        w.Switch(c);await Layout();
        Check(w.Pref.Category=="chats"&&w.CurrentPage?.Kind==Kind.Guide,"previous Git view does not steal focus");
        w.Switch(a);await Layout();
        Check(w.CurrentPage==chat&&w.Pref.Category=="chats"&&w.Search.Text=="навигация"&&
            Math.Abs(w.Sidebar.ActualWidth-308)<2,$"active document, filter and sidebar size restored ({w.CurrentPage?.Title}, {w.Pref.Category}, {w.Search.Text}, {w.Sidebar.ActualWidth})");
        Check(w.Dock.Layout.Descendents().OfType<LayoutDocumentPane>().Count()==2&&chat.Draft=="Проверить вкладки проектов",
            "independent project split and draft");
        w.Switch(b);await Layout();
        Check(w.Pref.Category=="git"&&w.CurrentPage==issue,"Git sidebar and active note restore independently");
        w.Open(w.Lookup("git")!);await Layout();
        var restored=(GitPanel)w.Dock.ActiveContent;
        Check(restored.Subject.Text=="Обновить список заданий"&&restored.Description.Text=="Черновик","project commit draft restored");
        w.Switch(a);await Layout();
        Check(!w.Categories.Children.OfType<Button>().Any(x=>x.Tag as string=="folders")&&w.ProjectTabs.IsVisible,
            "projects live in the caption only");
        w.Switch(a.ToUpperInvariant()+Path.DirectorySeparatorChar);
        Check(w.Pref.OpenProjects.Count(p=>MainWindow.SameFolder(p,a))==1,"one tab per normalized folder");
        var global=Paint("Brand");
        void SetColor(string path,string? color)=>AccentOption(w,path,color).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        SetColor(a,"#2966D3");SetColor(b,"#CA661C");SetColor(c,"#9245C4");
        await Layout();
        Check(AccentOption(w,a,"#2966D3").IsChecked&&AccentOption(w,b,"#CA661C").IsChecked&&
            Paint("Brand")==global&&w.CurrentPage==chat,"independent project colors leave theme and document intact");
        SetColor(b,null);
        Check(AccentOption(w,b,null).IsChecked&&ProjectHeader(w,b).TryFindResource("Brand")==global&&
            AccentOption(w,a,"#2966D3").IsChecked,"reset one project to application accent");
        SetColor(b,"#CA661C");
        w.PinProject(a);await Layout();
        Check(w.Pref.OpenProjects[0]==a&&w.Pref.PinnedProjects.Contains(a),"pin a project");
        w.MoveProject(c,b,false);
        Check(w.Pref.OpenProjects.IndexOf(c)<w.Pref.OpenProjects.IndexOf(b),"reorder project tabs");
        w.MoveProject(b,a,false);
        Check(w.Pref.OpenProjects[0]==a&&w.Pref.OpenProjects[1]==b,"pinned group stays first");
        var waiting=w.Add(new PageState{Kind=Kind.Chat,Folder=b,Agent="Claude",Title="Сценарии",Status="Нужен ответ"});
        var running=w.Add(new PageState{Kind=Kind.Chat,Folder=c,Agent="Kimi",Title="Фильтры",Busy=true});
        w.Search.Clear();await Layout();
        w.ApplyTheme();w.RenderProjects();await Layout();
        Check(Descendants<TextBlock>(w.ProjectTabs).Any(t=>t.IsVisible&&t.Text=="?")&&
            Descendants<TextBlock>(w.ProjectTabs).Any(t=>t.IsVisible&&t.Text=="●"),"waiting and running project indicators");
        Check(w.Navigation.Children.OfType<Button>().All(x=>x.Tag is PageState p&&p.Folder==a),"project isolation of chat sidebar");
        var oldWidth=w.Width;
        w.Width=1550;await Capture(w,"project-strip");
        var originalDark=w.Pref.Dark;
        w.Pref.Dark=!originalDark;w.ApplyTheme();w.RenderProjects();await Layout();
        var palette=ThemeAccent.Create(ThemeAccent.Parse("#2966D3"),w.Pref.Dark);
        Check(((SolidColorBrush)ProjectHeader(w,a).BorderBrush).Color==palette.Brand.Color&&
            ((SolidColorBrush)ProjectHeader(w,a).Background).Color==palette.Tint.Color,"tab accent follows dark and light palettes");
        await Capture(w,"project-alternate-theme");
        w.Pref.Dark=originalDark;w.ApplyTheme();w.RenderProjects();await Layout();
        w.Width=w.MinWidth;await Capture(w,"project-compact");
        Check(w.ProjectMenuButton.IsVisible&&w.AddProjectButton.IsVisible&&w.DragArea.ActualWidth>=70&&w.ProjectScroll.ActualWidth>100,
            "project bar leaves drag region at minimum width");
        w.Width=oldWidth;
        var saved=System.Text.Json.JsonSerializer.Deserialize<Preferences>(w.Db.Get("settings")!)!;
        Check(saved.OpenProjects.SequenceEqual(w.Pref.OpenProjects)&&saved.PinnedProjects.Contains(a),"tab order and pins persisted");
        w.CloseProject(c);await Layout();
        Check(running.Busy&&!w.Pref.OpenProjects.Contains(c)&&w.CurrentPage==chat,"closing inactive project leaves agent running");
        var reopen=w.ProjectMenu().Items.OfType<MenuItem>().Single(i=>i.Tag as string==c);
        reopen.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));await Layout();
        Check(w.Pref.Folder==c&&w.Pref.OpenProjects.Contains(c),"reopen from recent projects");
        Check(AccentOption(w,c,"#9245C4").IsChecked,"tab accent survives closing and reopening a project");
        w.CloseProject(c);await Layout();
        Check(w.Pref.Folder!=c&&w.Pref.OpenProjects.Contains(w.Pref.Folder),"active tab close switches to a neighbor");
        Check(w.Pref.OpenProjects.Contains(a)&&w.Pref.PinnedProjects.Contains(a),"pin survives project switches");
        running.Busy=false;waiting.Status="Ответ готов";
        w.Switch(b);await Layout();
        w.SetProjectName(b,"OKP · интерфейс");await Layout();
        Check(ProjectHeader(w,b).ContextMenu.Items.OfType<MenuItem>().Select(item=>item.Header).Contains("Переименовать…")&&
            ProjectHeader(w,b).ContextMenu.Items.OfType<MenuItem>().Select(item=>item.Header).Contains("Изменить папку…")&&
            Descendants<TextBlock>(ProjectHeader(w,b)).Any(text=>text.Text.Contains("OKP · интерфейс")),"project rename and folder actions in tab menu");
        var group=w.Catalog.Create(b,"Переносимая группа");w.Catalog.Link(b,group.Id,issue,w.Pref.Jira,true);w.Catalog.Save(w.Db);
        var created=await w.BoardService(b).Call(new VibeCoder.Runtime.Request("board-create",Title:"Переносимая карта",Sources:[]),cancel);
        Check(created.Error=="","create map before project folder change");
        waiting.Busy=true;
        Check(!w.RebindProject(b,Project("Blocked")),"busy project cannot change folder");
        waiting.Busy=false;
        Check(!w.RebindProject(a,b)&&w.Pref.Folder==b,"occupied target project is refused");
        var moved=Project("Moved/9.3");var activeBefore=w.CurrentPage;
        Check(w.RebindProject(b,moved),"rebind active project to another folder");await Layout();
        Check(w.Pref.Folder==moved&&w.CurrentPage==activeBefore&&issue.Folder==moved&&w.ProjectLabel(moved)=="OKP · интерфейс"&&
            w.Title.Contains("OKP · интерфейс"),"folder change preserves active document and project name");
        Check(AccentOption(w,moved,"#CA661C").IsChecked&&w.Catalog.In(moved).Single(item=>item.Id==group.Id).Documents.Contains(issue.Id),
            "folder change preserves accent and chat catalog");
        Check(VibeCoder.Runtime.ProjectMaps.List(w.Db,moved,true).Any(item=>item.Id==created.Id)&&
            VibeCoder.Runtime.ProjectMaps.List(w.Db,b,true).Length==0,"folder change moves project maps");
        w.Switch(a);await Layout();
        Check(w.RebindProject(moved,b)&&w.Pref.Folder==a&&issue.Folder==b,"rebind background project without changing current project");
        w.Switch(b);await Layout();
        Check(w.CurrentPage==activeBefore&&VibeCoder.Runtime.ProjectMaps.List(w.Db,b,true).Any(item=>item.Id==created.Id),
            "restored project keeps layout and map after round trip");
        w.SetProjectName(b,"");
        Check(w.ProjectLabel(b)==new DirectoryInfo(b).Name,"empty project name restores folder label");
        w.Switch(a);await Layout();
        await ProjectWindowChecks(w,a,b,c,chat,note,issue,cancel);
    }

    static async Task ProjectWindowChecks(MainWindow w,string a,string b,string c,PageState chat,PageState note,PageState issue,CancellationToken cancel)
    {
        async Task Layout()
        {
            await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
            w.UpdateLayout();
            await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
        }
        static LayoutDocument Doc(MainWindow window,string id)=>window.Dock.Layout.Descendents().OfType<LayoutDocument>().Single(x=>x.ContentId==id);
        static bool Accepts(MainWindow window,LayoutDocument doc)
        {
            var args=new AvalonDock.ContentDockingEventArgs(doc);
            window.CheckDockOwner(window.Dock,args);
            return !args.Cancel;
        }
        var agent=new ProjectAgent();
        chat.Draft="Проверить вкладки проектов";
        var task=w.Send(chat,agent);
        var detached=w.DetachProject(a);await Layout();
        Check(detached!=w&&detached.IsVisible&&detached.Pref.Folder==a&&w.Pref.Folder!=a&&
            detached.WindowProjects.Single()==a&&!w.WindowProjects.Contains(a),"detached project gets an independent full window");
        Check(detached.AgentTools.IsVisible&&detached.SidebarBody.IsVisible&&detached.Dock!=w.Dock&&
            detached.Dock.Layout.Descendents().OfType<LayoutDocumentPane>().Count()==2,"detached window retains shell and split");
        await Capture(detached,"project-detached");
        Check(AccentOption(detached,a,"#2966D3").IsChecked,"project accent follows detached window");
        Check(detached.ProjectWindows.Count()==2&&detached.Pref.Folder==a&&detached.Pref.Projects==w.Pref.Projects,
            "independent active projects share recent list");
        Check(!Descendants<TextBlock>(detached.Dock).Any(t=>t.Text=="Начните писать…"&&t.IsVisible),
            "restored visual note hides empty placeholder");
        Check(chat.Busy&&!task.IsCompleted&&detached.Pages==w.Pages,"detaching leaves agent active with shared state");
        w.Switch(b);w.Open(issue);await Layout();
        var moving=Doc(detached,note.Id);
        var floating=detached.Dock.CreateFloatingWindow(moving,false);
        floating.ShowActivated=false;floating.ShowInTaskbar=false;
        floating.Left=-11000;floating.Top=-11000;floating.Show();await Layout();
        Check(moving.IsFloating&&!Accepts(w,moving)&&Accepts(detached,moving),"floating document rejected by other project but accepted by owner");
        moving.Dock();await Layout();
        Check(!moving.IsFloating&&Doc(detached,note.Id)==moving&&w.Lookup(note.Id)==null,"native redock in original window only");
        w.Open(chat);await Layout();
        Check(w.Pref.Folder==b&&w.CurrentPage==issue&&detached.CurrentPage==chat,"cross-project navigation routes to the owner window");
        detached.Open(detached.Lookup("git")!);w.Open(w.Lookup("git")!);await Layout();
        Check(!Accepts(w,Doc(detached,"git"))&&!Accepts(detached,Doc(w,"git")),"same-ID repository tabs cannot cross projects");
        detached.Open(note);await Layout();
        var childAgent=new ProjectAgent();
        var childChat=detached.Chat("Kimi","Второй агент","",true);
        var childTask=detached.Send(childChat,childAgent);
        detached.TransferProject(a,w);await Layout();
        Check(!detached.IsVisible&&w.ProjectWindows.Count()==1&&w.Pref.Folder==a&&childChat.Busy,"project returns to main window without cancelling child agent");
        w.Switch(b);await Layout();
        agent.Release.SetResult();childAgent.Release.SetResult();
        await Task.WhenAll(task,childTask).WaitAsync(cancel);
        Check(chat.History.Last().Text=="Готово в "+a&&childChat.History.Last().Text=="Готово в "+a&&
            !chat.Busy&&!childChat.Busy,"agents finish in their source project after window transfer");
        w.Open(note);await Layout();
        Check(w.Pref.Folder==a&&w.CurrentPage==note,"global navigation switches project before opening tab");
        var oldManager=w.Dock;
        var oldTab=Doc(w,note.Id);
        var oldFloat=w.Dock.CreateFloatingWindow(oldTab,false);
        oldFloat.ShowActivated=false;oldFloat.ShowInTaskbar=false;
        oldFloat.Left=-11000;oldFloat.Top=-11000;oldFloat.Show();await Layout();
        w.Switch(c);await Layout();
        Check(oldManager!=w.Dock&&!Accepts(w,oldTab)&&!oldFloat.IsVisible,"switch retires old manager and its floating windows");
        var second=w.DetachProject(a);await Layout();
        Check(second.Pref.Folder==a&&w.Pref.Folder==c,"detach background project without changing focus");
        var returned=Doc(second,note.Id);
        Check(returned.IsFloating&&Accepts(second,returned)&&!Accepts(w,returned),"saved floating tab returns only with its original project");
        returned.Dock();await Layout();
        second.Open(note);await Layout();
        second.Close();await Layout();
        Check(w.WindowProjects.Contains(a)&&w.ProjectWindows.Count()==1,"closing project window returns tabs to main");
        foreach(var path in w.WindowProjects.OrderBy(p=>p==w.Pref.Folder).ToArray())w.CloseProject(path);
        await Layout();
        Check(w.StartProjects.IsVisible&&!w.Workspace.IsVisible&&w.Pref.OpenProjects.Count==0,"closing final tab opens project chooser");
        w.Switch(a);await Layout();
        Check(w.Workspace.IsVisible&&w.CurrentPage==note&&w.Pref.OpenProjects.Count==1,"reopen last project restores saved layout");
    }
}
