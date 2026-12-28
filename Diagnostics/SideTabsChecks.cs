using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Windows.Input;
using System.Windows.Threading;

namespace VibeCoder;

internal static partial class SelfTest
{
    static async Task SideTabsChecks(MainWindow w,CancellationToken cancel)
    {
        var dark=w.Pref.Dark;var width=w.Width;
        var folder=Directory.CreateDirectory(Path.Combine(App.DataDir,"Проект панели")).FullName;
        File.WriteAllText(Path.Combine(folder,"Plan.txt"),"План проекта\n1. Подготовить макет\n2. Проверить вкладки");
        var old=new PageState{Kind=Kind.Chat,SideChat=new PageState{Kind=Kind.Chat,Session="old",Draft="Старый черновик"}};
        old.RestoreSides();
        Check(old.SideChat==null&&old.SideTabs.Count==1&&old.SideTabs[0].Chat is {Session:"old",Draft:"Старый черновик"} migrated&&
            migrated.MainChat==old,"existing side chat becomes a tab");
        w.Width=1520;w.Pref.Dark=true;w.ApplyTheme();
        w.Switch(folder);
        var parent=w.Add(new PageState{Agent="Codex",Kind=Kind.Chat,Title="Вкладки проекта",Direct=true,Model="gpt-6.3-astra",
            SideFraction=.48});
        parent.Add("Вы","Как сравнить два варианта интерфейса?");
        parent.Add("Codex","Откройте один вариант в боковой панели. Так можно продолжать переписку и одновременно сверять изменения.");
        w.Arrange([parent],false);
        var pane=(ChatPane)w.Dock.ActiveContent;
        static void Press(Button b)=>b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        async Task Layout(){await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);w.UpdateLayout();}
        await Layout();
        var bitmap=new DataObject("PNG",new MemoryStream(File.ReadAllBytes(Path.Combine(Out,"start.png"))));
        pane.PasteImages(bitmap);parent.Draft="Проверь этот вариант";
        Press(pane.SideButton);await Layout();
        var work=pane.Workspace!;
        Check(work.ActiveView is SideStart&&work.Current?.Kind==SideKind.Start&&parent.SideChats.Count()==0,"no side session created by opening panel");
        await Capture(w,"side-home");
        var home=(SideStart)work.ActiveView!;
        Press(home.Chat);
        var first=work.Current!;
        first.Chat!.Draft="Первое уточнение";
        Check(pane.SidePane!.PasteImages(bitmap)&&first.Chat.DraftImages.Length==1,"paste into side composer");
        Press(work.AddButton);await Layout();
        Press(((SideStart)work.ActiveView!).Chat);await Layout();
        var second=work.Current!;
        second.Chat!.Draft="Другое уточнение";
        Check(first.Chat!=second.Chat&&first.Chat.MainChat==parent&&second.Chat.MainChat==parent&&second.Chat.Attachment==null,
            "independent chat tabs sharing only the parent");
        Press(work.AddButton);await Layout();
        var start=(SideStart)work.ActiveView!;
        start.Query.Text="Plan.txt";
        await WaitForRepo(()=>Descendants<Button>(start).Any(b=>b.Content as string=="Plan.txt"),"project file search",cancel);
        Press(Descendants<Button>(start).Single(b=>b.Content as string=="Plan.txt"));
        await WaitForRepo(()=>work.ActiveView is SideFiles files&&Descendants<TextBox>(files).Any(box=>box.Text.Contains("План проекта")),
            "file opens inside side tab",cancel);
        var fileTab=work.Current!;
        Check(SideBrowser.Parse("example.test")?.Scheme=="https"&&SideBrowser.Parse("javascript:alert(1)")==null&&
            SideBrowser.Parse("file:///C:/test.txt")==null,"URL parsing limited to HTTP and HTTPS");
        using var listener=new TcpListener(IPAddress.Loopback,0);
        listener.Start();
        int port=((IPEndPoint)listener.LocalEndpoint).Port;
        async Task Respond()
        {
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancel);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            while(true)
            {
                using var client=await listener.AcceptTcpClientAsync(timeout.Token);
                var connection=client.GetStream();
                using var reader=new StreamReader(connection,Encoding.ASCII,leaveOpen:true);
                if(await reader.ReadLineAsync(timeout.Token) is not {} request)continue;
                if(!request.StartsWith("GET / "))continue;
                while(await reader.ReadLineAsync(timeout.Token) is {Length:>0}){}
                const string page="<html><title>Local test</title><body>Browser OK</body></html>";
                await connection.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: text/html\r\nContent-Length: "+page.Length+"\r\nConnection: close\r\n\r\n"+page),timeout.Token);
                return;
            }
        }
        var response=Respond();
        Press(work.AddButton);await Layout();
        start=(SideStart)work.ActiveView!;
        start.Query.Text="http://127.0.0.1:"+port+"/";
        start.Query.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(w),0,Key.Enter)
            {RoutedEvent=Keyboard.PreviewKeyDownEvent});
        try
        {
            await WaitForRepo(()=>work.ActiveView is SideBrowser browser&&browser.Web?.DocumentTitle=="Local test",
                "Enter opens local page inside selected tab",cancel);
        }
        catch
        {
            var view=work.ActiveView as SideBrowser;
            throw new InvalidOperationException($"Browser check {work.ActiveView?.GetType().Name} / {view?.Web?.Source} / {response.Status} / "+
                (view==null?"":string.Join(" ",Descendants<TextBlock>(view).Select(t=>t.Text))));
        }
        await response;listener.Stop();
        var web=(SideBrowser)work.ActiveView!;
        Check(web.Web is {} core&&!core.Settings.IsWebMessageEnabled&&!core.Settings.AreHostObjectsAllowed,
            "web page has no terminal or native bridge");
        var urlTab=work.Current!;
        Press(work.AddButton);await Layout();
        Press(((SideStart)work.ActiveView!).Terminal);
        await WaitForRepo(()=>work.ActiveView is TerminalPane {Running:true},"open a project terminal from launcher",cancel);
        var terminal=(TerminalPane)work.ActiveView!;
        var shellTab=work.Current!;
        Press(work.AddButton);await Layout();
        for(int i=0;i<15;i++)work.NewTab();
        await Layout();
        Check(parent.SideTabs.Count==21&&work.AddButton.IsVisible&&work.AddButton.TranslatePoint(new Point(),work).X<work.ActualWidth-25,
            "tab overflow keeps plus button visible");
        var scroller=Descendants<TabScrollViewer>(work).First(t=>t.IsVisible);
        var left=(System.Windows.Controls.Primitives.RepeatButton)scroller.Template.FindName("PreviousTab",scroller);
        Check(left.IsVisible&&left.IsEnabled&&scroller.HorizontalOffset>0,"side tabs reveal the newest tab on overflow");
        var before=scroller.HorizontalOffset;
        left.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        await Layout();
        Check(scroller.HorizontalOffset<before&&work.Current==parent.SideTabs.Last(),"side arrow scrolls without switching");
        await Capture(w,"side-overflow");
        foreach(var tab in parent.SideTabs.Where(t=>t.Kind==SideKind.Start).ToArray())work.Close(tab);
        work.Select(first);await Layout();
        Check(first.Chat.Draft=="Первое уточнение"&&first.Chat.Attachment!=null&&second.Chat.Draft=="Другое уточнение","tab-specific drafts and attachments");
        work.Close(first);await Layout();
        Check(first.Closed&&parent.SideChats.Contains(first.Chat),"closed chat preserved");
        work.NewTab();await Layout();
        Press(Descendants<Button>(work.ActiveView!).Single(b=>b.Content as string=="Первое уточнение"));
        Check(work.Current==first&&!first.Closed,"reopen a closed chat with draft");
        work.Select(shellTab);Press(work.HideButton);await Layout();Press(pane.SideButton);await Layout();
        Check(work.ActiveView==terminal&&terminal.Running,"hide and reopen preserves running terminal");
        work.ToggleMaximize();await Layout();
        Check(work.ActualWidth>=pane.ActualWidth-5&&terminal.Running,"expand active terminal to full tab");
        work.ToggleMaximize();await Layout();
        var foreign=Directory.CreateDirectory(Path.Combine(App.DataDir,"Other workspace")).FullName;
        w.Switch(foreign);await Layout();
        Check(w.Pref.Folder==foreign&&terminal.Running&&!terminal.IsVisible,"running terminal detached from old layout");
        w.Switch(folder);w.Open(parent);await Layout();
        pane=(ChatPane)w.Dock.ActiveContent;work=pane.Workspace!;
        Check(work.ActiveView==terminal&&terminal.Running&&terminal.IsVisible,"project switch preserves terminal ownership and process");
        work.Select(urlTab);await Layout();
        Check(work.ActiveView==web&&web.Web?.DocumentTitle=="Local test","browser returns with the same page after project switch");
        Check(w.TerminalRunning(shellTab),"inactive running terminal remains protected on tab close");
        work.Select(shellTab);
        terminal.Send("exit\r");
        await WaitForRepo(()=>!terminal.Running,"shell finished before close",cancel);
        work.Close(shellTab);work.Close(urlTab);work.Close(fileTab);work.Select(second);
        w.Flush();
        var saved=w.Db.Load().Single(x=>x.Id==parent.Id);
        Check(saved.ActiveSide==second.Id&&saved.SideChats.Count()==2&&saved.SideChats.All(c=>c.MainChat==saved),
            "side tabs and active chat survive database reload");
        work.NewTab();await Layout();
        await Capture(w,"side-multiple");
        w.Width=width;w.Pref.Dark=dark;w.ApplyTheme();
    }
}
