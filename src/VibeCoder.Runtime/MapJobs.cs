namespace VibeCoder.Runtime;

// The desktop relay serves one call at a time. Never hold it while waiting for an LLM.
// Dispatch is serialized on the UI thread or by WorkspaceService.gate.
public sealed partial class MapJobs:IDisposable
{
    sealed record Job(string Id,string Chat,string Key,CancellationTokenSource Stop,Task<Reply> Result);
    Job? current;
    // Keep an already completed response long enough for the next poll from its device.
    readonly Dictionary<string,(Job Job,DateTime Until)> completed=[];
    void Release(Job job)
    {
        if(current==job)current=null;
        completed.Remove(job.Id);
        job.Stop.Cancel();job.Stop.Dispose();
    }

    public Reply Handle(Store store,PageState chat,Entry[] history,Request request,Preferences settings,
        bool observer,bool mobile=false,IAgent? testAgent=null,AnswerMap? board=null,MapState? boardState=null)
    {
        if(observer||request.Rights is {Observer:true}||request.Rights is {Edit:false}&&chat.Access!=AgentAccess.ReadOnly)
            return new(Error:"Недостаточно прав для запуска анализа.");
        if(request.Action is "map-poll" or "map-stop")
        {
            var job=current?.Id==request.QuestionId?current:
                request.QuestionId is {Length:32}?completed.GetValueOrDefault(request.QuestionId).Job:null;
            if(job==null||job.Chat!=chat.Id||job.Key!=request.Text)
                return new(Error:"Анализ завершён или отменён.");
            if(request.Action=="map-stop"){Release(job);return new();}
            if(!job.Result.IsCompleted)return new(job.Id);
            var reply=job.Result.Result;
            Release(job);return reply;
        }
        // The dialog decides who may ask. The agent, its connection and the model are chosen for this request.
        var engine=new MapEngine(request.Agent??"",request.Model??"",request.Direct);
        if(request.Action!="map-analyze"||!request.Accept||!engine.Fits(MapEngine.For(chat)))
            return new(Error:"Подтвердите анализ и проверьте агента и модель.");
        if(!engine.Direct&&mobile)return new(Error:"Для запуска CLI подключите компьютер.");
        if(current is {Result.IsCompleted:false})return new(Error:"Анализ уже выполняется. Дождитесь его завершения.");
        try
        {
            var map=board??AnswerMaps.Resolve(chat,history,request);
            var state=boardState??AnswerMaps.Load(store,chat.Id,map);
            if(request.MapQuestion is {} task&&(task.Revision!=state.Revision||task.Kind is not ("expand" or "explain" or "links")))
                return new(Error:"Карта изменилась или действие недоступно. Запустите анализ заново.");
            foreach(var prior in completed.Values.Where(v=>v.Until<DateTime.UtcNow).ToArray())Release(prior.Job);
            if(current!=null)
            {
                if(completed.Count>=8)Release(completed.Values.MinBy(v=>v.Until).Job);
                completed.Add(current.Id,(current,DateTime.UtcNow.AddMinutes(2)));
            }
            var stop=new CancellationTokenSource();
            string address=board==null?MapConversation.Address(map.Key,chat.Id,request.Rights):
                MapConversation.Address(request.BoardId,null,request.Rights);
            async Task<Reply> Analyze()
            {
                try
                {
                    if(request.MapQuestion is {Kind:"expand" or "explain"} question)
                        return new(MapResponse:await MapAnalysis.Ask(map,state,engine,question,settings,stop.Token,testAgent,address).ConfigureAwait(false));
                    return new(Suggestions:await MapAnalysis.Analyze(map,state,engine,settings,stop.Token,testAgent,address).ConfigureAwait(false));
                }
                catch(OperationCanceledException){return new(Error:"Анализ отменён.");}
                catch(IOException ex){return new(Error:ex.Message.Short());}
                catch(Exception){return new(Error:"Анализ недоступен. Проверьте настройки агента.");}
            }
            current=new(Guid.NewGuid().ToString("N"),chat.Id,request.Text,stop,Analyze());
            return new(current.Id);
        }
        catch(IOException ex){return new(Error:ex.Message);}
    }

    public void Dispose()
    {
        foreach(var job in builds.Values)job.Dispose();builds.Clear();
        if(current!=null)Release(current);
        foreach(var prior in completed.Values.ToArray())Release(prior.Job);
    }

    public static async Task<ModelInfo[]> RequestModels(IWorkspace service,MapEngine engine,CancellationToken cancel)
    {
        var reply=await service.Call(new("models",Agent:engine.Agent,Direct:engine.Direct),cancel);
        if(reply.Error!="")throw new IOException(reply.Error);
        return reply.Models??[];
    }

    public static async Task<MapSuggestion[]> RequestSuggestions(IWorkspace service,string chat,AnswerMap map,MapEngine engine,CancellationToken cancel,BoardView? board=null,int? revision=null)
    {
        var reply=await RequestAnalysis(service,chat,map,engine,cancel,board,revision.HasValue?new("links",0,revision.Value):null);
        return reply.Suggestions??throw new IOException("Список связей недоступен.");
    }

    public static async Task<MapResponse> RequestTopic(IWorkspace service,string chat,AnswerMap map,MapEngine engine,
        MapQuestion question,CancellationToken cancel,BoardView? board=null)
    {
        var reply=await RequestAnalysis(service,chat,map,engine,cancel,board,question);
        return reply.MapResponse??throw new IOException("Обновите приложение на компьютере для анализа узлов.");
    }

    static async Task<Reply> RequestAnalysis(IWorkspace service,string chat,AnswerMap map,MapEngine engine,
        CancellationToken cancel,BoardView? board,MapQuestion? question)
    {
        string prefix=board==null?"map-":"board-";
        var request=new Request(prefix+"analyze",Id:chat,Text:board?.Stamp??map.Key,MapKeys:board==null?map.Keys:null,
            BoardId:board?.Info.Id??"",Agent:engine.Agent,
            Model:engine.Model,Direct:engine.Direct,Accept:true,MapQuestion:question);
        var started=await service.Call(request,cancel);
        if(started.Error!="")throw new IOException(started.Error);
        if(started.Id=="")throw new IOException("Обновите VibeCoder на компьютере для анализа карты.");
        var poll=request with {Action=prefix+"poll",QuestionId=started.Id,Accept=false};
        try
        {
            while(true)
            {
                await Task.Delay(750,cancel);
                var result=await service.Call(poll,cancel);
                if(result.Error!="")throw new IOException(result.Error);
                if(result.Suggestions!=null||result.MapResponse!=null)return result;
                if(result.Id!=started.Id)throw new IOException("Анализ завершился без результата.");
            }
        }
        catch
        {
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(3));
            try{await service.Call(poll with {Action=prefix+"stop"},timeout.Token);}catch(Exception){}
            throw;
        }
    }
}
