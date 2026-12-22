using System.Text;
using System.Text.Json;
using System.Windows.Threading;
using System.Windows.Automation;
using ZstdSharp;

namespace VibeCoder;

internal static partial class SelfTest
{
    static async Task HistoryChecks(MainWindow w)
    {
        async Task Layout(int delay=35)
        {
            await Task.Delay(delay);
            await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
            w.UpdateLayout();
        }
        var dir=Path.Combine(App.DataDir,"HistoryTest");
        var root=Path.Combine(dir,"Workspace");
        var src=Path.Combine(root,"src");
        var nested=Path.Combine(src,"UI");
        var other=Path.Combine(dir,"AnotherProject");
        Directory.CreateDirectory(nested);Directory.CreateDirectory(other);
        Directory.CreateDirectory(Path.Combine(root,"docs"));
        var code=Path.Combine(src,"Интерфейс.pas");
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        File.WriteAllText(code,"unit InterfaceDemo;\n// Проверка кодировки\ninterface\nimplementation\nend.",Encoding.GetEncoding(1251));
        File.WriteAllText(Path.Combine(nested,"Editor.cs"),"class Editor {}");
        File.WriteAllText(Path.Combine(root,"README.md"),"# Чтение файлов");
        File.WriteAllText(Path.Combine(root,"main.csproj"),"<Project/>");

        void Write(string file,params object[] lines)
        {
            var path=Path.Combine(dir,file);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var bytes=Encoding.UTF8.GetBytes(string.Join("\n",lines.Select(x=>JsonSerializer.Serialize(x)))+"\n");
            if(file.EndsWith(".zst"))
            {
                using var compressor=new Compressor();
                bytes=compressor.Wrap(bytes).ToArray();
            }
            File.WriteAllBytes(path,bytes);
        }
        string codex=Guid.NewGuid().ToString(),claude=Guid.NewGuid().ToString();
        object Meta(string id,string source,string cwd)=>new {type="session_meta",payload=new {id,cwd,source}};
        object Turn(int n,string kind,string text)=>new{timestamp=DateTime.UnixEpoch.AddDays(n),type="event_msg",payload=new
            {type="item_completed",item=new{type=kind,id="id"+n,content=new[]{new {type="text",text}}}}};
        var image=Path.Combine(root,"docs","проект.png");
        File.Copy(Path.Combine(Out,"start.png"),image,true);
        var encoded=Convert.ToBase64String(File.ReadAllBytes(image));
        var msg=new{timestamp=DateTime.UnixEpoch.AddDays(1),type="event_msg",payload=new
            {type="item_completed",item=new{type="UserMessage",id="id1",content=new object[]{
                new{type="text",text="Сделай поиск по проекту"},new{type="localImage",path=image}}}}};
        Write(".codex/session_index.jsonl",new{id=codex,thread_name="Поиск по проекту"});
        Write(".codex/sessions/2026/12/14/rollout-1.jsonl.zst",Meta(codex,"vscode",root),msg,Turn(2,"AgentMessage","Проверяю проект"));
        Write(".codex/sessions/2026/12/15/rollout-2.jsonl",Meta(codex,"vscode",root),msg,
            new{type="event_msg",payload=new{type="tool_call",text=new string('x',350000)}},
            Turn(3,"Reasoning","private"),Turn(4,"AgentMessage","Готово"));
        Write(".codex/sessions/rollout-bot.jsonl",Meta("bot","exec",root),msg);
        Write(".codex/archived_sessions/rollout-past.jsonl",Meta("past","cli",Path.Combine(root,"missing")),msg);
        Write($".claude/projects/example/{claude}.jsonl",
            new{type="user",cwd=other,sessionId=claude,message=new {content=new object[]{
                new{type="text",text="Проверить фильтры"},new{type="image",source=new{type="base64",media_type="image/png",data=encoded}}}}},
            new{type="assistant",cwd=other,sessionId=claude,message=new {content=new[]{new {type="thinking",text="private"},new {type="text",text="Проверено"}}}},
            new{type="user",isSidechain=true,message=new {content="private"}},new{type="ai-title",aiTitle="Проверка фильтров"});
        Write(".kimi-code/sessions/wd_code/kimi/state.json",new{id="kimi",cwd=root,title="Проверка экспорта"});
        Write(".kimi-code/sessions/wd_code/kimi/agents/main/wire.jsonl",
            new{type="turn.prompt",origin=new{kind="user"},input=new object[]{new{type="text",text="Проверь экспорт"},
                new{type="image_url",image_url=new{url="data:image/png;base64,"+encoded}},new{type="localImage",path=image}}},
            new{type="context.append_loop_event",@event=new{type="content.part",part=new{type="think",think="private"}}},
            new{type="context.append_loop_event",@event=new{type="content.part",part=new{type="text",text="Готово"}}});
        Write(".kimi-code/sessions/wd_code/empty/state.json",new{id="empty",cwd=root});
        var report=LocalHistory.Scan(dir,[],CancellationToken.None);
        Check(report.Chats.Count==4&&report.Empty==1&&report.Errors==0,"three agents, archive, empty and service sessions");
        var imported=report.Chats.Single(x=>x.Session==codex);
        Check(imported.History.First().ImportedPictures?.Single().Location==image&&
            report.Chats.Single(x=>x.Session=="kimi").History.First().ImportedPictures?.Length==2&&
            report.Chats.Single(x=>x.Session==claude).History.First().ImportedPictures?.Single().Picture==true,
            "import local and embedded image attachments from all agents");
        Check(imported.Title=="Поиск по проекту"&&imported.History.Count==3&&imported.History.Last().Text=="Готово","compressed Codex files merged without repeats");
        Check(report.Chats.Where(x=>x.Agent!="Codex").All(x=>x.History.Count==2)&&report.Chats.All(x=>x.History.All(m=>m.Text!="private")),"only conversational text included");
        Check(report.Chats.Single(x=>x.Session==claude).Folder==other&&report.Chats.Single(x=>x.Archived).ReadOnlyHistory,"folder binding and read-only archives");
        w.Switch(root);
        Check(w.MergeHistory(report.Chats)==4&&w.MergeHistory(report.Chats)==0,"idempotent import");
        var importedEntry=w.Db.Load().Single(p=>p.Id==imported.Id).History.First();
        Check(ChatPicture.Parts(importedEntry,"Codex",root).Files.Single().Location==image,"imported picture survives storage");
        var again=LocalHistory.Scan(dir,report.Chats.Select(x=>x.Agent+"/"+x.Session),CancellationToken.None);
        Check(again.Chats.Count==0&&again.Existing==4,"skip known source sessions");
        Check(w.Db.Search("фильтры").Contains(report.Chats.Single(x=>x.Session==claude).Id)&&w.Pref.Projects.Contains(other),"imported text indexed and projects registered");
        w.SelectCategory("chats",false);
        List<Button> Headers()=>w.Navigation.Children.OfType<Button>().Where(b=>b.Tag is string).ToList();
        List<PageState> Visible()=>w.Navigation.Children.OfType<Button>().Select(x=>x.Tag).OfType<PageState>().ToList();
        Button Group(string path)=>Headers().Single(b=>string.Equals(b.Tag as string,path,StringComparison.OrdinalIgnoreCase));
        void Press(Button b)=>b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(Headers().Count==0&&Visible().Count==2,"current project dialogs only");
        w.ShowAllHistory();await Layout();
        Press(Group(root));await Layout();
        Check(!Visible().Any(d=>MainWindow.SameFolder(d.Folder,root))&&Headers().Count>=3,"project header collapses its dialogs");
        Press(Group(root));await Layout();
        Check(Visible().Count(d=>MainWindow.SameFolder(d.Folder,root))==2,"project header expands its dialogs");
        Check(Headers().Count>=3&&Visible().Contains(imported),"all projects grouped with current project first");
        Press(w.ChatGroupsButton);await Layout();
        Check(Visible().Count==w.Pages.Count(x=>x.Kind==Kind.Chat),"expand all visible projects");
        Press(w.ChatGroupsButton);await Layout();
        Check(Visible().Count==0&&Headers().Count>=3,"collapse all visible projects");
        w.Search.Text="фильтры";await Layout();
        Check(Visible().Any(x=>x.Session==claude),"search reveals a collapsed project");
        w.Search.Clear();await Layout();
        Check(Visible().Count==0,"clearing search restores collapsed groups");
        w.ChatAgent.SelectedItem="Claude";await Layout();
        Press(Group(other));await Layout();
        Check(Visible().Any(x=>x.Session==claude)&&Visible().All(x=>x.Agent=="Claude"),"agent filter works inside project groups");
        w.ChatAgent.SelectedIndex=0;await Layout();
        Press(Group(root));await Layout();
        w.Flush();
        var saved=JsonSerializer.Deserialize<Preferences>(w.Db.Get("settings")!)!;
        Check(saved.ChatGroups[root]&&saved.ChatGroups[other]&&!saved.ChatGroups[Path.Combine(root,"missing")],
            "per-project expansion saved");
        var sibling=Path.Combine(dir,"other","Workspace");
        var extra=w.Add(new PageState{Kind=Kind.Chat,Title="Другой проект",Agent="Codex",Folder=sibling});
        var same=w.Add(new PageState{Kind=Kind.Chat,Title="Проверка регистра пути",Agent="Claude",Folder=root.ToUpperInvariant()+Path.DirectorySeparatorChar});
        await Layout();
        Check(Group(root)!=Group(sibling)&&Visible().Contains(same)&&!Visible().Contains(extra),"different parents stay separate and path casing is ignored");
        Check(Descendants<TextBlock>(Group(sibling)).Any(label=>label.Text=="other"),"matching leaf names show distinct parent labels");
        w.SelectCategory("notes",false);w.ShowAllHistory();await Layout();
        Check(Visible().Contains(imported)&&!Visible().Contains(extra),"switching categories preserves group state");
        await Capture(w,"chat-projects");
        Press(w.BackToChats);await Layout();
        Check(Visible().Contains(same)&&!Visible().Contains(extra)&&Headers().Count==0,"project-only mode shares the same path rules");
        var added=w.Chat("Codex",direct:true);await Layout();
        Check(Visible().Contains(added),"new chat reveals its collapsed project");
        for(int i=0;i<80;i++)imported.History.Add(new Entry("Codex","Сообщение "+i,DateTime.Now));
        w.Open(imported);await Layout();
        Check(Descendants<Button>(w).Any(b=>b.IsVisible&&b.Content as string=="Продолжить"),"imported chat does not start agent until requested");
        var history=((ChatPane)w.Dock.ActiveContent).ConversationScroll;
        bool LoadedMessage(int number)=>Descendants<MarkdownView>(history).Any(view=>
            new System.Windows.Documents.TextRange(view.Document.ContentStart,view.Document.ContentEnd).Text.Trim()=="Сообщение "+number);
        Check(LoadedMessage(79)&&!LoadedMessage(0),"imported conversation opens at its newest messages");
        history.ScrollToTop();await Layout();
        Check(LoadedMessage(0)&&LoadedMessage(79)&&history.VerticalOffset>100,"older imported messages load by scrolling without a jump");
        var archive=report.Chats.Single(x=>x.Archived);
        w.Open(archive);await Layout();
        var reader=w.OwnedWindows.Cast<Window>().Single(x=>x.Content is ChatPane pane&&pane.DataContext==archive);
        Check(w.Pref.Folder==root&&w.Lookup(archive.Id)==null&&!Descendants<Button>(reader).Any(b=>b.IsVisible&&b.Content as string=="Продолжить"),
            "unavailable archive opens read-only outside current project");
        reader.Close();

        w.SelectCategory("files",false);await Layout();
        TreeViewItem Find(string path)=>w.ExplorerTree.Items.OfType<TreeViewItem>().First(x=>(string)x.Tag==path);
        Check(w.ExplorerLocation.IsVisible&&w.ExplorerFolder.Text=="Workspace"&&w.ExplorerLocation.ToolTip as string==root,"root name with full path only in tooltip");
        Check(w.Search.TranslatePoint(new Point(),w).Y<w.ExplorerLocation.TranslatePoint(new Point(),w).Y,"search above project root");
        var projectSource=Find(src);
        Check(w.ExplorerTree.Items.Count==4&&projectSource.Items.Count==1&&projectSource.Items[0] is string,"lazy project explorer");
        projectSource.IsExpanded=true;await Layout();
        Check(projectSource.Items.Count==2&&(string)((TreeViewItem)projectSource.Items[0]).Tag==nested,"folders precede files");
        projectSource.IsSelected=true;
        ((TreeViewItem)projectSource.Items[1]).IsSelected=true;
        Check(w.ExplorerFolder.Text=="Workspace","file selection keeps project root");
        w.OpenFile(code);await Layout(160);
        Check(w.CurrentPage?.FilePath==code&&Descendants<MarkdownView>(w).Where(x=>x.IsVisible).Any(v=>
            new System.Windows.Documents.TextRange(v.Document.ContentStart,v.Document.ContentEnd).Text.Contains("Проверка кодировки")),"open Delphi text in CP1251");
        await Capture(w,"explorer");
        w.OpenFile(code);
        Check(w.Pages.Count(x=>x.FilePath==code)==1,"one tab per project file");
        w.Search.Text="editor.cs";await Layout(550);
        Check(w.ExplorerTree.Items.Count==1&&((TreeViewItem)w.ExplorerTree.Items[0]).Tag as string==Path.Combine(nested,"Editor.cs"),"recursive filename search");
        ((TreeViewItem)w.ExplorerTree.Items[0]).IsSelected=true;
        Check(w.ExplorerLocation.ToolTip as string==root,"search keeps the root tooltip");
        w.Search.Clear();await Layout();
        Check(Find(src).IsExpanded,"restore expanded folders after search");
        w.Switch(other);w.SelectCategory("files",false);await Layout();
        Check(w.ExplorerTree.Items.OfType<TreeViewItem>().Count()==0&&w.ExplorerLocation.ToolTip as string==other&&w.ExplorerFolder.Text=="AnotherProject","explorer changes roots with project");
        w.Switch(root);await Layout();
        Check(Find(src).IsExpanded,"expanded state per project");
    }
}
