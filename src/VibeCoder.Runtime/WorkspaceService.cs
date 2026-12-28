using System.Security.Cryptography;
using System.Text;
using static VibeCoder.GitClient;

namespace VibeCoder.Runtime;

public sealed class WorkspaceService : IWorkspace,IProjectEndpoint
{
    readonly object gate=new();
    readonly Store store;
    readonly ChatCatalog catalog;
    readonly FileStream lease;
    readonly Preferences prefs;
    readonly string folder;
    readonly bool allowChanges,mobile;
    public bool ShareGit {get;set;}
    readonly Dictionary<string,PageState> documents;
    readonly Dictionary<string,Job> jobs=[];
    readonly AgentEvents events=new();
    readonly MapJobs mapJobs=new();
    readonly CancellationTokenSource shutdown=new();
    readonly Func<string,IAgent?>? overrideAgent;
    string version=NewId();
    bool disposed;
    sealed record Pending(Prompt Prompt,TaskCompletionSource<Request> Answer);
    sealed class Job
    {
        public required CancellationTokenSource Stop;
        public Pending? Waiting;
        public Task Task=Task.CompletedTask;
        public string Live="",Activity="",BackgroundWork="";
        public Entry[] Entries=[];
    }

    static string NewId()=>Guid.NewGuid().ToString("N");
    void Changed()=>version=NewId();
    static Entry[] Entries(PageState doc)=>doc.History.TakeLast(200).ToArray();
    static string Stamp(PageState page)=>page.Updated.Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture);
    public static string Storage(string directory,string root)
    {
        string key=GitConfig.RootKey(root);
        return Path.Combine(directory,"workspaces",Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..24]);
    }

    public WorkspaceService(string directory,Preferences settings,bool allowChanges=false,bool mobile=false)
        :this(directory,settings,allowChanges,mobile,null){}
    internal WorkspaceService(string directory,Preferences settings,bool allowChanges,bool mobile,Func<string,IAgent?>? agent)
    {
        folder=Path.TrimEndingDirectorySeparator(Path.GetFullPath(settings.Folder));
        if(!Directory.Exists(folder))throw new DirectoryNotFoundException("Папка проекта недоступна.");
        prefs=settings.ForFolder(folder);
        this.mobile=mobile;this.allowChanges=allowChanges&&!mobile;
        overrideAgent=agent;
        var path=Storage(directory,folder);
        Directory.CreateDirectory(path);
        if(!OperatingSystem.IsWindows())File.SetUnixFileMode(path,UnixFileMode.UserRead|UnixFileMode.UserWrite|UnixFileMode.UserExecute);
        try{lease=new FileStream(Path.Combine(path,"host.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);}
        catch(IOException){throw new IOException("Этот проект уже открыт службой. Подключитесь к ней вместо запуска второй копии.");}
        try
        {
            store=new Store(path);
            catalog=ChatCatalog.Load(store);
            documents=store.Load().Where(p=>GitConfig.RootKey(p.Folder)==GitConfig.RootKey(folder)&&p.Kind is Kind.Note or Kind.Chat or Kind.Issue)
                .ToDictionary(p=>p.Id);
        }
        catch{lease.Dispose();throw;}
    }

    public (string Selection,string[] Collapsed) ChatView()
    {
        lock(gate)
        {
            var ids=catalog.In(folder).Where(g=>g.Collapsed).Select(g=>g.Id).ToList();
            if(catalog.Collapsed(folder,null))ids.Add(ChatEdit.Loose);
            return (catalog.Current(folder),ids.ToArray());
        }
    }
    public void SaveChatView(string selection,ISet<string> collapsed)
    {
        lock(gate)
        {
            if(disposed)return;
            catalog.Select(folder,selection);
            foreach(var item in catalog.In(folder))item.Collapsed=collapsed.Contains(item.Id);
            catalog.Collapse(folder,null,collapsed.Contains(ChatEdit.Loose));
            catalog.Save(store);
        }
    }

    public void SetJira(Preferences settings)
    {
        lock(gate)
        {
            prefs.Jira=settings.Jira;prefs.JiraAuth=settings.JiraAuth;
            prefs.User=settings.User;prefs.Jql=settings.Jql;
            Changed();
        }
    }

    public Task<Reply> Call(Request command,CancellationToken cancel=default)=>Dispatch(command,false,true,cancel,true);
    public static async Task<Reply> Models(Request request,Preferences settings,CancellationToken cancel)
    {
        if(!Protocol.Agents.Contains(request.Agent))return new(Error:"Неизвестный агент.");
        if(request.Direct)return new(Models:Api.Suggestions(request.Agent).Select(id=>new ModelInfo(id,id,[],"")).ToArray());
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(TimeSpan.FromSeconds(25));
        try
        {
            var result=await (request.Agent switch
            {
                "Codex"=>Codex.Models(settings,limit.Token),
                "Claude"=>Claude.Models(settings,limit.Token),
                _=>Kimi.Models(new PageState{Agent="Kimi",Folder=settings.Folder},settings,limit.Token,_=>{})
            });
            return new(Models:result.ToArray());
        }
        catch(OperationCanceledException) when(!cancel.IsCancellationRequested){return new(Error:"Агент не ответил за 25 секунд.");}
    }

    public Task<Reply> Execute(Request request,bool observer,CancellationToken cancel)=>Dispatch(request,observer,request.Rights?.Git??ShareGit,cancel);

    async Task<Reply> Dispatch(Request request,bool observer,bool writeGit,CancellationToken cancel,bool local=false)
    {
        try
        {
            cancel.ThrowIfCancellationRequested();
            if(observer&&!Protocol.ReadAction(request.Action))return new(Error:"Подключение доступно только для просмотра.");
            if(request.Analysis is {} mode&&(!Enum.IsDefined(mode)||mode!=AnalysisMode.Off&&request.Rights is {Files:false}))
                return new(Error:"Проверьте режим и разрешение на чтение файлов.");
            if(request.Rights is {Edit:false}&&request.Action is "analysis-edit" or "analysis" or "answer" or "send" or "stop" or "input")
            {
                lock(gate)
                    if(documents.TryGetValue(request.Id,out var doc)&&doc.Access!=AgentAccess.ReadOnly)
                        return new(Error:"На устройстве нет права управления этим агентом.");
            }
            if(request.Action=="analysis-edit")
            {
                lock(gate)
                {
                    if(request.Rights is {Files:false}||!documents.TryGetValue(request.Id,out var doc)||doc.Kind!=Kind.Chat||
                        catalog.Trash.Contains(doc.Id)||request.Map==null||!int.TryParse(request.Version,out int through))
                        return new(Error:"Карта анализа недоступна.");
                    var result=doc.EditAnalysis(through,request.Map);
                    store.Save(doc);Changed();
                    return new(doc.Id,Map:result,Research:doc.AnalysisSnapshot());
                }
            }
            if(request.Action=="analysis"&&request.Analysis is {} value)
            {
                PageState chat;
                lock(gate)
                {
                    if(!documents.TryGetValue(request.Id,out chat!)||chat.Kind!=Kind.Chat||catalog.Trash.Contains(chat.Id)||chat.ReadOnlyHistory)
                        return new(Error:"Диалог недоступен.");
                }
                chat.SetAnalysis(value);
                lock(gate)
                {
                    if(!jobs.ContainsKey(chat.Id)&&documents.ContainsKey(chat.Id))store.Save(chat);
                    Changed();return new(chat.Id,Research:chat.AnalysisSnapshot(request.Rights?.Files!=false));
                }
            }
            if(request.Action is "map-files" or "folder" or "read-file" or "read-reference")return await ProjectFiles.Read(folder,request,!mobile&&(local||request.Rights?.Files==true),cancel);
            if(ProjectLinks.Handles(request.Action))
            {
                if(mobile)return new(Error:"Привязки к проекту доступны при подключении к компьютеру.");
                return await new ProjectLinks(folder,store,prefs,gate).Execute(request,observer,local||request.Rights?.Files==true,cancel);
            }
            if(request.Action=="models"&&(!mobile||request.Direct))return await Models(request,prefs,cancel);
            if(!mobile&&Repository.Handles(request.Action))
            {
                lock(gate)
                    if(request.Action=="change"&&jobs.Count!=0)return new(Error:"Дождитесь завершения активных агентов.");
                return await Repository.Execute(folder,request,writeGit&&!observer,cancel);
            }
            if(request.Action=="jira")
            {
                if(prefs.Jira=="")return new(Error:"Jira не настроена для этого проекта.");
                if(request.Id!="")
                {
                    lock(gate)
                        return documents.GetValueOrDefault(request.Id) is {Kind:Kind.Issue} cached&&cached.Site==prefs.Jira
                            ?new(Issues:[Issue.From(cached)]):new(Error:"Задача больше недоступна.");
                }
                var issues=await Jira.Search(prefs,cancel);
                lock(gate)
                {
                    if(disposed||issues.Any(i=>i.Site!=prefs.Jira))return new(Error:"Подключение Jira изменилось.");
                    return CacheIssues(issues);
                }
            }
            lock(gate)
            {
                if(disposed)return new(Error:"Служба остановлена.");
                if(MapJobs.BuildAction(request.Action))return mapJobs.Build(request,prefs,observer,mobile,overrideAgent?.Invoke(request.Agent),store);
                if(ProjectMaps.Handles(request.Action))
                {
                    bool files=!mobile&&(local||request.Rights?.Files==true);
                    var library=new ProjectMaps(store,folder,prefs.Jira,catalog,documents.Values,
                        p=>jobs.TryGetValue(p.Id,out var job)?job.Entries:Entries(p),files);
                    var result=library.Handle(request,observer,mapJobs,prefs,mobile,
                        request.Action=="board-analyze"&&documents.TryGetValue(request.Id,out var source)?overrideAgent?.Invoke(source.Agent):null);
                    if(result.Error==""&&ProjectMaps.Modifies(request.Action))
                    {
                        if(request.Action is "board-create" or "board-append"&&result.Board is {} board)
                        {
                            var issues=board.Parts.Where(p=>p.Available&&p.Ref.Kind=="jira").Select(p=>documents[p.Ref.Id]).ToArray();
                            if(issues.Length!=0)store.SaveBatch(issues);
                        }
                        Changed();
                    }
                    return result;
                }
                if(catalog.Trash.Contains(request.Id)&&request.Action!="catalog")return new(Error:"Диалог удалён.");
                return request.Action switch
                {
                    "list"=>List(request.Version,observer,request.Rights,local),
                    "catalog"=>Manage(request),
                    "find-messages"=>new(Hits:documents.Values.Where(p=>p.Kind==Kind.Chat&&catalog.Section(p)==ChatSection.Dialogs)
                        .Select(p=>Protocol.Match(p.Id,jobs.TryGetValue(p.Id,out var running)?running.Entries:p.History,request.Text))
                        .OfType<ConversationHit>().Take(150).ToArray()),
                    "watch"=>events.After(request.Version),
                    "chat" or "material" or "map" or "map-edit" or "map-append" or "map-versions" or "map-analyze" or "map-poll" or "map-stop"=>History(request,observer),
                    "input"=>Input(request),
                    "send"=>Send(request),
                    "stop"=>Stop(request.Id),
                    "answer"=>Answer(request),
                    "note"=>SaveNote(request),
                    _=>new(Error:"Неизвестная команда.")
                };
            }
        }
        catch(OperationCanceledException){throw;}
        catch(Exception ex) when(ex is IOException or ArgumentException or InvalidOperationException or HttpRequestException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {return new(Error:ex.Message.Short(350));}
    }

    internal Reply CacheIssues(IEnumerable<PageState> issues)
    {
        var known=documents.Values.Where(p=>p.Kind==Kind.Issue&&p.Site==prefs.Jira)
            .ToDictionary(p=>p.Ticket,StringComparer.OrdinalIgnoreCase);
        var linked=catalog.In(folder).SelectMany(g=>g.Documents).Concat(ProjectMaps.IssueIds(store,folder)).ToHashSet();
        var result=new List<Issue>();
        var changed=new List<PageState>();
        foreach(var page in issues.DistinctBy(p=>p.Ticket,StringComparer.OrdinalIgnoreCase))
        {
            if(page.Kind!=Kind.Issue||!ChatCatalog.CanLink(page,folder,prefs.Jira))continue;
            if(known.TryGetValue(page.Ticket,out var prior))page.Id=prior.Id;
            documents[page.Id]=page;
            if(linked.Contains(page.Id))changed.Add(page);
            result.Add(Issue.From(page));
        }
        if(changed.Count!=0){store.SaveBatch(changed);Changed();}
        return new(Issues:result.ToArray());
    }

    Reply Manage(Request request)
    {
        if(request.Catalog is not {} command)return new(Error:"Укажите действие.");
        if(command.Action=="purge")
        {
            if(!request.Accept)return new(Error:"Подтвердите удаление.");
            var deleted=catalog.Purge(store,folder,documents.Values,command.Ids,p=>jobs.ContainsKey(p.Id));
            foreach(var item in deleted)documents.Remove(item.Id);
            Changed();return new();
        }
        var doc=documents.GetValueOrDefault(request.Id);
        if(doc!=null&&jobs.ContainsKey(doc.Id)&&command.Action is not ("move" or "pin"))return new(Error:"Агент ещё работает.");
        var id=catalog.Apply(folder,doc,command,(page,section)=>{
            if(page.Busy||page.Waiting||page.SideChats.Any(c=>c.Busy||c.Waiting))return false;
            catalog.SetSection(page,section);return true;
        },prefs.Jira);
        if(doc!=null&&(command.Action is "rename" or "favorite" or "ticket"||command.Action=="attach"&&doc.Kind==Kind.Issue))store.Save(doc);
        catalog.Save(store);Changed();return new(id);
    }

    Reply List(string since,bool observer,DeviceRights? rights,bool local)
    {
        var stamp=rights==null?version:version+"-"+rights.Mode+"-"+rights.Git+"-"+rights.Files;
        if(since==stamp)return new();
        var chats=documents.Values.Where(p=>p.Kind==Kind.Chat&&!catalog.Trash.Contains(p.Id)).OrderByDescending(p=>p.Updated).Select(p=>{
            var job=jobs.GetValueOrDefault(p.Id);
            return new Conversation(p.Id,p.Agent,p.Model,p.Title,job==null?p.Status:job.Waiting!=null?"Нужен ответ":"Работает",
                job?.Activity??"",job!=null,p.Direct,p.Access==AgentAccess.Ask,p.Updated,observer||rights is {Edit:false}&&p.Access!=AgentAccess.ReadOnly?null:job?.Waiting?.Prompt??Prompt.From(p),catalog.Describe(p),job?.BackgroundWork??"",p.AnalysisMode);
        }).ToArray();
        var notes=documents.Values.Where(p=>p.Kind==Kind.Note).OrderByDescending(p=>p.Updated)
            .Select(p=>new Note(p.Id,p.Title,p.Body,Stamp(p))).ToArray();
        var tools=Protocol.Agents.Select(name=>new Tool(name,!mobile&&(overrideAgent!=null||AgentProcess.Resolve(name,prefs)!=""),
            Platform.ReadSecret(Api.Key(name))!="")).ToArray();
        return new(State:new(mobile?"На устройстве":new DirectoryInfo(folder).Name,stamp,tools,chats,notes,allowChanges&&rights?.Edit!=false,prefs.Jira!="",mobile,observer,rights?.Git==true,!mobile&&(local||rights?.Files==true),
            catalog.DescribeProject(folder,documents.Values,observer,prefs.Jira),ProjectMaps.List(store,folder,!mobile&&(local||rights?.Files==true))));
    }

    Reply Input(Request request)
    {
        if(!documents.TryGetValue(request.Id,out var doc)||doc.Kind!=Kind.Chat||doc.ReadOnlyHistory)return new(Error:"Диалог недоступен.");
        if(request.Input?.Action=="resume")
        {
            if(doc.FollowUps==null||doc.PendingSurvey!=null)return new(Error:"Очередь сейчас недоступна.");
            return Send(request,resume:true);
        }
        var result=InputList.Edit(doc,request);
        if(result.Error==""){store.Save(doc);Changed();}
        return result;
    }

    Reply History(Request request,bool observer)
    {
        var id=request.Id;
        if(!documents.TryGetValue(id,out var doc)||doc.Kind!=Kind.Chat)return new(Error:"Диалог не найден.");
        var history=jobs.TryGetValue(id,out var job)?job.Entries:Entries(doc);
        if(request.Action is "map-analyze" or "map-poll" or "map-stop")
            return mapJobs.Handle(store,doc,history,request,prefs,observer,mobile,overrideAgent?.Invoke(doc.Agent));
        if(request.Action is "map" or "map-edit" or "map-append" or "map-versions")
        {
            var result=AnswerMaps.Handle(store,doc,history,request,observer);
            if(request.Action is "map-edit" or "map-append"&&result.Map!=null)Changed();
            return result;
        }
        if(request.Action=="material")return Materials.Read(history,folder,request.Text);
        var timeline=Materials.Chat(history,folder,doc.Agent,job?.Live??"");
        return new(id,Messages:timeline.Entries,Live:timeline.Live,Usage:doc.Usage,Research:doc.AnalysisSnapshot(request.Rights?.Files!=false),
                Inputs:observer||request.Rights is {Edit:false}&&doc.Access!=AgentAccess.ReadOnly?null:InputList.From(doc));
    }

    Reply SaveNote(Request request)
    {
        if(string.IsNullOrWhiteSpace(request.Title)||request.Title.Length>256||request.Text.Length>500_000)
            return new(Error:"Нужно название до 256 символов и текст до 500 000 символов.");
        var doc=new PageState{Kind=Kind.Note,Folder=folder};
        if(request.Id!="")
        {
            if(!documents.TryGetValue(request.Id,out var prior)||prior.Kind!=Kind.Note||Stamp(prior)!=request.Version)
                return new(Error:"Заметка уже изменена. Скопируйте текст и откройте актуальную версию.");
            doc.Id=prior.Id;
        }
        doc.Title=request.Title.Trim();doc.Body=request.Text;
        doc.Updated=DateTime.UtcNow;
        store.Save(doc);documents[doc.Id]=doc;Changed();return new(doc.Id);
    }

    Reply Send(Request request,bool survey=false,bool resume=false)
    {
        if(!resume&&(string.IsNullOrWhiteSpace(request.Text)||request.Text.Length>100_000))return new(Error:"Введите сообщение до 100 000 символов.");
        if(request.Model==null||request.Model.Length>160||request.Effort==null||request.Effort.Length>36||
            request.Model.StartsWith('-')||request.Model.Any(char.IsControl)||request.Effort.StartsWith('-')||request.Effort.Any(char.IsControl))
            return new(Error:"Проверьте модель и уровень рассуждения.");
        PageState doc;
        if(request.Id=="")
        {
            if(!Protocol.Agents.Contains(request.Agent))return new(Error:"Такого агента нет.");
            if(!catalog.CanCreateIn(folder,request.ChatGroup)||!ChatEdit.ValidTicket(request.Ticket))
                return new(Error:"Проверьте выбранную группу и ключ Jira.");
            if(request.Edit&&(!allowChanges||request.Direct))return new(Error:"Редактирование отключено на компьютере.");
            doc=new PageState{Kind=Kind.Chat,Folder=folder,Agent=request.Agent,Title=request.Text.Trim().ReplaceLineEndings(" ").Short(64),
                Model=request.Model.Trim(),Effort=request.Effort.Trim(),Direct=request.Direct,Access=request.Edit?AgentAccess.Ask:AgentAccess.ReadOnly};
        }
        else
        {
            if(!documents.TryGetValue(request.Id,out var existing)||existing.Kind!=Kind.Chat)return new(Error:"Диалог не найден.");
            doc=existing;
            if(jobs.ContainsKey(doc.Id))return new(Error:"Агент уже работает.");
        }
        if(!doc.Direct&&mobile)return new(Error:"Для локальных агентов подключите компьютер.");
        if(doc.Access!=AgentAccess.ReadOnly&&(doc.Access!=AgentAccess.Ask||!allowChanges))return new(Error:"Для этого диалога нужно разрешить правки при запуске службы.");
        if(doc.Access==AgentAccess.Ask&&jobs.Keys.Any(id=>documents[id].Access==AgentAccess.Ask))
            return new(Error:"В этом проекте уже работает агент с правом изменений.");
        var handler=overrideAgent?.Invoke(doc.Agent);
        if(doc.Direct&&doc.Model=="")doc.Model=Api.Suggestions(doc.Agent)[0];
        if(handler==null&&doc.Direct&&Platform.ReadSecret(Api.Key(doc.Agent))=="")return new(Error:"Нет API-ключа для этого агента.");
        if(handler==null&&!doc.Direct&&AgentProcess.Resolve(doc.Agent,prefs)=="")return new(Error:"На компьютере не найден CLI "+doc.Agent+".");
        if(Materials.Import(request.Images) is not {} pictures)return new(Error:"До четырёх изображений PNG, JPEG, GIF, WebP общим размером до 8 МБ.");
        if(request.Id=="")
        {
            catalog.AssignNew(doc,request.ChatGroup,request.Ticket);
            if(request.ChatGroup!="")catalog.Save(store);
        }
        if(request.Analysis is {} mode)doc.SetAnalysis(mode);
        if(!survey&&!resume){doc.SetImages(pictures);doc.Draft=request.Text;}
        doc.Updated=DateTime.UtcNow;
        var job=new Job{Stop=CancellationTokenSource.CreateLinkedTokenSource(shutdown.Token),Entries=Entries(doc)};
        documents[doc.Id]=doc;jobs.Add(doc.Id,job);Changed();
        // Detaching a client must never cancel the job or its pending approval.
        job.Task=Task.Run(()=>Run(doc,job,handler,survey?request.Text:null,resume));
        return new(doc.Id);
    }

    async Task Run(PageState doc,Job job,IAgent? agent,string? surveyReply,bool resume)
    {
        void Persist()
        {
            lock(gate)
            {
                job.Entries=Entries(doc);
                doc.Updated=DateTime.UtcNow;
                store.Save(doc);Changed();
            }
        }
        async Task<Request> Wait(string details,Question[] questions)
        {
            var pending=new Pending(new(NewId(),details,questions),new(TaskCreationOptions.RunContinuationsAsynchronously));
            lock(gate){job.Waiting=pending;Changed();events.Publish(doc,true);}
            try{return await pending.Answer.Task.WaitAsync(job.Stop.Token).ConfigureAwait(false);}
            finally{lock(gate){job.Waiting=null;Changed();}}
        }
        var hooks=new AgentHooks(
            text=>doc.Access==AgentAccess.Ask&&Wait(text,[]).GetAwaiter().GetResult().Accept,
            async questions=>{
                var answer=await Wait("",questions.Select(Question.From).ToArray());
                return answer.Accept?answer.Answers:null;
            },Persist,question=>events.Publish(doc,question),_=>{},()=>{},AnalysisTools.Run);
        void OnChange(object? sender,System.ComponentModel.PropertyChangedEventArgs args)
        {
            if(args.PropertyName is not ("Live" or "Activity" or "BackgroundWork" or "PendingSurveys" or "FollowUps"))return;
            lock(gate)
            {
                if(args.PropertyName=="Activity")job.Entries=Entries(doc);
                job.Live=doc.Live;job.Activity=doc.Activity;job.BackgroundWork=doc.BackgroundWork;Changed();
            }
        }
        doc.PropertyChanged+=OnChange;
        try{await AgentExecution.Run(doc,prefs,hooks,job.Stop.Token,agent,surveyReply,resume);}
        catch(Exception ex){doc.Status="Ошибка";doc.Add("Система",ex.Message.Short());}
        finally
        {
            doc.PropertyChanged-=OnChange;
            lock(gate)
            {
                if(job.Stop.IsCancellationRequested)
                {
                    if(doc.Live!="")doc.Add(doc.Agent,doc.Live);
                    doc.Live="";doc.Status="Остановлен";doc.Busy=false;doc.Stop=null;
                    doc.Add("Система","Выполнение остановлено.");
                }
                jobs.Remove(doc.Id);job.Stop.Dispose();Changed();
                doc.Updated=DateTime.UtcNow;
                store.Save(doc);
            }
        }
    }

    Reply Stop(string id)
    {
        if(!jobs.TryGetValue(id,out var job))return new(Error:"Выполнение уже завершено.");
        job.Stop.Cancel();return new(id);
    }
    Reply Answer(Request request)
    {
        if(documents.TryGetValue(request.Id,out var doc)&&doc.PendingSurvey is {} survey&&survey.Id==request.QuestionId&&
            jobs.GetValueOrDefault(request.Id)?.Waiting==null)
        {
            if(request.Accept&&!survey.Valid(request.Answers))return new(Error:"Заполните все ответы.");
            if(jobs.ContainsKey(request.Id))return survey.Respond(request.Accept?request.Answers:null)?
                new(doc.Id):new(Error:"Ответ уже отправлен.");
            if(!request.Accept){AsyncQuestions.Remove(doc,survey);store.Save(doc);Changed();return new(doc.Id);}
            return Send(new("send",Id:doc.Id,Text:survey.Format(request.Answers!)),true);
        }
        if(!jobs.TryGetValue(request.Id,out var job)||job.Waiting is not {} pending||pending.Prompt.Id!=request.QuestionId||
            !pending.Answer.TrySetResult(request))return new(Error:"Запрос уже закрыт или заменён.");
        return new(request.Id);
    }

    public async ValueTask DisposeAsync()
    {
        Task[] tasks;
        lock(gate)
        {
            if(disposed)return;
            disposed=true;tasks=jobs.Values.Select(job=>job.Task).ToArray();
        }
        mapJobs.Dispose();
        shutdown.Cancel();
        try{await Task.WhenAll(tasks);}
        finally{store.Dispose();lease.Dispose();shutdown.Dispose();}
    }
}
