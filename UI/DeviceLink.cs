using VibeCoder.Runtime;

namespace VibeCoder;

public partial class MainWindow
{
    internal sealed class DeviceLink : IDisposable,IProjectEndpoint
    {
        readonly ProjectSession session;
        readonly ProjectDirectory directory;
        readonly Dictionary<string,AgentEvents> events=new(FolderComparer);
        internal void Forget(string folder)
        {
            events.Remove(folder);directory.Forget(folder);
        }
        AgentEvents For(string folder)
        {
            if(!events.TryGetValue(folder,out var value))events[folder]=value=new();
            return value;
        }
        readonly bool control,edit;
        readonly DesktopRelay relay;
        readonly MapJobs mapJobs=new();
        readonly string epoch=Guid.NewGuid().ToString("N");
        internal string Address {get;}
        internal int Mode=>edit?2:control?1:0;
        internal bool ShareGit=>relay.InitialGit;
        internal DeviceAccess? Devices=>relay.Devices;
        internal readonly Dictionary<string,(Prompt Request,Action<Request> Complete)> Prompts=[];
        internal void Notify(PageState page,bool question)
        {
            if(session.OwnerOf(page.Folder)!=null)For(page.Folder).Publish(page,question);
        }
        internal string Code=>relay.Code;
        internal string RelayStatus=>relay.RelayStatus;
        internal void ReloadRelay()=>relay.ReloadRelay();
        internal bool CanAnswer(PageState page)=>session.OwnerOf(page.Folder)!=null&&
            page.Access is AgentAccess.ReadOnly or AgentAccess.Ask;
        internal bool Running=>relay.Running;
        internal DeviceLink(MainWindow owner,string address,bool control,bool edit,int port=58439,bool git=false,bool files=false,DevicePairing? pairing=null,bool resume=false,bool confirm=false)
        {
            session=owner.session;Address=address;
            directory=new ProjectDirectory(()=>session.Main.Pref.OpenProjects.Where(p=>session.OwnerOf(p)!=null).ToArray(),
                ()=>session.Main.Pref.Folder,Dispatch);
            this.control=control;this.edit=edit&&control;
            relay=new DesktopRelay(this,address,control,port,pairing,WindowsComponents.DeviceHostDirectory()){RequireConfirmation=!owner.testing||confirm,Resume=resume,InitialMode=Mode,InitialGit=git,InitialFiles=files};
            relay.Closed+=()=>{
                mapJobs.Dispose();Prompts.Clear();
                if(session.Devices==this)session.Devices=null;
                foreach(var window in session.Windows)window.QueueNav();
            };
        }

        internal async Task Start()
        {
            await relay.Start();
            if(relay.Devices is {} access)
                access.Requested+=request=>{
                    if(session.Windows.Count==0||session.Main.testing)return;
                    var main=session.Main;
                    if(!session.Windows.Any(w=>w.OwnedWindows.Cast<Window>().Any(d=>d.Title=="Диспетчер устройств")))
                        main.TrayIcon?.Notify("Запрос подключения",request.Name+" · Откройте диспетчер устройств для подтверждения.",main.DeviceDialog);
                };
        }

        public Task<Reply> Execute(Request request,bool observer,CancellationToken cancel)=>
            directory.Execute(request,observer,cancel);

        async Task<Reply> Dispatch(string folder,Request request,bool observer,CancellationToken cancel)
        {
            if(!Running||session.OwnerOf(folder) is not {} window)return new(Error:"Доступ отключён.");
            var rights=request.Rights??new DeviceRights(0,false);
            var edit=rights.Edit;
            bool Permitted(PageState page)=>CanAnswer(page)&&(edit||page.Access==AgentAccess.ReadOnly);
            var pages=window.Pages.Where(p=>SameFolder(p.Folder,folder));
            if(observer&&!Protocol.ReadAction(request.Action))return new(Error:"Доступно только чтение.");
            if(request.Analysis is {} mode&&(!Enum.IsDefined(mode)||!rights.Files&&mode!=AnalysisMode.Off))
                return new(Error:"Проверьте режим и разрешение на чтение файлов.");
            if(MapJobs.BuildAction(request.Action))return mapJobs.Build(request,window.Pref.ForFolder(folder),observer,store:window.Db);
            if(request.Action is "work-watch" or "work-control")return AnswerMapPane.WorkRequest(folder,request,observer);
            if(request.Action=="presentation")return MapPitch.Remote(folder,request,observer);
            if(ProjectMaps.Handles(request.Action))return window.BoardCommand(folder,request,observer,mapJobs);
            if(ProjectLinks.Handles(request.Action))return await window.Links(folder).Execute(request,observer,rights.Files,cancel);
            if(request.Action=="watch")return For(folder).After(request.Version);
            var chats=window.Conversations.Where(p=>SameFolder(p.Folder,folder)).ToArray();
            var doc=chats.FirstOrDefault(c=>c.Id==request.Id);
            switch(request.Action)
            {
                case "catalog":
                    if(request.Catalog is not {} actionInfo)return new(Error:"Укажите действие.");
                    try
                    {
                        if(actionInfo.Action=="purge")
                        {
                            if(!request.Accept)return new(Error:"Подтвердите удаление.");
                            window.PurgeChats(folder,actionInfo.Ids);
                            return new();
                        }
                        var target=pages.FirstOrDefault(x=>x.Id==request.Id);
                        var id=window.Catalog.Apply(folder,target,actionInfo,window.SetChatSection,window.Pref.Jira);
                        window.SaveCatalog();window.Flush();
                        return new(id);
                    }
                    catch(IOException ex){return new(Error:ex.Message);}
                case "find-messages":return new(Hits:Protocol.Find(chats.Where(x=>window.Catalog.Section(x.MainChat??x)==ChatSection.Dialogs),request.Text).ToArray());
                case "map-files" or "folder" or "read-file" or "read-reference":return await ProjectFiles.Read(folder,request,rights.Files,cancel);
                case "models":return await WorkspaceService.Models(request,window.Pref.ForFolder(folder),cancel);
                case "list":
                    string version=epoch+"-"+window.session.DeviceRevision+"-"+rights.Mode+"-"+rights.Git+"-"+rights.Files;
                    if(request.Version==version)return new();
                    var tools=Agents.Select(name=>new Tool(name,AgentProcess.Resolve(name,window.Pref)!="",
                        Credentials.Read(Api.Key(name))!="")).ToArray();
                    var conversations=chats.OrderByDescending(c=>c.Updated).Select(c=>new Conversation(c.Id,c.Agent,c.Model,c.Title,
                        c.Status,c.Activity,c.Busy,c.Direct,c.Access==AgentAccess.Ask,c.Updated,
                        observer||!Permitted(c)?null:Prompts.GetValueOrDefault(c.Id).Request??Prompt.From(c),window.Catalog.Describe(c),c.BackgroundWork,c.AnalysisMode)).ToArray();
                    var notes=pages.Where(p=>p.Kind==Kind.Note).OrderByDescending(p=>p.Updated)
                        .Select(p=>new Runtime.Note(p.Id,p.Title,p.Body,p.Updated.Ticks.ToString())).ToArray();
                    return new(State:new Snapshot(Path.GetFileName(folder),version,tools,conversations,notes,
                        edit,window.Pref.Jira!="",false,observer,rights.Git,rights.Files,window.Catalog.DescribeProject(folder,pages,observer,window.Pref.Jira),ProjectMaps.List(window.Db,folder,rights.Files)));
                case "map-analyze" or "map-poll" or "map-stop" when doc!=null:
                    return mapJobs.Handle(window.Db,doc,doc.History.TakeLast(200).ToArray(),request,window.Pref,observer);
                case "map" or "map-edit" or "map-append" or "map-versions" when doc!=null:
                    var mapResult=AnswerMaps.Handle(window.Db,doc,doc.History.TakeLast(200).ToArray(),request,observer);
                    if(request.Action=="map-append"&&mapResult.Map!=null)window.MapUpdated();
                    if(request.Action=="map-edit"&&mapResult.Map is {} updated)
                    {
                        window.MapUpdated();
                        if(window.open.GetValueOrDefault((doc.MainChat??doc).Id)?.Content is ChatPane active)
                            active.Workspace?.UpdateMap(doc.Id,request.Text,updated);
                    }
                    return mapResult;
                case "analysis-edit" when doc!=null&&Permitted(doc)&&rights.Files&&request.Map!=null&&int.TryParse(request.Version,out var through):
                    var edited=doc.EditAnalysis(through,request.Map);
                    window.Changed(doc);window.Flush();
                    return new(doc.Id,Map:edited,Research:doc.AnalysisSnapshot());
                case "analysis" when doc!=null&&Permitted(doc)&&!doc.ReadOnlyHistory&&request.Analysis is {} next:
                    doc.SetAnalysis(next);window.Changed(doc);window.Flush();
                    return new(doc.Id,Research:doc.AnalysisSnapshot(rights.Files));
                case "chat" when doc!=null:
                    var timeline=Materials.Chat(doc.History.TakeLast(200).ToArray(),folder,doc.Agent,doc.Live);
                    return new(doc.Id,Messages:timeline.Entries,Live:timeline.Live,Usage:doc.Usage,Research:doc.AnalysisSnapshot(rights.Files),
                        Inputs:observer||!Permitted(doc)?null:InputList.From(doc));
                case "input" when doc!=null&&Permitted(doc):
                    if(request.Input?.Action=="resume")
                    {
                        if(doc.Busy||doc.PendingSurvey!=null||doc.ReadOnlyHistory||doc.FollowUps==null||
                            doc.Access!=AgentAccess.ReadOnly&&chats.Any(c=>c.Busy&&c.Access!=AgentAccess.ReadOnly))
                            return new(Error:"Очередь сейчас недоступна.");
                        _=window.Send(doc,resumeQueue:true);
                        return new(doc.Id);
                    }
                    var input=InputList.Edit(doc,request);
                    if(input.Error=="")window.Flush();
                    return input;
                case "material" when doc!=null:
                    var entries=doc.History.TakeLast(200).ToArray();
                    return await Task.Run(()=>Materials.Read(entries,folder,request.Text),cancel);
                case var action when Repository.Handles(action):
                    var root=SameFolder(window.Pref.Folder,folder)?window.CurrentRepository?.Root??window.GitScope:
                        window.Db.Get("git-selected/"+folder.ToUpperInvariant());
                    if(string.IsNullOrEmpty(root))root=folder;
                    if(!SameFolder(root,folder)&&!Results.InDirectory(root,folder))return new(Error:"Корень Git вне выбранного проекта.");
                    bool write=rights.Git&&!observer;
                    if(action!="change"||!write)return await Repository.Execute(root,request,write,cancel);
                    if(!window.CanChangeGit||chats.Any(c=>c.Busy))return new(Error:"Дождитесь завершения активных операций.");
                    window.GitRunning=true;window.UpdateNav();
                    try{return await Repository.Execute(root,request,true,cancel);}
                    finally
                    {
                        window.GitRunning=false;
                        if(!window.stopping&&SameFolder(window.Pref.Folder,folder)){window.RefreshGitList();window.LocalChanges?.Reload();}
                    }
                case "jira":
                    // Share only the Jira cache for this project. Network sync remains a local user action.
                    return new(Issues:pages.Where(p=>p.Kind==Kind.Issue&&p.Site==window.Pref.Jira&&
                        (request.Id==""||p.Id==request.Id)).Select(Runtime.Issue.From).ToArray());
                case "note":
                    if(string.IsNullOrWhiteSpace(request.Title)||request.Title.Length>256||request.Text.Length>500_000)
                        return new(Error:"Проверьте название и размер заметки.");
                    var note=pages.FirstOrDefault(x=>x.Kind==Kind.Note&&x.Id==request.Id);
                    if(request.Id!=""&&(note==null||request.Version!=note.Updated.Ticks.ToString()))
                        return new(Error:"Заметка уже изменилась. Откройте свежую версию.");
                    note??=window.Add(new PageState{Kind=Kind.Note,Folder=folder});
                    note.Title=request.Title;note.Body=request.Text;window.Flush();
                    return new(note.Id);
                case "stop" when doc!=null&&doc.Busy&&Permitted(doc):
                    doc.Stop?.Cancel();return new(doc.Id);
                case "answer" when doc!=null&&Permitted(doc):
                    if(doc.ActiveSurvey is {IsSecret:false} survey&&survey.Id==request.QuestionId)
                    {
                        if(request.Accept&&!survey.Valid(request.Answers))return new(Error:"Заполните все ответы.");
                        return survey.Respond(request.Accept?request.Answers:null)?new(doc.Id):new(Error:"Опрос уже завершён.");
                    }
                    if(!Prompts.ContainsKey(doc.Id)&&doc.ActiveSurvey==null&&doc.PendingSurvey is {IsSecret:false} pending&&
                        pending.Id==request.QuestionId)
                    {
                        if(!request.Accept){AsyncQuestions.Remove(doc,pending);window.Flush();return new(doc.Id);}
                        if(!pending.Valid(request.Answers))return new(Error:"Заполните все ответы.");
                        if(doc.Busy)return pending.Respond(request.Answers)?new(doc.Id):new(Error:"Ответ уже отправлен.");
                        if(doc.ReadOnlyHistory||doc.Access!=AgentAccess.ReadOnly&&chats.Any(c=>c.Busy&&c.Access!=AgentAccess.ReadOnly))
                            return new(Error:"Сейчас нельзя продолжить диалог.");
                        _=window.Send(doc,surveyReply:pending.Format(request.Answers!));
                        return new(doc.Id);
                    }
                    if(!Prompts.TryGetValue(doc.Id,out var decision)||decision.Request.Id!=request.QuestionId)
                        return new(Error:"Запрос уже закрыт или заменён.");
                    if(request.Accept&&decision.Request.Questions.Any(q=>request.Answers==null||
                        !request.Answers.TryGetValue(q.Key,out var values)||!values.Any(v=>!string.IsNullOrWhiteSpace(v))))
                        return new(Error:"Заполните все ответы.");
                    Prompts.Remove(doc.Id);decision.Complete(request);return new(doc.Id);
                case "send":
                    if(string.IsNullOrWhiteSpace(request.Text)||request.Text.Length>100_000)return new(Error:"Проверьте длину сообщения.");
                    if(Materials.Import(request.Images) is not {} pictures)return new(Error:"Допускается до четырёх изображений общим размером до 8 МБ.");
                    if(doc==null)
                    {
                        if(request.Id!=""||!Agents.Contains(request.Agent)||request.Model==null||request.Effort==null||
                           request.Model.Length>160||request.Effort.Length>36||request.Model.StartsWith('-')||request.Effort.StartsWith('-')||
                           request.Model.Any(char.IsControl)||request.Effort.Any(char.IsControl))return new(Error:"Проверьте параметры агента.");
                        if(!window.Catalog.CanCreateIn(folder,request.ChatGroup)||!ChatEdit.ValidTicket(request.Ticket))
                            return new(Error:"Проверьте выбранную группу и ключ Jira.");
                        if(request.Edit&&(!edit||request.Direct))return new(Error:"Правки отключены.");
                        if(request.Direct&&Credentials.Read(Api.Key(request.Agent))=="")return new(Error:"На компьютере нет ключа API.");
                        doc=window.Add(new PageState{Kind=Kind.Chat,Folder=folder,Title="Новый диалог",Agent=request.Agent,Direct=request.Direct,
                            Model=request.Direct&&request.Model==""?Api.Suggestions(request.Agent)[0]:request.Model,Effort=request.Effort,
                            Access=request.Edit?AgentAccess.Ask:AgentAccess.ReadOnly});
                        window.Catalog.AssignNew(doc,request.ChatGroup,request.Ticket);
                        if(request.ChatGroup!="")window.SaveCatalog();
                    }
                    if(doc.ReadOnlyHistory||doc.Busy||!Permitted(doc)||doc.Draft!=""||doc.Attachment!=null)
                        return new(Error:"Диалог занят, имеет черновик или требует другого уровня доступа. Проверьте его на компьютере.");
                    if(doc.Direct&&Credentials.Read(Api.Key(doc.Agent))=="")return new(Error:"На компьютере нет ключа API.");
                    if(doc.Access!=AgentAccess.ReadOnly&&chats.Any(c=>c.Busy&&c.Access!=AgentAccess.ReadOnly))
                        return new(Error:"С проектом уже работает агент с правом изменений.");
                    if(request.Analysis is {} level)doc.SetAnalysis(level);
                    doc.SetImages(pictures);
                    doc.Draft=request.Text;
                    _=window.Send(doc);
                    return new(doc.Id);
                default:return new(Error:"Действие недоступно.");
            }
        }

        public void Dispose()=>relay.Dispose();
    }

    internal DeviceLink? link {get=>session.Devices;set=>session.Devices=value;}
}
