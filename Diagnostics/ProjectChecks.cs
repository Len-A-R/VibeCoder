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
        var a=Project("VibeCoder");var b=Project("OKP/9.2.0");var c=Project("TaskMan");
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
    }
}
