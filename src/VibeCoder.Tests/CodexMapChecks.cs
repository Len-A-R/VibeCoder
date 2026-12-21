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
        string[] names=["map_get_structure","map_get_capabilities","map_get_bindings","map_add_node"];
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
            var target=index<names.Length?names[index]:"";
            var group=tools.FirstOrDefault(t=>t!.ToJsonString().Contains("map_get_structure"));
            var member=group.Items("tools").FirstOrDefault(t=>t.Str("name").EndsWith(target,StringComparison.Ordinal));
            JsonObject item;
            if(index<names.Length)
            {
                var function=tools.FirstOrDefault(t=>t.Str("name").EndsWith(target,StringComparison.Ordinal));
                string name=function?.Str("name")??member?.Str("name")??"mcp__vibecoder__"+target;
                item=new(){["type"]="function_call",["id"]="fc_"+index,["call_id"]="call_"+index,["name"]=name,
                    ["arguments"]=index==3?"{\"parentId\":\"root\",\"title\":\"Test topic\"}":"{}"};
                if(member!=null)item["namespace"]=group.Str("name");
            }
            else item=JsonSerializer.SerializeToNode(new{type="message",id="msg_end",role="assistant",status="completed",
                content=new[]{new{type="output_text",text="OK"}}})!.AsObject();
            http.Response.ContentType="text/event-stream";
            Task Event(object data)=>http.Response.WriteAsync("data: "+JsonSerializer.Serialize(data)+"\n\n");
            await Event(new{type="response.created",response=new{id=response,status="in_progress"}});
            await Event(new{type="response.output_item.done",output_index=0,item});
            await Event(new{type="response.completed",response=new{id=response,status="completed",output=new[]{item}}});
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
        var page=new PageState{Agent="Codex",Model="gpt-5.4",Access=AgentAccess.ReadOnly,Folder=root};
        var map=AnswerMap.Project("Fixture",[],[]);
        using var db=new Store(root);
        MapState state=new();
        var session=new MapCommandSession("test",map,()=>state,(edit,_)=>Task.FromResult(state=AnswerMaps.Save(db,"test",map,edit)),MapGrant.Editor);
        var spec=new MapBuildSpec(session.SessionId,"test","test","{}",session.Tools.Select(t=>t.Name).ToArray());
        var bridge=new MapNative(spec,session.Execute);
        string token=Guid.NewGuid().ToString("N");
        var relay=MapMcp.Serve(token,bridge,stop.Token);
        try
        {
            var launch=bridge.Launch(server,token);
            var args=launch.CodexArgs;
            var options=Codex.SessionOptions(page);
            check((string)options["sandbox"]=="read-only"&&(string)options["approvalPolicy"]=="never",
                "map turn keeps read-only sandbox and denies unrelated prompts");
            check(!args.Any(a=>a.Contains("map_delete_node")||a.Contains("default_tools_approval_mode"))&&
                args.Count(a=>a.EndsWith(".approval_mode=\"approve\""))==spec.Tools.Length,"only permitted map tools get an override");
            await new Codex().Run(new Turn(page,prefs,"Local test",stop.Token,_=>false,_=>{}){MapServer=launch});
            Console.WriteLine($"Requests: {round}, tool receipts: {bridge.Count}");
            if(bridge.Count==0&&outputs.Count>0)Console.WriteLine(outputs[0].Short(420));
            check(bridge.Listed.Task.IsCompletedSuccessfully,"Codex discovered scoped MCP server");
            check(!forbiddenListed,"delete tool is not exposed to the model");
            check(bridge.Count==4&&outputs.Count==4&&outputs.All(s=>!s.Contains("requires approval")),"Codex invokes all three reads and one edit through MCP");
            check(AnswerMaps.Load(db,"test",map).Styles[1].Title=="Test topic","Codex edit persisted in SQLite");
        }
        finally
        {
            stop.Cancel();
            try{await relay;}catch(OperationCanceledException){}
        }
    }
}
