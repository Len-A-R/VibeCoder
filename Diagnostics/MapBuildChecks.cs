using System.Text.Json;
using System.Windows.Threading;
using VibeCoder.Runtime;

namespace VibeCoder;

internal static partial class SelfTest
{
    // This producer cannot know when to send the second frame until the UI test releases it.
    sealed class GateAgent:IWorkspace,IAgent
    {
        readonly MapJobs jobs=new();
        readonly Preferences prefs=new(){Folder=App.DataDir};
        public readonly TaskCompletionSource Paused=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource Continue=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool Stopped,Done,DropReceipt;
        public List<string> Requests=[];
        string session="";
        public Task<Reply> Call(Request command,CancellationToken cancel=default)
        {
            if(command.Build!=null){session=command.Build.Session;Requests.Add(command.Build.Prompt);}
            var result=jobs.Build(command,prefs,false,false,this);
            if(DropReceipt&&command.Receipt!=null){DropReceipt=false;throw new System.Net.Http.HttpRequestException("test: lost receipt");}
            return Task.FromResult(result);
        }
        public ValueTask DisposeAsync(){jobs.Dispose();return ValueTask.CompletedTask;}
        public async Task Run(Turn t)
        {
            int seq=0;
            void Emit(string tool,object arguments)
            {
                string frame=JsonSerializer.Serialize(new{sessionId=session,commandId="s"+(++seq),sequence=seq,tool,arguments});
                t.Append(frame[..17]);t.Append(frame[17..]);t.Append("\n");
            }
            try
            {
                Emit("map_add_node",new{title="Рабочие станции",parentId="root",clientId="clients"});
                Paused.TrySetResult();await Continue.Task.WaitAsync(t.Cancel);
                Emit("map_add_nodes",new{nodes=new[]{
                    new{title="Windows",clientId="win",parentId="clients"},new{title="Linux",clientId="linux",parentId="clients"},
                    new{title="Служба устройств",clientId="server",parentId="root"}}});
                Emit("map_add_relation",new{fromId="win",toId="server",label="HTTPS"});
                Emit("map_progress",new{text="Связь создана"});
                Done=true;
            }
            catch(OperationCanceledException){Stopped=true;throw;}
        }
    }

    static async Task CheckAttachedBoard(MainWindow w,CancellationToken token)
    {
        var project=Directory.CreateDirectory(Path.Combine(App.DataDir,"Attachment")).FullName;
        w.Switch(project);
        var page=w.Add(new PageState{Agent="Codex",Kind=Kind.Chat,Folder=project,Title="План внедрения"});
        w.Arrange([page],false);
        var chat=(ChatPane)w.Dock.ActiveContent;
        var board=await MapAttachment.Create(w.BoardService(project),"Карта клиента");
        var target=new MapAttachment(board);
        chat.AttachMap(target);
        var pane=await target.Open(id=>w.OpenFromChat(page,id,0));
        await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
        Check(pane.BuildKey==board.Id&&chat.IsVisible&&pane.IsVisible,"attached board opens beside the current chat");
        Check(ReferenceEquals(pane,await target.Open(id=>w.OpenFromChat(page,id,0))),"an open map tab is reused");
        await Capture(w,"stage7-attached");
        await using var producer=new GateAgent();pane.BuildService=producer;
        var work=pane.RunBuild(new(new("Claude","",false),"Построй"));
        await producer.Paused.Task.WaitAsync(TimeSpan.FromSeconds(10),token);
        var read=await w.BoardService(project).Call(new("board-open",BoardId:board.Id));
        Check(read.Map?.Parents.Count==1&&!work.IsCompleted,"first increment saved in project board");
        var queue=pane.ActiveRun!.Queue;
        queue.Change("enqueue",text:"A");queue.Change("enqueue",text:"B");
        queue.Change("up",queue.Items[1].Id);queue.Change("remove",queue.Items[1].Id);
        Check(queue.Items.Single().Text=="B","reorder and remove queued tasks");
        producer.DropReceipt=true;
        producer.Continue.TrySetResult();await work;
        Check(producer.Requests.SequenceEqual(new[]{"Построй","B"})&&!producer.DropReceipt,"reconnect and run queued request exactly once");
        Check((await w.BoardService(project).Call(new("board-open",BoardId:board.Id))).Map?.Links.Count==2,"project map persists all increments");
        chat.AttachMap(null);
    }
    static async Task MapBuildChecks(MainWindow w,CancellationToken token)
    {
        var path=Directory.CreateDirectory(Path.Combine(App.DataDir,"StreamTest")).FullName;
        var map=AnswerMap.Project("Архитектура",[],[]);
        w.Pref.Dark=false;w.ApplyTheme();
        using(var db=new Store(path))
        {
            MapState state=new();
            var scene=new AnswerMapScene(map,state,true,edit=>Task.FromResult(state=AnswerMaps.Save(db,"stream",map,edit)));
            await using var producer=new GateAgent();
            var pane=new AnswerMapPane(scene,()=>false,key=>(Brush)w.FindResource(key),_=>new TextBlock(),_=>{},null)
                {BuildService=producer,BuildKey="stream"};
            pane.Configure(null,null,()=>new("Codex","",false),null);
            var host=new Window{Owner=w,Width=1120,Height=760,Content=new Border{Child=pane},ShowInTaskbar=false};
            host.Show();await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
            pane.BuildSetup(seed:"Построй карту архитектуры приложения.");await Capture(host,"stage7-setup");pane.CloseOverlay();
            var task=new MapTask(new("Codex","",false),"Построй карту");
            var drawn=new HashSet<int>();scene.Painted=id=>drawn.Add(id);
            var run=pane.RunBuild(task);
            await producer.Paused.Task.WaitAsync(TimeSpan.FromSeconds(10),token);
            await Capture(host,"stage7-first");
            Check(!producer.Done&&!run.IsCompleted&&scene.Map.Nodes.Count==2&&scene.Visible(1)&&scene.Map.Nodes[1].Title=="Рабочие станции",
                "first node in live scene before second frame");
            var pos=scene.Position(1);
            Check(pos.X>0&&pos.X<scene.ViewWidth&&pos.Y>0&&pos.Y<scene.ViewHeight&&scene.Hit(pos.X,pos.Y)==1&&
                drawn.Contains(1)&&AnswerMaps.Load(db,"stream",map).Parents.Count==1,"first topic painted and durable while producer is blocked");
            Check(scene.AgentNode==1&&scene.Selected!=1,"agent pointer is separate from the user selection");
            pane.PauseBuild();producer.Continue.TrySetResult();await Task.Delay(250,token);
            Check(state.Parents.Count==1&&!run.IsCompleted,"pause holds the next tool before the commit");
            scene.Pan(25,0);scene.Select(0);
            Check(scene.FollowingHeld,"manual pan suspends camera follow");
            await Capture(host,"stage7-paused");
            scene.FollowAgent(WatchMode.Branch);
            Check(!scene.FollowingHeld&&scene.Watch==WatchMode.Branch,"resume camera on current branch");
            pane.PauseBuild();
            var report=await run.WaitAsync(TimeSpan.FromSeconds(10),token);
            Check(producer.Done&&report.Contains("Связь создана")&&scene.State.Links.Count==1&&scene.Selected==0,
                "second frame and relation committed, user selection retained");
            Check(scene.AgentNode==-1,"cursor released on completion");
            scene.Frame();await Capture(host,"stage7-built");
            await using var stopped=new GateAgent();pane.BuildService=stopped;
            var partial=pane.RunBuild(task);
            await Task.WhenAny(stopped.Paused.Task,partial).WaitAsync(TimeSpan.FromSeconds(10),token);
            if(partial.IsCompleted)throw new IOException(await partial);
            pane.StopBuild();await partial;
            await WaitForRepo(()=>stopped.Stopped,"stop cancels the real producer",token);
            Check(scene.State.Parents.Count==5&&pane.Building==null,"stop preserves only committed nodes");
            host.Close();
        }
        await CheckAttachedBoard(w,token);
        using var reopened=new Store(path);
        var persisted=AnswerMaps.Load(reopened,"stream",map);
        Check(persisted.Parents.Count==5&&persisted.Links.Count==1,"restart restores the partial map from SQLite");
    }
}
