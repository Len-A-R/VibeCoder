using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using VibeCoder;
using VibeCoder.Runtime;

// Exercise the real app-server approval path, not just mcpServerStatus/list.
// Codex runs in a disposable profile against a loopback Responses fixture.
internal static class CodexMapChecks
{
    internal static async Task Run(string root,string cli,string server,Action<bool,string> check)
    {
        if(!File.Exists(cli)||!File.Exists(server))throw new FileNotFoundException("Pass Codex and VibeCoder.Server executable paths.");
        var host=WebApplication.CreateSlimBuilder();
        host.Logging.ClearProviders();
        host.WebHost.UseUrls("http://127.0.0.1:0");
        await using var model=host.Build();
        var dir=Directory.CreateDirectory(Path.Combine(root,"Source","Supply")).FullName;
        var path=Path.Combine(dir,"Order.pas");
        File.WriteAllText(path,"unit Order;\nprocedure BuildOrder;");
        await using var project=new WorkspaceService(Directory.CreateDirectory(Path.Combine(root,"test-db")).FullName,new Preferences{Folder=root});
        string[] names=["map_get_structure","map_get_capabilities","map_get_bindings","map_add_node",
            "map_project_find","map_project_list","map_project_search","map_project_read","map_bind_code"];
        int round=0;
        bool forbiddenListed=false;
        var outputs=new List<string>();
        model.MapPost("/v1/responses",async (HttpContext http)=>{
            var request=(await JsonNode.ParseAsync(http.Request.Body))!;
            var tools=request.Items("tools");
            var input=request.Items("input");
            var last=input.LastOrDefault(x=>x.Str("type")=="function_call_output");
            if(last!=null)outputs.Add(last.Str("output"));
            int index=round++;
            forbiddenListed|=tools.ToJsonString().Contains("map_delete_node",StringComparison.Ordinal);
            string response="resp_"+index;
            var target=index<names.Length?names[index]:index==names.Length+1?names[0]:index==names.Length+3?"map_analysis":"";
            var group=tools.FirstOrDefault(t=>t!.ToJsonString().Contains(target==""?"map_get_structure":target));
            var member=group.Items("tools").FirstOrDefault(t=>t.Str("name").EndsWith(target,StringComparison.Ordinal));
            JsonObject item;
            if(target!="")
            {
                var function=tools.FirstOrDefault(t=>t.Str("name").EndsWith(target,StringComparison.Ordinal));
                string name=function?.Str("name")??member?.Str("name")??"mcp__vibecoder__"+target;
                item=new(){["type"]="function_call",["id"]="fc_"+index,["call_id"]="call_"+index,["name"]=name,
                    ["arguments"]=index switch{
                        3=>JsonSerializer.Serialize(new{parentId="root",clientId="order",title="Test topic"}),
                        4=>JsonSerializer.Serialize(new{query="Supply"}),
                        5=>JsonSerializer.Serialize(new{path=dir}),
                        6=>JsonSerializer.Serialize(new{path=dir,query="BuildOrder"}),
                        7=>JsonSerializer.Serialize(new{path,first=2,last=2}),
                        8=>JsonSerializer.Serialize(new{nodeId="order",target=path,first=2,last=2}),
                        _ when target=="map_analysis"=>JsonSerializer.Serialize(new{id="entry",kind="fact",title="Test finding"}),
                        _=>"{}"}};
                if(member!=null)item["namespace"]=group.Str("name");
            }
            else item=JsonSerializer.SerializeToNode(new{type="message",id="msg_end",role="assistant",status="completed",
                content=new[]{new{type="output_text",text="OK"}}})!.AsObject();
            http.Response.ContentType="text/event-stream";
            Task Event(object data)=>http.Response.WriteAsync("data: "+JsonSerializer.Serialize(data)+"\n\n");
            await Event(new{type="response.created",response=new{id=response,status="in_progress"}});
            await Event(new{type="response.output_item.done",output_index=0,item});
            await Event(new{type="response.completed",response=new{id=response,status="completed",usage=new{input_tokens=100,output_tokens=20,total_tokens=120},output=new[]{item}}});
        });
        using var stop=new CancellationTokenSource(TimeSpan.FromSeconds(45));
        await model.StartAsync(stop.Token);
        var home=Directory.CreateDirectory(Path.Combine(root,"fixture-home")).FullName;
        File.WriteAllText(Path.Combine(home,"config.toml"),$"""
            model_provider = "local_fixture"
            model = "gpt-5.4"
            [model_providers.local_fixture]
            name = "Test"
            base_url = "{model.Urls.Single()}/v1"
            wire_api = "responses"
            request_max_retries = 0
            stream_max_retries = 0
            """);
        Environment.SetEnvironmentVariable("CODEX_HOME",home);
        Environment.SetEnvironmentVariable("OPENAI_API_KEY",null);
        Environment.SetEnvironmentVariable("CODEX_API_KEY",null);
        var prefs=new Preferences{Folder=root,Paths=new(){{"Codex",cli}}};
        var address=MapConversation.Address("test");
        var engine=new MapEngine("Codex","gpt-5.4",false);
        string previous="";
        var map=AnswerMap.Project("Fixture",[],[]);
        using var db=new Store(root);
        MapState state=new();
        var session=new MapCommandSession("test",map,()=>state,(edit,_)=>Task.FromResult(state=AnswerMaps.Save(db,"test",map,edit)),MapGrant.Editor|MapGrant.Code)
        {
            Project=new MapProjectReader(project,[]),
            Verify=async (b,c)=>CodeAnchor.Capture(b.Target,(await project.Call(new("read-file",Text:b.Target),c)).Live,b.First,b.Last,b.Id)
        };
        var spec=new MapBuildSpec(session.SessionId,"test","test","{}",session.Tools.Select(t=>t.Name).ToArray());
        var bridge=new MapNative(spec,session.Execute);
        string token=Guid.NewGuid().ToString("N");
        using var first=CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
        var relay=MapMcp.Serve(token,bridge,first.Token);
        try
        {
            using var conversation=await MapConversation.Open(address,engine,prefs,stop.Token);
            var page=conversation.Page;
            var launch=bridge.Launch(server,token);
            var args=launch.CodexArgs;
            var options=Codex.SessionOptions(page);
            check((string)options["sandbox"]=="read-only"&&(string)options["approvalPolicy"]=="never",
                "map turn keeps read-only sandbox and denies unrelated prompts");
            check(!args.Any(a=>a.Contains("map_delete_node")||a.Contains("default_tools_approval_mode"))&&
                args.Count(a=>a.EndsWith(".approval_mode=\"approve\""))==spec.Tools.Length,"only permitted map tools get an override");
            await new Codex().Run(new Turn(page,prefs,"Local test",stop.Token,_=>false,conversation.Remember){MapServer=launch,MapContext=conversation.Prior});
            previous=page.Session;
            Console.WriteLine($"Requests: {round}, tool receipts: {bridge.Count}");
            if(bridge.Count==0&&outputs.Count>0)Console.WriteLine(outputs[0].Short(420));
            check(bridge.Listed.Task.IsCompletedSuccessfully,"Codex discovered scoped MCP server");
            check(!forbiddenListed,"delete tool is not exposed to the model");
            check(bridge.Count==names.Length&&outputs.Count==names.Length&&outputs.All(s=>!s.Contains("requires approval")),"Codex invokes map and source tools through MCP");
            check(outputs[6].Contains("BuildOrder")&&outputs[7].Contains("BuildOrder"),"project search and numbered file excerpt returned to local model");
            check(state.Bindings().Single().Binding is {Target:"Source/Supply/Order.pas",First:2,Last:2},"absolute path bound to task");
            check(AnswerMaps.Load(db,"test",map).Styles[1].Title=="Test topic","Codex edit persisted in SQLite");
        }
        finally
        {
            first.Cancel();
            try{await relay;}catch(OperationCanceledException){}
        }
        // Resume from disk in a fresh app-server with a different MCP endpoint.
        var next=new MapCommandSession("test",map,()=>state,(_,_)=>throw new InvalidOperationException(),MapGrant.Editor);
        bridge=new MapNative(spec with{Session=next.SessionId,Tools=next.Tools.Select(t=>t.Name).ToArray()},next.Execute);
        token=Guid.NewGuid().ToString("N");
        relay=MapMcp.Serve(token,bridge,stop.Token);
        try
        {
            using var conversation=await MapConversation.Open(address,engine,prefs,stop.Token);
            check(previous!=""&&conversation.Page.Session==previous,"second turn restores the same stored thread");
            long tokens=0;
            await new Codex().Run(new Turn(conversation.Page,prefs,"Continue",stop.Token,_=>false,conversation.Remember)
                {MapServer=bridge.Launch(server,token),MapContext=conversation.Prior,MapUsage=n=>tokens=n});
            check(tokens==240,"token budget excludes previous turn: "+tokens);
            check(conversation.Page.Session==previous&&round==names.Length+3,"Codex resumes without creating another thread");
            check(bridge.Count==1&&bridge.Listed.Task.IsCompletedSuccessfully,"resumed turn calls the fresh MCP bridge");
            var chat=new PageState{Agent="Codex",Model="gpt-5.4",Folder=root,Draft="Check",AnalysisMode=AnalysisMode.Standard};
            var hooks=new AgentHooks(_=>false,_=>Task.FromResult<Dictionary<string,string[]>?>(null),()=>db.Save(chat),
                _=>{},_=>{},()=>{},AnalysisTools.Run);
            await AgentExecution.Run(chat,prefs,hooks,stop.Token);
            check(chat.Research?.Any(e=>e.Item.Title=="Test finding")==true&&chat.Status=="Ответ готов",
                "ordinary Codex app-server chat published a finding via stdio MCP");
            var chatId=chat.Session;
            chat.SetAnalysis(AnalysisMode.Off);chat.Draft="Continue";
            var size=chat.Research!.Length;
            await AgentExecution.Run(chat,prefs,hooks,stop.Token);
            check(chat.Session==chatId&&chatId!=""&&chat.Research.Length==size&&chat.Status=="Ответ готов",
                "ordinary Codex chat resumes unchanged without analysis");
        }
        finally
        {
            stop.Cancel();
            try{await relay;}catch(OperationCanceledException){}
        }
    }
}
