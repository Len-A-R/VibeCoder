using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Threading;

namespace VibeCoder;

internal static partial class SelfTest
{
    static async Task QueueChecks(MainWindow w,CancellationToken cancel)
    {
        var chat=w.Chat("Claude",direct:true);
        var pane=(ChatPane)w.Dock.ActiveContent;
        var order=new List<string>();
        var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var worker=new QuestionAgent(async t=>{
            order.Add(t.Prompt);
            if(t.Prompt=="Первая задача")
            {
                t.Tool("dotnet build VibeCoder.slnx -c Release --no-restore --verbosity minimal "+
                    "-p:ContinuousIntegrationBuild=true -p:Deterministic=true -p:RunAnalyzers=true "+
                    "-p:GenerateDocumentationFile=true -p:WarningLevel=4","first");
                await release.Task.WaitAsync(t.Cancel);
                t.ToolDone("first",output:"Успешно проверено");
            }
            t.Append("Готово");
        });
        chat.Draft="Первая задача";
        var running=w.Send(chat,worker);
        async Task Layout(){await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);w.UpdateLayout();}
        void Click(Button b)=>b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Button Queue()=>Descendants<Button>(pane).Single(b=>b.ToolTip as string=="Добавить в очередь · Enter");
        await Layout();
        var action=Descendants<Expander>(pane.ConversationScroll).Single(x=>x.Tag is Entry {RunningTool:true});
        action.IsExpanded=true;await Layout();
        var command=Descendants<Expander>(action).Single(x=>x.Tag is int);
        Check(!command.IsExpanded&&command.Content==null,"tool output is lazy and individually collapsed");
        command.IsExpanded=true;await Layout();
        Check(Descendants<TextBox>(action).Any(b=>b.Text.Length>180&&b.Text.EndsWith("-p:WarningLevel=4")),"running tool expands with full command in the conversation");
        await Capture(w,"chat-action");
        for(int i=1;i<=41;i++)chat.Add("Команда","Проверка "+i);
        await Layout();
        action=Descendants<Expander>(pane.ConversationScroll).Single(x=>x.Tag is Entry {RunningTool:true});
        command=Descendants<Expander>(action).Single(x=>x.Tag is int&&x.IsExpanded);
        Check(action.IsExpanded&&Descendants<Expander>(action).Count(x=>x.Tag is int)==42&&
            Descendants<TextBox>(command).Any(b=>b.Text.EndsWith("-p:WarningLevel=4")),"open action survives more than 40 tool events");
        command.IsExpanded=false;await Layout();
        Check(action.IsExpanded,"collapsing a tool leaves its group open");
        action.IsExpanded=false;
        await Layout();
        Check(!Descendants<Button>(pane).Any(b=>b.Content as string is "В очередь" or "Скорректировать"),"no standalone follow-up buttons");
        foreach(var prompt in new[]{"Проверить сборку","Проверить изменения","Лишнее"})
        {
            chat.Draft=prompt;Click(Queue());
        }
        await Layout();
        Check(chat.Busy&&chat.FollowUps?.Length==3&&chat.Draft=="","queue three messages without stopping");
        Click(Descendants<Button>(pane).Last(b=>b.ToolTip as string=="Убрать из очереди"));await Layout();
        Click(Descendants<Button>(pane).Last(b=>b.ToolTip as string=="Выше"));await Layout();
        chat.Draft="Будущий черновик";w.Flush();
        Check(w.Db.Load().Single(p=>p.Id==chat.Id).FollowUps?.First().Text=="Проверить изменения","queue order persists in SQLite");
        await Capture(w,"chat-inputs");
        var firstItem=Descendants<Button>(pane).Single(b=>b.ToolTip as string=="Проверить изменения");
        firstItem.Focus();await Layout();
        Check(Descendants<Button>(pane).Count(b=>b.Content as string=="Скорректировать"&&b.IsVisible)==1,
            "only focused queue item offers steering");
        pane.Width=365;await Layout();
        Click(Descendants<Button>(pane).Single(b=>b.Content as string=="Aa"));await Layout();
        Check(Descendants<Button>(pane).Any(b=>System.Windows.Automation.AutomationProperties.GetName(b)=="Параметры запроса"&&b.IsVisible)&&
            Descendants<Button>(pane).Where(b=>b.Content as string=="Aa"&&b.IsVisible).Single().ActualHeight<38,
            "narrow composer moves selectors to one menu");
        await Capture(w,"chat-narrow");
        var options=Descendants<Button>(pane).Single(b=>System.Windows.Automation.AutomationProperties.GetName(b)=="Параметры запроса");
        var model=Descendants<ComboBox>(pane).FirstOrDefault(b=>b.ToolTip as string=="Модель");
        Check(model==null,"model no longer consumes space on the compact toolbar");
        Click(options);await Layout();
        var menu=System.Windows.PresentationSource.CurrentSources.OfType<System.Windows.PresentationSource>()
            .Select(s=>s.RootVisual).OfType<FrameworkElement>().FirstOrDefault(v=>Descendants<ComboBox>(v).Any(c=>c.ToolTip as string=="Модель"));
        Check(menu!=null&&Descendants<AccessPicker>(menu).Any(a=>a.IsVisible)&&
            Descendants<ComboBox>(menu).Count(c=>c.IsVisible)>=2,"narrow popup shows all three selectors");
        Click(options);await Layout();
        pane.ClearValue(FrameworkElement.WidthProperty);await Layout();
        Check(Descendants<ComboBox>(pane).Any(b=>b.IsVisible&&b.ToolTip as string=="Модель"),"selectors return after expanding window");
        release.SetResult();await running.WaitAsync(TimeSpan.FromSeconds(5),cancel);
        Check(order.SequenceEqual(["Первая задача","Проверить изменения","Проверить сборку"])&&chat.Draft=="Будущий черновик"&&
            !chat.Busy&&chat.FollowUps==null,"queue runs serially without overwriting a new draft");
        Check(chat.History.Count(e=>e.Role=="Команда")==42&&chat.History.Any(e=>!e.RunningTool&&e.Text.Contains("Успешно проверено")),
            "completed tool replaces pending action and retains output");
        Check(!Descendants<Button>(pane).Any(b=>b.Content as string is "Скорректировать" or "В очередь"),"idle composer has no queue actions");
        chat.Draft="Вопрос";
        await w.Send(chat,new SignallingAgent(t=>{chat.EditInputs("enqueue",text:"Позже");t.Append("Продолжить?");}));
        Check(!chat.Busy&&chat.FollowUps?.Length==1,"question pauses queue");
        await w.Send(chat,worker,resumeQueue:true);
        Check(order.Last()=="Позже"&&chat.FollowUps==null,"explicit resume");
        chat.Draft="Начало";
        var interrupt=w.Send(chat,new QuestionAgent(async t=>{
            if(t.Prompt=="Начало")await Task.Delay(Timeout.Infinite,t.Cancel);
            else t.Append("Продолжено");
        }));
        chat.EditInputs("enqueue",text:"Уточнение");
        var queuedId=chat.FollowUps!.Single().Id;
        Check(chat.EditInputs("steer-queued",queuedId)!=""&&!chat.Stop!.IsCancellationRequested&&chat.FollowUps!.Length==1,"non-native correction requires confirmation");
        Check(chat.EditInputs("steer-queued",queuedId,confirmed:true)==""&&chat.FollowUps==null,"confirmed restart");
        await interrupt.WaitAsync(TimeSpan.FromSeconds(5),cancel);
        Check(chat.History.Last().Text=="Продолжено"&&chat.History[^2].Text=="Уточнение","correction continues in same dialog");

        var codex=w.Add(new PageState{Kind=Kind.Chat,Agent="Codex",Title="Проверка корректировки"});
        foreach(bool accepted in new[]{true,false})
        {
            codex.Draft="Запуск";
            var response=new TaskCompletionSource<JsonNode>(TaskCreationOptions.RunContinuationsAsynchronously);
            var pump=w.Send(codex,new QuestionAgent(async t=>{
                bool done=false;int count=0;
                await AsyncQuestions.Pump(t,"thread","turn",()=>done,()=>count++==0?response.Task:
                    Task.FromResult<JsonNode>(new JsonObject{["method"]="turn/completed"}),packet=>{
                    var sent=JsonSerializer.SerializeToNode(packet)!;
                    Check(sent.Str("method")=="turn/steer"&&sent["params"].Str("expectedTurnId")=="turn"&&
                        sent["params"]!["input"]![0].Str("text")=="Изменить план","correct the active turn");
                    response.SetResult(new JsonObject{["id"]=sent.Str("id"),[accepted?"result":"error"]=new JsonObject()});
                    return Task.CompletedTask;
                },_=>{done=true;return Task.CompletedTask;});
                t.Append("Ответ");
            }));
            codex.EditInputs("enqueue",text:"Изменить план");
            var id=codex.FollowUps!.Single().Id;
            codex.Draft="Черновик";
            Check(codex.EditInputs("steer-queued","old")==PageState.QueueChanged&&codex.FollowUps!.Length==1,"stale queue selection does not send anything");
            Check(codex.EditInputs("steer-queued",id)==""&&codex.FollowUps==null&&codex.Draft=="Черновик","promote queued input exactly once without taking the draft");
            await pump.WaitAsync(TimeSpan.FromSeconds(5),cancel);
            Check(codex.History.Count(e=>e.Text=="Изменить план")==1&&
                (accepted?codex.FollowUps==null:codex.FollowUps?.First().Text=="Изменить план"),"only acknowledged correction enters history, rejection retained");
        }
    }
}
