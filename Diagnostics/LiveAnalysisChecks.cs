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

    sealed class BoxesPeer:IAnalysisPeer
    {
        public Task Run(Turn turn)=>throw new Exception("MCP отсутствует.");
        public async Task Run(Turn turn,MapNative tools)
        {
            var response=await tools.Invoke("boxes","map_analysis",new(){["kind"]="fact",["id"]="a",
                ["title"]="**Условие**\nТолько одна надпись истинна."},turn.Cancel);
            if(!response.Success)throw new IOException(response.Error?.Message);
            turn.Append("""
                Проверим все три варианта:

                1. **Ключ в красной коробке**
                   - Красная — **истина**.
                   - Синяя — **истина**.
                   - Зелёная — **ложь**.
                2. **Ключ в синей коробке**
                   - Красная — **ложь**.
                   - Синяя — **ложь**.
                   - Зелёная — **истина**.
                3. **Ключ в зелёной коробке**
                   - Красная — **ложь**.
                   - Синяя — **истина**.
                   - Зелёная — **истина**.

                **Ответ: ключ находится в синей коробке. Единственная истинная надпись — на зелёной коробке.**
                """);
        }
    }

    sealed class DeliveryPeer:IAnalysisPeer
    {
        public Task Run(Turn turn)=>throw new Exception("MCP отсутствует.");
        public async Task Run(Turn turn,MapNative tools)
        {
            var response=await tools.Invoke("limit","map_analysis",new(){["kind"]="fact",["id"]="a",
                ["title"]="Доставка бесплатная от **1000 ₽** включительно."},turn.Cancel);
            if(!response.Success)throw new IOException(response.Error?.Message);
            turn.Append("""
                **Проверка** граничных значений для `Sum >= 1000`.

                | Сумма, ₽ | Было | Стало | По требованиям |
                |---:|---|---|---|
                | 0 | платная | платная | платная |
                | 999 | платная | платная | платная |
                | 999,99 | платная | платная | платная |
                | **1000** | **платная** | **бесплатная** | **бесплатная** |
                | 1000,01 | бесплатная | бесплатная | бесплатная |
                | 1001 | бесплатная | бесплатная | бесплатная |

                Все шесть результатов совпали с требованиями.
                """);
        }
    }

    static async Task CheckTableCard(MainWindow w,string folder,CancellationToken cancel)
    {
        var page=w.Add(new PageState{Agent="Claude",Kind=Kind.Chat,Folder=folder,Title="Бесплатная доставка",
            Draft="Проверь стоимость доставки до и после исправления.",SideFraction=.68,AnalysisMode=AnalysisMode.Standard});
        w.Arrange([page],false);
        var chat=(ChatPane)w.Dock.ActiveContent;
        await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
        await w.Send(page,new DeliveryPeer());
        var panel=(AnalysisPanel)chat.Workspace!.ActiveView!;
        await WaitForRepo(()=>panel.Graph.Nodes.Any(n=>n.Kind=="result"),"table answer arrives in analysis",cancel);
        var scene=panel.Scene;
        int id=panel.Graph.Nodes.FindIndex(n=>n.Kind=="result");
        var label=scene.Caption(id)!;
        var grid=label.Bands!;
        Check(grid.Length==7&&grid[0].Header&&grid.All(b=>b.Edges.Length==5&&b.Edges==grid[0].Edges)&&
            label.Rich![grid[4].Line].Where(p=>p.Offset!=null).Count(p=>p.Run.Mark==TopicMark.Bold)==4&&
            !label.Lines.Any(t=>t.Contains('|'))&&label.Lines.Last().EndsWith("требованиями.")&&
            scene.Card(id).Title.Height>=label.TextHeight+label.Footer,"one header, six rows, bold threshold, aligned columns and trailing paragraph");
        chat.Workspace.ToggleMaximize();
        await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
        scene.Frame();await Capture(w,"analysis-table");
        chat.Workspace.ToggleMaximize();
        var sample=AnswerMap.Project("Таблица",[],[]);
        var state=sample.Apply(sample.Initial(),new("create",0,Style:new(
            "| A | B |\n|---|---|\n| | [ссылка](https://example.org) |\n| Длинный текст с переносом | `код` |",Design:new(Width:220))));
        var narrow=new AnswerMapScene(sample,state,false,_=>throw new NotSupportedException());
        narrow.Resize(840,600);narrow.Frame();
        var caption=narrow.Caption(1)!;
        var bands=caption.Bands!;
        Check(bands[2].Height>1&&caption.Rich![bands[1].Line][0].Offset>bands[1].Edges[1],
            "narrow cells wrap and empty first column does not shift the second");
        var box=narrow.TitleBox(1);
        var target=caption.Rich![bands[1].Line][0];
        var point=narrow.Screen(new(box.Left+caption.Left+target.Offset!.Value+target.Width/2,
            box.MidY-caption.TextHeight/2+(bands[1].Line+.5f)*caption.Pitch+3*AnswerMapScene.CellPadding));
        string? address=null;
        narrow.OpenMarkdownLink+=url=>address=url;
        narrow.Press(point.X,point.Y);narrow.Release(point.X,point.Y);
        Check(address=="https://example.org","click inside a formatted table cell resolves its link");
    }

    sealed class SurveyPeer:IAnalysisPeer
    {
        public Task Run(Turn turn)=>throw new Exception("MCP отсутствует.");
        public async Task Run(Turn turn,MapNative tools)
        {
            async Task<MapReceipt> Send(string id,string name,object input)
            {
                var response=await tools.Invoke(id,name,JsonSerializer.SerializeToNode(input)!.AsObject(),turn.Cancel);
                if(!response.Success)throw new IOException(response.Error?.Message);
                return response;
            }
            await Send("1","map_analysis",new{id="first",kind="fact",title="За смену первый станок изготовит 80 деталей."});
            var poll=await Send("2","map_ask_user",new{text="Сколько деталей в час выпускает второй станок?",options=new[]{"2 детали","3 детали","4 детали"}});
            if(poll.Data?["answers"]?[0]?.ToString()!="3 детали")throw new IOException("Ожидался ответ.");
            await Send("3","map_analysis",new{id="second",kind="fact",title="Второй станок изготовит 24 детали."});
            turn.Append("Итого **104 детали**. Заказ будет выполнен.");
        }
    }

    static async Task CheckResearchDialogue(MainWindow w,string folder,CancellationToken cancel)
    {
        var doc=w.Add(new PageState{Agent="Codex",Kind=Kind.Chat,Folder=folder,Title="Выпуск за смену",SideFraction=.63,
            Draft="Успеют ли два станка изготовить 100 деталей за смену?",AnalysisMode=AnalysisMode.Standard});
        w.Arrange([doc],false);
        var chat=(ChatPane)w.Dock.ActiveContent;
        await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
        var waiting=w.Send(doc,new SurveyPeer());
        await WaitForRepo(()=>doc.ActiveSurvey!=null&&chat.SurveyView!=null,"survey starts while research is running",cancel);
        var panel=(AnalysisPanel)chat.Workspace!.ActiveView!;
        await WaitForRepo(()=>panel.Graph.Nodes.Any(n=>n.Survey!=null),"question published to live graph",cancel);
        panel.Scene.Frame();await Capture(w,"analysis-question");
        var q=panel.Graph.Nodes.Single(n=>n.Survey!=null);
        Check(q.Title.Contains("3 детали")&&q.Status==AnalysisRun.Waiting&&!waiting.IsCompleted,"choices displayed before answer");
        Check(doc.ActiveSurvey!.Respond(new(){{doc.ActiveSurvey.Questions.Single().Key,["3 детали"]}}),"reply delivered to waiting MCP request");
        await waiting.WaitAsync(TimeSpan.FromSeconds(8),cancel);
        await WaitForRepo(()=>panel.Graph.Nodes.Any(n=>n.Kind=="result"),"reply and result displayed",cancel);
        var reply=panel.Graph.Nodes.Single(n=>n.Kind=="reply");
        Check(reply.Parent==q.Id&&panel.Graph.Nodes.Single(n=>n.Id.EndsWith("/nsecond")).Parent==reply.Id&&
            panel.Graph.Nodes.Single(n=>n.Kind=="result").Parent==reply.Id&&panel.Graph.Nodes.Count(n=>n.Kind=="task")==1,
            "no new task after survey, next MCP finding and result follow reply");
        chat.Workspace.ToggleMaximize();await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
        panel.Scene.Frame();await Capture(w,"analysis-resumed");
        void Click(string caption)=>Descendants<Button>(panel).First(b=>b.Content?.ToString()==caption&&b.IsVisible)
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Click("Хронология");
        Check(panel.Scene.State.Arrangement=="auto","switch to tree");
        Click("Редактор");
        await WaitForRepo(()=>panel.Editor?.IsLoaded==true,"open full research editor",cancel);
        var canvas=panel.Editor!.Scene;
        Check(canvas.Writable&&Descendants<Button>(panel.Editor).Any(b=>System.Windows.Automation.AutomationProperties.GetName(b)=="Связать узлы"),
            "research editor has standard tools");
        await canvas.Edit(new("create",panel.Graph.Index[reply.Id],Style:new("Проверить время наладки")));
        Check(canvas.Map.Nodes.Last().Title=="Проверить время наладки","add manual child to answer");
        canvas.Frame();await Capture(w,"analysis-editor");
        Click("‹ К анализу");
        Check(panel.Graph.Nodes.Any(n=>n.Kind=="manual")&&panel.Editor==null,"manual node retained on live canvas");
        var saved=w.Db.Load().Single(p=>p.Id==doc.Id);
        var restored=new AnalysisGraph(saved.AnalysisSnapshot()!,-1,AnalysisMode.Standard);
        Check(restored.State.Arrangement=="auto"&&restored.Map.Edited(restored.State).Nodes.Last().Title=="Проверить время наладки",
            "restore user additions and layout after restart");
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
        await WaitForRepo(()=>!panel.Scene.Animating,"source camera settled",cancel);
        await Capture(w,"analysis-source");
        Check(panel.Scene.Current.Title==source.Title&&panel.Graph.Nodes[panel.Scene.Selected].Source==source.Source,
            "source selection retained during camera travel: "+panel.Scene.Current.Title);
        var open=Descendants<Button>(panel).Single(b=>b.Content?.ToString()=="↗ Открыть");
        open.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await WaitForRepo(()=>chat.Workspace.Current is {Kind:SideKind.Files,FirstLine:2,LastLine:2},
            "source opened in side viewer at line 2",cancel);
        chat.ShowAnalysis();
        Check(chat.Workspace.ActiveView==panel,"return to existing analysis tab");
        if(chat.Workspace.Expanded)chat.Workspace.ToggleMaximize();
        var boxes=w.Add(new PageState{Agent="Kimi",Kind=Kind.Chat,Folder=folder,Title="Три коробки",SideFraction=.58,
            Draft="Есть три коробки: красная, синяя и зелёная.\nВ одной из них находится ключ.\n\nКрасная — «Ключ здесь».\nСиняя — «Ключ не в синей».\nЗелёная — «Ключ не в красной».\n\nИстинна ровно одна надпись.\nВ какой коробке находится ключ?",
            AnalysisMode=AnalysisMode.Detailed});
        w.Arrange([boxes],false);
        var boxesChat=(ChatPane)w.Dock.ActiveContent;
        await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
        await w.Send(boxes,new BoxesPeer());
        var boxesPanel=(AnalysisPanel)boxesChat.Workspace!.ActiveView!;
        await WaitForRepo(()=>boxesPanel.Graph.Nodes.Any(n=>n.Kind=="result"),"multiline answer arrived on canvas",cancel);
        var boxesScene=boxesPanel.Scene;
        var card=boxesPanel.Graph.Nodes.FindIndex(n=>n.Kind=="result");
        var labels=boxesScene.Caption(card)!;
        Check(labels.Lines.Length>=16&&labels.Lines.Count(s=>s.Contains('•'))==9&&labels.Lines.Last().EndsWith("коробке.")&&
            labels.Lines.Any(string.IsNullOrEmpty)&&labels.Lines.All(s=>!s.Contains('…'))&&
            boxesScene.Caption(0)!.Lines.Last()=="В какой коробке находится ключ?"&&boxesScene.Caption(1)!.Lines.Length==2&&
            boxesScene.Card(card).Title.Height>=labels.Lines.Length*labels.Pitch&&
            labels.Rich!.All(row=>row.Sum(p=>p.Width)<=boxesScene.Card(card).Title.Width-labels.Left-labels.Right),
            "boxes: no clipping, 9 bullets, blank lines, rich formatting and final sentence");
        boxesScene.Frame();await Capture(w,"analysis-boxes");
        await CheckTableCard(w,folder,cancel);
        await CheckResearchDialogue(w,folder,cancel);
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
