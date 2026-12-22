using System.Text.Json.Nodes;
using System.Threading.Channels;
using System.Windows.Threading;

namespace VibeCoder;

internal static partial class SelfTest
{
    static async Task ClaudeBackgroundChecks(MainWindow w,CancellationToken cancel)
    {
        var input=Channel.CreateUnbounded<JsonNode>();
        var prompts=new List<string>();
        var page=w.Add(new PageState{Agent="Claude",Kind=Kind.Chat,Title="Фоновые проверки",Direct=true});
        page.Draft="Проверь форму";
        w.Arrange([page],false);
        await w.Dispatcher.InvokeAsync(w.UpdateLayout,DispatcherPriority.ApplicationIdle);
        var pane=(ChatPane)w.Dock.ActiveContent;
        Task Send(object _) => throw new InvalidOperationException("unexpected follow-up request");
        Task<JsonNode> Read(Turn turn)=>input.Reader.ReadAsync(turn.Cancel).AsTask();
        void Event(string json)=>input.Writer.TryWrite(JsonNode.Parse(json)!);
        var agent=new QuestionAgent(async turn=>{
            prompts.Add(turn.Prompt);
            if(turn.Prompt=="В очереди"){turn.Append("Очередь выполнена.");return;}
            await Claude.ReadResponse(turn,()=>Read(turn),Send);
        });
        int finished=0;
        w.Pref.OnFinished=SignalChannels.Sound;
        w.SignalSent+=(kind,_)=>{if(kind==MainWindow.SignalEvent.Finished)finished++;};
        const string start="""{"type":"system","subtype":"task_started","task_id":"b1","run_id":"run1","is_backgrounded":true,"task_type":"local_bash"}""";
        const string result="""{"type":"result","subtype":"success","result":"Когда прогон закончится, сообщу итог."}""";
        const string completed="""{"type":"system","subtype":"task_notification","task_id":"b1","run_id":"run1","status":"completed","summary":"Проверка завершена."}""";
        const string empty="""{"type":"system","subtype":"background_tasks_changed","tasks":[]}""";
        const string init="""{"type":"system","subtype":"init"}""";
        const string final="""{"type":"result","subtype":"success","result":"Тест прошёл."}""";
        var running=w.Send(page,agent);
        Event("""{"type":"system","subtype":"background_tasks_changed","tasks":[{"task_id":"b1","run_id":"run1","task_type":"local_bash"},{"task_id":"watch","ambient":true}]}""");
        Event(start);
        Event("""{"type":"user","tool_use_result":{"backgroundTaskId":"b1"}}""");
        Event(result);
        await WaitForRepo(()=>page.Live.Contains("сообщу итог")&&page.BackgroundWork.Contains("фоновую задачу"),"first successful result leaves one background job",cancel);
        Check(page.Busy&&!running.IsCompleted&&finished==0&&pane.Working.IsVisible&&
            Descendants<TextBlock>(pane.Working).Any(b=>b.Text.Contains("фоновую задачу")),"working indicator and no early completion notification");
        Check(page.EditInputs("enqueue",text:"В очереди")=="","can enqueue during background work");
        await Capture(w,"claude-background");
        Event(completed);Event(empty);
        await WaitForRepo(()=>page.BackgroundWork.Contains("обрабатывает"),"task ended, still waiting for Claude",cancel);
        Check(finished==0&&page.Busy&&prompts.Count==1,"queue does not race task notification");
        Event(init);
        Event("""{"type":"stream_event","event":{"type":"message_start"}}""");
        Event("""{"type":"stream_event","event":{"type":"content_block_delta","delta":{"text":"Тест прошёл."}}}""");
        Event(final);
        await running.WaitAsync(TimeSpan.FromSeconds(5),cancel);
        var reply=page.History.First(e=>e.Role=="Claude");
        Check(ChatText.Answer(reply)=="Тест прошёл."&&ChatText.Progress(reply).EndsWith("сообщу итог.")&&
            reply.Text.Contains("итог.\n\nТест"),"final answer is separate from interim progress and not duplicated");
        Check(prompts.SequenceEqual(["Проверь форму","В очереди"])&&!page.Busy&&page.BackgroundWork==""&&
            finished==1&&page.Status=="Ответ готов","queue and completion wait for final result");

        page.Draft="Быстрый тест";running=w.Send(page,agent);
        Event(start);Event(completed);Event(empty);Event(result);Event(init);Event(final);
        await running.WaitAsync(TimeSpan.FromSeconds(5),cancel);
        Check(ChatText.Answer(page.History.Last())=="Тест прошёл."&&finished==2,"completion before interim result still waits for final answer");

        page.Draft="Долгий тест";running=w.Send(page,agent);
        Event(start);Event(result);
        await WaitForRepo(()=>page.BackgroundWork!=""&&page.Live!="","waiting can be stopped",cancel);
        page.Stop!.Cancel();await running.WaitAsync(TimeSpan.FromSeconds(5),cancel);
        Check(!page.Busy&&page.Status=="Остановлен"&&page.BackgroundWork==""&&finished==2,"stop cancels the waiting turn without success");

        page.Draft="Сбой";running=w.Send(page,agent);
        Event(start);Event(result);input.Writer.Complete(new IOException("closed"));
        await running.WaitAsync(TimeSpan.FromSeconds(5),cancel);
        Check(page.Status=="Ошибка"&&finished==2,"lost connection cannot signal success");

        var tasks=new ClaudeBackground();
        void Observe(string message)=>tasks.Observe(JsonNode.Parse(message)!);
        Observe("""{"type":"system","subtype":"task_started","task_id":"service","is_backgrounded":true,"ambient":true}""");
        Observe("""{"type":"system","subtype":"task_started","task_id":"foreground","is_backgrounded":false}""");
        Check(!tasks.MoreAfterResult(),"foreground commands and ambient watchers do not delay completion");
        Observe(start);
        Observe("""{"type":"system","subtype":"task_started","task_id":"b1","run_id":"run2","is_backgrounded":true}""");
        Observe("""{"type":"user","tool_use_result":{"backgroundTaskId":"b2"}}""");
        Observe(completed);
        Check(tasks.Count==2&&tasks.MoreAfterResult(),"older notification cannot finish a newer task run");
        Observe("""{"type":"system","subtype":"task_notification","task_id":"b2","status":"failed"}""");
        Observe(init);
        Check(tasks.Count==1&&tasks.MoreAfterResult(),"other active tasks keep the session open");
        Observe(empty);Observe(init);
        Check(!tasks.MoreAfterResult(),"full task snapshot clears missed notifications");
    }
}
