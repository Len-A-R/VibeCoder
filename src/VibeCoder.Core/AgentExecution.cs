namespace VibeCoder;

internal sealed record AgentHooks(
    Func<string,bool> Approve,
    Func<AgentQuestion[],Task<Dictionary<string,string[]>?>> Ask,
    Action Persist,
    Action<bool> Finished,
    Action<string> Notify,
    Action MissingKey);

internal static class AgentExecution
{
    static IAgent Create(PageState page)=>page.Direct?new Api():page.Agent switch
    {
        "Codex"=>new Codex(),"Claude"=>new Claude(),"Kimi"=>new Kimi(),
        _=>throw new NotSupportedException("Агент не поддерживается.")
    };

    internal static async Task Run(PageState d,Preferences prefs,AgentHooks hooks,
        CancellationToken lifetime,IAgent? testAgent=null,string? surveyReply=null)
    {
        if(d.Busy||surveyReply==null&&string.IsNullOrWhiteSpace(d.Draft)&&d.Attachment==null)return;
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
        var answering=surveyReply!=null?d.PendingSurvey:null;
        var prompt=surveyReply??d.Draft.Trim();
        var context=d.MainChat!=null?SideContext.Capture(d):null;
        var input=context!=null&&!d.Direct?context.WithPrompt(prompt):prompt;
        if(d.Title=="Новый диалог")d.Title=prompt==""?d.Attachment!.Name:prompt.ReplaceLineEndings(" ").Short(64);
        var images=surveyReply==null?d.DraftImages:[];
        if(surveyReply==null){d.Draft="";d.SetImages([]);}
        if(answering!=null)AsyncQuestions.Remove(d,answering);
        d.Live="";d.Busy=true;d.Activity="Подключение…";d.Status="Работает";
        var entry=new Entry("Вы",prompt,DateTime.Now,File:images.FirstOrDefault()){ExtraImages=images.Length>1?images[1..]:null};
        d.History.Add(entry);d.Refresh();hooks.Persist();
        using var cancel=CancellationTokenSource.CreateLinkedTokenSource(lifetime);d.Stop=cancel;
        bool offered=false;
        try
        {
            var handler=testAgent??Create(d);
            var turn=new Turn(d,prefs.ForFolder(d.Folder),input,cancel.Token,hooks.Approve,
                id=>{if(!lifetime.IsCancellationRequested){d.Session=id;hooks.Persist();}})
            {
                Image=entry.File,ExtraImages=entry.ExtraImages,Context=context,Ask=hooks.Ask,
                Offered=()=>{offered=true;hooks.Persist();hooks.Finished(true);}
            };
            await handler.Run(turn);
            cancel.Token.ThrowIfCancellationRequested();
            if(context!=null&&!d.Direct&&d.Session!="")d.SharedEntries=context.End;
            // Text-only clients can ask for input in the final reply instead of emitting a tool request.
            if(d.PendingSurvey!=null||d.Live.TrimEnd().EndsWith('?'))turn.PendingQuestion=true;
            d.Status=turn.PendingQuestion?"Нужен ответ":"Ответ готов";
            if(!turn.PendingQuestion&&d.Live==""&&d.History.LastOrDefault()?.File==null)d.Add("Система","Завершено без текстового ответа.");
            if(!lifetime.IsCancellationRequested&&!(offered&&d.PendingSurvey!=null))hooks.Finished(turn.PendingQuestion);
        }
        catch(Exception ex)
        {
            if(lifetime.IsCancellationRequested)return;
            d.Status=cancel.IsCancellationRequested?"Остановлен":"Ошибка";
            if(d.Direct&&d.Live==""&&d.History.LastOrDefault() is {Role:"Вы"} failed)
                d.History[^1]=failed with {ExcludeFromApi=true};
            if(d.Live!=""){d.Add(d.Agent,d.Live);d.Live="";}
            d.Add("Система",cancel.IsCancellationRequested?"Выполнение остановлено.":ex.Message.Short(1800));
            if(answering!=null&&!cancel.IsCancellationRequested)d.PendingSurveys=[answering,..d.PendingSurveys??[]];
            else if(surveyReply==null&&!cancel.IsCancellationRequested&&d.Draft==""&&d.Attachment==null){d.Draft=prompt;d.SetImages(images);}
        }
        finally
        {
            if(!lifetime.IsCancellationRequested)
            {
                if(d.Live!="")d.Add(d.Agent,d.Live);
                d.Live="";d.Busy=false;d.Activity="";d.Stop=null;hooks.Persist();
                hooks.Notify(d.Agent+"  ·  "+d.Status+"  ·  "+d.Title);
            }
        }
    }
}
