using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Threading;

namespace VibeCoder;

internal static partial class SelfTest
{
    static async Task WebLinkChecks(MainWindow w,CancellationToken cancel)
    {
        using var listener=new TcpListener(IPAddress.Loopback,0);
        listener.Start();
        using var stop=CancellationTokenSource.CreateLinkedTokenSource(cancel);
        async Task Reply()
        {
            try
            {
                while(!stop.IsCancellationRequested)
                {
                    using var socket=await listener.AcceptTcpClientAsync(stop.Token);
                    using var stream=socket.GetStream();
                    using var input=new StreamReader(stream,Encoding.ASCII,leaveOpen:true);
                    var request=await input.ReadLineAsync(stop.Token);
                    if(request==null)continue;
                    while(await input.ReadLineAsync(stop.Token) is {Length:>0}){}
                    string ticket=request.Contains("DEMO-2")?"DEMO-2":"DEMO-1";
                    string page="<html><title>"+ticket+"</title><body><h2>"+ticket+"</h2>VibeCoder link test</body></html>";
                    await stream.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: text/html\r\nContent-Length: "+page.Length+"\r\nConnection: close\r\n\r\n"+page),stop.Token);
                }
            }
            catch(OperationCanceledException) when(stop.IsCancellationRequested){}
        }
        var serving=Reply();
        var address="http://127.0.0.1:"+((IPEndPoint)listener.LocalEndpoint).Port+"/browse/";
        var first=new Uri(address+"DEMO-1");
        var second=new Uri(address+"DEMO-2?view=detail#comments");
        string text=string.Join("\n\n",Enumerable.Repeat("Проверка прокрутки в длинном ответе с автоматическим переносом текста на следующую строку.",34));
        string table=$"| Билет | Зависимость |\n|---|---|\n|[DEMO-1]({first}), [DEMO-2]({second})| Связанные задачи |";
        var chat=w.Add(new PageState{Agent="Codex",Kind=Kind.Chat,Direct=true,Title="Интернет-ссылки"});
        chat.Add("Вы","Проверь связанные задачи.");
        chat.Add("Codex",text+"\n\n## Зависимости от других задач\n\n"+table+"\n\n"+first+"\n\n"+text);
        w.Width=1340;w.Arrange([chat],false);
        async Task Layout(){await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);w.UpdateLayout();}
        await Layout();
        var pane=(ChatPane)w.Dock.ActiveContent;
        var viewer=pane.ConversationScroll;
        var md=Descendants<MarkdownView>(pane).Single(m=>m.Document.Blocks.OfType<Table>().Any());
        var links=md.Document.Blocks.OfType<Table>().Single().RowGroups[0].Rows[1].Cells[0].Blocks.OfType<Paragraph>()
            .SelectMany(p=>p.Inlines.OfType<Hyperlink>()).ToArray();
        var plain=md.Document.Blocks.OfType<Paragraph>().SelectMany(p=>p.Inlines.OfType<Hyperlink>()).Single();
        Check(links.Length==2&&links[1].Tag is Uri url&&url.AbsoluteUri==second.AbsoluteUri&&plain.Tag is Uri,
            "Markdown table and plain URLs preserve distinct link targets");
        double Top()=>md.TranslatePoint(links[1].ContentStart.GetCharacterRect(LogicalDirection.Forward).TopLeft,pane).Y;
        viewer.ScrollToVerticalOffset(viewer.VerticalOffset+Top()-viewer.TranslatePoint(new Point(),pane).Y-viewer.ViewportHeight/2);
        await Layout();
        double y=Top(),offset=viewer.VerticalOffset;
        links[1].BringIntoView();await Layout();
        Check(offset>viewer.ViewportHeight&&Math.Abs(offset-viewer.VerticalOffset)<1,"web link focus does not jump to the top");
        var launched=new List<Uri>();
        pane.OpenWeb(second,ModifierKeys.Control,launched.Add);
        Check(launched.Single().AbsoluteUri==second.AbsoluteUri&&!chat.SideOpen,"Ctrl-click routes the exact URL outside without opening a side tab");
        links[1].RaiseEvent(new RoutedEventArgs(Hyperlink.ClickEvent));
        await WaitForRepo(()=>pane.Workspace?.ActiveView is SideBrowser b&&b.Web?.DocumentTitle=="DEMO-2","ordinary click loads the selected issue in WebView2",cancel);
        Check(chat.SideTabs.Count==1&&Math.Abs(Top()-y)<3&&w.CurrentPage==chat,"opening a browser preserves the chat anchor and reuses the blank tab");
        var browser=pane.Workspace!.ActiveView;
        await Capture(w,"web-link-table");
        plain.RaiseEvent(new RoutedEventArgs(Hyperlink.ClickEvent));
        await WaitForRepo(()=>pane.Workspace?.ActiveView is SideBrowser b&&b.Web?.DocumentTitle=="DEMO-1","plain link opens side browser",cancel);
        links[1].RaiseEvent(new RoutedEventArgs(Hyperlink.ClickEvent));await Layout();
        Check(pane.Workspace.ActiveView==browser&&chat.SideTabs.Count==2,"return to existing browser tab for the same address");
        pane.Workspace.NewTab();
        var start=(SideStart)pane.Workspace.ActiveView!;
        start.Chat.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));await Layout();
        var side=pane.SidePane!;
        side.OpenWeb(second,ModifierKeys.None,launched.Add);await Layout();
        Check(pane.Workspace.ActiveView==browser&&launched.Count==1,"side chat opens pages in its parent workspace");
        stop.Cancel();await serving;
    }
}
