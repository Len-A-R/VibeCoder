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
            if(host.stopping||!SameFolder(folder,host.Pref.Folder))return Task.FromResult(new Reply(Error:"Проект изменился."));
            if(command.Action=="folder")return ProjectFiles.Read(folder,command,true,cancel);
            return Task.FromResult(host.BoardCommand(folder,command,false,host.boardJobs,true));
        }
        public ValueTask DisposeAsync()=>ValueTask.CompletedTask;
    }

    Reply BoardCommand(string folder,Request request,bool observer,MapJobs jobs,bool local=false)
    {
        bool files=local||request.Rights?.Files==true;
        var pages=Pages.Where(p=>SameFolder(p.Folder,folder)).Concat(Conversations.Where(p=>SameFolder(p.Folder,folder)));
        var library=new ProjectMaps(Db,folder,Pref.Jira,Catalog,pages,
            p=>local?p.History.ToArray():p.History.TakeLast(200).ToArray(),files);
        var reply=library.Handle(request,observer,jobs,Pref);
        if(reply.Error==""&&ProjectMaps.Modifies(request.Action))
        {
            session.DeviceRevision++;
            QueueNav();
            if(!local&&open.GetValueOrDefault(reply.Id)?.Content is BoardPanel pane)
            {
                if(reply.Board==null)open[reply.Id].Close();
                else
                {
                    if(pane.DataContext is PageState page){page.Title=reply.Board.Info.Title;RefreshHeader(open[reply.Id],page);}
                    pane.Sync(reply.Board.Info);
                }
            }
        }
        return reply;
    }

    internal PageState BoardPage(BoardInfo b)=>new(){Id=b.Id,Title=b.Title,Kind=Kind.ProjectMap,Folder=Pref.Folder};
    internal Task ImportBoardDocument(string folder,MapDocument document)
    {
        if(!SameFolder(folder,Pref.Folder))throw new IOException("Изменился текущий проект.");
        var result=BoardCommand(folder,new("board-import",Title:document.Title,Map:new("import",Snapshot:document.State)),false,boardJobs,true);
        if(result.Board==null)throw new IOException(result.Error);
        Open(BoardPage(result.Board.Info));return Task.CompletedTask;
    }

    PageState? LookupBoard(string id)
    {
        if(open.GetValueOrDefault(id)?.Content is BoardPanel {DataContext:PageState page})return page;
        return ProjectMaps.List(Db,Pref.Folder,true).FirstOrDefault(b=>b.Id==id) is {} b?BoardPage(b):null;
    }
    readonly Dictionary<string,(ChatFolder? Group,BoardRef[] Sources,string Title)> pendingMaps=[];
    internal void NewBoard(ChatFolder? group=null,BoardRef[]? sources=null,string title="")
    {
        var draft=new PageState{Id="board-new-"+Guid.NewGuid().ToString("N"),Kind=Kind.ProjectMap,Title="Новая карта",Folder=Pref.Folder};
        pendingMaps[draft.Id]=(group,sources??[],group?.Title??title);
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
            },()=>NewBoard(),board=>Open(BoardPage(board)));
        return view;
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
