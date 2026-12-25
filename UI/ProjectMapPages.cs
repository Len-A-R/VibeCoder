using VibeCoder.Runtime;
using System.Windows.Threading;

namespace VibeCoder;

public partial class MainWindow
{
    readonly MapJobs boardJobs=new();
    sealed class LocalBoard(MainWindow host,string folder):IWorkspace
    {
        public Task<Reply> Call(Request command,CancellationToken cancel=default)
        {
            cancel.ThrowIfCancellationRequested();
            if(host.stopping||!SameFolder(folder,host.Pref.Folder)&&host.session.OwnerOf(folder)!=host)return Task.FromResult(new Reply(Error:"Проект изменился."));
            if(MapJobs.BuildAction(command.Action))return Task.FromResult(host.boardJobs.Build(command,host.Pref.ForFolder(folder),false,store:host.Db));
            if(command.Action=="material")
            {
                var chat=host.Conversations.FirstOrDefault(c=>c.Id==command.Id&&SameFolder(c.Folder,folder));
                return Task.FromResult(chat==null?new Reply(Error:"Диалог недоступен."):Materials.Read(chat.History.ToArray(),folder,command.Text));
            }
            if(command.Action is "map-files" or "folder" or "read-file")return ProjectFiles.Read(folder,command,true,cancel);
            if(command.Action=="models")return WorkspaceService.Models(command,host.Pref.ForFolder(folder),cancel);
            if(ProjectLinks.Handles(command.Action))return host.Links(folder).Execute(command,false,true,cancel);
            return Task.FromResult(host.BoardCommand(folder,command,false,host.boardJobs,true));
        }
        public ValueTask DisposeAsync()=>ValueTask.CompletedTask;
    }

    internal IWorkspace BoardService(string folder)=>new LocalBoard(this,folder);
    readonly object linkGate=new();
    internal ProjectLinks Links(string folder)=>new(folder,Db,Pref.ForFolder(folder),linkGate);

    Reply BoardCommand(string folder,Request request,bool observer,MapJobs jobs,bool local=false)
    {
        bool files=local||request.Rights?.Files==true;
        var pages=Pages.Where(p=>SameFolder(p.Folder,folder)).Concat(Conversations.Where(p=>SameFolder(p.Folder,folder)));
        var library=new ProjectMaps(Db,folder,Pref.Jira,Catalog,pages,
            p=>local?p.History.ToArray():p.History.TakeLast(200).ToArray(),files);
        var reply=library.Handle(request,observer,jobs,Pref.ForFolder(folder));
        if(reply.Error==""&&ProjectMaps.Modifies(request.Action))
        {
            session.DeviceRevision++;
            QueueNav();
            var home=reply.Board?.Document??reply.Board?.Info;
            var owner=home?.Id??reply.Id;
            if(!local&&open.GetValueOrDefault(owner)?.Content is BoardPanel pane)
            {
                if(home==null)open[owner].Close();
                else
                {
                    if(pane.DataContext is PageState page){page.Title=home.Title;RefreshHeader(open[owner],page);}
                    pane.Sync(home);
                }
            }
        }
        return reply;
    }

    internal PageState BoardPage(BoardInfo b)=>new(){Id=b.Id,Title=b.Title,Kind=Kind.ProjectMap,Folder=Pref.Folder};
    internal Task ImportBoardDocument(string folder,MapDocument document)
    {
        if(!SameFolder(folder,Pref.Folder))throw new IOException("Изменился текущий проект.");
        var result=BoardCommand(folder,new(document.Sheets==null?"board-import":"board-book-import",Title:document.Title,Map:document.Sheets==null?new("import",Snapshot:document.State):null,Sheets:document.Sheets),false,boardJobs,true);
        if(result.Board==null)throw new IOException(result.Error);
        Open(BoardPage(result.Board.Info));return Task.CompletedTask;
    }

    PageState? LookupBoard(string id)
    {
        if(open.GetValueOrDefault(id)?.Content is BoardPanel {DataContext:PageState page})return page;
        return ProjectMaps.List(Db,Pref.Folder,true).FirstOrDefault(b=>b.Id==id) is {} b?BoardPage(b):null;
    }
    readonly Dictionary<string,(ChatFolder? Group,BoardRef[] Sources,string Title,string Start)> pendingMaps=[];
    internal void NewBoard(ChatFolder? group=null,BoardRef[]? sources=null,string title="",string start=BoardPanel.StartBlank)
    {
        var draft=new PageState{Id="board-new-"+Guid.NewGuid().ToString("N"),Kind=Kind.ProjectMap,Title="Новая карта",Folder=Pref.Folder};
        pendingMaps[draft.Id]=(group,sources??[],group?.Title??title,start);
        Open(draft);
        if(open.TryGetValue(draft.Id,out var tab))
        {
            string key=draft.Id;tab.Closed+=(_,_)=>pendingMaps.Remove(key);
        }
    }

    BoardPanel BoardDocument(PageState page)
    {
        var draft=pendingMaps.GetValueOrDefault(page.Id);
        var info=page.Id.StartsWith("board-new-")?null:ProjectMaps.List(Db,page.Folder,true).FirstOrDefault(b=>b.Id==page.Id);
        var view=new BoardPanel(new LocalBoard(this,page.Folder),info?.Id??"",info?.Group??draft.Group?.Id??"",
            draft.Title??"",draft.Sources??[],true,true,()=>Pref.Dark,Paint,
            markdown=>new MarkdownView(markdown,true),BoardJump,summary=>{
                if(!open.TryGetValue(page.Id,out var tab))return;
                if(summary==null){tab.Close();QueueNav();return;}
                if(page.Id!=summary.Id)
                {
                    pendingMaps.Remove(page.Id);open.Remove(page.Id);page.Id=summary.Id;
                    tab.ContentId=summary.Id;open[summary.Id]=tab;
                }
                page.Title=summary.Title;RefreshHeader(tab,page);QueueNav();
            },()=>NewBoard(),board=>Open(BoardPage(board)),MapLinks,draft.Start??BoardPanel.StartBlank,page.Folder);
        return view;
    }

    BoardLinks? mapLinks;
    internal BoardLinks MapLinks=>mapLinks??=new(){
        OpenCode=(path,first,last)=>OpenFile(Path.GetFullPath(path,Pref.Folder),first,last),
        OpenIssue=(key,title)=>{OpenIssue(key,title);return Task.FromResult(true);},OpenGit=binding=>{_=OpenGitBinding(binding);return true;},
        PickCommit=(repo,node,bind)=>{_=PickCommitInGraph(repo,node,bind);return true;},
        OpenBoard=async id=>{
            var page=LookupBoard(id)??throw new IOException("Карта удалена или недоступна.");
            Open(page);
            if(open.GetValueOrDefault(id)?.Content is not BoardPanel)await Dispatcher.InvokeAsync(()=>{},DispatcherPriority.Loaded);
            return open.GetValueOrDefault(id)?.Content as BoardPanel;
        }};

    internal void OpenIssue(string key,string title)
    {
        if(Pref.Jira==""){Info("Jira не настроена для этого проекта.");return;}
        var page=ProjectPages.FirstOrDefault(p=>p.Kind==Kind.Issue&&p.Site==Pref.Jira&&p.Ticket.Equals(key,StringComparison.OrdinalIgnoreCase));
        // The card reads the issue itself. A binding may point to an issue outside the saved filter.
        page??=Add(new PageState{Kind=Kind.Issue,Site=Pref.Jira,Folder=Pref.Folder,Ticket=key,Title=title==""?key:title});
        Open(page);
    }

    internal string RepositoryId(GitRepository repo)=>SameFolder(repo.Folder,Pref.Folder)?"":
        Path.GetRelativePath(Pref.Folder,repo.Folder).Replace('\\','/');
    // Shows history in the graph. Nothing is checked out and the working copy is not touched.
    async Task OpenGitBinding(MapBinding binding)
    {
        try
        {
            await ResolveGitFolder(lifetime.Token);
            var repo=Repositories.FirstOrDefault(r=>RepositoryId(r)==binding.Repo);
            if(repo==null){Info("Репозиторий «"+(binding.Repo==""?"проекта":binding.Repo)+"» недоступен.");return;}
            if(repo!=CurrentRepository)
            {
                SelectRepository(repo);
                if(repo!=CurrentRepository)return;
            }
            OpenGraph(binding.Kind switch
            {
                "commit"=>new GitTarget("Коммит "+binding.ShortTarget,binding.Target),
                "repo"=>null,
                _=>new GitTarget(binding.ShortTarget,binding.Target)
            });
        }
        catch(OperationCanceledException){}
        catch(Exception ex) when(ex is IOException or System.ComponentModel.Win32Exception){Info(ex.Message.Short());}
    }
    // The map's commit picker hands over to the graph of the Git section. Nothing is checked out.
    async Task PickCommitInGraph(string repoId,string node,Func<string,string,Task<string>> bind)
    {
        try
        {
            await ResolveGitFolder(lifetime.Token);
            var repo=Repositories.FirstOrDefault(r=>RepositoryId(r)==repoId);
            if(repo==null){Info("Репозиторий «"+(repoId==""?"проекта":repoId)+"» недоступен.");return;}
            if(repo!=CurrentRepository)
            {
                SelectRepository(repo);
                if(repo!=CurrentRepository)return;
            }
            OpenGraph(null);
            Graph?.StartPick(node,commit=>CurrentRepository is {} now&&RepositoryId(now)==repoId?bind(commit.Hash,commit.Subject):
                Task.FromResult("Граф показывает другой репозиторий. Вернитесь в «"+(repoId==""?"репозиторий проекта":repoId)+"» или отмените выбор."));
        }
        catch(OperationCanceledException){}
        catch(Exception ex) when(ex is IOException or System.ComponentModel.Win32Exception){Info(ex.Message.Short());}
    }
    internal async Task BindCommit(GitCommit commit)
    {
        if(MapLinks.Active is not {} panel||CurrentRepository is not {} repo)return;
        string error=await panel.Attach(new(MapBinding.NewId(),"commit",commit.Hash,commit.Subject.ReplaceLineEndings(" ").Short(72),RepositoryId(repo)));
        Info(error==""?"Коммит "+commit.ShortHash+" привязан к узлу карты.":error);
    }

    void BoardJump(BoardPart part,MapNode node)
    {
        var source=part.Ref;
        if(source.Kind=="file"){OpenFile(Path.Combine(Pref.Folder,source.Id));return;}
        if(source.Kind=="answer")
        {
            var chat=Conversations.FirstOrDefault(c=>c.Id==source.Id&&SameFolder(c.Folder,Pref.Folder));
            if(chat!=null)
            {
                int index=Materials.Messages(chat.History.ToArray(),chat.Folder).ToList()
                    .FindIndex(m=>m.Role==chat.Agent&&m.At==part.At&&m.Text==part.Text);
                if(index>=0)
                {
                    Open(chat);
                    Dispatcher.InvokeAsync(()=>{
                        if(open.GetValueOrDefault((chat.MainChat??chat).Id)?.Content is ChatPane pane)
                            (chat.MainChat==null?pane:pane.SidePane)?.RevealAnswer(index,node);
                    },DispatcherPriority.Loaded);
                    return;
                }
            }
        }
        else if(ProjectPages.FirstOrDefault(p=>p.Id==source.Id&&ChatCatalog.CanLink(p,Pref.Folder,Pref.Jira)) is {} page)
        {Open(page);return;}
        Info("Источник изменился или недоступен. Обновите карту.");
    }

    void BoardList(string term)
    {
        var items=ProjectMaps.List(Db,Pref.Folder,true).Where(b=>b.Title.Contains(term,StringComparison.OrdinalIgnoreCase)).ToArray();
        foreach(var b in items)
        {
            var caption=(b.Pinned?"Закреплена · ":"")+"Источников "+b.Count+(Catalog.Find(Pref.Folder,b.Group) is {} group&&group.Title!=b.Title?" · "+group.Title:"");
            var button=Row(b.Title,caption,new Image{Source=TabIcon("diagram")},CurrentPage?.Id==b.Id,
                ()=>Open(BoardPage(b)),b.Title+"\n"+caption,b.Pinned?"Brand":"Muted");
            var menu=new ContextMenu();
            var pin=new MenuItem{Header=b.Pinned?"Открепить":"Закрепить"};
            pin.Click+=(_,_)=>{
                var result=BoardCommand(Pref.Folder,new("board-pin",BoardId:b.Id,Version:b.Version,Accept:!b.Pinned),false,boardJobs,true);
                if(result.Error!="")Info(result.Error);
                else if(open.GetValueOrDefault(b.Id)?.Content is BoardPanel pane)pane.Sync(result.Board?.Info);
            };
            menu.Items.Add(pin);button.ContextMenu=menu;Navigation.Children.Add(button);
        }
        if(items.Length==0)Navigation.Children.Add(Text(term==""?"Нажмите «＋», чтобы собрать карту из ответов, заметок, задач Jira и файлов.":"Карты не найдены.",13,"Muted"));
    }
}
