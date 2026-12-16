namespace VibeCoder.Runtime;

// No prompts, document names, paths, or access keys are sent to the notification channel.
public sealed record AgentEvent(long Sequence,string Chat,string Agent,bool Question);

public sealed class AgentEvents
{
    readonly Queue<AgentEvent> events=new();
    long last;

    public void Publish(PageState page,bool question)
    {
        lock(events)
        {
            events.Enqueue(new(++last,page.Id,page.Agent,question));
            while(events.Count>128)events.Dequeue();
        }
    }

    public Reply After(string cursor)
    {
        lock(events)
        {
            // Subscribe at the tail. A reconnect uses the last acknowledged event.
            var entries=long.TryParse(cursor,out var seen)&&seen>=0&&seen<=last
                ?events.Where(e=>e.Sequence>seen).ToArray():[];
            return new(Id:last.ToString(System.Globalization.CultureInfo.InvariantCulture),Events:entries);
        }
    }
}

public sealed class EventSubscription : IDisposable
{
    readonly CancellationTokenSource stop=new();
    readonly IWorkspace host;
    readonly Action<AgentEvent> receive;
    readonly Action<string> status;
    public EventSubscription(IWorkspace host,Action<AgentEvent> receive,Action<string> status)
    {
        this.host=host;this.receive=receive;this.status=status;
        _=Task.Run(()=>Listen(stop.Token));
    }

    async Task Listen(CancellationToken token)
    {
        var cursor="";
        int delay=1;
        while(!token.IsCancellationRequested)
        {
            try
            {
                var response=await host.Call(new("watch",Version:cursor),token);
                if(token.IsCancellationRequested)break;
                if(response.Events==null){status("Служба не поддерживает уведомления или доступ отключён.");break;}
                if(cursor==""||delay!=1)status("Уведомления подключены");
                foreach(var signal in response.Events)receive(signal);
                cursor=response.Id;delay=1;
                if(host is not RemoteWorkspace)await Task.Delay(900,token);
            }
            catch(OperationCanceledException) when(token.IsCancellationRequested){break;}
            catch(Exception)
            {
                if(token.IsCancellationRequested)break;
                if(delay==1)status("Переподключение к компьютеру…");
                try{await Task.Delay(TimeSpan.FromSeconds(delay),token);}catch(OperationCanceledException){break;}
                delay=Math.Min(30,delay*2);
            }
        }
    }
    public void Dispose()=>stop.Cancel();
}
