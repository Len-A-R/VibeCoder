using Avalonia.Controls;
using VibeCoder.Runtime;

namespace VibeCoder.Client;

public sealed partial class WorkspaceView
{
    void AddExplanation(ContextMenu menu,Message action)
    {
        LinkItem(menu,"Объяснить",()=>{
            var info=ActionExplanation.From(action.Role,action.Text,action.Running,action.Files?.Length??0);
            var chat=state?.Chats.FirstOrDefault(c=>c.Id==selected);
            bool api=device||service is RemoteWorkspace||chat?.Direct==true;
            var engine=new MapEngine(agent,chat?.Direct==api?chat.Model:"",api);
            var response=new Border();
            var ask=Click("Подробнее у "+engine.Agent,()=>{},true);
            var body=Stack(Text(info.Summary,14,Ink),Text(info.Outcome,13,Accent,true),response,
                Text("Данные из журнала",12,Muted,true),Code(info.Record,Ink),
                Text("Показанный фрагмент будет отправлен отдельным запросом через "+(api?"API этого устройства":"локальный агент")+". Запрос расходует токены.",12,Muted),ask);
            var stop=new CancellationTokenSource();
            body.DetachedFromVisualTree+=(_,_)=>{stop.Cancel();stop.Dispose();};
            ask.Click+=async (_,_)=>{
                var token=stop.Token;
                ask.IsEnabled=false;response.Child=Text("Агент разбирает действие…",13,Muted);
                try
                {
                    var explanation=await info.Ask(engine,host.settings,token);
                    if(!token.IsCancellationRequested)response.Child=Formatted(explanation);
                }
                catch(Exception e)
                {
                    if(token.IsCancellationRequested)return;
                    response.Child=Text(e.Message,13,Warn);ask.IsEnabled=true;
                }
            };
            host.Choose("Объяснение действия",body);
            return Task.CompletedTask;
        });
    }
}
