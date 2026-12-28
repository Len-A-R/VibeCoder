using System.Text.Json;
using System.Text.Json.Nodes;

namespace VibeCoder;

public sealed class Codex : IAgent
{
    static async Task Start(AgentProcess rpc)
    {
        await rpc.Call("initialize",new { clientInfo=new { name="vibecoder", title="VibeCoder",version=typeof(Codex).Assembly.GetName().Version!.ToString(3) } });
        await rpc.Send(new {method="initialized"});
    }
    public static async Task<List<ModelInfo>> Models(Preferences prefs,CancellationToken ct)
    {
        using var rpc=new AgentProcess("Codex",prefs,prefs.Folder,ct,"app-server","--listen","stdio://");
        await Start(rpc);
        return await ReadModels(cursor=>rpc.Call("model/list",new{cursor,limit=100,includeHidden=false}));
    }

    internal static async Task<List<ModelInfo>> ReadModels(Func<string?,Task<JsonNode>> fetch)
    {
        var models=new List<ModelInfo>();
        var ids=new HashSet<string>();
        var cursors=new HashSet<string>();
        string? cursor=null;
        do
        {
            var page=await fetch(cursor);
            foreach(var m in page.Items("data"))
            {
                var id=m.Str("model");
                if(id.Length==0||m?["hidden"]?.GetValue<bool>()==true||!ids.Add(id))continue;
                var info=new ModelInfo(id,m.Str("displayName") is {Length:>0} name?name:id,
                    m.Items("supportedReasoningEfforts").Select(x=>x.Str("reasoningEffort")).ToArray(),
                    m.Str("defaultReasoningEffort"));
                if(m?["isDefault"]?.GetValue<bool>()==true)models.Insert(0,info);
                else models.Add(info);
            }
            cursor=page.Str("nextCursor");
        }while(cursor.Length>0&&cursors.Add(cursor));
        return models;
    }

    public static async Task<List<PageState>> History(Preferences prefs,CancellationToken ct)
    {
        using var rpc=new AgentProcess("Codex",prefs,prefs.Folder,ct,"app-server");
        await Start(rpc);
        var r=await rpc.Call("thread/list",new{cwd=prefs.Folder,limit=50,archived=false});
        return r.Items("data").Where(t=>t.Str("id")!="").Select(t=>new PageState
        {
            Kind=Kind.Chat, Agent="Codex", Session=t.Str("id"), Folder=prefs.Folder,Status="Из Codex",
            Title=(t.Str("name") is {Length:>0} name?name:t.Str("preview")).ReplaceLineEndings(" ").Short(90)
        }).ToList();
    }
    public static async Task ReadHistory(PageState d,Preferences prefs,CancellationToken ct)
    {
        using var rpc=new AgentProcess("Codex",prefs,d.Folder,ct,"app-server");
        await Start(rpc);
        var r=await rpc.Call("thread/read",new{threadId=d.Session,includeTurns=true});
        foreach(var turn in r["thread"].Items("turns"))
        foreach(var item in turn.Items("items"))
        {
            if(item.Str("type")=="userMessage")
            {
                var (text,images)=LocalHistory.ParseContent(JsonSerializer.SerializeToElement(item?["content"]),d.Folder);
                d.History.Add(new Entry("Вы",text==""&&images.Count>0?"[Изображение]":text,DateTime.Now)
                    {ImportedPictures=images.Count>0?images.ToArray():null});
            }
            if(item.Str("type")=="agentMessage"&&item.Str("phase")!="analysis")
                d.History.Add(new Entry(d.Agent,item.Str("text"),DateTime.Now){Commentary=item.Str("phase")=="commentary"});
            if(item.Str("type")=="imageView"&&Results.BlockFile(d,item) is {} picture)
                d.History.Add(new Entry("Команда","Просмотр изображения · "+picture.Name,DateTime.Now,true){ImportedPictures=[picture]});
            if(item.Str("type")=="imageGeneration")Results.Block(d,item);
            if(item.Str("type")=="mcpToolCall")foreach(var block in item?["result"].Items("content")??[])Results.Block(d,block);
        }
    }

    internal static Dictionary<string,object> SessionOptions(PageState d)
    {
        var (sandbox,policy,reviewer)=d.Access switch
        {
            AgentAccess.ReadOnly=>("read-only","never","user"),
            AgentAccess.Ask=>("workspace-write","on-request","user"),
            AgentAccess.AutoReview=>("workspace-write","on-request","auto_review"),
            AgentAccess.Full=>("danger-full-access","never","user"),
            _=>throw new InvalidOperationException("Неизвестный режим доступа Codex.")
        };
        var args=new Dictionary<string,object>{{"cwd",d.Folder},{"sandbox",sandbox},
            {"approvalPolicy",policy},{"approvalsReviewer",reviewer}};
        if(d.Model.Length>0)args["model"]=d.Model;
        if(d.Session!=""){args["threadId"]=d.Session;args["excludeTurns"]=true;}
        return args;
    }

    internal static void VerifyAccess(JsonNode session,Dictionary<string,object> expected)
    {
        var sandbox=session["sandbox"].Str("type") switch
        {
            "readOnly"=>"read-only","workspaceWrite"=>"workspace-write","dangerFullAccess"=>"danger-full-access",_=>""
        };
        var reviewer=session.Str("approvalsReviewer");
        if(reviewer=="guardian_subagent")reviewer="auto_review";
        if(sandbox!=(string)expected["sandbox"]||session.Str("approvalPolicy")!=(string)expected["approvalPolicy"]||
           reviewer!=(string)expected["approvalsReviewer"])
            throw new InvalidOperationException("Codex не подтвердил выбранный уровень доступа. Проверьте версию CLI и ограничения профиля. Сообщение не отправлено.");
    }

    internal static async Task<object> UserInput(Turn t,JsonNode? payload)
    {
        var responses=await AgentQuestion.Answer(t,payload,false)??[];
        return new {answers=responses.ToDictionary(x=>x.Key,x=>new {answers=x.Value})};
    }

    internal static object? Approval(Turn t,string method,JsonNode? p)
    {
        if(method is "item/commandExecution/requestApproval" or "item/fileChange/requestApproval")
        {
            var details=string.Join("\n",new[]{p.Str("command"),p.Str("cwd"),p.Str("grantRoot"),p.Str("reason"),
                p.Str("networkApprovalContext"),t.Doc.Activity}.Where(x=>x!="").Distinct());
            var allow=t.Doc.Access!=AgentAccess.ReadOnly&&t.Approve(
                (method.Contains("command")?"Выполнить команду?":"Разрешить изменение файлов?")+"\n"+details);
            return new {decision=allow?"accept":"decline"};
        }
        if(method=="item/permissions/requestApproval")
        {
            var permissions=p?["permissions"] as JsonObject;
            bool grant=t.Doc.Access!=AgentAccess.ReadOnly&&permissions is {Count:>0}&&t.Approve(
                "Разрешить дополнительный доступ до конца текущего запроса?\n"+p.Str("cwd")+"\n"+
                p.Str("reason")+"\n"+permissions.ToJsonString(new System.Text.Json.JsonSerializerOptions{WriteIndented=true}));
            return new {permissions=grant?permissions:new JsonObject(),scope="turn"};
        }
        return null;
    }

    internal static string HistoryRoot=>Environment.GetEnvironmentVariable("CODEX_HOME") is {Length:>0} root?root:
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".codex");

    internal static Dictionary<int,List<Entry>> RecoverImages(string root,string session,Entry[] history,CancellationToken cancel,DateTime? through=null,LocalHistory.ActionCursor? cursor=null)
    {
        Dictionary<int,List<Entry>> result=[];
        if(history.Length==0)return result;
        var known=history.Where(e=>e.Role is "Команда" or "Файлы"&&e.ImportedPictures!=null).ToArray();
        int slot=0;
        foreach(var action in LocalHistory.ActionImages(root,session,history[0].At,through??history[^1].At,cancel,cursor))
        {
            // A native imageView and a tool output can contain the very same frame.
            var files=action.ImportedPictures!.Where(file=>!known.Any(e=>
                Math.Abs((e.At-action.At).TotalSeconds)<5&&e.ImportedPictures!.Any(x=>x.Location==file.Location))).ToArray();
            if(files.Length==0)continue;
            while(slot<history.Length&&history[slot].At<action.At)slot++;
            if(slot==0||slot==history.Length&&through==null||slot<history.Length&&history[slot].Role=="Вы")continue;
            if(!result.TryGetValue(slot,out var group))result[slot]=group=[];
            group.Add(action with{ImportedPictures=files});
        }
        return result;
    }

    internal static void ImageViewed(Turn t,JsonNode item)
    {
        var file=Results.BlockFile(t.Doc,item);
        t.ToolDone(item.Str("id"),"Просмотр изображения · "+(file?.Name??item.Str("path")),
            file==null?"Файл недоступен.":"",pictures:file==null?null:[file]);
    }

    static string Outcome(JsonNode? item)=>item.Str("status") switch{
        "failed" or "declined"=>"Ошибка","cancelled" or "canceled" or "interrupted"=>"Отменено",
        _=>item.Str("exitCode") is "" or "0"?"Завершено":"Ошибка"};
    public async Task Run(Turn t)
    {
        var d=t.Doc;
        int firstEntry=Math.Max(0,d.History.Count-1);
        string[] launch=t.ExplainOnly?
            ["app-server","--listen","stdio://","-c","features.shell_tool=false","-c","features.unified_exec=false","-c","web_search=\"disabled\"","-c","mcp_servers={}"]:
            t.MapServer?.CodexArgs??["app-server","--listen","stdio://"];
        using var rpc=new AgentProcess("Codex",t.Settings,d.Folder,t.Cancel,launch);
        await Start(rpc);
        bool done=false;
        // Codex reports lifetime thread totals. Count only the current map task.
        long? before=d.Session==""?0:null;
        string turnId="";
        var streamed=new HashSet<string>();
        var apps=new List<JsonNode>();
        string? problem=null;
        rpc.UserInput=p=>UserInput(t,p);
        rpc.Request=(method,p)=>Approval(t,method,p);
        rpc.Event=(method,p)=>{
            var item=p?["item"];
            switch(method)
            {
                case "item/agentMessage/delta":
                    streamed.Add(p.Str("itemId")); t.Append(p.Str("delta"));break;
                case "item/started":
                    if(item.Str("type")=="imageView")t.Tool("Просмотр изображения · "+item.Str("path"),item.Str("id"));
                    if(item.Str("type")=="dynamicToolCall")t.Tool(item.Str("tool"),item.Str("id"));
                    if(item.Str("type")=="commandExecution")t.Tool(item.Str("command"),item.Str("id"));
                    if(item.Str("type")=="mcpToolCall")t.Tool(item.Str("server")+" · "+item.Str("tool"),item.Str("id"));
                    if(item.Str("type")=="webSearch")t.Tool("Поиск · "+item.Str("query"),item.Str("id"));
                    if(item.Str("type")=="fileChange")t.Tool(string.Join(", ",item.Items("changes").Select(x=>x.Str("path"))),item.Str("id"),"Файлы");
                    if(item.Str("type")=="agentMessage")
                    {
                        if(d.Live.Length>0)t.Append("\n\n");
                        t.AnswerStart=d.Live.Length;
                    }
                    break;
                case "item/completed":
                    if(item.Str("type")=="agentMessage")
                    {
                        AsyncQuestions.Received(t,item!,streamed.Contains(item.Str("id")));
                        var text=item.Str("text");
                        if(text.Length>0&&d.Live.EndsWith(text,StringComparison.Ordinal))t.AnswerStart=d.Live.Length-text.Length;
                    }
                    if(item.Str("type")=="imageView")ImageViewed(t,item!);
                    if(item.Str("type")=="dynamicToolCall")
                        t.ToolDone(item.Str("id"),item.Str("tool"),item.Str("status"),pictures:t.ToolFiles(item.Items("contentItems")),status:Outcome(item));
                    if(item.Str("type")=="mcpToolCall")
                        t.ToolDone(item.Str("id"),item.Str("server")+" · "+item.Str("tool"),item.Str("status")+" "+item?["error"].Str("message"),
                            pictures:t.ToolFiles(item?["result"].Items("content")??[]),status:Outcome(item));
                    if(item.Str("type")=="webSearch")t.ToolDone(item.Str("id"),"Поиск · "+item.Str("query"));
                    if(item.Str("type")=="imageGeneration")Results.Block(d,item);
                    if(item.Str("type")=="mcpToolCall"&&item?["result"]!=null)
                    {
                        if(item["mcpAppUi"]!=null||item.Str("mcpAppResourceUri")!="")apps.Add(item);
                    }
                    if(item.Str("type")=="fileChange")
                    {
                        t.ToolDone(item.Str("id"),string.Join("\n",item.Items("changes").Select(x=>x.Str("path")+"\n"+x.Str("diff"))),role:"Файлы");
                        foreach(var change in item.Items("changes"))Results.Record(d,Results.Local(change.Str("path"),d.Folder));
                    }
                    if(item.Str("type")=="commandExecution")t.ToolDone(item.Str("id"),item.Str("command")+"\nКод завершения "+item.Str("exitCode"),item.Str("aggregatedOutput"),status:Outcome(item));
                    break;
                case "thread/tokenUsage/updated":
                    var u=p?["tokenUsage"];
                    if(t.MapUsage!=null&&long.TryParse(u?["total"].Str("totalTokens")??"",out var tokens))
                    {
                        if(turnId==""||p.Str("turnId") is {Length:>0} reported&&reported!=turnId)before=tokens;
                        else
                        {
                            if(before==null&&long.TryParse(u?["last"].Str("totalTokens")??"",out var last))
                                before=Math.Max(0,tokens-last);
                            t.MapUsage(Math.Max(0,tokens-(before??0)));
                        }
                    }
                    d.Usage=u?["last"].Str("totalTokens")+" / "+u.Str("modelContextWindow")+" токенов";break;
                case "turn/completed":
                    done=true;
                    if(p?["turn"].Str("status")!="completed")problem=p?["turn"]?["error"].Str("message") is {Length:>0} msg?msg:"Выполнение прервано.";
                    break;
            }
        };
        var args=SessionOptions(d);
        if(t.ExplainOnly)args["ephemeral"]=true;
        var session=await rpc.Call(d.Session==""?"thread/start":"thread/resume",args);
        VerifyAccess(session,args);
        var threadId=session["thread"].Str("id");
        if(threadId.Length==0)throw new InvalidOperationException("Codex не вернул идентификатор диалога.");
        t.SaveSession(threadId);
        var request=new Dictionary<string,object>{{"threadId",threadId},{"input",t.Content()}};
        if(d.Model.Length>0)request["model"]=d.Model;
        if(d.Effort.Length>0)request["effort"]=d.Effort;
        var started=await rpc.Call("turn/start",request);
        turnId=started["turn"].Str("id");
        var cursor=new LocalHistory.ActionCursor();
        async Task ReadPictures()
        {
            if(!d.Busy||t.MapContext!=null||t.MapServer!=null&&!t.Analyzing||t.MapOutput!=null)return;
            // Custom tools can return screenshots without emitting an imageView notification.
            var history=d.History.Skip(firstEntry).ToArray();
            var until=DateTime.Now;
            var recovered=await Task.Run(()=>RecoverImages(HistoryRoot,threadId,history,t.Cancel,until,cursor),t.Cancel);
            foreach(var group in recovered.Values)
                foreach(var action in group)
                {
                    d.History.Add(t.AtAction(action));
                    d.ResearchRun?.Action(action,"Завершено");
                }
        }
        async Task Dispatch(JsonNode message)
        {
            if(message.Str("method")=="item/started"&&message["params"]?["item"].Str("type")=="agentMessage")
                await ReadPictures();
            await rpc.Dispatch(message);
        }
        await AsyncQuestions.Pump(t,threadId,turnId,()=>done,rpc.Read,rpc.Send,Dispatch);
        await ReadPictures();
        if(problem!=null)throw new InvalidOperationException(problem);
        foreach(var app in apps.ToArray())
        {
            var uri=app.Str("mcpAppResourceUri") is {Length:>0} id?id:app["mcpAppUi"].Str("resourceUri");
            if(!uri.StartsWith("ui://",StringComparison.OrdinalIgnoreCase))continue;
            try
            {
                var result=await rpc.Call("mcpServer/resource/read",new {threadId,uri,server=app.Str("server"),
                    originCallId=app.Str("id")}).WaitAsync(TimeSpan.FromSeconds(10),t.Cancel);
                var resource=result.Items("contents").FirstOrDefault(x=>x.Str("mimeType").StartsWith("text/html"));
                var text=resource.Str("text");
                if(text.Length==0&&resource.Str("blob") is {Length:>0} blob)text=System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(blob));
                if(text.Length>0)Results.Record(d,new ResultFile(app.Str("tool"),"mcp",Source:text,
                    ToolInput:app["arguments"]?.ToJsonString(),ToolOutput:app["result"]?.ToJsonString()));
            }
            catch(Exception ex) when(!t.Cancel.IsCancellationRequested)
            {
                d.Add("Система","Интерфейс "+app.Str("tool")+" недоступен. "+ex.Message.Short());
                if(ex is TimeoutException)break;
            }
        }
    }
}
