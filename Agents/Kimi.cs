using System.Text.Json.Nodes;

namespace VibeCoder;

public sealed class Kimi : IAgent
{
    static JsonNode? Option(JsonNode options,string id)=>options.Items("configOptions").FirstOrDefault(x=>x.Str("id")==id);
    // Kimi Code 2 distinguishes routine auto-approval (yolo) from unattended execution (auto).
    internal static string PermissionMode(AgentAccess access)=>access switch
    {
        AgentAccess.ReadOnly=>"plan",AgentAccess.Ask=>"default",
        AgentAccess.AutoReview=>"yolo",AgentAccess.Full=>"auto",
        _=>throw new InvalidOperationException("Неизвестный режим доступа Kimi Code.")
    };
    static async Task Init(AgentProcess rpc)
    {
        await rpc.Call("initialize",new {protocolVersion=1,clientCapabilities=new {},clientInfo=new {name="VibeCoder",version="0.1.0"}});
    }
    // A session opened for model discovery belongs to the new tab and is reused for its first prompt.
    public static async Task<List<ModelInfo>> Models(PageState d,Preferences p,CancellationToken cancel,Action<string> save)
    {
        using var rpc=new AgentProcess("Kimi",p,d.Folder,cancel,"acp");
        await Init(rpc);
        var info=d.Session==""?await rpc.Call("session/new",new {cwd=d.Folder,mcpServers=Array.Empty<object>()}):
            await rpc.Call("session/resume",new {sessionId=d.Session,cwd=d.Folder,mcpServers=Array.Empty<object>()});
        if(d.Session=="")save(info.Str("sessionId"));
        var model=Option(info,"model");
        var thinking=Option(info,"thinking");
        var efforts=thinking.Items("options").Select(x=>x.Str("value")).Where(x=>x!="").Distinct().ToArray();
        return model.Items("options").Where(x=>x.Str("value")!="").DistinctBy(x=>x.Str("value"))
            .OrderByDescending(x=>x.Str("value")==model.Str("currentValue"))
            .Select(x=>new ModelInfo(x.Str("value"),x.Str("name") is {Length:>0} name?name:x.Str("value"),
                efforts,thinking.Str("currentValue"))).ToList();
    }
    public async Task Run(Turn t)
    {
        var d=t.Doc;
        using var rpc=new AgentProcess("Kimi",t.Settings,d.Folder,t.Cancel,"acp");
        await Init(rpc);
        rpc.Request=(method,p)=>{
            if(method!="session/request_permission")return null;
            var allow=t.Approve(p?["toolCall"].Str("title")+"\n"+p?["toolCall"].Str("rawInput"));
            var opt=p.Items("options").FirstOrDefault(x=>x.Str("kind")== (allow?"allow_once":"reject_once"));
            if(opt==null)return new {outcome=new {outcome="cancelled"}};
            return new {outcome=new {outcome="selected",optionId=opt.Str("optionId")}};
        };
        bool ready=false;
        var files=new Dictionary<string,string[]>();
        rpc.Event=(method,p)=>{
            var u=p?["update"];
            if(!ready||method!="session/update")return;
            switch(u.Str("sessionUpdate"))
            {
                case "agent_message_chunk":
                    Results.Block(d,u?["content"]);t.Append(u?["content"].Str("text")??"");break;
                case "tool_call_update":
                    if(u.Str("status") is "completed" or "failed")
                    {
                        var pictures=t.ToolFiles(u.Items("content").OfType<JsonObject>().Select(p=>p["content"]));
                        t.ToolDone(u.Str("toolCallId"),output:string.Join("\n",u.Items("content").Select(p=>p?["content"].Str("text"))),pictures:pictures,status:u.Str("status")=="failed"?"Ошибка":"Завершено");
                    }
                    else foreach(var part in u.Items("content").OfType<JsonObject>())Results.Block(d,part["content"]);
                    if(u.Str("status")=="completed"&&files.Remove(u.Str("toolCallId"),out var paths))
                        foreach(var path in paths)Results.Record(d,Results.Local(path,d.Folder));
                    break;
                case "tool_call":
                    t.Tool(u.Str("title"),u.Str("toolCallId"));
                    if(u.Str("kind")=="edit")files[u.Str("toolCallId")]=u.Items("locations").Select(x=>x.Str("path")).ToArray();
                    break;
                case "usage_update":if(long.TryParse(u.Str("used"),out var used))t.MapUsage?.Invoke(used);d.Usage=u.Str("used")+" / "+u.Str("size")+" токенов";break;
            }
        };
        var info=d.Session==""?await rpc.Call("session/new",new {cwd=d.Folder,mcpServers=t.MapServer?.KimiServers??[]}):
            await rpc.Call("session/load",new {sessionId=d.Session,cwd=d.Folder,mcpServers=t.MapServer?.KimiServers??[]});
        if(d.Session=="")t.SaveSession(info.Str("sessionId"));
        var mode=PermissionMode(d.Access);
        foreach(var (key,value) in new[]{("mode",mode),("model",d.Model),("thinking",d.Effort)})
        {
            if(value.Length==0||Option(info,key).Str("currentValue")==value)continue;
            info=await rpc.Call("session/set_config_option",new {sessionId=d.Session,configId=key,value});
        }
        if(Option(info,"mode").Str("currentValue")!=mode)
            throw new InvalidOperationException("Kimi Code не подтвердил выбранный режим. Сообщение не отправлено.");
        ready=true;
        var result=await rpc.Call("session/prompt",new {sessionId=d.Session,prompt=t.Content()});
        if(result.Str("stopReason") is "cancelled" or "refusal")throw new InvalidOperationException(result.Str("stopReason"));
    }
}
