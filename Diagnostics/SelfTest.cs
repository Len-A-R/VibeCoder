using System.Net;
using System.Net.Http;
using System.Text;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using AvalonDock.Layout;
using System.Windows.Documents;

namespace VibeCoder;

internal static partial class SelfTest
{
    static readonly string Out=AppContext.BaseDirectory;
    static void Check(bool success,string msg)
    {
        if(!success)throw new InvalidOperationException(msg);
        File.AppendAllText(Path.Combine(Out,"test-output.txt"),"OK   "+msg+"\n");
    }
    static async Task Capture(Window w,string file)
    {
        await Task.Delay(180);await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
        w.UpdateLayout();
        CaptureElement((FrameworkElement)w.Content,file);
    }
    static void CaptureElement(FrameworkElement content,string file)
    {
        var bitmap=new RenderTargetBitmap((int)content.ActualWidth,(int)content.ActualHeight,96,96,PixelFormats.Pbgra32);
        bitmap.Render(content);
        var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream=File.Create(Path.Combine(Out,file+".png"));encoder.Save(stream);
    }
    sealed class JiraMock : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken cancel)
        {
            var json=await req.Content!.ReadAsStringAsync(cancel);
            if(!req.RequestUri!.AbsolutePath.EndsWith("/rest/api/2/search")||!json.Contains("jql"))throw new Exception("JQL");
            if(!json.Contains("\"versions\"")||!json.Contains("\"fixVersions\""))throw new Exception("Jira version fields not requested");
            var id=json.Contains("\"startAt\":0")?1:2;
            return new(HttpStatusCode.OK){Content=new StringContent(
                """{"total":2,"issues":[{"key":"DEMO-X","fields":{"summary":"Проверка вкладок","description":"Две вкладки","status":{"name":"В работе"},"versions":[{"name":"9.0.1"}],"fixVersions":[{"name":"9.2.0"}]}}]}""".Replace("DEMO-X","DEMO-"+id),Encoding.UTF8,"application/json")};
        }
    }
    sealed class Stub : IAgent
    {
        public async Task Run(Turn t)
        {
            t.SaveSession("test-session");
            t.Append("Начало");await Task.Delay(45,t.Cancel);t.Append(" ответа");
        }
    }
    sealed class LongTurn : IAgent
    {
        public async Task Run(Turn t)
        {
            t.Append("Идёт работа…");await Task.Delay(15000,t.Cancel);
        }
    }
    static IEnumerable<T> Descendants<T>(DependencyObject root) where T:DependencyObject
    {
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
        {
            var child=VisualTreeHelper.GetChild(root,i);
            if(child is T found)yield return found;
            foreach(var next in Descendants<T>(child))yield return next;
        }
    }

    static int Colors(Paragraph code)=>code.Inlines.OfType<Run>().Select(run=>run.Foreground).Distinct().Count();

    static async Task HighlightChecks()
    {
        var view=new MarkdownView();
        string fence=new((char)96,3);
        foreach(var (tag,source) in new (string,string)[]{
            ("delphi","begin WriteLn('Привет', 123); end;"),
            ("c#","var count = 42; // comment"),
            ("T-SQL","SELECT COUNT(*) FROM users WHERE Id = 42 -- комментарий"),
            ("json","{\"name\": \"A\", \"count\": 14}"),
            ("js","const count = 42; // comment"),
            ("py","print(\"Привет\", 123)"),
            ("powershell","Get-Content $file -Raw"),
            ("","SELECT 'пример', 42;")})
        {
            view.ShowMarkdown(fence+tag+"\n"+source+"\n"+fence);
            await view.Highlighted;
            var para=view.Document.Blocks.OfType<Paragraph>().Single();
            if(Colors(para)<3||string.Concat(para.Inlines.OfType<Run>().Select(x=>x.Text))!=source)
                File.AppendAllText(Path.Combine(Out,"test-output.txt"),string.Join("|",para.Inlines.OfType<Run>().Select(x=>x.Foreground+":"+x.Text))+"\n");
            Check(Colors(para)>=3&&string.Concat(para.Inlines.OfType<Run>().Select(x=>x.Text))==source,
                "syntax and exact source: "+(tag==""?"auto":tag));
        }
        view.ShowMarkdown("~~~cs\n/* open\nstill a comment */\nvar n = 23;\n~~~");
        await view.Highlighted;
        var parts=view.Document.Blocks.OfType<Paragraph>().Single().Inlines.OfType<Run>();
        Check(parts.Any(r=>r.Text.Contains("still a comment")&&r.Foreground==Paint("SyntaxComment")),"multiline token state");
        foreach(var tag in new[]{"text","unknown-lang"})
        {
            view.ShowMarkdown("~~~"+tag+"\nSELECT 'пример', 42;\n~~~");
            await view.Highlighted;
            Check(Colors(view.Document.Blocks.OfType<Paragraph>().Single())==1,"plain fallback: "+tag);
        }
        view.ShowMarkdown("~~~sql\nSELECT 42;\n~~~");
        view.ShowMarkdown("Обновлённый текст");
        await view.Highlighted;
        Check(new TextRange(view.Document.ContentStart,view.Document.ContentEnd).Text.Trim()=="Обновлённый текст","stale highlighting discarded");
    }

    public static async Task Check(MainWindow w)
    {
        File.WriteAllText(Path.Combine(Out,"test-output.txt"),"");
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(195));
        var cancel=timeout.Token;
        if(Environment.GetCommandLineArgs().Contains("--claude-background-only")){await ClaudeBackgroundChecks(w,cancel);return;}
        if(Environment.GetCommandLineArgs().Contains("--inline-pictures-only")){await InlinePictureChecks(w,cancel);return;}
        if(Environment.GetCommandLineArgs().Contains("--artifact-links-only")){await ArtifactLinkChecks(w,cancel);return;}
        if(Environment.GetCommandLineArgs().Contains("--actions-only")){await ActionChecks(w,cancel);return;}
        if(Environment.GetCommandLineArgs().Contains("--composer-only")){await ComposerChecks(w);return;}
        if(Environment.GetCommandLineArgs().Contains("--variants-only")){await ResultChecks(w);return;}
        if(Environment.GetCommandLineArgs().Contains("--manager-only")){await CheckFileManager(w,cancel);return;}
        if(Environment.GetCommandLineArgs().Contains("--file-io-only")){await CheckFileOperations(cancel);return;}
        if(Environment.GetCommandLineArgs().Contains("--comments-only")){await CheckMapComments(cancel);return;}
        if(Environment.GetCommandLineArgs().Contains("--summary-only")){CheckSummaryLayouts();return;}
        if(Environment.GetCommandLineArgs().Contains("--sheets-only")){await MapSheetChecks(w,cancel);return;}
        if(Environment.GetCommandLineArgs().Contains("--relations-only")){await RelationChecks(w,cancel);return;}
        if(Environment.GetCommandLineArgs().Contains("--map-text-only")){MapTextChecks();return;}
        if(Environment.GetCommandLineArgs().Contains("--build-map-only")){await MapBuildChecks(w,cancel);return;}
        if(Environment.GetCommandLineArgs().Contains("--navigation-only")){await MapNavigationChecks(w);return;}
        if(Environment.GetCommandLineArgs().Contains("--limits-only")){await AgentLimitChecks(w);return;}
        if(Environment.GetCommandLineArgs().Contains("--disk-space-only")){await DiskSpaceChecks(w);return;}
        await Capture(w,"start");
        Check(w.Dock.Layout!=null,"WPF startup");
        await WindowChromeChecks(w);
        if(Environment.GetCommandLineArgs().Contains("--chrome-only"))return;
        if(Environment.GetCommandLineArgs().Contains("--tray-only"))
        {
            using var tray=w.TrayIcon=new Tray(w);
            try
            {
                w.ShowInTaskbar=true;
                await RibbonChecks(w);
                w.CloseWindowButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(!w.IsVisible&&!w.ShowInTaskbar,"close button hides the main window from the taskbar");
                tray.Show();
                Check(w.IsVisible&&w.ShowInTaskbar,"tray click restores the main window and taskbar entry");
                w.Close();
                await w.Dispatcher.InvokeAsync(()=>{},System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                Check(!w.IsVisible&&!w.ShowInTaskbar,"system close also hides without shutting down");
                tray.Show();
            }
            finally{w.TrayIcon=null;w.ShowInTaskbar=false;}
            return;
        }
        if(Environment.GetCommandLineArgs().Contains("--chat-folders-only")){await ChatFolderChecks(w);return;}
        if(Environment.GetCommandLineArgs().Contains("--queue-only")){await QueueChecks(w,cancel);return;}
        if(Environment.GetCommandLineArgs().Contains("--reading-only")){await ChatReadingChecks(w,cancel);return;}
        if(Environment.GetCommandLineArgs().Contains("--web-links-only")){await WebLinkChecks(w,cancel);return;}
        if(Environment.GetCommandLineArgs().Contains("--source-only")){await SourceChecks(w,cancel);return;}
        if(Environment.GetCommandLineArgs().Contains("--boards-only")){await BoardChecks(w,cancel);return;}
        if(Environment.GetCommandLineArgs().Contains("--map-only")){await MapChecks(w,cancel);return;}
        if(Environment.GetCommandLineArgs().Contains("--links-only")){await LinkChecks(w,cancel);return;}
        if(Environment.GetCommandLineArgs().Contains("--frames-only")){await FrameChecks(w);return;}
        if(Environment.GetCommandLineArgs().Contains("--devices-only")){await DeviceChecks(w,cancel);return;}
        if(Environment.GetCommandLineArgs().Contains("--signals-only")){await SignalChecks(w);return;}
        if(Environment.GetCommandLineArgs().Contains("--access-only")){await AccessChecks(w,cancel);return;}
        if(Environment.GetCommandLineArgs().Contains("--merge-only")){await MergeChecks(w,cancel);return;}
        if(Environment.GetCommandLineArgs().Contains("--git-setup-only")){await GitSetupChecks(w,cancel);return;}
        if(Environment.GetCommandLineArgs().Contains("--git-only")){await GitChecks(w,cancel);return;}
        if(Environment.GetCommandLineArgs().Contains("--repositories-only")){await RepositoryChecks(w,cancel);return;}
        if(Environment.GetCommandLineArgs().Contains("--filter-preview")){await FilterPreview(w,cancel);return;}
        if(Environment.GetCommandLineArgs().Contains("--repository-preview")){await RepositoryPreview(w,cancel);return;}
        if(Environment.GetCommandLineArgs().Contains("--git-actions-only")){await GitOperationsChecks(w,cancel);return;}
        if(Environment.GetCommandLineArgs().Contains("--commit-actions-only")){await CommitActionChecks(w,cancel);return;}
        if(Environment.GetCommandLineArgs().Contains("--commit-view-only")){await CommitViewerChecks(w,cancel);return;}
        if(Environment.GetCommandLineArgs().Contains("--changes-only")){await LocalChangesChecks(w,cancel);return;}
        if(Environment.GetCommandLineArgs().Contains("--models-only")){await ModelChecks(w,cancel);return;}
        if(Environment.GetCommandLineArgs().Contains("--history-only")){await HistoryChecks(w);return;}
        if(Environment.GetCommandLineArgs().Contains("--terminal-only")){await TerminalChecks(w,cancel);return;}
        if(Environment.GetCommandLineArgs().Contains("--side-tabs-only")){await SideTabsChecks(w,cancel);return;}
        if(Environment.GetCommandLineArgs().Contains("--side-only")){await SideChatChecks(w,cancel);return;}
        if(Environment.GetCommandLineArgs().Contains("--gallery-only")){await GalleryChecks(w,cancel);return;}
        if(Environment.GetCommandLineArgs().Contains("--questions-only")){await QuestionRailChecks(w);return;}
        if(Environment.GetCommandLineArgs().Contains("--projects-only")){await ProjectChecks(w,cancel);return;}
        if(Environment.GetCommandLineArgs().Contains("--dock-only")){await DockChecks(w);return;}
        if(Environment.GetCommandLineArgs().Contains("--notes-only")){await NoteImageChecks(w);return;}
        if(Environment.GetCommandLineArgs().Contains("--jira-only")){await JiraChecks(w);return;}
        await SettingsChecks(w);
        if(Environment.GetCommandLineArgs().Contains("--settings-only"))return;
        await DockChecks(w);
        if(Environment.GetCommandLineArgs().Contains("--tabs-only")){await TabIconChecks(w);return;}
        if(Environment.GetCommandLineArgs().Contains("--dock-only"))return;
        if(Environment.GetCommandLineArgs().Contains("--chat-materials-only")){await ChatMaterialChecks(w,cancel);return;}
        if(Environment.GetCommandLineArgs().Contains("--results-only")){await ResultChecks(w);return;}
        await HighlightChecks();
        var models=await Codex.Models(w.Pref,cancel);
        Check(models.Count>0 && models[0].Efforts.Length>0,"Codex models: "+models.Count);
        using(var rpc=new AgentProcess("Codex",w.Pref,w.Pref.Folder,cancel,"app-server"))
        {
            await rpc.Call("initialize",new {clientInfo=new {name="vibecoder",version=typeof(Codex).Assembly.GetName().Version!.ToString(3)}});
            await rpc.Send(new {method="initialized"});
            var ready=await rpc.Call("thread/start",new {ephemeral=true,model=models[0].Id,cwd=w.Pref.Folder,sandbox="read-only",approvalPolicy="on-request"});
            Check(ready["thread"].Str("id")!="","Codex ephemeral read-only thread");
            Check(ready.Str("model")==models[0].Id,"Codex accepted the first listed model for the temporary thread");
        }
        if(AgentProcess.Resolve("Claude",w.Pref)!="")
            Check((await Claude.Models(w.Pref,cancel)).Count>0,"Claude initialize");
        if(AgentProcess.Resolve("Kimi",w.Pref)!="")
        {
            var probe=new PageState{Agent="Kimi",Folder=w.Pref.Folder};
            var list=await Kimi.Models(probe,w.Pref,cancel,id=>probe.Session=id);
            Check(list.Count>0&&probe.Session!="","Kimi initialize and ACP session");
            Check((await Kimi.Models(probe,w.Pref,cancel,_=>{})).Count>0,"Kimi session resume");
        }
        var doc=w.Note("Проверить перетаскивание и сохранение раскладки.","DEMO-1","План проверки");
        w.Flush();
        Check(w.Db.Search("перетаскивание").Contains(doc.Id),"SQLite FTS5 Cyrillic");
        w.SelectCategory("notes",false);
        Check(w.Navigation.Children.Count==1&&w.ListTitle.Text=="Заметки","single category view");
        w.SelectCategory("notes");
        Check(w.Pref.RailHidden&&w.Sidebar.Width.Value==0,"collapse from active category");
        w.SelectCategory("chats");
        Check(!w.Pref.RailHidden&&w.ListTitle.Text=="Диалоги  ·  0","expand on category change and show chat count");
        w.SelectCategory("notes");
        await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
        w.UpdateLayout();
        var editor=Descendants<MarkdownEditor>(w).First(x=>x.IsVisible);
        editor.SetMode("edit");
        await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
        editor.Source.Select(0,9);editor.Format("bold");
        Check(doc.Body.StartsWith("**Проверить**"),"Markdown source editing");
        editor.Source.Clear();
        editor.Format("check");
        Check(doc.Body=="- [ ] ","Markdown on empty line");
        editor.Source.Text="SELECT 42;";
        editor.Source.SelectAll();
        editor.InsertCode("sql");
        Check(editor.Source.Text.ReplaceLineEndings("\n")==new string((char)96,3)+"sql\nSELECT 42;\n"+new string((char)96,3)
            &&editor.Source.SelectedText=="SELECT 42;","language picker wraps selection");
        doc.Body="""
            ### Delphi
            ~~~delphi
            procedure Greet(const Name: string);
            begin
              WriteLn('Привет, ', Name); // приветствие
            end;
            ~~~

            ### C#
            ~~~csharp
            var count = 42;
            Console.WriteLine("Готово", count);
            ~~~

            ### SQL
            ~~~sql
            SELECT name, COUNT(*) AS total
            FROM tasks WHERE status = 'open'
            GROUP BY name;
            ~~~
            """;
        editor.SetMode("split");
        await editor.Preview.Highlighted;
        Check(editor.Preview.Document.Blocks.OfType<Paragraph>().Count(b=>Colors(b)>=3)==3,"three syntax blocks in light note");
        await Capture(w,"syntax-light");
        doc.Body="""
            ## Что проверяем

            - [x] Сохранение **раскладки**
            - [ ] Перенос вкладки на другой монитор

            > Тестируем светлую и тёмную темы.

            | Сценарий | Результат |
            | --- | --- |
            | Повторный запуск | Готово |
            | Черновики | Готово |

            ~~~csharp
            var workspace = new Workspace();
            ~~~
            """;
        editor.SetMode("split");
        await Capture(w,"markdown");
        Check(editor.Preview.Document.Blocks.OfType<Table>().Count()==1,"Markdown table");
        Check(editor.Preview.Document.Blocks.OfType<System.Windows.Documents.List>().Any(),"Markdown list");
        Check(editor.Preview.Document.Blocks.OfType<Section>().Any(),"Markdown blockquote");
        Check(editor.Preview.Document.Blocks.OfType<Paragraph>().Any(p=>p.FontSize>=20),"Markdown heading");
        var markdownSource=doc.Body;
        editor.SetMode("preview");
        Check(doc.Body==markdownSource&&editor.Preview.IsVisible,"read-only Markdown preview");
        w.SelectCategory("notes");
        w.SaveLayout("collapsed");
        w.SelectCategory("notes");
        Check(w.Restore("collapsed")&&w.Pref.RailHidden,"saved sidebar state");
        w.SelectCategory("notes");
        await Capture(w,"preview");
        var chat=w.Chat("Codex","Проверить две вкладки","DEMO-1");
        await w.Send(chat,new Stub());
        Check(!chat.Busy&&chat.History.Last().Text=="Начало ответа"&&chat.Session=="test-session","stream and save");
        w.Arrange([chat,doc],true);
        await w.Models(chat);
        await Task.Delay(500);
        await Capture(w,"workspace");
        w.SaveLayout("test");
        w.Arrange([chat],false);
        Check(w.Restore("test"),"layout round trip");
        await Capture(w,"restored");
        Check(w.Dock.Layout!.Descendents().OfType<LayoutDocumentPane>().Count()==2,"restored split");
        Check(w.Dock.Layout!.Descendents().OfType<LayoutDocument>().Select(x=>x.ContentId).ToHashSet().SetEquals([doc.Id,chat.Id]),"restored document ids");
        Check(w.Db.Load().Single(x=>x.Id==chat.Id).History.Count==2,"conversation history");
        var local=await Jira.Search(new HttpClient(new JiraMock()){BaseAddress=new Uri("https://jira.invalid/")},w.Pref,cancel);
        Check(local.Count==2&&local[1].Ticket=="DEMO-2","Jira pagination");
        foreach(var agent in MainWindow.Agents)
        {
            var d=new PageState{Agent=agent,Direct=true,Model="test"};
            d.Add("Вы","test");
            var turn=new Turn(d,w.Pref,"test",cancel,_=>false,_=>{});
            using var req=Api.Build(turn,"dummy");
            Check(req.RequestUri!.Scheme=="https"&&!(await req.Content!.ReadAsStringAsync(cancel)).Contains("dummy"),agent+" request");
            var chunk=agent switch
            {
                "Codex"=>"""{"type":"response.output_text.delta","delta":"Hi"}""",
                "Claude"=>"""{"type":"content_block_delta","delta":{"text":"Hi"}}""",
                _=>"""{"choices":[{"delta":{"content":"Hi"}}]}"""
            };
            await Api.Stream(turn,new StringReader("data: "+chunk+"\n\ndata: [DONE]\n"));
            Check(d.Live=="Hi",agent+" API SSE");
        }
        var name="test/"+Guid.NewGuid().ToString("N");
        try{Credentials.Set(name,"тест");Check(Credentials.Read(name)=="тест","Windows Credential Manager");}
        finally{Credentials.Set(name,"");}
        var running=w.Chat("Codex","Остановка");
        var runningTask=w.Send(running,new LongTurn());
        var active=w.Dock.Layout.Descendents().OfType<LayoutDocument>().Single(x=>x.ContentId==running.Id);
        active.Close();
        Check(running.Busy&&!runningTask.IsCompleted,"closing the tab leaves its agent running");
        running.Stop!.Cancel();await runningTask;
        Check(!running.Busy&&running.Status=="Остановлен","explicit stop");
        var apiChat=w.Chat("Claude","API draft","",true);
        Check(apiChat.Draft=="API draft"&&apiChat.Session=="","API profile separate from local chat");
        await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
        var composer=Descendants<ChatPane>(w).First(x=>x.IsVisible&&x.FocusedConversation==apiChat).Input;
        composer.SelectAllText();
        composer.Format("italic");
        Check(apiChat.Draft=="*API draft*"&&composer.Markdown=="*API draft*","chat Markdown formatting keeps plain Markdown");
        Check(composer.Document.Blocks.OfType<Paragraph>().SelectMany(p=>p.Inlines).OfType<Run>()
            .Any(r=>r.Text=="API draft"&&r.FontStyle==FontStyles.Italic),"chat Markdown styled while typing");
        apiChat.Draft="API draft";
        w.SelectCategory("search",false);w.Search.Text="перенос";
        await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
        Check(w.Navigation.Children.Count==1,"global search finds note content");
        w.SelectCategory("chats",false);
        w.Pref.Dark=true;w.ApplyTheme();
        chat.Add("Codex","### Пример кода\n\n~~~csharp\nvar total = 42; // количество задач\nConsole.WriteLine(total);\n~~~\n\n~~~sql\nSELECT COUNT(*) FROM tasks\nWHERE status = 'open';\n~~~");
        w.Arrange([chat,w.Add(local.First())],true);
        await Capture(w,"dark");
        var chatViews=Descendants<MarkdownView>(w).Where(v=>v.IsVisible).ToArray();
        await Task.WhenAll(chatViews.Select(v=>v.Highlighted));
        Check(chatViews.Any(v=>v.Document.Blocks.OfType<Paragraph>().Count(p=>Colors(p)>=3)>=2),"syntax in dark chat");
        Check(Descendants<MarkdownView>(w).Any(m=>m.Document.Blocks.OfType<Paragraph>().Any(p=>p.FontSize>=18)),"Markdown inside chat");
        w.SelectCategory("chats",false);w.SelectCategory("chats");
        await Capture(w,"compact");
        w.SelectCategory("chats");
        using(var tray=new Tray(w))
        {
            var items=tray.Menu.Items.OfType<MenuItem>().ToArray();
            tray.Menu.Measure(new Size(450,450));
            tray.Menu.Arrange(new Rect(tray.Menu.DesiredSize));
            tray.Menu.UpdateLayout();
            Check(tray.Menu.Template==Application.Current.FindResource("MenuSurface")&&
                items.Select(i=>i.Header as string).SequenceEqual(["Открыть VibeCoder","Диспетчер устройств","Скрыть в трей","Выход"])&&
                items.All(i=>i.Icon!=null&&i.Template==Application.Current.FindResource("MenuRow")),"tray uses shared menu and icons");
            CaptureElement(tray.Menu,"menu-tray");
            items.Single(i=>i.Header as string=="Скрыть в трей").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Check(!w.IsVisible,"tray hides host");
            items.Single(i=>i.Header as string=="Открыть VibeCoder").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Check(w.IsVisible,"tray restores host");
        }
        w.SaveLayout("final");
        w.Flush();
        Check(w.Db.Load().Single(x=>x.Id==apiChat.Id).Draft=="API draft","draft recovery");
        var fixture=Path.Combine(App.DataDir,"fixture");
        Directory.CreateDirectory(fixture);
        await GitClient.GitRead(fixture,cancel,"init","--quiet");
        File.WriteAllText(Path.Combine(fixture,"новый.txt"),"пример");
        Check((await GitClient.GitRead(fixture,cancel,"status","--short")).Contains("новый.txt"),"Git UTF-8 filenames");
        w.Switch(fixture);
        w.Note("Второй проект");
        w.Switch(chat.Folder);
        Check(w.Dock.Layout.Descendents().OfType<LayoutDocument>().Any(x=>x.ContentId==chat.Id),"per-project restore");
        await ResultChecks(w);
        await ChatMaterialChecks(w,cancel);
        await JiraChecks(w);
        await NoteImageChecks(w);
        await TabIconChecks(w);
        await GitChecks(w,cancel);
        await GitSetupChecks(w,cancel);
        await MergeChecks(w,cancel);
        await RepositoryChecks(w,cancel);
        await HistoryChecks(w);
        await QuestionRailChecks(w);
        await GalleryChecks(w,cancel);
        await SideChatChecks(w,cancel);
        await SideTabsChecks(w,cancel);
        await TerminalChecks(w,cancel);
        await ModelChecks(w,cancel);
        await AccessChecks(w,cancel);
        await SignalChecks(w);
        if(File.Exists(Path.Combine(Out,"Server","VibeCoder.Server.exe")))await DeviceChecks(w,cancel);
        await ProjectChecks(w,cancel);
        await FrameChecks(w);
        await ChatFolderChecks(w);
        File.AppendAllText(Path.Combine(Out,"test-output.txt"),"Test data: "+App.DataDir+"\n");
    }

    static async Task DockChecks(MainWindow w)
    {
        async Task Layout()
        {
            await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
            w.UpdateLayout();
        }
        var first=w.Note("Первая");
        var second=w.Note("Вторая");
        var moving=w.Note();
        w.Arrange([first,second,moving],true);
        w.Open(moving);
        await Layout();
        var root=w.Dock.Layout;
        var tab=root.Descendents().OfType<LayoutDocument>().Single(x=>x.ContentId==moving.Id);
        var header=Descendants<AvalonDock.Controls.LayoutDocumentTabItem>(w).First(x=>x.Model==tab);
        Check(VisualTreeHelper.GetParent(header) is Grid {IsItemsHost:false},"detached header never removes from WPF ItemsHost");
        var floating=w.Dock.CreateFloatingWindow(tab,false);
        floating.ShowActivated=false;floating.ShowInTaskbar=false;
        floating.Left=-10000;floating.Top=-10000;
        floating.Show();
        await Layout();
        Check(tab.IsFloating,"empty note in floating window");
        Check(tab.IconSource!=null&&Descendants<Image>(floating).Any(i=>i.Source==tab.IconSource),"note icon in floating window");
        var group=root.RootPanel.Children.OfType<LayoutDocumentPaneGroup>().Single();
        var third=new LayoutDocumentPane();
        group.Children.Add(third);
        third.Children.Add(tab);
        tab.IsSelected=true;tab.IsActive=true;
        root.CollectGarbage();
        await Layout();
        Check(!tab.IsFloating && group.Children.Count==3&&third.Children.Single()==tab,"third container after detaching an empty note");
        Check(Descendants<Button>(w.Dock).Count(button=>button.Tag is LayoutDocumentPane&&button.IsVisible)==3,
            "maximize buttons follow containers created by docking");
        Check(Descendants<Image>(w).Any(i=>i.Source==tab.IconSource),"detached note icon remains visible after docking");
        w.SaveLayout("three");
        w.Arrange([first],false);
        Check(w.Restore("three"),"restore three containers");
        await Layout();
        Check(w.Dock.Layout.Descendents().OfType<LayoutDocumentPane>().Count()==3,"all three panes restored");
        w.Arrange([first,second,moving],true,true,3);
        await Layout();
        Check(w.Dock.Layout.Descendents().OfType<LayoutDocumentPane>().Count()==3,"three stacked panes");
        w.Arrange([first,second,moving],true,false,3);
        await Layout();
        Check(w.Dock.Layout.Descendents().OfType<LayoutDocumentPane>().Count()==3,"three side by side panes");
        w.Arrange([w.Lookup("home")!],false);
        w.Pages.RemoveAll(p=>p==first||p==second||p==moving);
        await Layout();
    }
}
