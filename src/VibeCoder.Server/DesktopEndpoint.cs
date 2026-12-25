using System.Text;
using System.Text.Json;
using VibeCoder.Runtime;

namespace VibeCoder.Server;

// One request at a time over redirected streams owned by the launching desktop.
// The parent owns persistent device grants and passes the TLS identity only through this pipe.
internal sealed class DesktopEndpoint : IProjectEndpoint
{
    readonly SemaphoreSlim gate=new(1);
    readonly StreamWriter output=new(Console.OpenStandardOutput(),new UTF8Encoding(false)){AutoFlush=true};
    readonly StreamReader input=new(Console.OpenStandardInput(),Encoding.UTF8);
    volatile TaskCompletionSource<Reply>? pending;

    internal async Task<DesktopIdentity?> ReadIdentity()=>
        JsonSerializer.Deserialize<DesktopIdentity>(await input.ReadLineAsync()??throw new EndOfStreamException());

    internal async Task Pump(Runtime.ConnectionInfo info)
    {
        await output.WriteLineAsync(JsonSerializer.Serialize(info));
        try
        {
            while(await input.ReadLineAsync() is {} line)
                pending?.TrySetResult(JsonSerializer.Deserialize<Reply>(line)??new(Error:"Пустой ответ приложения."));
        }
        finally{pending?.TrySetCanceled();}
    }

    public async Task<Reply> Execute(Request request,bool observer,CancellationToken cancel)
    {
        if(observer&&!Protocol.ReadAction(request.Action))return new(Error:"Доступно только чтение.");
        await gate.WaitAsync(cancel);
        try
        {
            pending=new(TaskCreationOptions.RunContinuationsAsynchronously);
            await output.WriteLineAsync(JsonSerializer.Serialize(new LocalCommand(request,observer)));
            // A disconnected client must not make the next caller consume its response.
            return await pending.Task;
        }
        finally{pending=null;gate.Release();}
    }
}
