using VibeCoder.Runtime;
#if WINDOWS
using System.Windows.Threading;
#else
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
#endif

namespace VibeCoder;

internal sealed partial class MapRun
{
    internal TaskCompletionSource<string>? Waiting;
    internal Guid QuestionId;
    internal string Question="";
    internal async Task<string> Ask(string question,CancellationToken cancel)
    {
        if(Waiting!=null)throw new IOException("Сначала ответьте на текущий вопрос.");
        var answer=Waiting=new(TaskCreationOptions.RunContinuationsAsynchronously);
        Question=MapMaterial.Clean(question.Short(800));QuestionId=Guid.NewGuid();Refresh?.Invoke();
        try{return await answer.Task.WaitAsync(cancel);}
        finally{Waiting=null;Question="";QuestionId=default;Refresh?.Invoke();}
    }
    internal void Clarify(string text)
    {
        if(Waiting!=null)Waiting.TrySetResult(text);
        else Guidance=(Guidance+"\n"+text).Trim().Short(16000);
        Refresh?.Invoke();
    }
    internal MapWorker Snapshot()=>new(Id,TaskSpec.Engine.Agent,Slot,Node,MapMaterial.Clean(Status.Short(180)),Paused,
        Nodes,Links,Bindings,Usage,QuestionId,Question);
}

internal sealed partial class AnswerMapPane
{
    internal string BuildChat="";
    readonly MapWorkFeed feed=new();
    static readonly List<WeakReference<AnswerMapPane>> liveMaps=[];
    static AnswerMapPane? Owner(string folder,string key,string chat)
    {
        liveMaps.RemoveAll(w=>!w.TryGetTarget(out _));
        if(string.IsNullOrEmpty(folder)||string.IsNullOrEmpty(key))return null;
        foreach(var weak in liveMaps)
            if(weak.TryGetTarget(out var pane)&&pane.BuildKey==key&&pane.BuildChat==chat&&
                string.Equals(pane.PresentationFolder,folder,OperatingSystem.IsWindows()?StringComparison.OrdinalIgnoreCase:StringComparison.Ordinal))
                return pane;
        return null;
    }
    void Publish()
    {
        if(string.IsNullOrEmpty(PresentationFolder)||string.IsNullOrEmpty(BuildKey))return;
        liveMaps.RemoveAll(w=>!w.TryGetTarget(out var p)||p.BuildKey==BuildKey&&p.PresentationFolder==PresentationFolder&&p.BuildChat==BuildChat);
        liveMaps.Add(new(this));
    }
    internal static Reply WorkRequest(string folder,Request request,bool observer,bool local=false)
    {
        if(request.Work is not {} query||request.Action is not ("work-watch" or "work-control"))
            return new(Error:"Недопустимый запрос.");
        var pane=Owner(folder,request.BoardId,request.Id);
        if(pane==null||!local&&(request.Rights==null||pane.PresentationFiles&&!request.Rights.Files))
            return new();
        if(request.Action=="work-control")
        {
            if(!local&&(observer||request.Rights is not {Mode:1 or 2}))return new(Error:"Нет права управления агентом.");
            var run=pane.runs.FirstOrDefault(r=>r.Id==query.Run&&!r.Finished);
            if(run==null||query.Stream!=pane.feed.Id)return new(Error:"Задача уже завершена.");
            switch(query.Action)
            {
                case "pause":if(!run.Paused)run.Pause();break;
                case "resume":if(run.Paused)run.Pause();break;
                case "stop":run.Cancel();break;
                case "clarify" when run.TaskSpec.Native&&query.Question==run.QuestionId&&query.Text is {Length:>0 and <=4000}:
                    run.Clarify(query.Text);break;
                default:return new(Error:"Команда устарела или недоступна.");
            }
        }
        return new(Feed:pane.feed.Read(query,pane.Scene.State,pane.runs.Where(r=>!r.Finished).Select(r=>r.Snapshot()).ToArray()));
    }

    readonly DispatcherTimer watchClock=new(){Interval=TimeSpan.FromSeconds(2)};
    CancellationTokenSource? watching;
    MapWatch watch=new();
    bool readingWork;
    MapWorker[] remoteAgents=[];
    Guid followRemote;
    void InstallWorkWatch()
    {
        async void Tick(object? sender,EventArgs args)
        {
            if(readingWork||watching==null||Building!=null||BuildService==null||Scene.Saving||Scene.Interacting)return;
            var ct=watching.Token;
            readingWork=true;
            try
            {
                var response=await Read(new("work-watch",Id:BuildChat,BoardId:BuildKey,
                    Work:watch with{Revision=Scene.State.Revision}),ct);
                if(ct.IsCancellationRequested||Building!=null||Scene.Saving||Scene.Interacting)return;
                if(response.Feed is {} frame&&frame.Revision>=Scene.State.Revision)
                {
                    if(frame.Stream!=watch.Stream||frame.Revision!=Scene.State.Revision)
                    {
                        if(frame.Revision>Scene.State.Revision)Scene.UpdateState(frame.Apply(Scene.Map,Scene.State));
                        watch=new(frame.Stream,frame.Sequence,frame.Revision);
                    }
                    RemotePanel(frame.Agents);
                }
                else if(response.Feed==null)RemotePanel([]);
                watchClock.Interval=TimeSpan.FromMilliseconds(remoteAgents.Length==0?2200:450);
            }
            catch(OperationCanceledException){}
            catch(Exception){watch=new();watchClock.Interval=TimeSpan.FromSeconds(3);}
            finally{readingWork=false;}
        }
        watchClock.Tick+=Tick;
        void Start()
        {
            if(watching!=null||BuildService==null)return;
            if(BuildService is not RemoteWorkspace&&Owner(PresentationFolder,BuildKey,BuildChat) is not {ActiveCount:>0})return;
            watching=new();watchClock.Start();Tick(null,EventArgs.Empty);
        }
        void Stop()
        {
            watchClock.Stop();watching?.Cancel();watching?.Dispose();watching=null;
        }
#if WINDOWS
        Loaded+=(_,_)=>Start();Unloaded+=(_,_)=>Stop();
#else
        AttachedToVisualTree+=(_,_)=>Start();DetachedFromVisualTree+=(_,_)=>Stop();
#endif
    }
    Task<Reply> Read(Request req,CancellationToken cancel)
    {
        if(BuildService is RemoteWorkspace remote)return remote.Call(req,cancel);
        if(Owner(PresentationFolder,BuildKey,BuildChat)==this)return Task.FromResult(new Reply());
        return Task.FromResult(WorkRequest(PresentationFolder,req,false,true));
    }
    void RemotePanel(MapWorker[] agents)
    {
        if(remoteAgents.SequenceEqual(agents))return;
        foreach(var old in remoteAgents)Scene.RemovePointer(old.Id);
        remoteAgents=agents;
        if(agents.Length==0)
        {
            if(followRemote!=default)Scene.EndAgent();
            followRemote=default;CloseReport();return;
        }
        buildBar.Children.Clear();Show(activityBox,true);
        foreach(var worker in agents)
        {
            Scene.Pointer(worker.Id,worker.Node,worker.Agent,worker.Slot);
            if(worker.Id==followRemote&&!Scene.FollowingHeld&&worker.Node>=0)
                Scene.Observe(new("map_highlight",worker.Node));
            var row=new WrapPanel();
            row.Children.Add(Tool(worker.Agent+" · "+worker.Nodes+" тем",worker.Message,()=>{
                followRemote=worker.Id;Scene.Track(worker.Id,worker.Agent,worker.Slot,WatchMode.Follow);
                if(worker.Node>=0)Scene.Observe(new("map_highlight",worker.Node));
            },worker.Id==followRemote));
            if(Scene.Writable)
            {
                row.Children.Add(Tool(worker.Paused?"▶":"Ⅱ","Пауза или продолжение",()=>_=ControlWork(worker,worker.Paused?"resume":"pause")));
                row.Children.Add(Tool("Стоп","Остановить задачу",()=>_=ControlWork(worker,"stop")));
                row.Children.Add(Tool(worker.Question==""?"Уточнить":"Ответить","Уточнить задачу",()=>{
                    if(Blocked)return;
                    var form=Sheet("Связь с агентом",400);
                    form.Children.Add(Label(worker.Question==""?worker.Message:worker.Question,"Ink"));
                    var text=Input("Ответ или уточнение","",4000);
                    form.Children.Add(text);
                    form.Children.Add(Tool("Отправить","Ответить агенту",()=>{
                        if(string.IsNullOrWhiteSpace(text.Text))return;
                        CloseOverlay();_=ControlWork(worker,"clarify",text.Text);
                    },true));
                }));
            }
            buildBar.Children.Add(row);
            buildBar.Children.Add(Label((worker.Question==""?worker.Message:worker.Question)+
                $" · +{worker.Links} связей · +{worker.Bindings} привязок"));
        }
    }
    async Task ControlWork(MapWorker worker,string action,string text="")
    {
        try
        {
            var result=await Read(new("work-control",Id:BuildChat,BoardId:BuildKey,Work:watch with{
                Run=worker.Id,Action=action,Text=text,Question=worker.QuestionId,Revision=Scene.State.Revision}),watching?.Token??default);
            if(result.Error!="")throw new IOException(result.Error);
            RemotePanel(result.Feed?.Agents??[]);
        }
        catch(OperationCanceledException){}
        catch(Exception e){if(!Blocked)Sheet("Управление задачей",380).Children.Add(Label(e.Message.Short(180),"Error"));}
    }
}
