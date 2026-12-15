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
            string? answer=null;
            await Run(t=>{
                w.Dispatcher.InvokeAsync(()=>{
                    var dialog=w.OwnedWindows.Cast<Window>().FirstOrDefault(x=>x.IsVisible);
                    if(dialog==null)return;
                    try{
                        Descendants<CheckBox>(dialog).Single().IsChecked=true;
                        Descendants<Button>(dialog).Single(b=>b.Content as string=="Ответить").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    }
                    catch{dialog.Close();}
                },DispatcherPriority.ApplicationIdle);
                var result=Codex.Approval(t,"item/tool/requestUserInput",prompt);
                answer=JsonSerializer.SerializeToNode(result)?["answers"]?["id1"]?["answers"]?[0]?.ToString();
                t.Append("Принято");
            });
            Check(answer=="Да"&&signals.Count==2&&signals[0].Item1==SignalEvent.Question&&!page.Waiting,
                "Codex interactive question delivered and answered");
            var request=JsonNode.Parse("""{"subtype":"can_use_tool","tool_name":"AskUserQuestion","input":{"questions":[{"question":"Выбор","multiSelect":true}]}}""");
            var turn=new Turn(page,w.Pref,"",CancellationToken.None,_=>false,_=>{}){Ask=qs=>new(){{qs[0].Key,["А","Б"]}}};
            var response=JsonSerializer.SerializeToNode(Claude.Respond(turn,request));
            Check(response?["updatedInput"]?["answers"].Str("Выбор")=="А, Б","Claude question maps multiple answers");
            w.Flush();
            var stored=JsonSerializer.Deserialize<Preferences>(w.Db.Get("settings")!);
            Check(stored?.OnFinished==SignalChannels.Sound&&stored.OnQuestion==SignalChannels.Windows,"notification preferences persist");
        }
        finally
        {
            w.SignalSent-=Recorded;
            w.Pref.OnFinished=SignalChannels.Off;w.Pref.OnQuestion=SignalChannels.Off;
        }
    }
}
