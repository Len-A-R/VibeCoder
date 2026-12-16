using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Threading;
using SignalEvent=VibeCoder.MainWindow.SignalEvent;

namespace VibeCoder;

internal static partial class SelfTest
{
    sealed class SignallingAgent(Action<Turn> run):IAgent
    {
        public Task Run(Turn turn){run(turn);return Task.CompletedTask;}
    }
    sealed class QuestionAgent(Func<Turn,Task> run):IAgent
    {
        public Task Run(Turn turn)=>run(turn);
    }
    static async Task SignalChecks(MainWindow w)
    {
        var signals=new List<(SignalEvent,SignalChannels)>();
        void Recorded(SignalEvent evt,SignalChannels mode)=>signals.Add((evt,mode));
        w.SignalSent+=Recorded;
        var page=w.Add(new PageState{Agent="Codex",Kind=Kind.Chat,Title="Проверка уведомлений"});
        async Task Run(Action<Turn> callback)
        {
            page.Draft="Проверка";signals.Clear();
            await w.Send(page,new SignallingAgent(callback));
        }
        try
        {
            await Run(t=>t.Append("Готово"));
            Check(w.Pref.OnFinished==SignalChannels.Off&&w.Pref.OnQuestion==SignalChannels.Off&&signals.Count==0,"signals initially off");
            var panel=new StackPanel();
            var getMode=w.SignalRow(panel,"Нужен ответ",SignalEvent.Question,SignalChannels.Off);
            var boxes=Descendants<CheckBox>(panel).ToArray();
            foreach(var box in boxes){box.IsChecked=true;box.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));}
            var both=SignalChannels.Windows|SignalChannels.Sound;
            Check(getMode()==both,"independent sound and banner controls");
            Descendants<Button>(panel).Single().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(signals.SequenceEqual([(SignalEvent.Question,both)]),"preview routes selected channels");
            w.Pref.OnFinished=SignalChannels.Sound;w.Pref.OnQuestion=SignalChannels.Windows;
            await Run(t=>t.Append("Готово"));
            Check(signals.SequenceEqual([(SignalEvent.Finished,SignalChannels.Sound)]),"one completion signal");
            await Run(t=>t.Append("Какой вариант выбрать?"));
            Check(page.Status=="Нужен ответ"&&signals.SequenceEqual([(SignalEvent.Question,SignalChannels.Windows)]),"text question has no duplicate completion");
            await Run(t=>t.PendingQuestion=true);
            Check(signals.SequenceEqual([(SignalEvent.Question,SignalChannels.Windows)]),"structured pending question");
            await Run(_=>throw new IOException("fixture error"));
            Check(page.Status=="Ошибка"&&signals.Count==0,"error is not successful completion");
            await Run(t=>t.Doc.Stop!.Cancel());
            Check(page.Status=="Остановлен"&&signals.Count==0,"cancel does not signal success");
            bool wasWaiting=false;
            await Run(t=>{
                w.Dispatcher.InvokeAsync(()=>{
                    var dialog=w.OwnedWindows.Cast<Window>().FirstOrDefault(x=>x.IsVisible);
                    wasWaiting=page.Waiting&&page.Busy&&dialog!=null;
                    dialog?.Close();
                },DispatcherPriority.ApplicationIdle);
                t.Approve("Тестовый запрос");
                t.Append("Готово");
            });
            Check(wasWaiting&&!page.Waiting&&signals.SequenceEqual([(SignalEvent.Question,SignalChannels.Windows),(SignalEvent.Finished,SignalChannels.Sound)]),
                "approval signals while waiting then clears");
            var prompt=JsonNode.Parse("""{"questions":[{"id":"id1","question":"Продолжить?","options":[{"label":"Да","description":"Далее"}]}]}""");
            w.Open(page);await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
            var pane=(ChatPane)w.Dock.ActiveContent;
            page.Draft="Проверка";signals.Clear();
            string? answer=null;
            var pending=w.Send(page,new QuestionAgent(async t=>{
                var result=await Codex.UserInput(t,prompt);
                answer=JsonSerializer.SerializeToNode(result)?["answers"]?["id1"]?["answers"]?[0]?.ToString();
                t.Append("Принято");
            }));
            await Capture(w,"survey");
            var card=pane.SurveyView!;
            Check(!pending.IsCompleted&&page.Waiting&&page.Busy&&card.IsVisible&&w.IsEnabled&&!w.OwnedWindows.Cast<Window>().Any(x=>x.IsVisible&&x.Title.Contains("Нужен ваш ответ")),
                "inline survey awaits the user without a modal window");
            void Submit(SurveyCard view)=>Descendants<Button>(view).Single(b=>b.Content as string is "Ответить" or "Далее")
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Submit(card);
            Check(!pending.IsCompleted&&page.Waiting,"empty survey cannot be submitted");
            Descendants<RadioButton>(card).Single().IsChecked=true;
            Submit(card);
            await pending.WaitAsync(TimeSpan.FromSeconds(4));
            Check(answer=="Да"&&signals.Count==2&&signals[0].Item1==SignalEvent.Question&&!page.Waiting&&pane.SurveyView==null,
                "Codex interactive question delivered and answered");
            page.Draft="Несколько вопросов";
            var batch=JsonNode.Parse("""{"questions":[{"id":"a","header":"Платформы","question":"Где проверить изменения?","multiSelect":true,"options":[{"label":"Windows","description":"Клиент WPF"},{"label":"Linux","description":"Клиент Avalonia"}]},{"id":"b","question":"Какой проект открыть?"}]}""");
            Dictionary<string,string[]>? responses=null;
            pending=w.Send(page,new QuestionAgent(async t=>{responses=await AgentQuestion.Answer(t,batch,false);t.Append("Готово");}));
            await Capture(w,"survey-batch");
            card=pane.SurveyView!;
            foreach(var choice in Descendants<CheckBox>(card))choice.IsChecked=true;
            Submit(card);w.UpdateLayout();
            Descendants<TextBox>(card).Single().Text="Тестовый проект";
            Submit(card);await pending.WaitAsync(TimeSpan.FromSeconds(4));
            Check(responses?["a"].SequenceEqual(["Windows","Linux"])==true&&responses["b"].Single()=="Тестовый проект",
                "multiple choice and free text in a single survey");
            page.Draft="Остановка";
            pending=w.Send(page,new QuestionAgent(async t=>{await AgentQuestion.Answer(t,prompt,false);}));
            page.Stop!.Cancel();
            await pending.WaitAsync(TimeSpan.FromSeconds(4));
            Check(!page.Waiting&&pane.SurveyView==null&&page.Status=="Остановлен","cancel removes the survey");
            var request=JsonNode.Parse("""{"subtype":"can_use_tool","tool_name":"AskUserQuestion","input":{"questions":[{"question":"Выбор","multiSelect":true}]}}""");
            var turn=new Turn(page,w.Pref,"",CancellationToken.None,_=>false,_=>{}){Ask=qs=>Task.FromResult<Dictionary<string,string[]>?>(new(){{qs[0].Key,["А","Б"]}})};
            var response=JsonSerializer.SerializeToNode(await Claude.Respond(turn,request));
            Check(response?["updatedInput"]?["answers"].Str("Выбор")=="А, Б","Claude question maps multiple answers");
            await AsyncSurveyChecks(w,page,pane,signals);
            w.Flush();
            var stored=JsonSerializer.Deserialize<Preferences>(w.Db.Get("settings")!);
            Check(stored?.OnFinished==SignalChannels.Sound&&stored.OnQuestion==SignalChannels.Windows,"notification preferences persist");
        }
        finally
        {
            if(page.Busy){page.Stop?.Cancel();await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);}
            w.SignalSent-=Recorded;
            w.Pref.OnFinished=SignalChannels.Off;w.Pref.OnQuestion=SignalChannels.Off;
        }
    }
}
