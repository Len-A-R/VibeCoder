using System.Text.RegularExpressions;
using System.Text.Json.Nodes;

namespace VibeCoder.Runtime;

// This private catalog is deliberately separate from the editor's command dispatcher.
public static class AnalysisTools
{
    const string Name="map_analysis";
    const string Instructions="As you work, use map_analysis to publish concise public findings with evidence, in the user's language. "+
        "Report the first verified fact promptly, then report updates, contradictory evidence and the final conclusion. "+
        "When rejecting a hypothesis, publish why in note and connect the check with опровергает. "+
        "When you actually need a decision, call map_ask_user with text and options. After the answer omit parent for new findings in the continuation. "+
        "Do not send hidden reasoning, secrets, command output or personal data. Continue answering in chat normally.";
    static readonly MapTool Tool=new(Name,
        "Upsert by short id (ASCII letters, digits, _, -). kind: question, open, source, fact, hypothesis, check, conflict, conclusion. "+
        "Organize branches with parent (earlier id). Short title, optional note and status (open, running, verified, rejected, error, cancelled). "+
        "targets are earlier ids. relation from this node to targets: "+string.Join(", ",AnalysisFrame.Relations)+
        " (default основано на). For references set type=code (project relative path + first,last), jira (issue key), commit (full hash and optional repo), web (https).",
        MapGrant.Read,MapTools.Fields("id kind title parent? note? status? targets?:ids relation? type? target? repo? first?:integer last?:integer"));
    static readonly MapTool AskTool=new("map_ask_user",
        "Ask a non-secret clarification in chat. Supply text and optionally a list of short options. Wait for the reply. Never request credentials.",
        MapGrant.Read,MapTools.Fields("text options?:ids multiple?:boolean"));
    static MapNative Bridge(Turn turn)
    {
        var doc=turn.Doc;
        var run=doc.ResearchRun!;
        Dictionary<string,MapReceipt> seen=[];
        async Task<MapReceipt> Apply(MapCommand cmd,CancellationToken cancel)
        {
            if(seen.TryGetValue(cmd.CommandId,out var prior))return prior;
            try
            {
                if(!run.Enabled||run!=doc.ResearchRun||cmd.Sequence>4096)throw new IOException("Сбор недоступен.");
                var p=cmd.Arguments;
                if(cmd.Tool==AskTool.Name)
                {
                    MapTools.Validate(p,AskTool.Schema);
                    var question=p.Str("text").Trim();
                    var options=p.Items("options");
                    if(question.Length is 0 or >2000||options.Count>20||options.Any(o=>string.IsNullOrWhiteSpace(o?.ToString())||o!.ToString().Length>500)||
                        doc.PendingSurvey!=null||doc.ActiveSurvey!=null||turn.Ask==null)
                        throw new IOException("Проверьте вопрос и варианты или дождитесь ответа на предыдущий вопрос.");
                    var payload=new JsonObject{["questions"]=new JsonArray(new JsonObject{
                        ["id"]="answer",["question"]=question,["options"]=options.DeepClone(),["multiSelect"]=p["multiple"]?.DeepClone()})};
                    var response=await AgentQuestion.Answer(turn,payload,false);
                    return seen[cmd.CommandId]=new(cmd.CommandId,true,cmd.Sequence,Data:System.Text.Json.JsonSerializer.SerializeToNode(
                        new{skipped=response==null,answers=response?.GetValueOrDefault("answer")??[]}));
                }
                MapTools.Validate(p,Tool.Schema);
                string id=p.Str("id"),kind=p.Str("kind"),title=AnalysisRun.Safe(p.Str("title"));
                string Key(string value)=>Regex.IsMatch(value,@"\A[a-zA-Z0-9_-]{1,48}\z")?run.Id+"/n"+value:throw new IOException("Проверьте id.");
                if(title==""||kind is not ("question" or "open" or "source" or "fact" or "hypothesis" or "check" or "conflict" or "conclusion"))
                    throw new IOException("Проверьте kind и title.");
                var relation=p.Str("relation") is {Length:>0} r?r:"основано на";
                var links=p.Items("targets").Select(t=>new Evidence(Key(t!.ToString()),relation)).Distinct().ToArray();
                if(links.Length>32)throw new IOException("Не более 32 оснований.");
                var status=p.Str("status") switch{
                    ""=>"","open"=>"Открыто","running"=>"Проверяется","verified"=>"Подтверждено",
                    "rejected"=>"Опровергнуто","error"=>"Ошибка","cancelled"=>"Отменено",_=>throw new IOException("Проверьте status.")};
                string target=p.Str("target"),type=p.Str("type"),url="";
                MapBinding? binding=null;
                if(type=="web")
                {
                    if(!Uri.TryCreate(target,UriKind.Absolute,out var uri)||uri.Scheme is not ("https" or "http")||uri.UserInfo!=""||uri.Query!=""||target.Length>1500)
                        throw new IOException("Укажите веб-ссылку без параметров и данных доступа.");
                    url=uri.GetLeftPart(UriPartial.Path);
                }
                else if(type!="")
                {
                    int first=p["first"]?.GetValue<int>()??0,last=p["last"]?.GetValue<int>()??first;
                    binding=new(MapBinding.NewId(),type,target,Repo:p.Str("repo"),First:first,Last:last);
                    if(type is not ("jira" or "commit" or "code")||!AnswerMap.ValidBinding(binding))throw new IOException("Неверная привязка.");
                    if(type=="code")
                    {
                        var read=await ProjectFiles.Read(doc.Folder,new("read-file",Text:target),true,cancel);
                        if(read.Error!=""||read.Data!=null)throw new IOException("Исходник недоступен.");
                        if(first>0)binding=CodeAnchor.Capture(target,read.Live,first,last,binding.Id);
                    }
                }
                cancel.ThrowIfCancellationRequested();
                if(run!=doc.ResearchRun)throw new IOException("Задача завершена.");
                run.Publish(new(Key(id),run.Id,kind,title,run.RequestedAt,
                    AnalysisRun.Safe(p.Str("note")),status,links,binding,url,Parent:p.Str("parent") is {Length:>0} parent?Key(parent):""));
                return seen[cmd.CommandId]=new(cmd.CommandId,true,cmd.Sequence,id);
            }
            catch(Exception e) when(e is not OperationCanceledException)
            {
                return new(cmd.CommandId,false,cmd.Sequence,Error:new("INVALID",e is IOException?e.Message:"Проверьте параметры.",cmd.Sequence));
            }
        }
        return new(new(run.Id,doc.Id,"","",[Name,AskTool.Name]),Apply,[Tool,AskTool]);
    }

    public static async Task Run(Turn turn,IAgent agent)
    {
        var run=turn.Doc.ResearchRun!;
        var bridge=Bridge(turn);
        var name=Guid.NewGuid().ToString("N");
        using var stop=CancellationTokenSource.CreateLinkedTokenSource(turn.Cancel);
        var server=MapMcp.Serve(name,bridge,stop.Token);
        try
        {
            if(agent is Api or IAnalysisPeer)
            {
                using var client=new AnalysisMcp(name);
                MapNative tools;
                try{tools=await client.Connect(turn.Cancel);}
                catch(Exception e) when(e is IOException or TimeoutException or PlatformNotSupportedException)
                {
                    run.Warning("MCP недоступен. Сохраняются только события чата.");
                    await agent.Run(turn);return;
                }
                if(agent is IAnalysisPeer fixture)await fixture.Run(turn,tools);
                else await MapToolApi.Run(turn with{Analyzing=true,MapContext=[new("Вы",Instructions,DateTime.Now)],
                    MapUsage=n=>turn.Doc.Usage=n+" ток."},tools);
            }
            else if(agent is Codex or Claude or Kimi&&File.Exists(MapMcp.Executable))
            {
                var mapped=turn with{Analyzing=true,Prompt=turn.Prompt+"\n\n"+Instructions,MapServer=bridge.Launch(MapMcp.Executable,name)};
                await agent.Run(mapped);
                turn.AnswerStart=mapped.AnswerStart;turn.PendingQuestion=mapped.PendingQuestion;
            }
            else
            {
                run.Warning("Доступны события чата. Агент без инструментов анализа.");
                await agent.Run(turn);
            }
        }
        finally
        {
            stop.Cancel();
            try{await server;}catch(OperationCanceledException){}catch(Exception e) when(e is IOException or PlatformNotSupportedException or UnauthorizedAccessException){run.Warning("Ошибка канала анализа.");}
        }
        if(!run.Published&&run.Enabled)run.Warning("Агент не передал структурированных фактов. Доступны события чата.");
    }
}
