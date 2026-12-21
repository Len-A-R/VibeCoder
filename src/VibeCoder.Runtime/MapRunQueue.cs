namespace VibeCoder.Runtime;

// The same ordering and atomic dequeue rules as the chat composer, without a chat session.
public sealed class MapRunQueue : IDisposable
{
    readonly PageState queue=new(){Busy=true,Stop=new CancellationTokenSource()};
    public MapRunQueue()=>queue.BeginInput();
    public (string Id,string Text)[] Items=>(queue.FollowUps??[]).Select(i=>(i.Id,i.Text)).ToArray();
    public string Change(string action,string id="",string text="")
    {
        if(action=="enqueue"&&(text.Length>16000||Items.Length>=20))return "Очередь вмещает 20 запросов до 16 000 символов.";
        if(action is not ("enqueue" or "remove" or "up" or "down"))return "Неизвестное действие.";
        return queue.EditInputs(action,id,text);
    }
    public string? Take()=>queue.TakeInput()?.Text;
    public void Dispose(){queue.EndInput();queue.Stop?.Dispose();queue.Stop=null;}
}
