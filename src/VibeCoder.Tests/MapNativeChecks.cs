using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using VibeCoder;
using VibeCoder.Runtime;

internal static class MapNativeChecks
{
    internal static async Task Run(string root,Action<bool,string> check,string exe,bool probe)
    {
        foreach(string client in probe?new[]{"Codex","Claude","Kimi"}:new[]{"test"})
        {
            using var stop=new CancellationTokenSource(TimeSpan.FromSeconds(17));
            var ct=stop.Token;
            var spec=new MapBuildSpec(Guid.NewGuid().ToString("N"),"map","task","{}",["map_add_node"]);
            var calls=new List<MapCommand>();
            var bridge=new MapNative(spec,(cmd,_)=>{
                calls.Add(cmd);return Task.FromResult(new MapReceipt(cmd.CommandId,true,cmd.Sequence,"saved"));
            });
            var token=Guid.NewGuid().ToString("N");
            var server=MapMcp.Serve(token,bridge,ct);
            var connection=new MapServerLaunch(exe,token);
            try
            {
                if(probe)
                {
                    var prefs=new Preferences{Folder=root};
                    var page=new PageState{Agent=client,Folder=root,Access=AgentAccess.ReadOnly};
                    if(client=="Codex")Environment.SetEnvironmentVariable("CODEX_HOME",Directory.CreateDirectory(Path.Combine(root,"codex")).FullName);
                    using var proc=client=="Claude"?Claude.Client(prefs,root,ct,page,new Turn(page,prefs,"",ct,_=>false,_=>{}){MapServer=connection}):
                        new AgentProcess(client,prefs,root,ct,client=="Kimi"?["acp"]:connection.CodexArgs);
                    if(client=="Codex")
                    {
                        await proc.Call("initialize",new{clientInfo=new{name="vibecoder",version="1.0.0"}});
                        await proc.Send(new{method="initialized"});
                        var r=await proc.Call("mcpServerStatus/list",new{limit=20});
                        Console.WriteLine("Codex listed map tool: "+r.ToJsonString().Contains("map_add_node"));
                    }
                    if(client=="Claude")
                    {
                        await Claude.Start(proc);
                        await proc.Send(new{type="control_request",request_id="mcp",request=new{subtype="mcp_status"}});
                    }
                    if(client=="Kimi")
                    {
                        var info=await proc.Call("initialize",new{protocolVersion=1,clientCapabilities=new{},clientInfo=new{name="VibeCoder",version="1"}});
                        Console.WriteLine("ACP mcpCapabilities "+info["agentCapabilities"]?["mcpCapabilities"]);
                        await proc.Call("session/new",new{cwd=root,mcpServers=connection.KimiServers});
                    }
                    await bridge.Listed.Task.WaitAsync(TimeSpan.FromSeconds(8),ct);
                    check(calls.Count==0,client+" initialized and discovered local MCP tools without sending a prompt");
                    continue;
                }
                var launch=new ProcessStartInfo(exe){UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true};
                launch.ArgumentList.Add("--map-mcp");launch.ArgumentList.Add(token);
                using var process=Process.Start(launch)!;
                int id=0;
                async Task<JsonNode> Call(string method,object args)
                {
                    await process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(new{jsonrpc="2.0",id=++id,method,@params=args}));
                    return JsonNode.Parse((await process.StandardOutput.ReadLineAsync(ct))!)!["result"]!;
                }
                await Call("initialize",new{protocolVersion="2025-11-25"});
                var list=await Call("tools/list",new{});
                check(list.Items("tools").Single().Str("name")=="map_add_node","MCP restricts discovery to permitted tools");
                var reply=await Call("tools/call",new{name="map_add_node",arguments=new{parentId="root",title="Тест"}});
                check(reply["structuredContent"].Str("nodeId")=="saved"&&calls.Count==1,"MCP stdio to pipe returns durable receipt");
                reply=await Call("tools/call",new{name="map_delete_node",arguments=new{}});
                check(reply["isError"]!.GetValue<bool>()&&calls.Count==1,"MCP unauthorized invocation rejected");
                process.StandardInput.Close();
                await process.WaitForExitAsync(ct);
                foreach(var agent in new[]{"Codex","Claude","Kimi"})
                {
                    var page=new PageState{Agent=agent,Model="mock",Direct=true};
                    page.History.Add(new Entry("Вы","test",DateTime.Now));
                    var handler=new Mock(agent);
                    using var http=new HttpClient(handler);
                    int before=calls.Count;
                    await MapToolApi.Run(new(page,new(),"test",ct,_=>false,_=>{}),bridge,http);
                    check(calls.Count==before+1&&calls.Last().Arguments.Str("title")=="Тест"&&handler.Feedback,agent+" SSE tool fragments and result round trip");
                }
            }
            catch(Exception e) when(probe){Console.WriteLine(client+" probe: "+e.GetType().Name+" · tools/list "+bridge.Listed.Task.IsCompletedSuccessfully);}
            finally{stop.Cancel();try{await server;}catch(OperationCanceledException){}}
        }
    }

    sealed class Mock(string agent):HttpMessageHandler
    {
        int n;
        public bool Feedback;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken cancel)
        {
            string body=await req.Content!.ReadAsStringAsync(cancel);
            if(!body.Contains("map_add_node"))throw new Exception("missing schema");
            var stream=new StringBuilder();
            void Event(object e)=>stream.Append("data: ").Append(JsonSerializer.Serialize(e)).Append("\n\n");
            if(n++==0)
            {
                const string left="{\"parentId\":\"root\",\"title\":\"",right="Тест\"}";
                if(agent=="Codex")Event(new{type="response.output_item.done",item=new{type="function_call",name="map_add_node",call_id=agent,arguments=left+right}});
                if(agent=="Claude")
                {
                    Event(new{type="content_block_start",index=0,content_block=new{type="tool_use",id=agent,name="map_add_node",input=new{}}});
                    foreach(var part in new[]{left,right})Event(new{type="content_block_delta",index=0,delta=new{type="input_json_delta",partial_json=part}});
                    Event(new{type="content_block_stop",index=0});
                }
                if(agent=="Kimi")
                {
                    foreach(var part in new[]{left,right})Event(new{choices=new[]{new{delta=new{tool_calls=new[]{new{index=0,id=agent,function=new{name="map_add_node",arguments=part}}}}}}});
                    Event(new{choices=new[]{new{finish_reason="tool_calls"}}});
                }
            }
            else Feedback=body.Contains("saved");
            if(agent=="Kimi")stream.Append("data: [DONE]\n");else Event(new{type=agent=="Codex"?"response.completed":"message_stop"});
            return new(System.Net.HttpStatusCode.OK){Content=new StringContent(stream.ToString())};
        }
    }
}
