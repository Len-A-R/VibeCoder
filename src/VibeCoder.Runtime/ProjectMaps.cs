using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace VibeCoder.Runtime;

// Only the host resolves references. The stored document contains no chat or file contents.
public sealed record BoardRef(string Kind,string Id,string Key="");
public sealed record BoardInfo(string Id,string Title,string Group,bool Pinned,int Count,string Version,DateTime Updated,bool Files,string Parent="",SheetBook? Book=null);
public sealed record BoardOption(BoardRef Ref,string Title,string Detail,string[] Groups);
public sealed record BoardPart(BoardRef Ref,string Title,string Text,DateTime At,bool Available=true,Material[]? Pictures=null);
public sealed record BoardAgent(string Id,MapEngine Engine);
public sealed record BoardView(BoardInfo Info,BoardPart[] Parts,string Stamp,MapEngine? Engine,string AgentChat,BoardAgent[]? Agents=null,BoardInfo? Document=null)
{
    public AnswerMap Build()=>AnswerMap.Project(Info.Title,Parts.Select(p=>new MapSource(p.Text,p.At)).ToArray(),
        Parts.Select(p=>p.Title).ToArray());
}

public sealed partial class ProjectMaps
{
    sealed record Saved(BoardInfo Info,BoardRef[] Sources,string[] Anchors,MapState State);
    readonly Store db;
    readonly string folder,site;
    readonly ChatCatalog catalog;
    readonly Dictionary<string,PageState> pages;
    readonly Func<PageState,Entry[]> entries;
    readonly bool files;
    readonly Dictionary<string,BoardPart[]> answers=[];

    static string Hash(string value)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    internal static string Prefix(string folder)=>"project-maps/"+Hash(GitConfig.RootKey(folder))+"/";
    static string Token()=>Guid.NewGuid().ToString("N");
    internal static IEnumerable<string> IssueIds(Store db,string folder)
    {
        var prefix=Prefix(folder);
        foreach(var id in db.Layouts(prefix))
            if(db.Get(prefix+id) is {} data&&JsonSerializer.Deserialize<Saved>(data) is {} doc)
                foreach(var source in doc.Sources.Where(s=>s.Kind=="jira"))yield return source.Id;
    }

    // Bindings and anchors are addressed by identifier, so the stored state answers without rebuilding the sources.
    internal static (BoardInfo Info,MapState State)? Peek(Store db,string folder,string id,bool files)
    {
        try
        {
            if(!AnswerMap.BoardId(id)||db.Get(Prefix(folder)+id) is not {} json||JsonSerializer.Deserialize<Saved>(json) is not {} doc||
                doc.Info.Files&&!files||doc.State?.Styles==null||!Accessible(db,folder,doc.Info,files))return null;
            var info=doc.Info;
            var owner=info.Parent==""?info:JsonSerializer.Deserialize<Saved>(db.Get(Prefix(folder)+info.Parent)!)!.Info;
            if(owner.Book?.Tabs.FirstOrDefault(t=>t.Id==id) is {} tab)info=info with{Title=tab.Title,Files=owner.Files};
            return (info,doc.State);
        }
        catch(JsonException){return null;}
    }

    public static BoardInfo[] List(Store db,string folder,bool files)=>AllSheets(db,folder,files).Where(b=>b.Parent=="").ToArray();
    internal static BoardInfo[] AllSheets(Store db,string folder,bool files)=>db.MapHeaders(Prefix(folder))
        .Select(s=>JsonSerializer.Deserialize<BoardInfo>(s)!).Where(b=>files||!b.Files)
        .OrderByDescending(b=>b.Pinned).ThenByDescending(b=>b.Updated).ToArray();

    internal ProjectMaps(Store db,string folder,string site,ChatCatalog catalog,IEnumerable<PageState> project,
        Func<PageState,Entry[]> entries,bool files)
    {
        this.db=db;this.folder=folder;this.site=site;this.catalog=catalog;this.entries=entries;this.files=files;
        var root=GitConfig.RootKey(folder);
        pages=project.Where(p=>p.Kind is Kind.Chat or Kind.Note or Kind.Issue&&
            !string.IsNullOrEmpty(p.Folder)&&GitConfig.RootKey(p.Folder)==root&&
            (p.Kind!=Kind.Issue||site!=""&&site==p.Site)&&!catalog.Trash.Contains((p.MainChat??p).Id))
            .DistinctBy(p=>p.Id).ToDictionary(p=>p.Id);
    }

    BoardOption[] Options()
    {
        var groups=catalog.In(folder).ToArray();
        return pages.Values.OrderByDescending(p=>p.Updated).Select(p=>{
            string kind=p.Kind switch{Kind.Chat=>"chat",Kind.Issue=>"jira",_=>"note"};
            string[] ids=p.Kind==Kind.Chat?[catalog.GroupOf(p.MainChat??p)]:
                groups.Where(g=>g.Documents.Contains(p.Id)||p.Kind==Kind.Issue&&p.Ticket!=""&&p.Ticket==g.Ticket).Select(g=>g.Id).ToArray();
            var caption=p.Kind==Kind.Issue?p.Ticket+" · "+p.Title:p.Title;
            var names=groups.Where(g=>ids.Contains(g.Id)).Select(g=>g.Title);
            return new BoardOption(new(kind,p.Id),caption,string.Join(" · ",names.Prepend(p.Kind==Kind.Chat?p.Agent:
                p.Kind==Kind.Note?"Заметка":"Jira")),ids);
        }).ToArray();
    }

    BoardPart[] Answers(PageState page)
    {
        if(answers.TryGetValue(page.Id,out var cached))return cached;
        var history=entries(page);
        var messages=Materials.Messages(history.Where((e,i)=>e.Role==page.Agent&&!e.Commentary&&
            !(i==history.Length-1&&page.PendingSurvey!=null&&page.ActiveSurvey==null)).ToArray(),folder);
        return answers[page.Id]=messages.Where(m=>!string.IsNullOrWhiteSpace(m.Text)).Select(m=>{
            var source=new MapSource(m.Text,m.At);
            string title=m.Text.TrimStart(' ','#','\r','\n').Split('\n',2)[0].Trim().Short(68);
            return new BoardPart(new("answer",page.Id,source.Key),page.Agent+" · "+title,m.Text,m.At,Pictures:m.Files?.Where(f=>f.Offset>=0).ToArray());
        }).DistinctBy(x=>x.Ref).ToArray();
    }

    BoardPart? Resolve(BoardRef source)
    {
        if(source.Kind=="file")
        {
            if(!files)throw new IOException("Для этой карты требуется доступ к файлам проекта.");
            var file=ProjectFiles.ReadCore(folder,new("read-file",Text:source.Id),default);
            if(file.Error!=""||file.Data!=null||file.Live.Contains('\0'))return null;
            var body=file.Live;
            if(!source.Id.EndsWith(".md",StringComparison.OrdinalIgnoreCase)&&!source.Id.EndsWith(".markdown",StringComparison.OrdinalIgnoreCase))
                body="~~~~"+Path.GetExtension(source.Id).TrimStart('.')+"\n"+body+"\n~~~~";
            return new(source,"Файл · "+Path.GetFileName(source.Id),body,DateTime.UnixEpoch);
        }
        if(!pages.TryGetValue(source.Id,out var page))return null;
        return source.Kind switch
        {
            "answer" when page.Kind==Kind.Chat=>Answers(page).FirstOrDefault(p=>p.Ref==source),
            "note" when page.Kind==Kind.Note=>new(source,"Заметка · "+page.Title,
                string.IsNullOrWhiteSpace(page.Body)?"Пустая заметка":page.Body,page.Updated),
            "jira" when page.Kind==Kind.Issue=>new(source,page.Ticket+" · "+page.Title,
                string.Join("\n\n",new[]{page.Status,page.Body}.Where(x=>!string.IsNullOrWhiteSpace(x))).Trim() is {Length:>0} text?text:page.Title,page.Updated),
            _=>null
        };
    }

    // Keep nodes addressed by their source, parent and text. A new paragraph must never
    // silently transfer an old link to a different paragraph that occupies its row.
    static string[] Anchors(AnswerMap map,BoardPart[] parts,bool legacy=false)
    {
        var anchors=new string[map.Nodes.Count];anchors[0]="root";
        var seen=new Dictionary<string,int>();
        foreach(var n in map.Nodes.Skip(1))
        {
            int parent=legacy?n.LegacyParent??n.Parent:n.Parent;
            if(parent==0){anchors[n.Id]=Hash(JsonSerializer.Serialize(parts[n.SourceIndex].Ref));continue;}
            string fingerprint=Hash(anchors[parent]+"\n"+n.Text);
            int i=seen.GetValueOrDefault(fingerprint);seen[fingerprint]=i+1;
            anchors[n.Id]=fingerprint+"."+i;
        }
        return anchors;
    }

    static MapState Restore(Saved prior,AnswerMap map,string[] anchors,BoardPart[] parts)
    {
        if(prior.Anchors.Length==0)return map.Initial();
        if(prior.Anchors.SequenceEqual(anchors))return prior.State.Copy();
        var ids=anchors.Select((k,i)=>(k,i)).ToDictionary(x=>x.k,x=>x.i);
        // Up to 0.19 a list under a paragraph belonged directly to the section.
        if(map.Nodes.Any(n=>n.LegacyParent.HasValue))
        {
            var previous=Anchors(map,parts,true);
            if(prior.Anchors.SequenceEqual(previous))return prior.State.Copy();
            for(int i=1;i<previous.Length;i++)ids.TryAdd(previous[i],i);
        }
        var state=new MapState{HideLinks=prior.State.HideLinks,Revision=prior.State.Revision,Arrangement=prior.State.Arrangement,Design=prior.State.Design};
        state.Import(prior.State,prior.Anchors.Length,anchors.Length,i=>ids.TryGetValue(prior.Anchors[i],out int target)?target:null);
        return state;
    }

    public static bool Modifies(string action)=>action is "board-book-import" or "board-sheet" or "board-create" or "board-append" or "board-edit" or "board-pin"
        or "board-rename" or "board-save" or "board-delete" or "board-remove" or "board-import" or "board-restore" or "board-branch";
    public static bool Handles(string action)=>action is "board-book-import" or "board-sheet" or "board-source" or "board-list" or "board-options" or "board-answers" or "board-create"
        or "board-open" or "board-append" or "board-edit" or "board-save" or "board-pin" or "board-rename" or "board-delete"
        or "board-analyze" or "board-poll" or "board-stop" or "board-remove" or "board-import" or "board-versions" or "board-restore" or "board-new-answers" or "board-branch";

    internal Reply Handle(Request request,bool observer,MapJobs jobs,Preferences prefs,bool mobile=false,IAgent? agent=null)
    {
        try{return Dispatch(request,observer,jobs,prefs,mobile,agent);}
        catch(Exception ex) when(ex is IOException or ArgumentException or JsonException or UnauthorizedAccessException)
        {return new(Error:ex.Message.Short());}
    }
    Reply Dispatch(Request r,bool observer,MapJobs jobs,Preferences prefs,bool mobile,IAgent? agent)
    {
        string action=r.Action=="board-book-import"?"board-import":r.Action;
        if(!Handles(action)||observer&&!Protocol.ReadAction(action))return new(Error:"Доступно только чтение.");
        if(action=="board-list")return new(Boards:List(db,folder,files));
        if(action=="board-options")return new(Options:Options());
        if(action=="board-source")
        {
            if(r.Sources is not [var choice]||choice==null||choice.Kind is not ("note" or "chat" or "jira" or "answer"))
                throw new IOException("Укажите один источник текущего проекта.");
            if(choice.Kind=="chat"&&pages.TryGetValue(choice.Id,out var dialog)&&dialog.Kind==Kind.Chat)
            {
                var history=entries(dialog).Where(e=>e.Role=="Вы"||e.Role==dialog.Agent).TakeLast(100);
                return new(dialog.Title,Live:MapMaterial.Clean(string.Join("\n",history.Select(e=>e.Role+": "+e.Text))).Short(240000));
            }
            var part=Resolve(choice)??throw new IOException("Материал недоступен.");
            return new(part.Title,Live:MapMaterial.Clean(part.Text).Short(240000));
        }
        if(action=="board-answers")
        {
            if(!pages.TryGetValue(r.Id,out var chat)||chat.Kind!=Kind.Chat)return new(Error:"Диалог недоступен.");
            return new(Options:Answers(chat).Reverse().Select(a=>new BoardOption(a.Ref,a.Title,a.At.ToLocalTime().ToString("dd.MM.yyyy HH:mm"),[])).ToArray());
        }
        var name=r.Title?.Trim()??"";
        if(action is "board-create" or "board-import" or "board-branch" or "board-rename"&&(name.Length is 0 or >100||name.Any(char.IsControl)))
            return new(Error:"Введите название карты до 100 символов.");
        bool create=action is "board-create" or "board-import" or "board-branch";
        string id=create?"board-"+Token():r.BoardId;
        if(id is not {Length:38}||!id.StartsWith("board-",StringComparison.Ordinal)||!Guid.TryParseExact(id[6..],"N",out _))
            return new(Error:"Некорректный идентификатор карты.");
        string key=Prefix(folder)+id;
        Saved saved;
        if(create)
        {
            if(r.ChatGroup!=""&&catalog.Find(folder,r.ChatGroup)==null)return new(Error:"Группа уже недоступна.");
            saved=new(new(id,name,r.ChatGroup,false,0,"",DateTime.UtcNow,false),[],[],new());
        }
        else
        {
            if(db.Get(key) is not {} json||JsonSerializer.Deserialize<Saved>(json) is not {} found||found.Info.Files&&!files)
                return new(Error:"Карта недоступна. Проверьте проект и права на чтение файлов.");
            saved=found;
        }
        Saved? owner=null;
        if(saved.Info.Parent!="")
        {
            owner=Read(saved.Info.Parent);
            if(!CanOpen(owner.Info,id,files)||action is "board-delete" or "board-pin" or "board-rename" or "board-sheet")
                throw new IOException("Лист недоступен. Обновите документ.");
        }
        if(action=="board-sheet")return ChangeBook(r,saved,jobs,prefs,mobile,agent);
        if(!create&&saved.Info.Book?.Tabs.Any(t=>t.Id==id&&t.Deleted)==true&&
            action is not ("board-open" or "board-delete" or "board-rename" or "board-pin"))
            throw new IOException("Лист в корзине.");
        if(action=="board-import"&&r.Sheets!=null)return ImportBook(r,saved,jobs,prefs,mobile,agent);
        if(action=="board-import")
        {
            var snapshot=r.Map?.Snapshot??throw new IOException("Укажите файл карты.");
            var document=new MapDocument(name,snapshot);document.Validate();
            snapshot=snapshot.Copy();snapshot.Revision=0;
            saved=saved with{Anchors=["root"],State=snapshot};
        }
        if(action=="board-branch")
        {
            // A branch split off into its own map stays inside the project, so it keeps its bindings.
            var piece=r.Map?.Fragment??throw new IOException("Выберите ветвь для новой карты.");
            var blank=AnswerMap.Project(name,[],[]);
            var grown=blank.Apply(new MapState(),new("paste",0,Fragment:piece));
            grown.Revision=0;
            saved=saved with{Anchors=["root"],State=grown};
        }
        if(action=="board-versions")return r.Accept?new(id,Operations:db.Operations(key,files)):new(id,Versions:db.Versions(key,files));
        if(action=="board-new-answers")
        {
            var fresh=new List<BoardOption>();
            foreach(var group in saved.Sources.Where(s=>s.Kind=="answer").GroupBy(s=>s.Id))
            {
                if(!pages.TryGetValue(group.Key,out var chat)||chat.Kind!=Kind.Chat)continue;
                var all=Answers(chat);
                int last=Array.FindLastIndex(all,p=>group.Contains(p.Ref));
                if(last<0)continue;
                fresh.AddRange(all.Skip(last+1).Select(p=>new BoardOption(p.Ref,p.Title,
                    chat.Title.Short(48)+" · "+p.At.ToLocalTime().ToString("dd.MM HH:mm"),[])));
            }
            return new(id,Options:fresh.ToArray());
        }
        bool jobAction=action is "board-analyze" or "board-poll" or "board-stop";
        if(!create&&action!="board-open"&&!jobAction&&saved.Info.Version!=r.Version)
            return new(Error:"Карта уже изменилась. Обновите её и повторите действие.");
        if(action=="board-delete")
        {
            if(!r.Accept)return new(Error:"Подтвердите удаление карты.");
            db.RemoveMap(key,(saved.Info.Book?.Tabs??[]).Where(t=>t.Id!=id).Select(t=>Prefix(folder)+t.Id).Append(UndoKey(key)));return new(id);
        }
        var previous=saved;
        if(action=="board-restore")
        {
            if(!r.Accept)throw new IOException("Подтвердите восстановление.");
            saved=JsonSerializer.Deserialize<Saved>(db.VersionBody(key,r.MapVersion,files))
                ??throw new IOException("Не удалось прочитать версию карты.");
            saved=saved with{Info=saved.Info with{Id=id,Pinned=previous.Info.Pinned,Parent=previous.Info.Parent,Book=previous.Info.Book}};
        }
        var info=saved.Info;
        if(action=="board-pin")info=info with {Pinned=r.Accept};
        if(action=="board-rename")info=info with {Title=name};
        var selected=saved.Sources.ToList();
        bool adding=action is "board-create" or "board-append";
        if(adding&&!(create&&r.Sources is {Length:0}))
        {
            if(r.Sources is not {Length:>0 and <=100})return new(Error:"Выберите от 1 до 100 материалов за раз.");
            foreach(var s in r.Sources)
            {
                if(s==null||s.Id is not {Length:>0 and <=2048}||s.Kind is not ("answer" or "jira" or "note" or "file")||
                   (s.Kind=="answer"?s.Key is not {Length:64}:s.Key!=""))return new(Error:"Недопустимый источник.");
                if(!selected.Contains(s))selected.Add(s);
            }
            if(selected.Count==saved.Sources.Length)return new(Error:"Эти материалы уже добавлены.");
        }
        if(action=="board-remove")
        {
            if(!r.Accept||r.Sources is not [var remove]||!selected.Remove(remove))return new(Error:"Подтвердите исключение источника.");
        }
        var parts=new List<BoardPart>();
        long total=0;
        foreach(var source in selected)
        {
            var part=Resolve(source);
            if(part==null&&!saved.Sources.Contains(source))throw new IOException("Материал недоступен. Выберите ответ, заметку, задачу Jira или текстовый файл проекта.");
            part??=new(source,"Источник недоступен","Источник удалён или доступ к нему закрыт.",DateTime.UnixEpoch,false);
            total+=part.Text.Length;
            if(total>1_000_000)throw new IOException("Материалы превышают один миллион символов.");
            parts.Add(part);
        }
        string stamp=Hash(string.Join('|',parts.Select(p=>Hash(p.Title+"\n"+p.Text))));
        if((action is "board-edit" or "board-analyze" or "board-save"||action=="board-rename"&&r.Text!="")&&r.Text!=stamp)return new(Error:"Источники изменились. Обновите карту.");
        var providers=parts.Where(p=>p.Available&&p.Ref.Kind=="answer").Select(p=>pages[p.Ref.Id])
            .Where(c=>r.Rights==null||c.Access==AgentAccess.ReadOnly||r.Rights.Edit&&c.Access==AgentAccess.Ask)
            .DistinctBy(c=>c.Id).ToList();
        if(!observer&&r.Rights is not {Edit:false}&&providers.Count==0&&!parts.Any(p=>p.Ref.Kind=="answer"))
        {
            foreach(var agentName in Protocol.Agents)
                foreach(bool direct in mobile?new[]{true}:[false,true])
                    providers.Add(new PageState{Agent=agentName,Model="",Access=AgentAccess.ReadOnly,Direct=direct,Folder=folder,
                        Id="map-agent-"+agentName+(direct?"-api":"-cli")});
        }
        var provider=jobAction?providers.FirstOrDefault(c=>c.Id==r.Id):providers.FirstOrDefault();
        var engine=provider==null||observer?null:MapEngine.For(provider);
        bool ownFiles=parts.Any(p=>p.Ref.Kind=="file");
        info=info with{Count=parts.Count,Files=ownFiles||info.Book?.Tabs.Any(t=>t.Id!=id&&t.Files)==true};
        var view=new BoardView(info,parts.ToArray(),stamp,engine,provider?.Id??"",
            observer?null:providers.Select(c=>new BoardAgent(c.Id,MapEngine.For(c))).ToArray(),owner?.Info);
        var map=view.Build();
        var anchors=Anchors(map,view.Parts);
        var state=Restore(saved,map,anchors,view.Parts);
        if(adding)
        {
            int imported=create?ImportAnswerMap(r.MapKeys,view,map,state):0;
            CopyLinks(Math.Max(saved.Sources.Length,imported),view,map,state);
        }
        map.FreeZones(state);
        if(action=="board-restore")state.Revision=checked(previous.State.Revision+1);
        map.Validate(state);
        if(jobAction)
        {
            if(provider==null||provider.Id!=r.Id)return new(Error:"Для анализа нужен доступ к агенту карты.");
            return jobs.Handle(db,provider,[],r with {Action=action.Replace("board-","map-"),Text=id+":"+r.Text,BoardId=owner?.Info.Id??id},
                prefs,observer,mobile,agent,map,state);
        }
        MapAudit? audit=null;
        if(action=="board-edit")
        {
            if(r.Map==null)throw new IOException("Укажите действие на карте.");
            var before=state.Styles.GetValueOrDefault(0)?.Title??"";
            var basis=state;state=map.Apply(state,r.Map);
            audit=MapAudit.Capture(map,r.Map,basis,state);
            // The central topic of a project map is its name. Renaming the topic, or undoing that, renames the map.
            var topic=(state.Styles.GetValueOrDefault(0)?.Title??"").Trim();
            if(owner==null&&info.Book==null&&topic!=before.Trim()&&topic.Length is >0 and <=100&&!topic.Any(char.IsControl))info=info with{Title=topic};
        }
        if(action=="board-rename"&&info.Book==null&&state.Styles.GetValueOrDefault(0) is {Title.Length:>0} root&&root.Title!=name)
        {
            // A topic renamed earlier would otherwise keep the old name over the new one.
            state.Styles[0]=root with{Title=name};
            state.Revision=checked(state.Revision+1);
        }
        if(action!="board-open")
        {
            info=info with{Version=Token(),Updated=DateTime.UtcNow};
            var prior=create||action=="board-pin"?null:new MapVersionInfo(previous.Info.Version,previous.Info.Updated,
                previous.Info.Title,previous.State.Revision,action=="board-edit"?r.Map!.Action:action,previous.Info.Files);
            Dictionary<string,string>? related=null;
            if(owner!=null||info.Book!=null)
            {
                var home=owner?.Info??info;
                var tabs=home.Book!.Tabs.Select(t=>t.Id==id?t with{Files=ownFiles,Version=info.Version}:t).ToArray();
                home=home with{Book=home.Book with{Tabs=tabs,Update=Token()},Files=tabs.Any(t=>t.Files),Updated=info.Updated};
                if(owner!=null)
                {
                    owner=owner with{Info=home};
                    related=new(){{Prefix(folder)+home.Id,JsonSerializer.Serialize(owner)}};
                }
                else info=home;
            }
            db.SaveMap(key,JsonSerializer.Serialize(new Saved(info,selected.ToArray(),anchors,state)),prior,
                prior==null?null:()=>JsonSerializer.Serialize(previous),audit,related);
            view=view with{Info=info,Document=owner?.Info};
        }
        return new(id,Map:state,Board:action=="board-edit"?view with{Parts=[]}:view);
    }

    int ImportAnswerMap(string[]? keys,BoardView board,AnswerMap map,MapState state)
    {
        if(keys is not {Length:>0 and <=AnswerMap.SourceLimit}||keys.Length>board.Parts.Length)return 0;
        var chat=board.Parts[0].Ref.Id;
        var parts=board.Parts.Take(keys.Length).ToArray();
        if(parts.Where((p,i)=>p.Ref.Kind!="answer"||p.Ref.Id!=chat||keys[i]!=p.Ref.Key).Any())return 0;
        var original=AnswerMap.Create(parts.Select(p=>new MapSource(p.Text,p.At)).ToArray(),pages[chat].Agent);
        var source=AnswerMaps.Load(db,chat,original);
        // A single reply gains a synthetic root. Multi-reply maps already have that root.
        int offset=keys.Length==1?1:0;
        state.HideLinks=source.HideLinks;
        foreach(var n in original.Nodes)state.Folded.Remove(n.Id+offset);
        state.Arrangement=source.Arrangement;state.Design=source.Design;
        state.Import(source,original.Nodes.Count,map.Nodes.Count,n=>n+offset);
        return keys.Length;
    }

    void CopyLinks(int oldCount,BoardView view,AnswerMap map,MapState state)
    {
        for(int i=oldCount;i<view.Parts.Length;i++)
        {
            var item=view.Parts[i];
            if(item.Ref.Kind!="answer")continue;
            var single=new AnswerMap(item.Text,item.At,pages[item.Ref.Id].Agent);
            int start=map.Nodes[0].Children[i];
            state.Import(AnswerMaps.Load(db,item.Ref.Id,single),single.Nodes.Count,map.Nodes.Count,n=>n+start);
        }
    }
}
