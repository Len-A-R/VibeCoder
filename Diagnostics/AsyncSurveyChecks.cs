using System.Text.Json;
using System.Text.Json.Nodes;
using SignalEvent=VibeCoder.MainWindow.SignalEvent;

namespace VibeCoder;

internal static partial class SelfTest
{
    static async Task AsyncSurveyChecks(MainWindow w,PageState page,ChatPane pane,List<(SignalEvent,SignalChannels)> signals)
    {
        const string title="На каких данных проверить изменения?";
        var body=title+"\n- На тестовом проекте\n- На копии рабочего проекта";
        var item=JsonSerializer.SerializeToNode(new {id="async-1",type="agentMessage",text=body,
            questions=new[]{new {title,options=new[]{"На тестовом проекте","На копии рабочего проекта"}}}})!;
        signals.Clear();
        page.Draft="Проверь изменения";
        await w.Send(page,new SignallingAgent(turn=>{
            AsyncQuestions.Received(turn,item,false);
            turn.Append("\n\nПодготовил проверку.");
        }));
        var poll=page.PendingSurvey!;
        Check(page.Status=="Нужен ответ"&&page.History.Last().Text==body+"\n\nПодготовил проверку."&&
            signals.SequenceEqual([(SignalEvent.Question,SignalChannels.Windows)]),"async question appears once despite follow-up output");
        Check(AsyncQuestions.WithoutCard(page.History.Last().Text,poll)=="Подготовил проверку.","pending poll does not duplicate its card in message text");
        await Capture(w,"survey-async");
        Check(pane.SurveyView?.IsVisible==true&&Descendants<RadioButton>(pane.SurveyView).Count()==2,
            "async choices remain visible after completion");
        var persisted=w.Db.Load().Single(x=>x.Id==page.Id);
        Check(persisted.PendingSurvey?.Questions.Single().Choices.Last().Label=="На копии рабочего проекта",
            "restart restores structured question and options");
        page.Draft="Не отправлять черновик";
        page.SetImages([new ResultFile("Черновик","png")]);
        var answer=poll.Format(new(){["0"]=["На тестовом проекте"]});
        await w.Send(page,new SignallingAgent(t=>{
            Check(t.Prompt==answer&&t.Image==null,"next turn contains only the survey response");
            t.Append("Принято");
        }),answer);
        Check(page.PendingSurvey==null&&pane.SurveyView==null&&page.Draft=="Не отправлять черновик"&&page.DraftImages.Length==1,"survey reply keeps the draft intact");
        page.SetImages([]);
        var secret=JsonNode.Parse("""{"questions":[{"id":"s","question":"Секрет","isSecret":true}]}""");
        page.Draft="Тест";
        var waiting=w.Send(page,new QuestionAgent(async t=>{await AgentQuestion.Answer(t,secret,false);t.Append("Готово");}));
        await w.Dispatcher.InvokeAsync(()=>w.UpdateLayout(),System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        Check(Runtime.Prompt.From(page)==null&&pane.SurveyView!=null,"secret question stays local");
        var card=pane.SurveyView!;
        Descendants<PasswordBox>(card).Single().Password="test-secret-123";
        Descendants<Button>(card).Single(b=>b.Content as string=="Ответить").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await waiting.WaitAsync(TimeSpan.FromSeconds(4));
        Check(!JsonSerializer.Serialize(page).Contains("test-secret-123"),"password is not saved with the survey");
        var legacy=new PageState{Agent="Codex",Kind=Kind.Chat,Status="Нужен ответ"};
        legacy.Add("Codex","В работе.\n\n\n\n"+body+body+"\n\nГотово.");
        AsyncQuestions.Restore(legacy);
        Check(legacy.PendingSurvey?.Questions.Single().Choices.Length==2&&
            AsyncQuestions.Display(legacy.History[0])=="В работе.\n\n\n\n"+body+"\n\nГотово."&&legacy.History[0].Text.Contains(body+body),
            "legacy doubled question restored without modifying the source");
        var doc=new PageState{Agent="Codex",Kind=Kind.Chat};
        var turn=new Turn(doc,w.Pref,"",default,_=>false,_=>{});
        turn.Append(body);
        AsyncQuestions.Received(turn,item,true);
        Check(doc.Live==body,"streamed question is not duplicated");
        var pending=doc.PendingSurvey!;
        var output=new TaskCompletionSource<JsonNode>(TaskCreationOptions.RunContinuationsAsynchronously);
        bool done=false;int count=0;
        var pumping=AsyncQuestions.Pump(turn,"thread","turn",()=>done,()=>count++==0?output.Task:Task.FromResult<JsonNode>(new JsonObject{["method"]="turn/completed"}),packet=>{
            var sent=JsonSerializer.SerializeToNode(packet)!;
            Check(sent.Str("method")=="turn/steer"&&sent["params"].Str("expectedTurnId")=="turn"&&
                sent["params"]!["input"]![0].Str("text").Contains("Своя копия"),"reply targets the active Codex turn");
            output.SetResult(new JsonObject{["id"]=sent.Str("id"),["result"]=new JsonObject()});
            return Task.CompletedTask;
        },_=>{done=true;return Task.CompletedTask;});
        Check(pending.Respond(new(){["0"]=["Своя копия"]})&&!pending.Respond(null),"one response per pending survey");
        await pumping.WaitAsync(TimeSpan.FromSeconds(4));
        Check(doc.PendingSurvey==null&&doc.History.Last().Role=="Вы"&&doc.History.Last().Text.Contains("Своя копия"),
            "acknowledged answer is visible in the conversation");
    }
}
