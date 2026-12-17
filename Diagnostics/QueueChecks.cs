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
            if(t.Prompt=="Первая задача")await release.Task.WaitAsync(t.Cancel);
            t.Append("Готово");
        });
        chat.Draft="Первая задача";
        var running=w.Send(chat,worker);
        async Task Layout(){await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);w.UpdateLayout();}
        void Click(Button b)=>b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Button Queue()=>Descendants<Button>(pane).First(b=>b.Content as string=="В очередь");
        await Layout();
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
        release.SetResult();await running.WaitAsync(TimeSpan.FromSeconds(5),cancel);
        Check(order.SequenceEqual(["Первая задача","Проверить изменения","Проверить сборку"])&&chat.Draft=="Будущий черновик"&&
            !chat.Busy&&chat.FollowUps==null,"queue runs serially without overwriting a new draft");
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
        Check(chat.EditInputs("steer",text:"Уточнение")!=""&&!chat.Stop!.IsCancellationRequested,"non-native correction requires confirmation");
        Check(chat.EditInputs("steer",text:"Уточнение",confirmed:true)=="","confirmed restart");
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
            Check(codex.EditInputs("steer",text:"Изменить план")=="","accept one correction");
            await pump.WaitAsync(TimeSpan.FromSeconds(5),cancel);
            Check(codex.History.Count(e=>e.Text=="Изменить план")==1&&
                (accepted?codex.FollowUps==null:codex.FollowUps?.First().Text=="Изменить план"),"only acknowledged correction enters history, rejection retained");
        }
    }
}
