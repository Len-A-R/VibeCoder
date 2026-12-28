using System.Text.Json;
using System.Text.Json.Nodes;
using VibeCoder;
using VibeCoder.Runtime;

internal static class LiveAnalysisChecks
{
    sealed class Sample: IAnalysisPeer
    {
        public readonly TaskCompletionSource Paused=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource Resume=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Calls;
        public Turn? Active;
        public MapNative? Tools;
        public Task Run(Turn turn,MapNative tools){Tools=tools;return Run(turn);}
        public async Task Run(Turn turn)
        {
            Active=turn;Calls++;
            turn.SaveSession("one");
            turn.Tool("git status --password=not-for-map","git");
            turn.ToolDone("git",output:"private-output");
            turn.Append("Данные map_analysis {\"kind\":\"fact\"}");
            if(Tools!=null)
            {
                var response=await Tools.Invoke("1","map_analysis",new(){["kind"]="fact",["id"]="a",["title"]="Найден факт"},turn.Cancel);
                if(!response.Success)throw new IOException(response.Error?.Message);
            }
            Paused.TrySetResult();await Resume.Task.WaitAsync(turn.Cancel);
            turn.Append("Готово.");
        }
    }
    sealed class Step(Func<Turn,Task> run):IAgent
    {
        public Task Run(Turn turn)=>run(turn);
    }
    static async Task QuestionChecks(string root,Action<bool,string> check)
    {
        var page=new PageState{Agent="Codex",Folder=root,Draft="Расчёт смены",AnalysisMode=AnalysisMode.Standard};
        var prefs=new Preferences{Folder=root};
        using var store=new Store(Path.Combine(root,"question-checks"));
        var hooks=new AgentHooks(_=>false,_=>throw new NotSupportedException(),()=>store.Save(page),_=>{},_=>{},()=>{});
        Task Run(Func<Turn,Task> body,string? answer=null)=>AgentExecution.Run(page,prefs,hooks,default,new Step(body),answer);
        const string question="Сколько деталей в час?";
        var form=JsonNode.Parse("""{"id":"poll","questions":[{"id":"rate","question":"Сколько деталей в час?","options":[{"label":"3","description":"Достаточно"},{"label":"2"}]}]}""")!;
        await Run(t=>{
            var run=t.Doc.ResearchRun!;
            run.Publish(new(run.Id+"/nrate",run.Id,"fact","Первый станок",DateTime.Now));
            AsyncQuestions.Received(t,form,false);
            AsyncQuestions.Received(t,form,false);
            return Task.CompletedTask;
        });
        var before=page.AnalysisSnapshot()!;
        var prompt=before.At(-1).Values.Single(x=>x.Kind=="question");
        check(prompt.Status==AnalysisRun.Waiting&&prompt.Title.Contains("3 — Достаточно")&&prompt.Title.Contains("- 2")&&
            prompt.Parent.EndsWith("/nrate")&&!before.At(-1).Values.Any(n=>n.Kind=="result"),"pending survey with choices under latest finding, no duplicate result");
        var initial=new AnalysisGraph(before,-1,AnalysisMode.Detailed);
        int target=initial.Index[prompt.Id];
        var saved=page.EditAnalysis(before.Events.Length,new("create",target,Style:new("Комментарий к вопросу"),Expected:0));
        check(saved.Arrangement=="timeline"&&saved.Revision==1,"analysis editor uses chronological layout");
        store.Save(page);page=store.Load().Single();
        await Run(t=>{t.Append("104 детали");return Task.CompletedTask;},page.PendingSurvey!.Format(new(){{"rate",["3"]}}));
        var after=page.AnalysisSnapshot()!;
        var nodes=after.At(-1);
        var reply=nodes.Values.Single(n=>n.Kind=="reply");
        check(nodes.Values.Count(n=>n.Kind=="task")==1&&reply.Parent==prompt.Id&&reply.Title=="3"&&
            nodes.Values.Single(n=>n.Kind=="result").Parent==reply.Id&&after.At(before.Events.Length)[prompt.Id].Status==AnalysisRun.Waiting,
            "answer after restart and subsequent result stay in original branch, history unchanged");
        var expanded=new AnalysisGraph(after,-1,AnalysisMode.Standard);
        var editedMap=expanded.Map.Edited(expanded.State);
        check(editedMap.Nodes.Last().Title=="Комментарий к вопросу"&&editedMap.Nodes.Last().Parent==expanded.Index[prompt.Id]&&
            expanded.State.Styles[expanded.Index[prompt.Id]].Details!.Tag.Contains("Получен ответ"),
            "manual child survives new findings without freezing the question status");
        page.Draft="Новый вопрос";
        await Run(t=>{t.Append("Выбрать цвет?\n1. Красный\n2. Синий");return Task.CompletedTask;});
        page.Draft="Синий";
        await Run(t=>{t.Append("Принято.");return Task.CompletedTask;});
        nodes=page.AnalysisSnapshot()!.At(-1);
        check(nodes.Values.Count(n=>n.Kind=="task")==2&&nodes.Values.Any(n=>n.Kind=="reply"&&n.Title=="Синий"&&nodes[n.Parent].Title.Contains("Красный")),
            "text-only choices resume on the next ordinary message");
        var newGraph=new AnalysisGraph(page.AnalysisSnapshot()!,-1,AnalysisMode.Detailed);
        check(newGraph.Map.Edited(newGraph.State).Nodes.Last().Parent==newGraph.Index[prompt.Id],
            "new root for independent task keeps previous manual edits on correct branch");
        hooks=hooks with{Ask=q=>{
            check(page.AnalysisSnapshot()!.At(-1).Values.Any(n=>n.Status==AnalysisRun.Waiting&&n.Title.Contains(question)),"blocking question visible before reply");
            return Task.FromResult<Dictionary<string,string[]>?>(new(){{"rate",["2"]}});
        }};
        page.Draft="Ещё один расчёт";
        await Run(async t=>{await AgentQuestion.Answer(t,form,false);t.Append("96 деталей");});
        nodes=page.AnalysisSnapshot()!.At(-1);
        check(nodes[nodes.Values.Single(n=>n.Title=="96 деталей").Parent].Title=="2","synchronous answer and continuation have a common branch");
    }
    internal static async Task Run(string root,Action<bool,string> check)
    {
        await QuestionChecks(root,check);
        string sampleText="## Заголовок\r\n\r\n1. **Красная**\r\n   - _Нет_\r\n   - `Код`\r\n2. Синяя\r\n\r\n> Вывод<br>ещё строка\r\n\r\n**Ответ:** ключ в синей коробке.";
        var rich=AnswerMap.ParseTitle(sampleText)!;
        check(rich.Source==sampleText&&rich.Text.StartsWith("Заголовок\n\n1. Красная\n    • Нет\n    • Код\n2. Синяя")&&
            rich.Text.Contains("Вывод\nещё строка")&&rich.Text.EndsWith("Ответ: ключ в синей коробке.")&&
            rich.Runs.Any(r=>r.Mark==TopicMark.Italic)&&rich.Runs.Any(r=>r.Mark==TopicMark.Code),
            "all Markdown blocks, explicit lines, nested lists and final paragraph retained");
        var blocks=AnswerMap.ParseTitle("- [x] Готово\n- [ ] Проверить\n\n```sql\nSELECT 1\n  FROM t\n```\n\n| A | B |\n|---|---|\n| 1 | 2 |")!;
        check(blocks.Text.Contains("[x]")&&blocks.Text.Contains("[ ]")&&blocks.Text.Contains("SELECT 1\n  FROM t")&&
            blocks.Text.Contains("1  |  2"),"task lists, code indentation and table rows retained");
        const string grid="Ввод\n\n| № | Сумма | Результат |\n|---|---:|:---:|\n| 1 | **1000** | `да` |\n| 2 | | [ещё](https://example.org) |\n\nИтог";
        var parsed=AnswerMap.ParseTitle(grid)!;
        var table=parsed.Tables.Single();
        string Cell(int row,int column)
        {
            var c=table.Rows[row].Cells[column];
            return string.Concat(parsed.Runs.Skip(c.Start).Take(c.Count).Select(r=>r.Text));
        }
        check(table.Rows.Length==3&&table.Rows[0].Header&&table.Rows.All(r=>r.Cells.Length==3)&&Cell(2,1)==""&&Cell(2,2)=="ещё"&&
            parsed.Runs[table.Rows[2].Cells[2].Start].Url=="https://example.org"&&parsed.Runs[table.Rows[1].Cells[1].Start].Mark==TopicMark.Bold&&
            table.Alignment[1]==TopicAlignment.Right&&table.Alignment[2]==TopicAlignment.Center&&parsed.Source==grid,
            "table structure, empty cells, alignment and formatted references survive parsing");
        check(AnswerMap.ParseTitle(grid+"\n\n"+grid)!.Tables.Length==2&&AnswerMap.ParseTitle("```\n"+grid+"\n```")!.Tables.Length==0,
            "independent table blocks and literal fenced pipes");
        var model=AnswerMap.Project("Документ",[],[]);
        var change=model.Apply(model.Initial(),new("create",0,Style:new(sampleText)));
        check(model.Edited(change).Nodes[1].EditTitle==sampleText,"multiline title survives edit");
        var legacy=new PageState{Agent="Kimi"};
        var at=DateTime.Now;
        var full=sampleText+"\n"+new string('я',2300)+"\nконец";
        legacy.History.Add(new("Kimi",full,at));
        legacy.Research=[new(1,at,new("reply","run","result",full.ReplaceLineEndings(" ").Short(84),at,Status:"Ответ"))];
        legacy.RecoverAnalysis();
        check(legacy.Research[0].Item.Title==full.ReplaceLineEndings("\n")&&AnalysisRun.Safe(full).EndsWith("конец"),
            "restore legacy previews and preserve answers longer than 2048 characters");
        check(AnalysisRun.Safe(full+"\npassword=hidden")=="Содержимое скрыто","redact credentials beyond old preview boundary");
        var folder=Directory.CreateDirectory(Path.Combine(root,"live")).FullName;
        using var limit=new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var ct=limit.Token;
        var sample=new Sample();
        var prefs=new Preferences{Folder=folder};
        string id;
        await using(var host=new WorkspaceService(root,prefs,false,false,_=>sample))
        {
            async Task<Reply> Ask(Request r)
            {
                var result=await host.Call(r,ct);
                if(result.Error!="")throw new IOException(result.Error);
                return result;
            }
            async Task Idle(string chat)
            {
                while((await Ask(new("list"))).State!.Chats.Single(x=>x.Id==chat).Busy)await Task.Delay(20,ct);
            }
            check(JsonSerializer.Deserialize<PageState>("{}")!.AnalysisMode==AnalysisMode.Off,"legacy chats default to off");
            id=(await Ask(new("send",Text:"Проверка"))).Id;
            await sample.Paused.Task.WaitAsync(ct);
            check(sample.Tools==null&&sample.Active!.Prompt=="Проверка"&&sample.Active.MapServer==null&&
                (await Ask(new("chat",Id:id))).Research==null,"off uses original prompt, no tools or map records");
            var catchup=(await Ask(new("analysis",Id:id,Analysis:AnalysisMode.Brief))).Research!;
            check(catchup.Warning!=""&&catchup.Events.Any(e=>e.Item.Kind=="action")&&!catchup.Events.Any(e=>e.Item.Kind=="fact"),
                "mid-turn activation catches actions, never parses text commands");
            sample.Resume.SetResult();await Idle(id);
            sample=new Sample();
            await Ask(new("send",Id:id,Text:"Сверка"));
            await sample.Paused.Task.WaitAsync(ct);
            async Task<AnalysisFrame> Mode(AnalysisMode m)=>(await Ask(new("analysis",Id:id,Analysis:m))).Research!;
            var brief=await Mode(AnalysisMode.Brief);
            var events=brief.Events;
            var detailed=await Mode(AnalysisMode.Detailed);
            var standard=await Mode(AnalysisMode.Standard);
            check(new AnalysisGraph(detailed,-1,detailed.Mode).Nodes.Count>new AnalysisGraph(brief,-1,brief.Mode).Nodes.Count&&
                events.Length==standard.Events.Length&&sample.Calls==1,"one session, one graph and different detail projections");
            var tools=sample.Tools!;
            var denied=await tools.Invoke("bad","map_delete_node",new(),ct);
            check(!denied.Success,"ordinary chat MCP cannot edit the working document");
            var args=new JsonObject{["id"]="b",["kind"]="conclusion",["title"]="Результат",["targets"]=new JsonArray("a")};
            var off=await Mode(AnalysisMode.Off);
            sample.Active!.Tool("test","ignored");sample.Active.ToolDone("ignored");
            check(!(await tools.Invoke("off","map_analysis",args,ct)).Success,"disabled interval rejects incoming findings");
            var resumed=await Mode(AnalysisMode.Brief);
            check(resumed.Events.Count(e=>e.Item.Kind=="action")==off.Events.Count(e=>e.Item.Kind=="action"),"no backfill of disabled interval");
            var first=await tools.Invoke("2","map_analysis",args,ct);
            var repeat=await tools.Invoke("2","map_analysis",args,ct);
            var frame=(await Ask(new("chat",Id:id))).Research!;
            check(first.Success&&repeat.Success&&frame.Events.Count(e=>e.Item.Kind=="conclusion")==1&&sample.Active.Doc.Session=="one","redelivery is idempotent and keeps session");
            check(!(await tools.Invoke("3","map_analysis",new(){["id"]="oops",["kind"]="source",["title"]="path",["type"]="code",["target"]="../secret.txt"},ct)).Success,"out-of-project MCP target rejected");
            var op=new Request("analysis-edit",Id:id,Version:events.Length.ToString(),Map:new("create",0,Style:new("Моя заметка"),Expected:0));
            check((await host.Execute(op,true,ct)).Error!=""&&(await host.Execute(op with{Rights=new(2,true,false)},false,ct)).Error!="",
                "observer and device without files cannot edit analysis");
            var editor=await Ask(op);
            var device=JsonSerializer.Deserialize<AnalysisFrame>(JsonSerializer.Serialize(editor.Research))!;
            var latest=new AnalysisGraph(device,-1,AnalysisMode.Brief);
            check(editor.Map?.Revision==1&&latest.Map.Edited(latest.State).Nodes.Last().Title=="Моя заметка"&&
                latest.Nodes.Any(n=>n.Kind=="conclusion")&&(await host.Call(op,ct)).Error!="",
                "device edit on previous prefix survives live changes, stale revision rejected");
            var serialized=JsonSerializer.Serialize(frame);
            check(!serialized.Contains("private-output")&&!serialized.Contains("not-for-map"),"no raw command or output in journal");
            check((await host.Execute(new("chat",Id:id){Rights=new(0,false,false)},true,ct)).Research==null&&
                (await host.Execute(new("analysis",Id:id,Analysis:AnalysisMode.Off),true,ct)).Error!="","device rights and observer protection");
            await Ask(new("stop",Id:id));await Idle(id);
            check((await Ask(new("chat",Id:id))).Research?.Events.Last().Item.Status=="Остановлен","cancel preserves partial graph and status");
            var other=(await Ask(new("send",Text:"Отдельно"))).Id;
            sample.Resume.TrySetResult();await Idle(other);
            check((await Ask(new("chat",Id:other))).Research==null,"different chat isolated");
        }
        var stream=new PageState{Agent="Codex",Folder=folder,Draft="Поток",AnalysisMode=AnalysisMode.Detailed};
        var fixture=new Sample();int calls=0;
        var hooks=new AgentHooks(_=>false,_=>Task.FromResult<Dictionary<string,string[]>?>(null),()=>{},
            _=>{},_=>{},()=>{},AnalysisTools.Run);
        var task=AgentExecution.Run(stream,prefs,hooks,ct,fixture);
        await fixture.Paused.Task.WaitAsync(ct);
        for(int i=0;i<500;i++)
        {
            fixture.Active!.Tool("Get-Content file.cs","read"+i);
            fixture.Active.ToolDone("read"+i);
        }
        var chart=new AnalysisGraph(stream.AnalysisSnapshot()!,-1,AnalysisMode.Detailed);
        check(chart.Groups.Values.Any(group=>group.Length==500)&&chart.Nodes.Count<10,"500 repeated commands remain inspectable as one group");
        check(stream.EditInputs("enqueue",text:"Очередь")==""&&stream.FollowUps?.Length==1,"queue intact while publishing");
        stream.SetAnalysis(AnalysisMode.Off);fixture.Resume.SetResult();
        await task.WaitAsync(ct);
        check(fixture.Calls==2&&stream.Research!.Select(e=>e.Item.Run).Distinct().Count()==1,"queued turn reads off at execution time");
        var bad=new PageState{Agent="Codex",Folder=folder,AnalysisMode=AnalysisMode.Standard,Draft="Проверка"};
        var stub=new Sample();stub.Resume.SetResult();
        await AgentExecution.Run(bad,prefs,hooks with{Persist=()=>{if(++calls==1)throw new IOException("fixture");}},ct,stub);
        check(bad.Status=="Ответ готов"&&bad.AnalysisWarning!=null,"storage fault surfaces without losing the chat response");
        await using var reopened=new WorkspaceService(root,prefs);
        var saved=(await reopened.Call(new("chat",Id:id))).Research!;
        check(saved.Mode==AnalysisMode.Brief&&saved.Events.Any(e=>e.Item.Kind=="conclusion"),"SQLite restart restores mode, events, evidence");
        await using var otherProject=new WorkspaceService(root,new(){Folder=Directory.CreateDirectory(Path.Combine(root,"other-project")).FullName});
        check((await otherProject.Call(new("chat",Id:id))).Error!="","project isolation");
    }
}
