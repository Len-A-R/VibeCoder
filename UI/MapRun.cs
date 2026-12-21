using VibeCoder.Runtime;
#if !WINDOWS
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
#endif

namespace VibeCoder;

internal sealed partial class MapRun(MapTask task,MapState initial)
{
    internal readonly Guid Id=Guid.NewGuid();
    internal readonly CancellationTokenSource Stop=new();
    internal readonly MapRunQueue Queue=new();
    internal MapTask TaskSpec=task;
    internal MapState? Before=initial;
    internal int LastRevision=initial.Revision;
    internal bool Paused,Reconnecting,Interrupted,Failed,Finished;
    internal string Guidance="",Status="Ожидание первой команды",Report="";
    internal int Nodes,Links,Bindings,Operations;
    internal Action? Refresh;
    internal MapCommandSession? Dispatcher;
    internal void Pause(){Paused=!Paused;Refresh?.Invoke();}
    internal void Cancel(){if(!Finished)Stop.Cancel();}
}

internal sealed partial class AnswerMapPane
{
    readonly List<MapRun> runs=[];
    internal MapRun? ActiveRun=>tracking is {Finished:false}?tracking:runs.LastOrDefault(r=>!r.Finished);
    internal CancellationTokenSource? Building=>ActiveRun?.Stop;
    internal void StopBuild()=>ActiveRun?.Cancel();
    internal void PauseBuild()=>ActiveRun?.Pause();
    readonly SemaphoreSlim commitGate=new(1,1);
    internal async Task<string> RunBuild(MapTask task,bool replace=false)
    {
        if(BuildService==null||!Scene.Writable||Scene.Saving)return "Построение недоступно.";
        if(ActiveCount>=4||replace&&ActiveCount>0||runs.Any(r=>!r.Finished&&r.Exclusive))
            return "До четырёх агентов на карте. Перестроение запускается отдельно.";
        var run=new MapRun(task,Scene.State);
        run.Slot=Enumerable.Range(0,4).First(i=>!runs.Any(r=>!r.Finished&&r.Slot==i));run.Exclusive=replace;
        runs.Add(run);Publish();sheetEditor?.ActivityChanged();
        string? scopeKey=task.Scope==0?null:Scene.State.Identity(task.Scope);
        foreach(var old in runs.Where(r=>r.Finished&&!r.PendingReview).Reverse().Skip(8).ToArray())runs.Remove(old);
        try
        {
            do
            {
                run.TaskId=Guid.NewGuid();
                run.Before=Scene.State;run.LastRevision=Scene.State.Revision;
                run.Operations=run.Nodes=run.Links=run.Bindings=0;
                run.Report=await RunOne(run,run.TaskSpec,replace);
                if(run.PendingReview||run.Stop.IsCancellationRequested||run.Failed||run.Queue.Take() is not {} next)break;
                int scope=scopeKey==null?0:Scene.Map.Nodes.FindIndex(n=>!n.Omitted&&Scene.State.Identity(n.Id)==scopeKey);
                if(scope<0)
                {
                    run.Failed=true;run.Report="Область задачи удалена. Выберите ветвь заново.";ShowBuildResult(run.Report,true);break;
                }
                run.TaskSpec=run.TaskSpec with{Prompt=next,Scope=scope,Context=(run.TaskSpec.Prompt.Short(4000)+"\n"+run.Report.Short(2000))};
                replace=false;
            }while(true);
        }
        finally
        {
            run.Finished=true;run.Refresh=null;sheetEditor?.ActivityChanged();
            run.Dispatcher?.ReleaseBuffers();
            if(run.Dispatcher?.FailedCommand==null)run.Dispatcher=null;
            run.TaskSpec=run.TaskSpec with{Materials=null,Context=""};
            run.Before=null;
            run.Stop.Dispose();run.Queue.Dispose();
            Scene.RemovePointer(run.Id);run.Panel=null;
            if(ActiveRun is {} remaining)
            {
                if(tracking==run)WatchRun(remaining,remaining.TaskSpec.Follow);
                else ShowRuns();
            }
            else{tracking=null;Scene.EndAgent();}
        }
        if(ActiveCount>0)return run.Report;
        if(run.PendingReview)
        {
            ShowBuildResult("Предложения готовы. Карта не изменена.");
            buildBar.Children.Add(Tool("Рассмотреть","Проверить изменения",()=>ReviewWork(run),true));
            if(!Blocked)ReviewWork(run);
        }
        else if(run.Interrupted||run.Failed||run.Dispatcher?.FailedCommand!=null)
            buildBar.Children.Add(Tool("Действия с результатом…","Продолжить, отменить или сохранить копию",()=>ResultOptions(run)));
        return run.Report;
    }

    void RunInputs(MapRun run)
    {
        var form=Sheet("Задача · "+run.TaskSpec.Engine.Agent,460);
        form.Children.Add(Label(run.TaskSpec.Prompt.Short(260),"Ink"));
        string scope=string.Join(", ",Scene.Selection.Where(Scene.Valid).Take(12).Select(i=>
            Scene.Map.Nodes[i].Title.Short(48)+" ["+(Scene.State.AgentKeys.GetValueOrDefault(i)??"n"+i)+"]"));
        if(scope!="")form.Children.Add(Label("Выделено · "+scope));
        var input=Input("Уточнение или следующий запрос","",15000);
        input.Height=86;input.AcceptsReturn=true;input.TextWrapping=TextWrapping.Wrap;
        var error=Label("","Error");
        form.Children.Add(input);form.Children.Add(error);
        void Change(string action,string id="",string text="")
        {
            if(run.Finished){error.Text="Задача завершилась.";return;}
            string problem=run.Queue.Change(action,id,text);
            if(problem!=""){error.Text=problem;return;}
            run.Refresh?.Invoke();RunInputs(run);
        }
        string Prompt()=>((scope==""?"":"Выделено: "+scope+"\n")+(input.Text??"").Trim()).Short(15990);
        var actions=new WrapPanel();
        if(run.Question!="")form.Children.Add(Label(run.Question,"Brand",true));
        if(run.TaskSpec.Native)actions.Children.Add(Tool(run.Question!=""?"Ответить":"Уточнить","Передать с очередным ответом инструмента",()=>{
            if(run.Finished||string.IsNullOrWhiteSpace(input.Text))return;
            run.Clarify(Prompt());
            run.Refresh?.Invoke();CloseOverlay();
        },true));
        actions.Children.Add(Tool("В очередь","Запустить следующий запрос после завершения",()=>{
            if(!string.IsNullOrWhiteSpace(input.Text))Change("enqueue",text:Prompt());
        }));
        form.Children.Add(actions);
        form.Children.Add(Label(run.Dispatcher?.NativeCorrection==true?"Codex получит уточнение в активном запросе. Очередь расходует токены.":run.TaskSpec.Native?"Уточнение передаётся при следующем вызове инструмента. Запросы в очереди запускаются автоматически и расходуют токены.":
            "В JSON Lines нет обратного канала. Уточнение можно отправить следующим запросом с контекстом карты."));
        foreach(var item in run.Queue.Items)
            form.Children.Add(Columns((Label(item.Text.Short(90),"Ink"),1),
                (Tool("↑","Выше",()=>Change("up",item.Id)),0),(Tool("↓","Ниже",()=>Change("down",item.Id)),0),
                (Tool("×","Убрать из очереди",()=>Change("remove",item.Id)),0)));
        input.Focus();
    }
    void ResultOptions(MapRun run)
    {
        var form=Sheet("Результат задачи",430);
        var error=Label("","Error");
        form.Children.Add(Label(run.Report.Short(200),"Ink"));
        form.Children.Add(Tool("Оставить на карте","Оставить сохранённые изменения",CloseOverlay));
        form.Children.Add(Tool("Сохранить отдельную карту","Создать копию результата",()=>_=SaveCopy(),true));
        form.Children.Add(Tool("Отменить правки задачи","Вернуть карту без этой задачи",()=>_=RollBack()));
        if(run.Dispatcher?.Conflict is {} conflict&&run.Dispatcher.FailedCommand?.Tool=="map_update_node")
        {
            form.Children.Add(Label("Конфликт · "+conflict.Original,"Ink",true));
            if(conflict.Note!="")form.Children.Add(Label(conflict.Note.Short(260)));
            var name=Input("Итоговое название",conflict.Title??conflict.Original,8000);
            var note=Input("Итоговый комментарий",conflict.Comment??conflict.Note,4000);
            if(conflict.Title!=null)form.Children.Add(name);
            if(conflict.Comment!=null){note.AcceptsReturn=true;note.Height=90;form.Children.Add(note);}
            form.Children.Add(Tool("Оставить мою правку","Закрыть без изменений",CloseOverlay));
            form.Children.Add(Tool("Применить итог","Проверить и сохранить выбранные значения",async ()=>{
                try
                {
                    var r=await run.Dispatcher.ResolveConflict(conflict,name.Text??"",note.Text??"",default);
                    if(r.Success)CloseOverlay();else error.Text=r.Error?.Message;
                }
                catch(Exception e){error.Text=e.Message.Short(180);}
            },true));
        }
        else if(run.Dispatcher?.FailedCommand is {} failed)
            form.Children.Add(Tool("Повторить · "+failed.Tool,"Повторить неуспешную операцию без запроса к модели",()=>_=Retry()));
        form.Children.Add(Tool("Продолжить…","Открыть задачу с прежним запросом",()=>{
            CloseOverlay();BuildSetup("Продолжить построение",run.TaskSpec.Prompt);
        }));
        foreach(var item in run.Queue.Items)form.Children.Add(Tool(item.Text.Short(50),"Продолжить с этим запросом",()=>{
            CloseOverlay();BuildSetup("Из очереди",item.Text);
        }));
        form.Children.Add(error);
        async Task SaveCopy()
        {
            if(importDocument==null){error.Text="Недоступно в этой карте.";return;}
            try{await importDocument(MapDocument.Capture(Scene.Map,Scene.State,"Копия · "+Scene.Map.Nodes[0].Title.Short(72)));CloseOverlay();}
            catch(Exception e){error.Text=e.Message.Short(180);}
        }
        async Task RollBack()
        {
            try
            {
                await ApplyChanges(run.Plan.Steps.Where(op=>op.Author.TaskId==run.TaskId.ToString("N")),true);CloseOverlay();
            }
            catch(Exception e){error.Text=e.Message.Short(200);}
        }
        async Task Retry()
        {
            try
            {
                var response=await run.Dispatcher!.Retry(default);
                if(response.Success)CloseOverlay();else error.Text=response.Error?.Message;
            }
            catch(Exception ex){error.Text=ex.Message.Short(150);}
        }
    }
}
