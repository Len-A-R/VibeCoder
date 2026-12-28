using System.Text.Json.Nodes;

namespace VibeCoder;

internal static class AsyncQuestions
{
    internal static void Received(Turn turn,JsonNode item,bool streamed)
    {
        var doc=turn.Doc;
        var text=item.Str("text");
        var questions=AgentQuestion.Parse(item,false);
        if(questions.Length==0)
        {
            if(!streamed)turn.Append(text);
            return;
        }
        var key=item.Str("id");
        if(key=="")key=Guid.NewGuid().ToString("N");
        if(doc.PendingSurveys?.Any(p=>p.Id==key)==true)return;
        var rendered=AgentSurvey.Markup(questions);
        if(!streamed)turn.Append(text);
        if(!doc.Live.TrimEnd().EndsWith(rendered,StringComparison.Ordinal))
            turn.Append((doc.Live==""?"":"\n\n")+rendered);
        if(questions.Any(q=>q.Secret))return;
        doc.PendingSurveys=[..doc.PendingSurveys??[],new(key,questions)];
        doc.ResearchRun?.Ask(doc.PendingSurveys[^1]);
        turn.Offered?.Invoke();
    }

    // Before structured storage, Codex's generated list was appended immediately
    // followed by the identical message text, and then by later progress.
    static AgentQuestion? LegacyBlock(string block)
    {
        if(block.Length<10||block.Length%2!=0||!block.Contains("\n- ",StringComparison.Ordinal))return null;
        int half=block.Length/2;
        if(!block.AsSpan(0,half).SequenceEqual(block.AsSpan(half)))return null;
        var lines=block[..half].Split('\n');
        if(lines.Length<2||!lines[0].Contains('?')||!lines.Skip(1).All(l=>l.StartsWith("- ")&&l.Length>2))return null;
        return new("0","",lines[0],lines.Skip(1).Select(l=>new AgentChoice(l[2..],"")).ToArray(),false,false);
    }
    internal static void Restore(PageState doc)
    {
        if(doc.Agent!="Codex"||doc.Direct||doc.Status!="Нужен ответ"||doc.PendingSurveys!=null||doc.ReadOnlyHistory)return;
        var message=doc.History.Reverse().TakeWhile(e=>e.Role!="Вы").FirstOrDefault(e=>e.Role==doc.Agent);
        if(message==null)return;
        var questions=message.Text.ReplaceLineEndings("\n").Split("\n\n").Select(LegacyBlock)
            .OfType<AgentQuestion>().Select((q,i)=>q with {Key=i.ToString()}).ToArray();
        if(questions.Length>0)doc.PendingSurveys=[new(Guid.NewGuid().ToString("N"),questions)];
    }
    internal static string Display(Entry entry)
    {
        if(entry.Role!="Codex"||!entry.Text.Contains("\n- ",StringComparison.Ordinal))return entry.Text;
        var blocks=entry.Text.ReplaceLineEndings("\n").Split("\n\n");
        bool changed=false;
        for(int i=0;i<blocks.Length;i++)
            if(LegacyBlock(blocks[i])!=null){blocks[i]=blocks[i][..(blocks[i].Length/2)];changed=true;}
        return changed?string.Join("\n\n",blocks):entry.Text;
    }

    internal static string WithoutCard(string text,AgentSurvey? survey)
    {
        if(survey==null||text=="")return text;
        var block=AgentSurvey.Markup(survey.Questions);
        if(block=="")return text;
        int start=text.LastIndexOf(block,StringComparison.Ordinal);
        if(start<0||start>0&&text[start-1]!='\n')return text;
        int end=start+block.Length;
        if(end<text.Length&&text[end]!='\n')return text;
        return string.Join("\n\n",new[]{text[..start].TrimEnd(),text[end..].TrimStart()}.Where(part=>part!=""));
    }
    internal static void Remove(PageState doc,AgentSurvey survey,bool answered=false)
    {
        if(doc.PendingSurveys?.Contains(survey)!=true)return;
        if(!answered)doc.SkipAnalysis(survey.AnalysisKey);
        doc.PendingSurveys=doc.PendingSurveys.Length==1?null:doc.PendingSurveys.Where(x=>x!=survey).ToArray();
        if(!doc.Busy&&doc.PendingSurveys==null&&doc.Status=="Нужен ответ")doc.Status="Ответ готов";
    }
    internal static void Retry(PageState doc,AgentSurvey survey)
    {
        if(doc.PendingSurveys?.Contains(survey)!=true)return;
        var replacement=new AgentSurvey(Guid.NewGuid().ToString("N"),survey.Questions){Index=survey.Index,OriginalId=survey.AnalysisKey};
        foreach(var pair in survey.Selected)replacement.Selected[pair.Key]=pair.Value;
        foreach(var pair in survey.Text)replacement.Text[pair.Key]=pair.Value;
        doc.PendingSurveys=doc.PendingSurveys.Select(x=>x==survey?replacement:x).ToArray();
        doc.Add("Система","Агент не подтвердил получение ответа. Проверьте выбор и ответьте ещё раз.");
    }

    // This is the only reader of the app-server stream. Keep processing deltas
    // while the user decides, and consume the steer acknowledgement exactly once.
    internal static async Task Pump(Turn turn,string threadId,string turnId,Func<bool> done,
        Func<Task<JsonNode>> read,Func<object,Task> send,Func<JsonNode,Task> dispatch)
    {
        AgentSurvey? sending=null;
        string? requestId=null,reply=null;
        string? correctionId=null;
        ChatInput? correction=null;
        var doc=turn.Doc;
        try
        {
            while(!done())
            {
                var incoming=read();
                if(sending==null&&correction==null&&doc.PendingSurvey==null&&turnId!=""&&doc.Steering?.Task is {} signal&&
                    await Task.WhenAny(signal,incoming)==signal)
                {
                    correction=await signal;
                    correctionId="steer-"+Guid.NewGuid().ToString("N");
                    var update=turn with {Prompt=correction.Text,Image=correction.Images.FirstOrDefault(),
                        ExtraImages=correction.Images.Length>1?correction.Images[1..]:null};
                    await send(new {jsonrpc="2.0",id=correctionId,method="turn/steer",
                        @params=new {threadId,expectedTurnId=turnId,input=update.Content()}});
                }
                if(sending==null&&doc.PendingSurvey is {} survey&&turnId!="")
                {
                    if(await Task.WhenAny(incoming,survey.Response.Task)==survey.Response.Task)
                    {
                        if(await survey.Response.Task is {} values)
                        {
                            sending=survey;requestId="reply-"+Guid.NewGuid().ToString("N");
                            reply=survey.Format(values);
                            await send(new {jsonrpc="2.0",id=requestId,method="turn/steer",
                                @params=new {threadId,expectedTurnId=turnId,input=new[]{new {type="text",text=reply}}}});
                        }
                        else Remove(doc,survey);
                    }
                }
                var item=await incoming;
                if(correction!=null&&item.Str("id")==correctionId&&item["method"]==null)
                {
                    if(item["error"]==null&&item["result"]!=null)
                    {
                        if(doc.Live!=""){doc.Add(doc.Agent,doc.Live);doc.Live="";}
                        doc.History.Add(correction.Message());
                        doc.ResearchRun?.Correction(doc.History[^1]);
                        turn.AnswerStart=0;
                        doc.AcceptCorrection();correction=null;
                    }
                    // A rejected or unacknowledged message remains pending for EndInput to recover.
                }
                else if(sending!=null&&item.Str("id")==requestId&&item["method"]==null)
                {
                    if(item["error"]!=null||item["result"]==null)Retry(doc,sending);
                    else
                    {
                        if(doc.Live!=""){doc.Add(doc.Agent,doc.Live);doc.Live="";}
                        doc.Add("Вы",reply!);
                        turn.AnswerStart=0;
                        Remove(doc,sending,answered:true);
                        doc.ResearchRun?.Respond(doc.WaitingAnalysis(sending.AnalysisKey)?.Id,doc.History[^1]);
                    }
                    sending=null;
                }
                else await dispatch(item);
            }
        }
        finally
        {
            if(doc.PendingSurvey is {} pending&&pending.Response.Task.IsCompleted)
            {
                if(pending.Response.Task.Result==null)Remove(doc,pending);
                else Retry(doc,pending);
            }
        }
    }
}
