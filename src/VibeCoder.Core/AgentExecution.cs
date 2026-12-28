namespace VibeCoder;

internal sealed record AgentHooks(
    Func<string,bool> Approve,
    Func<AgentQuestion[],Task<Dictionary<string,string[]>?>> Ask,
    Action Persist,
    Action<bool> Finished,
    Action<string> Notify,
    Action MissingKey,Func<Turn,IAgent,Task>? Analyze=null);

internal static class AgentExecution
{
    internal static IAgent Create(PageState page)=>page.Direct?new Api():page.Agent switch
    {
        "Codex"=>new Codex(),"Claude"=>new Claude(),"Kimi"=>new Kimi(),
        _=>throw new NotSupportedException("Агент не поддерживается.")
    };

    internal static async Task Run(PageState d,Preferences prefs,AgentHooks hooks,
        CancellationToken lifetime,IAgent? testAgent=null,string? surveyReply=null,bool resumeQueue=false)
    {
        if(d.Busy||lifetime.IsCancellationRequested||!resumeQueue&&surveyReply==null&&string.IsNullOrWhiteSpace(d.Draft)&&d.Attachment==null)return;
        if(resumeQueue&&(d.FollowUps==null||d.PendingSurvey!=null))return;
        if(d.MainChat is {} parent)
        {
            if(parent.ReadOnlyHistory){hooks.Notify("История открыта только для чтения.");return;}
            if(parent.Session!=""&&parent.Session==d.Session){hooks.Notify("Сессии основного и бокового чата должны различаться.");return;}
            d.Direct=parent.Direct;d.Model=parent.Model;d.Effort=parent.Effort;d.Ticket=parent.Ticket;
        }
        if(d.ReadOnlyHistory){hooks.Notify("История открыта только для чтения.");return;}
        if(d.Direct&&testAgent==null&&Platform.ReadSecret(Api.Key(d.Agent))=="")
        {
            hooks.Notify("Для прямого API требуется ключ.");hooks.MissingKey();return;
        }
        var current=resumeQueue?d.TakeInput():null;
        if(resumeQueue&&current==null)return;
        string? continuation=null;
        do
        {
            var result=await RunTurn(d,prefs,hooks,lifetime,testAgent,surveyReply,current,continuation);
            continuation=result.Restart==null?null:result.Run;
            if(lifetime.IsCancellationRequested)return;
            surveyReply=null;
            current=result.Restart??(result.Continue?d.TakeInput():null);
        }while(current!=null);
        d.Busy=false;d.Activity="";hooks.Persist();
        if(d.Status=="Ответ готов")hooks.Finished(false);
        hooks.Notify(d.Agent+"  ·  "+d.Status+"  ·  "+d.Title);
    }

    static async Task<(bool Continue,ChatInput? Restart,string Run)> RunTurn(PageState d,Preferences prefs,AgentHooks hooks,
        CancellationToken lifetime,IAgent? testAgent,string? surveyReply,ChatInput? queued,string? continuation)
    {
        var answering=surveyReply!=null?d.PendingSurvey:null;
        var replyTo=queued==null&&d.AnalysisMode!=AnalysisMode.Off&&(answering!=null||d.Status=="Нужен ответ")?
            d.WaitingAnalysis(answering?.AnalysisKey??""):null;
        if(replyTo!=null)continuation=replyTo.Run;
        var prompt=queued?.Text??surveyReply??d.Draft.Trim();
        var context=d.MainChat!=null?SideContext.Capture(d):null;
        var input=context!=null&&!d.Direct?context.WithPrompt(prompt):prompt;
        var images=queued?.Images??(surveyReply==null?d.DraftImages:[]);
        if(d.Title=="Новый диалог")d.Title=prompt==""?images.FirstOrDefault()?.Name??"Диалог":prompt.ReplaceLineEndings(" ").Short(64);
        if(surveyReply==null&&queued==null){d.Draft="";d.SetImages([]);}
        if(answering!=null)AsyncQuestions.Remove(d,answering,answered:true);
        using var cancel=CancellationTokenSource.CreateLinkedTokenSource(lifetime);d.Stop=cancel;
        d.BeginInput();d.Live="";d.Busy=true;d.Activity="Подключение…";d.Status="Работает";
        var entry=new Entry("Вы",prompt,DateTime.Now,File:images.FirstOrDefault()){ExtraImages=images.Length>1?images[1..]:null};
        d.History.Add(entry);d.Refresh();
        var run=d.ResearchRun=new AnalysisRun(d,entry,hooks.Persist,continuation,replyTo);
        if(run.Enabled)run.Switch(AnalysisMode.Off);
        else hooks.Persist();
        bool offered=false;
        bool advance=false;
        int answerStart=0;
        ChatInput? restart=null;
        try
        {
            var handler=testAgent??Create(d);
            var turn=new Turn(d,prefs.ForFolder(d.Folder),input,cancel.Token,hooks.Approve,
                id=>{if(!lifetime.IsCancellationRequested){d.Session=id;hooks.Persist();}})
            {
                Image=entry.File,ExtraImages=entry.ExtraImages,Context=context,Ask=hooks.Ask,
                Offered=()=>{offered=true;hooks.Persist();hooks.Finished(true);}
            };
            if(run.StartedEnabled&&hooks.Analyze!=null)await hooks.Analyze(turn,handler);
            else await handler.Run(turn);
            if(turn.AnswerStart>0&&turn.AnswerStart<d.Live.Length)answerStart=turn.AnswerStart;
            else
            {
                // Some providers stream no explicit final-answer boundary. Do not
                // carry an offset across an intervening question or user response.
                for(int i=d.History.Count-1;i>=0;i--)
                {
                    var item=d.History[i];
                    if(item.Role is "Вы" or "Система"||item.Role==d.Agent)break;
                    if(item.ActionOffset<=0)continue;
                    if(item.ActionOffset<d.Live.Length&&!string.IsNullOrWhiteSpace(d.Live[item.ActionOffset..]))
                        answerStart=item.ActionOffset;
                    break;
                }
            }
            cancel.Token.ThrowIfCancellationRequested();
            if(context!=null&&!d.Direct&&d.Session!="")d.SharedEntries=context.End;
            // Text-only clients can ask for input in the final reply instead of emitting a tool request.
            if(d.PendingSurvey!=null||d.Live.TrimEnd().EndsWith('?')||
               run.Enabled&&AnalysisRun.QuestionWithChoices(d.Live[answerStart..]))turn.PendingQuestion=true;
            d.Status=turn.PendingQuestion?"Нужен ответ":"Ответ готов";
            if(!turn.PendingQuestion&&d.Live==""&&d.History.LastOrDefault()?.File==null)d.Add("Система","Завершено без текстового ответа.");
            advance=!turn.PendingQuestion;
            if(turn.PendingQuestion&&!lifetime.IsCancellationRequested&&!(offered&&d.PendingSurvey!=null))hooks.Finished(true);
        }
        catch(Exception ex)
        {
            if(lifetime.IsCancellationRequested)return (false,null,run.Id);
            d.Status=cancel.IsCancellationRequested?"Остановлен":"Ошибка";
            bool correcting=!d.NativeSteering&&d.Steering?.Task.IsCompletedSuccessfully==true;
            if(!correcting&&d.Direct&&d.Live==""&&d.History.LastOrDefault() is {Role:"Вы"} failed)
                d.History[^1]=failed with {ExcludeFromApi=true};
            if(d.Live!=""){d.Add(d.Agent,d.Live);d.Live="";}
            d.Add("Система",correcting?"Ответ прерван для уточнения задачи.":cancel.IsCancellationRequested?"Выполнение остановлено.":ex.Message.Short(1800));
            if(answering!=null&&!cancel.IsCancellationRequested)d.PendingSurveys=[answering,..d.PendingSurveys??[]];
            else if(queued!=null&&!cancel.IsCancellationRequested)d.PutBack(queued);
            else if(surveyReply==null&&!cancel.IsCancellationRequested&&d.Draft==""&&d.Attachment==null){d.Draft=prompt;d.SetImages(images);}
        }
        finally
        {
            var unconfirmed=d.EndInput();
            var answered=DateTime.Now;
            if(run.Enabled&&!cancel.IsCancellationRequested)run.Answer(answerStart,answered);
            run.Finish(cancel.IsCancellationRequested?"Остановлен":d.Status);
            d.ResearchRun=null;
            if(!lifetime.IsCancellationRequested)
            {
                for(int i=d.History.Count-1;i>=0&&!ReferenceEquals(d.History[i],entry);i--)
                    if(d.History[i].RunningTool)d.History[i]=d.History[i] with{RunningTool=false};
                if(d.Live!="")d.History.Add(new Entry(d.Agent,d.Live,answered){AnswerStart=answerStart});
                if(unconfirmed!=null)
                {
                    if(!d.NativeSteering&&d.PendingSurvey==null)
                        restart=!d.Direct&&d.Session==""?unconfirmed with {Text=prompt+"\n\nУточнение: "+unconfirmed.Text}:unconfirmed;
                    else
                    {
                        d.PutBack(unconfirmed);advance=false;
                        d.Add("Система","Получение уточнения не подтверждено. Оно сохранено в начале очереди. Проверьте его перед запуском.");
                    }
                }
                d.Live="";d.Stop=null;
            }
        }
        return (advance,restart,run.Id);
    }
}
