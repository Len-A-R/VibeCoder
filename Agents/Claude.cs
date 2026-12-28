using System.Text.Json.Nodes;

namespace VibeCoder;

public sealed class Claude : IAgent
{
    internal static string PermissionMode(AgentAccess access)=>access switch
    {
        AgentAccess.ReadOnly=>"plan",AgentAccess.Ask=>"manual",
        AgentAccess.AutoReview=>"auto",AgentAccess.Full=>"bypassPermissions",
        _=>throw new InvalidOperationException("Неизвестный режим доступа Claude Code.")
    };

    internal static async Task<object> Respond(Turn turn,JsonNode? req)
    {
        if(req.Str("subtype")=="can_use_tool")
        {
            if(turn.MapServer!=null&&req.Str("tool_name").StartsWith("mcp__vibecoder__map_",StringComparison.Ordinal))
                return new {behavior="allow",updatedInput=req?["input"]};
            if(req.Str("tool_name")=="AskUserQuestion")
            {
                var response=await AgentQuestion.Answer(turn,req?["input"],true);
                if(response!=null&&req?["input"]?.DeepClone() is JsonObject input)
                {
                    input["answers"]=System.Text.Json.JsonSerializer.SerializeToNode(
                        response.ToDictionary(x=>x.Key,x=>string.Join(", ",x.Value)));
                    return new {behavior="allow",updatedInput=input};
                }
            }
            else if(turn.Approve(req.Str("tool_name")+"\n"+req.Str("input")))
                return new {behavior="allow",updatedInput=req?["input"]};
        }
        return new {behavior="deny",message="Действие отклонено"};
    }

    internal static AgentProcess Client(Preferences p,string folder,CancellationToken cancel,PageState? d=null,Turn? turn=null)
    {
        var args=new List<string>{"-p","--verbose","--input-format","stream-json","--output-format","stream-json",
            "--include-partial-messages","--permission-prompts","host","--permission-mode",PermissionMode(d?.Access??AgentAccess.ReadOnly)};
        if(turn?.MapContext!=null||turn?.MapOutput!=null||turn?.MapServer!=null)
        {
            if(!turn.Analyzing)args.AddRange(["--strict-mcp-config","--tools",""]);
            if(turn.MapServer!=null)args.AddRange(["--mcp-config",turn.MapServer.ClaudeConfig,"--allowedTools","mcp__vibecoder"]);
        }
        if(d==null||turn?.ExplainOnly==true)args.Add("--no-session-persistence");
        if(d?.Session.Length>0)args.AddRange(["--resume",d.Session]);
        if(d?.Model.Length>0 && d.Model!="default")args.AddRange(["--model",d.Model]);
        if(d?.Effort.Length>0)args.AddRange(["--effort",d.Effort]);
        return new AgentProcess("Claude",p,folder,cancel,args.ToArray());
    }

    internal static async Task<JsonNode> Start(AgentProcess client)
    {
        await client.Send(new {type="control_request",request_id="init",request=new {subtype="initialize"}});
        while(true)
        {
            var m=await client.Read();
            if(m.Str("type")=="result")throw new InvalidOperationException(m.Str("result"));
            if(m.Str("type")!="control_response")continue;
            var response=m["response"]!;
            if(response.Str("subtype")=="error")throw new InvalidOperationException(response.Str("error"));
            return response["response"]!;
        }
    }
    public static async Task<List<ModelInfo>> Models(Preferences p,CancellationToken cancel)
    {
        using var client=Client(p,p.Folder,cancel);
        var r=await Start(client);
        return r.Items("models").Where(m=>m.Str("value")!="").DistinctBy(m=>m.Str("value"))
            .Select(m=>new ModelInfo(m.Str("value"),m.Str("displayName") is {Length:>0} name?name:m.Str("value"),
                m.Items("supportedEffortLevels").Select(x=>x?.ToString()??"").Where(x=>x!="").Distinct().ToArray(),"")).ToList();
    }

    public async Task Run(Turn t)
    {
        var d=t.Doc;
        using var client=Client(t.Settings,d.Folder,t.Cancel,d,t);
        await Start(client);
        await client.Send(new {type="user",message=new {role="user",content=t.Image==null?(object)t.Prompt:t.Content()},parent_tool_use_id=(string?)null,session_id=d.Session});
        await ReadResponse(t,client.Read,client.Send);
    }

    internal static async Task ReadResponse(Turn t,Func<Task<JsonNode>> read,Func<object,Task> send)
    {
        var d=t.Doc;
        var tasks=new ClaudeBackground();
        bool streamed=false,newMessage=false,intermediate=false;
        int resultStart=d.Live.Length;
        var files=new Dictionary<string,string>();

        void Text(string value)
        {
            if(value.Length==0)return;
            if(newMessage&&d.Live.Length>0&&t.MapOutput==null)
            {
                if(!d.Live.EndsWith("\n\n",StringComparison.Ordinal))t.Append(d.Live.EndsWith('\n')?"\n":"\n\n");
                if(intermediate)t.AnswerStart=d.Live.Length;
            }
            newMessage=intermediate=false;
            t.Append(value);
        }

        try
        {
            while(true)
            {
                t.Cancel.ThrowIfCancellationRequested();
                JsonNode m;
                try
                {
                    // No time limit on the actual task. Only guard the handoff back to Claude.
                    m=tasks.AwaitingNext?await read().WaitAsync(TimeSpan.FromSeconds(30),t.Cancel):await read();
                }
                catch(TimeoutException) when(tasks.AwaitingNext)
                {
                    throw new IOException("Фоновая работа завершилась, но Claude не прислал итоговый ответ. Продолжите в этом диалоге.");
                }
                catch(IOException ex) when((tasks.Count!=0||tasks.AwaitingNext)&&!t.Cancel.IsCancellationRequested)
                {
                    throw new IOException("Связь с Claude прервалась до завершения фоновой работы. Проверьте результат в этом диалоге.",ex);
                }
                if(tasks.Observe(m))
                {
                    string outcome=m.Str("status") switch{"completed"=>"Завершена","failed"=>"Ошибка","stopped"=>"Остановлена",_=>"Изменена"};
                    t.ToolDone("background/"+m.Str("task_id"),"Фоновая задача "+m.Str("task_id")+" · "+outcome,m.Str("summary"));
                }
                d.BackgroundWork=tasks.Label;
                if(m.Str("session_id") is {Length:>0} session && d.Session=="")t.SaveSession(session);
                switch(m.Str("type"))
                {
                    case "control_request":
                        var req=m["request"];
                        object answer=await Respond(t,req);
                        await send(new {type="control_response",response=new {subtype="success",request_id=m.Str("request_id"),response=answer}});
                        break;
                    case "stream_event":
                        var ev=m["event"];
                        if(ev.Str("type")=="message_start"){streamed=false;newMessage=true;}
                        var text=ev?["delta"].Str("text");
                        if(!string.IsNullOrEmpty(text)){streamed=true;Text(text);}
                        break;
                    case "assistant":
                        if(!streamed)newMessage=true;
                        foreach(var block in m["message"].Items("content"))
                        {
                            Results.Block(d,block);
                            if(block.Str("type")=="text"&&!streamed)Text(block.Str("text"));
                            if(block.Str("type")=="tool_use")
                            {
                                t.Tool(block.Str("name")+" "+block.Str("input"),block.Str("id"));
                                if(block.Str("name") is "Write" or "Edit"&&block?["input"] is JsonObject input)
                                    files[block.Str("id")]=input.Str("file_path");
                            }
                        }
                        break;
                    case "user":
                        if(m["message"]?["content"] is JsonArray returned)
                            foreach(var item in returned.OfType<JsonObject>())
                            {
                                if(item.Str("type")!="tool_result")continue;
                                var output=item["content"] is JsonArray content?
                                    string.Join("\n",content.Where(x=>x.Str("type")=="text").Select(x=>x.Str("text"))):item.Str("content");
                                var pictures=item["content"] is JsonArray parts?t.ToolFiles(parts):null;
                                t.ToolDone(item.Str("tool_use_id"),output:output,pictures:pictures,status:item.Str("is_error").Equals("true",StringComparison.OrdinalIgnoreCase)?"Ошибка":"Завершено");
                                if(item.Str("is_error")!="true"&&files.Remove(item.Str("tool_use_id"),out var path))
                                    Results.Record(d,Results.Local(path,d.Folder));
                            }
                        break;
                    case "result":
                        if(m.Str("is_error")=="true"||m.Str("subtype")!="success")throw new InvalidOperationException(m.Str("result")+" "+m.Str("errors"));
                        if(d.Live.Length==resultStart)Text(m.Str("result"));
                        if(m["usage"] is {} counts)t.MapUsage?.Invoke((counts["input_tokens"]?.GetValue<long>()??0)+(counts["output_tokens"]?.GetValue<long>()??0));
                        if(m["usage"] is {} usage)d.Usage=$"Вход {usage.Str("input_tokens")}  ·  Выход {usage.Str("output_tokens")} ток.";
                        if(!tasks.MoreAfterResult())return;
                        d.BackgroundWork=tasks.Label;
                        resultStart=d.Live.Length;
                        streamed=false;newMessage=intermediate=true;
                        break;
                }
            }
        }
        finally{d.BackgroundWork="";}
    }
}
