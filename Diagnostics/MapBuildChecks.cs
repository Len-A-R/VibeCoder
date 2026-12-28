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
        public bool Stopped,Done,DropReceipt,Ask,ExpectCorrection;
        public string Correction="";
        public List<string> Requests=[];
        public string[] Tools=[];
        string session="";
        public Task<Reply> Call(Request command,CancellationToken cancel=default)
        {
            if(command.Action=="map-files")return ProjectFiles.Read(prefs.Folder,command,true,cancel);
            if(command.Build!=null){session=command.Build.Session;Requests.Add(command.Build.Prompt);Tools=command.Build.Tools;}
            var result=jobs.Build(command,prefs,false,false,this);
            if(DropReceipt&&command.Receipt!=null){DropReceipt=false;throw new System.Net.Http.HttpRequestException("test: lost receipt");}
            return Task.FromResult(result);
        }
        public ValueTask DisposeAsync(){jobs.Dispose();return ValueTask.CompletedTask;}
        public async Task Run(Turn t)
        {
            t.MapUsage?.Invoke(100);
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
                if(ExpectCorrection)
                {
                    Correction=(await t.Doc.Steering!.Task.WaitAsync(t.Cancel)).Text;
                    t.Doc.AcceptCorrection();
                }
                if(Ask)Emit("map_ask_user",new{text="Добавить сервер?"});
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
        pane.BuildSetup(seed:"Изучи модуль Supply и построй карту взаимодействия компонентов.");
        await Capture(w,"map-project-setup");
        var access=Descendants<ComboBox>(pane).Single(c=>c.SelectedItem?.ToString()=="Чтение проекта");
        access.SelectedIndex=1;await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
        Check(Descendants<TextBox>(pane).Any(b=>System.Windows.Automation.AutomationProperties.GetName(b)=="Каталоги проекта"&&b.IsVisible),
            "project access defaults to reading and exposes folder limit");
        pane.CloseOverlay();
        await using var producer=new GateAgent();pane.BuildService=producer;
        var work=pane.BuildFromChat(new(new("Claude","",false),"Построй"));
        await producer.Paused.Task.WaitAsync(TimeSpan.FromSeconds(10),token);
        var read=await w.BoardService(project).Call(new("board-open",BoardId:board.Id));
        Check(producer.Tools.Contains("map_project_search")&&producer.Tools.Contains("map_project_read")&&producer.Tools.Contains("map_bind_code"),
            "chat-attached map automatically receives project tools and code binding");
        Check(read.Map?.Parents.Count==1&&!work.IsCompleted,"first increment saved in project board");
        var queue=pane.ActiveRun!.Queue;
        queue.Change("enqueue",text:"A");queue.Change("enqueue",text:"B");
        queue.Change("up",queue.Items[1].Id);queue.Change("remove",queue.Items[1].Id);
        Check(queue.Items.Single().Text=="B","reorder and remove queued tasks");
        producer.DropReceipt=true;
        producer.Continue.TrySetResult();await work;
        Check(producer.Requests.SequenceEqual(new[]{"Построй","B"})&&!producer.DropReceipt,"reconnect and run queued request exactly once");
        Check((await w.BoardService(project).Call(new("board-open",BoardId:board.Id))).Map?.Links.Count==2,"project map persists all increments");
        var log=await pane.LoadOperations!();
        Check(log.Length==6&&log.GroupBy(op=>op.Author.TaskId).Count()==2,"one audit group per queued task");
        Check((await w.BoardService(project).Call(new("board-versions",BoardId:board.Id))).Versions!.Length==2,"one full checkpoint per task");
        await pane.ActivityHistory();await Capture(w,"stage7-history");pane.CloseOverlay();
        await pane.Scene.Edit(new("create",0,Style:new("Ручная тема")));
        pane.Dismiss(); // close the new topic’s inline editor
        var group=log.GroupBy(op=>op.Author.TaskId).Last().ToArray();
        await pane.ApplyChanges(group,true);
        Check(pane.Scene.Map.Nodes.Any(n=>n.Title=="Ручная тема")&&pane.Scene.State.Parents.Count==5,"rollback one agent task leaves user and other group");
        await pane.ApplyChanges(group,false);
        Check(pane.Scene.State.Parents.Count==9,"repeat a group of edits");
        chat.AttachMap(null);
    }
    static async Task CheckParallelMaps(MainWindow w,CancellationToken token)
    {
        var map=new AnswerMap("# Платформа\n## Клиент\n## Сервер",DateTime.UnixEpoch,"Codex");
        MapState state=new();
        var scene=new AnswerMapScene(map,state,true,edit=>Task.FromResult(state=map.Apply(state,edit)));
        var pane=new AnswerMapPane(scene,()=>false,key=>(Brush)w.FindResource(key),_=>new TextBlock(),_=>{},null){BuildKey="parallel"};
        var host=new Window{Owner=w,Width=1100,Height=760,Content=new Border{Child=pane},ShowInTaskbar=false};
        host.Show();host.UpdateLayout();
        await using var a=new GateAgent{ExpectCorrection=true};await using var b=new GateAgent();
        pane.BuildService=a;
        var first=pane.RunBuild(new(new("Codex","",false),"Клиент",Scope:1));
        await a.Paused.Task.WaitAsync(TimeSpan.FromSeconds(10),token);
        var client=pane.ActiveRun!;client.Pause();
        pane.BuildService=b;
        var second=pane.RunBuild(new(new("Claude","",false),"Сервер",Scope:2));
        await b.Paused.Task.WaitAsync(TimeSpan.FromSeconds(10),token);
        Check(pane.ActiveCount==2&&scene.PointerCount==2&&state.Parents.SequenceEqual([1,2]),"two agents, separate sessions, scopes and pointers");
        pane.FollowRun(client);Check(scene.AgentNode==3&&client.Usage==100,"switch camera and show reported usage");
        await Capture(host,"stage7-parallel");
        b.Continue.TrySetResult();await second.WaitAsync(TimeSpan.FromSeconds(12),token);
        Check(state.Parents.Count==5&&!first.IsCompleted,"one agent continues while another is paused");
        client.Clarify("Только клиент");client.Pause();a.Continue.TrySetResult();await first.WaitAsync(TimeSpan.FromSeconds(12),token);
        Check(a.Correction=="Только клиент"&&client.Guidance=="","active Codex correction acknowledged once");
        Check(state.Parents.Count==8&&state.Links.Count==2&&scene.PointerCount==0,"parallel edits merge and resources released");
        await using var limited=new GateAgent();pane.BuildService=limited;
        var report=await pane.RunBuild(new(new("Kimi","",false),"Лимит",Budget:50));
        Check(report.Contains("лимит")&&state.Parents.Count==8,"token budget stops the next operation");
        host.Close();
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
            await using var draft=new GateAgent();pane.BuildService=draft;
            draft.Continue.TrySetResult();
            var proposal=pane.RunBuild(task with{Propose=true});
            await proposal.WaitAsync(TimeSpan.FromSeconds(8),token);
            Check(state.Parents.Count==5&&pane.PendingPlan is {Steps.Count:3},"proposals run in a separate document");
            var plan=pane.PendingPlan!;
            plan.Include(0,false);
            Check(plan.Included.Count==0,"reject dependent proposals");
            plan.Include(2,true);
            Check(plan.Included.Count==3,"select required parents when accepting dependent link");
            await Capture(host,"stage7-review");
            var accept=Descendants<Button>(pane).Single(b=>System.Windows.Automation.AutomationProperties.GetName(b)=="Сохранить одной правкой");
            accept.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitForRepo(()=>pane.PendingPlan==null&&state.Parents.Count==9,"accept dependency chain in a single edit",token);
            await scene.Undo();Check(state.Parents.Count==5,"one undo restores the state before accepting proposals");
            host.Close();
        }
        await CheckParallelMaps(w,token);
        await CheckAttachedBoard(w,token);
        await ResearchChecks(w,token);
        using var reopened=new Store(path);
        var persisted=AnswerMaps.Load(reopened,"stream",map);
        Check(persisted.Parents.Count==5&&persisted.Links.Count==1,"restart restores the partial map from SQLite");
    }
}
