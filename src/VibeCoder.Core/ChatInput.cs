using System.Text.Json.Serialization;

namespace VibeCoder;

internal sealed record ChatInput(string Id,string Text,ResultFile[] Images)
{
    internal Entry Message()=>new("Вы",Text,DateTime.Now,File:Images.FirstOrDefault())
        {ExtraImages=Images.Length>1?Images[1..]:null};
}

public sealed partial class PageState
{
    readonly object inputGate=new();
    [JsonInclude,JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    internal ChatInput[]? FollowUps {get;private set;}
    [JsonIgnore] internal TaskCompletionSource<ChatInput>? Steering {get;private set;}
    [JsonIgnore] internal bool NativeSteering=>Agent=="Codex"&&!Direct;
    internal const string ContinueWarning="Текущий ответ будет остановлен. Агент продолжит в этом диалоге с вашим уточнением. Уже выполненные действия сохранятся.";
    internal const string QueueChanged="Очередь уже изменилась. Проверьте её и повторите действие.";

    internal string EditInputs(string action,string id="",string text="",ResultFile[]? images=null,bool confirmed=false)
    {
        CancellationTokenSource? interrupt=null;
        lock(inputGate)
        {
            var list=(FollowUps??[]).ToList();
            if(action is "enqueue" or "steer" or "steer-queued")
            {
                if(!Busy||Steering==null||Stop==null||Stop.IsCancellationRequested)return "Агент уже закончил работу. Отправьте сообщение обычным способом.";
                ChatInput input;
                int queued=-1;
                if(action=="steer-queued")
                {
                    queued=list.FindIndex(i=>i.Id==id);
                    if(queued<0)return QueueChanged;
                    input=list[queued];
                }
                else
                {
                    if((string.IsNullOrWhiteSpace(text)&&images is not {Length:>0})||text.Length>100_000)return "Введите сообщение до 100 000 символов.";
                    input=new ChatInput(Guid.NewGuid().ToString("N"),text.Trim(),images??[]);
                }
                if(action!="enqueue")
                {
                    if(Waiting||PendingSurvey!=null||ActiveSurvey!=null)return "Сначала ответьте на вопрос агента.";
                    if(!NativeSteering&&!confirmed)return ContinueWarning;
                    if(!Steering.TrySetResult(input))return "Предыдущее уточнение ещё не подтверждено.";
                    if(queued>=0)list.RemoveAt(queued);
                    if(!NativeSteering)interrupt=Stop;
                }
                else list.Add(input);
            }
            else
            {
                int i=list.FindIndex(x=>x.Id==id);
                if(i<0)return QueueChanged;
                if(action=="remove")list.RemoveAt(i);
                else
                {
                    int next=action=="up"?i-1:action=="down"?i+1:-1;
                    if(next<0||next>=list.Count)return QueueChanged;
                    (list[i],list[next])=(list[next],list[i]);
                }
            }
            FollowUps=list.Count==0?null:list.ToArray();
        }
        try{interrupt?.Cancel();}catch(ObjectDisposedException){}
        OnPropertyChanged(nameof(FollowUps));
        return "";
    }

    internal void BeginInput()
    {
        lock(inputGate)Steering=new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    internal void AcceptCorrection()
    {
        BeginInput();
        OnPropertyChanged(nameof(FollowUps));
    }

    internal ChatInput? EndInput()
    {
        lock(inputGate)
        {
            var pending=Steering?.Task;
            Steering=null;
            return pending?.IsCompletedSuccessfully==true?pending.Result:null;
        }
    }

    internal ChatInput? TakeInput()
    {
        ChatInput item;
        lock(inputGate)
        {
            if(FollowUps is not {Length:>0} list)return null;
            item=list[0];FollowUps=list.Length==1?null:list[1..];
        }
        OnPropertyChanged(nameof(FollowUps));return item;
    }

    internal void PutBack(ChatInput input)
    {
        lock(inputGate)FollowUps=[input,..FollowUps??[]];
        OnPropertyChanged(nameof(FollowUps));
    }
}
