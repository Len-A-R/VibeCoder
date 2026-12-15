using AvalonDock.Layout;
using System.Windows.Threading;

namespace VibeCoder;

internal static partial class SelfTest
{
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
        await MainWindow.GitRead(b,cancel,"init","-q","-b","develop");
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
            Math.Abs(w.Sidebar.ActualWidth-308)<2,"active document, filter and sidebar size restored");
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
        w.Width=w.MinWidth;await Capture(w,"project-compact");
        Check(w.ProjectMenuButton.IsVisible&&w.AddProjectButton.IsVisible&&w.DragArea.ActualWidth>=70&&w.ProjectScroll.ActualWidth>100,
            "project bar leaves drag region at minimum width");
        w.Width=oldWidth;
        w.CloseProject(c);await Layout();
        Check(running.Busy&&!w.Pref.OpenProjects.Contains(c)&&w.CurrentPage==chat,"closing inactive project leaves agent running");
        var reopen=w.ProjectMenu().Items.OfType<MenuItem>().Single(i=>i.Tag as string==c);
        reopen.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));await Layout();
        Check(w.Pref.Folder==c&&w.Pref.OpenProjects.Contains(c),"reopen from recent projects");
        w.CloseProject(c);await Layout();
        Check(w.Pref.Folder!=c&&w.Pref.OpenProjects.Contains(w.Pref.Folder),"active tab close switches to a neighbor");
        Check(w.Pref.OpenProjects.Contains(a)&&w.Pref.PinnedProjects.Contains(a),"pin survives project switches");
        running.Busy=false;waiting.Status="Ответ готов";
        w.Switch(a);await Layout();
    }
}
