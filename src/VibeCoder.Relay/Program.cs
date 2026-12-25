using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;

// Pairs two outbound WebSockets. The application TLS stream passes through
// unchanged. This process never dials a destination supplied by a client.
var secret=Environment.GetEnvironmentVariable("VIBECODER_RELAY_TOKEN")?.Trim();
if(secret?.Length!=64||!secret.All(Uri.IsHexDigit))
{
    Console.Error.WriteLine("VIBECODER_RELAY_TOKEN must contain 64 hexadecimal characters.");
    return 2;
}
var credential=Encoding.ASCII.GetBytes("Bearer "+secret);
var builder=WebApplication.CreateSlimBuilder(args);
builder.Logging.ClearProviders();
builder.WebHost.ConfigureKestrel(k=>{
    k.AddServerHeader=false;k.Limits.MaxConcurrentConnections=192;
    k.Limits.MaxConcurrentUpgradedConnections=128;k.Limits.MaxRequestBodySize=0;
    k.Limits.RequestHeadersTimeout=TimeSpan.FromSeconds(10);
});
var app=builder.Build();
app.UseWebSockets(new WebSocketOptions{KeepAliveInterval=TimeSpan.FromSeconds(20)});
var waiting=new ConcurrentDictionary<string,Slot>();
app.MapGet("/health",()=>Results.Text("ok"));
app.MapGet("/v1/{role}",async (HttpContext context,string role)=>{
    var headers=context.Request.Headers;
    string room=headers["X-VC-Route"].ToString();
    var cancel=context.RequestAborted;
    if(role is not ("host" or "join")||!context.WebSockets.IsWebSocketRequest||
       headers.ContainsKey("Origin")||room.Length!=64||!room.All(Uri.IsHexDigit))
    {context.Response.StatusCode=400;return;}
    if(role=="host"&&!CryptographicOperations.FixedTimeEquals(credential,Encoding.ASCII.GetBytes(headers.Authorization.ToString())))
    {context.Response.StatusCode=401;return;}
    try
    {
        if(role=="host")
        {
            using var host=await context.WebSockets.AcceptWebSocketAsync();
            var slot=new Slot(host,cancel);
            if(!waiting.TryAdd(room,slot))return;
            try
            {
                await host.SendAsync(new byte[]{1},WebSocketMessageType.Binary,true,cancel);
                slot.Ready.TrySetResult();
                await slot.Finished.Task.WaitAsync(TimeSpan.FromSeconds(60),cancel);
            }
            catch(TimeoutException)
            {
                // A matched pair owns the socket until either participant leaves.
                if(!waiting.TryRemove(new KeyValuePair<string,Slot>(room,slot)))
                    await slot.Finished.Task.WaitAsync(cancel);
                else await host.SendAsync(new byte[]{3},WebSocketMessageType.Binary,true,cancel);
            }
            finally{slot.Ready.TrySetCanceled();waiting.TryRemove(new KeyValuePair<string,Slot>(room,slot));}
            return;
        }
        if(!waiting.TryRemove(room,out var match)){context.Response.StatusCode=503;return;}
        try
        {
            await match.Ready.Task.WaitAsync(cancel);
            using var peer=await context.WebSockets.AcceptWebSocketAsync();
            using var lifetime=CancellationTokenSource.CreateLinkedTokenSource(cancel,match.Cancel);
            var token=lifetime.Token;
            await match.Host.SendAsync(new byte[]{2},WebSocketMessageType.Binary,true,token);
            using var a=WebSocketStream.Create(match.Host,WebSocketMessageType.Binary,false);
            using var b=WebSocketStream.Create(peer,WebSocketMessageType.Binary,false);
            var outbound=a.CopyToAsync(b,32768,token);
            var inbound=b.CopyToAsync(a,32768,token);
            await Task.WhenAny(outbound,inbound);
            lifetime.Cancel();peer.Abort();match.Host.Abort();
            await Task.WhenAll(outbound,inbound);
        }
        finally{match.Finished.TrySetResult();}
    }
    catch(Exception e) when(e is IOException or OperationCanceledException or WebSocketException or ObjectDisposedException){}
});
await app.RunAsync();
return 0;

sealed class Slot(WebSocket host,CancellationToken cancel)
{
    internal WebSocket Host=>host;
    internal CancellationToken Cancel=>cancel;
    internal TaskCompletionSource Ready {get;}=new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal TaskCompletionSource Finished {get;}=new(TaskCreationOptions.RunContinuationsAsynchronously);
}
