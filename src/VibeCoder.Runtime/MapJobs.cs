namespace VibeCoder.Runtime;

// The desktop relay serves one call at a time. Never hold it while waiting for an LLM.
// Dispatch is serialized on the UI thread or by WorkspaceService.gate.
public sealed class MapJobs:IDisposable
{
    sealed record Job(string Id,string Chat,string Key,CancellationTokenSource Stop,Task<Reply> Result);
    Job? current;

    public Reply Handle(Store store,PageState chat,Entry[] history,Request request,Preferences settings,
        bool observer,bool mobile=false,IAgent? testAgent=null)
    {
        if(observer||request.Rights is {Observer:true}||request.Rights is {Edit:false}&&chat.Access!=AgentAccess.ReadOnly)
            return new(Error:"Недостаточно прав для запуска анализа.");
        if(request.Action is "map-poll" or "map-stop")
        {
            if(current is not {} job||job.Chat!=chat.Id||job.Key!=request.Text||job.Id!=request.QuestionId)
                return new(Error:"Анализ завершён или отменён.");
            if(request.Action=="map-stop"){Dispose();return new();}
            if(!job.Result.IsCompleted)return new(job.Id);
            var reply=job.Result.Result;
            Dispose();return reply;
        }
        var engine=MapEngine.For(chat);
        if(request.Action!="map-analyze"||!request.Accept||engine!=new MapEngine(request.Agent,request.Model,request.Direct))
            return new(Error:"Подтвердите анализ с текущей моделью диалога.");
        if(!engine.Direct&&mobile)return new(Error:"Для запуска CLI подключите компьютер.");
        if(current is {Result.IsCompleted:false})return new(Error:"Анализ уже выполняется. Дождитесь его завершения.");
        try
        {
            var map=AnswerMaps.Resolve(chat,history,request);
            var state=AnswerMaps.Load(store,chat.Id,map);
            Dispose();
            var stop=new CancellationTokenSource();
            async Task<Reply> Analyze()
            {
                try{return new(Suggestions:await MapAnalysis.Analyze(map,state,engine,settings,stop.Token,testAgent).ConfigureAwait(false));}
                catch(OperationCanceledException){return new(Error:"Анализ отменён.");}
                catch(IOException ex){return new(Error:ex.Message.Short());}
                catch(Exception){return new(Error:"Анализ недоступен. Проверьте настройки агента.");}
            }
            current=new(Guid.NewGuid().ToString("N"),chat.Id,map.Key,stop,Analyze());
            return new(current.Id);
        }
        catch(IOException ex){return new(Error:ex.Message);}
    }

    public void Dispose()
    {
        if(current is not {} job)return;
        current=null;
        job.Stop.Cancel();job.Stop.Dispose();
    }

    public static async Task<MapSuggestion[]> RequestSuggestions(IWorkspace service,string chat,AnswerMap map,MapEngine engine,CancellationToken cancel)
    {
        var request=new Request("map-analyze",Id:chat,Text:map.Key,MapKeys:map.Keys,Agent:engine.Agent,
            Model:engine.Model,Direct:engine.Direct,Accept:true);
        var started=await service.Call(request,cancel);
        if(started.Error!="")throw new IOException(started.Error);
        if(started.Id=="")throw new IOException("Обновите VibeCoder на компьютере для анализа карты.");
        var poll=new Request("map-poll",Id:chat,Text:map.Key,QuestionId:started.Id);
        try
        {
            while(true)
            {
                await Task.Delay(750,cancel);
                var result=await service.Call(poll,cancel);
                if(result.Error!="")throw new IOException(result.Error);
                if(result.Suggestions!=null)return result.Suggestions;
                if(result.Id!=started.Id)throw new IOException("Анализ завершился без результата.");
            }
        }
        catch
        {
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(3));
            try{await service.Call(poll with {Action="map-stop"},timeout.Token);}catch(Exception){}
            throw;
        }
    }
}
