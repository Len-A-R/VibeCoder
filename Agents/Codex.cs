using System.Text.Json.Nodes;

namespace VibeCoder;

public sealed class Codex : IAgent
{
    static async Task Start(AgentProcess rpc)
    {
        await rpc.Call("initialize",new { clientInfo=new { name="vibecoder", title="VibeCoder",version="0.1.0" } });
        await rpc.Send(new {method="initialized"});
    }
    public static async Task<List<ModelInfo>> Models(Preferences prefs,CancellationToken ct)
    {
        using var rpc=new AgentProcess("Codex",prefs,prefs.Folder,ct,"app-server","--listen","stdio://");
        await Start(rpc);
        var r=await rpc.Call("model/list",new{limit=100,includeHidden=false});
        return r.Items("data").Select(m=>new ModelInfo(m.Str("model"),m.Str("displayName"),
            m.Items("supportedReasoningEfforts").Select(x=>x.Str("reasoningEffort")).ToArray(),
            m.Str("defaultReasoningEffort"))).ToList();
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
            if(item.Str("type")=="userMessage")d.Add("Вы",string.Join("\n",item.Items("content").Select(x=>x.Str("text"))));
            if(item.Str("type")=="agentMessage")d.Add(d.Agent,item.Str("text"));
            if(item.Str("type")=="imageGeneration")Results.Block(d,item);
            if(item.Str("type")=="mcpToolCall")foreach(var block in item?["result"].Items("content")??[])Results.Block(d,block);
        }
    }

    public async Task Run(Turn t)
    {
        var d=t.Doc;
        using var rpc=new AgentProcess("Codex",t.Settings,d.Folder,t.Cancel,"app-server","--listen","stdio://");
        await Start(rpc);
        bool done=false;
        var streamed=new HashSet<string>();
        var apps=new List<JsonNode>();
        string? problem=null;
        rpc.Request=(method,p)=>{
            if(method is "item/commandExecution/requestApproval" or "item/fileChange/requestApproval")
            {
                var details=string.Join("\n",new[]{p.Str("command"),p.Str("cwd"),p.Str("grantRoot"),p.Str("reason"),d.Activity}.Where(x=>x!=""));
                var allow=t.Approve((method.Contains("command")?"Выполнить команду?":"Разрешить изменение файлов?")+"\n"+details);
                return new {decision=allow?"accept":"decline"};
            }
            if(method=="item/permissions/requestApproval")return new {permissions=new {},scope="turn"};
            return null;
        };
        rpc.Event=(method,p)=>{
            var item=p?["item"];
            switch(method)
            {
                case "item/agentMessage/delta":
                    streamed.Add(p.Str("itemId")); t.Append(p.Str("delta"));break;
                case "item/started":
                    if(item.Str("type")=="commandExecution")t.Tool(item.Str("command"));
                    if(item.Str("type")=="fileChange")t.Tool(string.Join(", ",item.Items("changes").Select(x=>x.Str("path"))));
                    if(item.Str("type")=="agentMessage" && d.Live.Length>0)t.Append("\n\n");
                    break;
                case "item/completed":
                    if(item.Str("type")=="imageGeneration")Results.Block(d,item);
                    if(item.Str("type")=="mcpToolCall"&&item?["result"]!=null)
                    {
                        foreach(var block in item["result"].Items("content"))Results.Block(d,block);
                        if(item["mcpAppUi"]!=null||item.Str("mcpAppResourceUri")!="")apps.Add(item);
                    }
                    if(item.Str("type")=="agentMessage"&&!streamed.Contains(item.Str("id")))t.Append(item.Str("text"));
                    if(item.Str("type")=="fileChange")
                    {
                        d.Add("Файлы",string.Join("\n",item.Items("changes").Select(x=>x.Str("path")+"\n"+x.Str("diff"))));
                        foreach(var change in item.Items("changes"))Results.Record(d,Results.Local(change.Str("path"),d.Folder));
                    }
                    if(item.Str("type")=="commandExecution")d.Add("Команда",item.Str("command")+"\nКод завершения "+item.Str("exitCode"));
                    break;
                case "thread/tokenUsage/updated":
                    var u=p?["tokenUsage"];d.Usage=u?["last"].Str("totalTokens")+" / "+u.Str("modelContextWindow")+" токенов";break;
                case "turn/completed":
                    done=true;
                    if(p?["turn"].Str("status")!="completed")problem=p?["turn"]?["error"].Str("message") is {Length:>0} msg?msg:"Выполнение прервано.";
                    break;
            }
        };
        var sandbox=d.Edit?"workspace-write":"read-only";
        var args=new Dictionary<string,object>{{"cwd",d.Folder},{"sandbox",sandbox},{"approvalPolicy","on-request"}};
        if(d.Model.Length>0)args["model"]=d.Model;
        if(d.Session!="")args["threadId"]=d.Session;
        var session=await rpc.Call(d.Session==""?"thread/start":"thread/resume",args);
        var threadId=session["thread"].Str("id");
        if(threadId.Length==0)throw new InvalidOperationException("Codex не вернул идентификатор диалога.");
        t.SaveSession(threadId);
        var request=new Dictionary<string,object>{{"threadId",threadId},{"input",t.Content()}};
        if(d.Model.Length>0)request["model"]=d.Model;
        if(d.Effort.Length>0)request["effort"]=d.Effort;
        await rpc.Call("turn/start",request);
        while(!done)await rpc.Dispatch(await rpc.Read());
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
