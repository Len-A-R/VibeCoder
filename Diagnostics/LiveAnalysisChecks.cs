using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Threading;
using VibeCoder.Runtime;

namespace VibeCoder;

internal static partial class SelfTest
{
    sealed class ResearchPeer:IAnalysisPeer
    {
        internal readonly TaskCompletionSource Paused=new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource Release=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task Run(Turn turn)=>throw new Exception("MCP отсутствует.");
        public async Task Run(Turn turn,MapNative tools)
        {
            int seq=0;
            async Task Emit(object item)
            {
                var response=await tools.Invoke("call"+(++seq),"map_analysis",JsonSerializer.SerializeToNode(item)!.AsObject(),turn.Cancel);
                if(!response.Success)throw new IOException(response.Error?.Message);
            }
            turn.Append("Сверяю требование с исходниками и результатом проверки.");
            await Emit(new{id="task",kind="source",title="DEMO-42",type="jira",target="DEMO-42"});
            await Emit(new{id="rule",kind="fact",title="Правило требует учитывать ИГК",targets=new[]{"task"}});
            Paused.TrySetResult();await Release.Task.WaitAsync(turn.Cancel);
            turn.Tool("Get-Content Example.pas","read");turn.ToolDone("read",output:"fixture");
            await Emit(new{id="call",kind="source",title="Вызов из Delphi",type="code",target="Example.pas",first=2,last=2});
            await Emit(new{id="sql",kind="source",title="Отбор остатков",type="code",target="Example.sql",first=1,last=1});
            await Emit(new{id="call",kind="source",title="Вызов из Delphi",targets=new[]{"sql"},relation="вызывает"});
            await Emit(new{id="idea",kind="hypothesis",title="Фильтр пропущен",status="open",targets=new[]{"rule","sql"}});
            await Emit(new{id="access",kind="check",title="Доступ запрещён",status="error",parent="idea"});
            await Emit(new{id="retry",kind="check",title="Отбор по ИГК сработал",parent="idea",status="verified",targets=new[]{"idea"},relation="опровергает"});
            await Emit(new{id="idea",kind="hypothesis",title="Фильтр пропущен",status="rejected",note="Повторная проверка вернула только нужный ИГК."});
            await Emit(new{id="answer",kind="conclusion",title="Фильтр учитывает ИГК",targets=new[]{"retry","call"}});
            turn.Append("\n\nВ тестовом примере гипотеза не подтвердилась.");
        }
    }

    static async Task ResearchChecks(MainWindow w,CancellationToken cancel)
    {
        var folder=Directory.CreateDirectory(Path.Combine(App.DataDir,"Analysis")).FullName;
        File.WriteAllText(Path.Combine(folder,"Example.pas"),"begin\n  SelectStock();\nend.");
        File.WriteAllText(Path.Combine(folder,"Example.sql"),"select * from fixture where igk = :igk");
        w.Switch(folder);w.Width=1480;w.Height=940;
        var page=w.Add(new PageState{Agent="Codex",Kind=Kind.Chat,Folder=folder,Title="Проверка отбора"});
        w.Arrange([page],false);
        var chat=(ChatPane)w.Dock.ActiveContent;
        await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
        page.Draft="Проверь, учитывает ли пример расчёта ИГК.";
        await Capture(w,"analysis-off");
        Check(page.AnalysisMode==AnalysisMode.Off&&page.Research==null,"no research by default");
        chat.SetAnalysis(AnalysisMode.Brief);
        Check(page.Draft.StartsWith("Проверь")&&page.Research==null,"choosing a mode preserves the draft and creates no graph");
        var peer=new ResearchPeer();
        var run=w.Send(page,peer);
        await Task.WhenAny(peer.Paused.Task,run).WaitAsync(TimeSpan.FromSeconds(10),cancel);
        if(run.IsCompleted)throw new Exception("Early completion: "+page.History.Last().Text);
        var panel=(AnalysisPanel)chat.Workspace!.ActiveView!;
        var scene=panel.Scene;
        var painted=new HashSet<int>();scene.Painted=i=>painted.Add(i);
        await Task.Delay(350,cancel);await Capture(w,"analysis-live");
        const string fact="Правило требует учитывать ИГК";
        int node=scene.Map.Nodes.Single(n=>n.Title==fact).Id;
        var pos=scene.Position(node);
        Check(!run.IsCompleted&&page.Busy&&painted.Contains(node)&&pos.X>0&&pos.X<scene.ViewWidth&&pos.Y>0&&pos.Y<scene.ViewHeight&&
            scene.Hit(pos.X,pos.Y)==node&&w.Db.Load().Single(d=>d.Id==page.Id).Research!.Any(e=>e.Item.Title==fact),
            "MCP fact persisted, visible, painted and hit-tested before agent completion");
        page.SideOpen=false;peer.Release.TrySetResult();await run.WaitAsync(TimeSpan.FromSeconds(10),cancel);
        Check(!page.SideOpen&&page.Status=="Ответ готов","new events do not reopen panel");
        chat.ShowAnalysis();
        foreach(var mode in new[]{AnalysisMode.Brief,AnalysisMode.Standard,AnalysisMode.Detailed})
        {
            if(mode==AnalysisMode.Detailed)chat.Workspace.ToggleMaximize();
            panel.Follow(true);chat.SetAnalysis(mode);await Task.Delay(240,cancel);
            panel.Scene.Frame();await Capture(w,"analysis-"+mode.ToString().ToLowerInvariant());
        }
        var events=page.Research!;
        var hypothesis=events.First(e=>e.Item.Kind=="hypothesis");
        panel.Seek(hypothesis.Sequence);
        Check(panel.Graph.All[hypothesis.Item.Id].Status=="Открыто","timeline restores the initial hypothesis");
        await Capture(w,"analysis-history");
        panel.PlayButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await WaitForRepo(()=>panel.StepNumber>hypothesis.Sequence,"playback advances while journal remains unchanged",cancel);
        panel.Seek(-1);
        Check(!panel.Playing&&panel.StepNumber==-1,"live button resumes without replaying commands");
        Check(panel.Graph.All[hypothesis.Item.Id].Status=="Опровергнуто"&&page.Research==events,"live restores rejection without mutating journal");
        var source=panel.Graph.All.Values.Single(n=>n.Source?.Target=="Example.pas");
        panel.Locate(source);
        Check(panel.Scene.Current.Title==source.Title&&source.Source?.First==2,"source with line range retained");
        await Capture(w,"analysis-source");
        var open=Descendants<Button>(panel).Single(b=>b.Content?.ToString()=="↗ Открыть");
        open.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await WaitForRepo(()=>chat.Workspace.Current is {Kind:SideKind.Files,FirstLine:2,LastLine:2},
            "source opened in side viewer at line 2",cancel);
        chat.ShowAnalysis();
        Check(chat.Workspace.ActiveView==panel,"return to existing analysis tab");
        if(chat.Workspace.Expanded)chat.Workspace.ToggleMaximize();
        var map=AnswerMap.Project("Документ",[],[]);
        await w.ImportBoardDocument(folder,new("Документ",map.Initial()));
        await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
        var board=(BoardPanel)w.Dock.ActiveContent;
        string home=board.Info!.Id;
        await board.SheetCommand("rename",home,"Анализ");
        var analysis=await board.OpenAnalysis();
        string sheet=analysis.BuildKey;
        Check(sheet!=home&&board.Tabs.Single(t=>t.Id==home).Title=="Анализ"&&board.Tabs.Single(t=>t.Analysis).Id==sheet,
            "analysis never overwrites a same-named working sheet");
        await analysis.Scene.Edit(new("create",0,Style:new("Вывод")));
        await board.SheetCommand("rename",sheet,"Результаты");
        await board.GoSheet(home);
        Check((await board.OpenAnalysis()).BuildKey==sheet,"renamed analysis sheet reused by id");
        await board.TransferAnalysis(home,[1]);
        Check(board.SheetInfo!.Id==home&&board.Pane!.Scene.State.Styles.Values.Any(s=>s.Details?.Bindings?.Any(b=>b.Target==sheet&&b.Node!="")==true),
            "explicit transfer keeps the cross-sheet evidence link");
    }
}
