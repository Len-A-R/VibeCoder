using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;

namespace VibeCoder.Runtime;

public sealed record RelayRoute(string Server,string Room)
{
    internal static RelayRoute Parse(string server,string room)
    {
        if(room==null||server==null||room.Length!=64||!room.All(Uri.IsHexDigit)||server.Length>250||
           !Uri.TryCreate(server,UriKind.Absolute,out var uri)||uri.UserInfo!=""||uri.Query!=""||uri.Fragment!=""||
           uri.AbsolutePath!="/"||uri.Scheme!="https"&&!(uri.Scheme=="http"&&uri.IsLoopback))
            throw new ArgumentException("Введите HTTPS-адрес Relay без пути, например https://relay.example.org.");
        return new(uri.GetLeftPart(UriPartial.Authority),room);
    }
    internal async Task<ClientWebSocket> Connect(string? token,CancellationToken cancel,int retries=5)
    {
        var ws=new ClientWebSocket();
        try
        {
            var url=new UriBuilder(Server);
            url.Scheme=url.Scheme=="https"?"wss":"ws";
            url.Path=token==null?"/v1/join":"/v1/host";
            ws.Options.CollectHttpResponseDetails=true;
            ws.Options.SetRequestHeader("X-VC-Route",Room);
            if(token!=null)ws.Options.SetRequestHeader("Authorization","Bearer "+token);
            ws.Options.KeepAliveInterval=TimeSpan.FromSeconds(15);
            // The waiting host socket is not read by the broker until matched.
            // Use unsolicited keepalives while idle, not ping/ack timeouts.
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancel);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            await ws.ConnectAsync(url.Uri,timeout.Token).ConfigureAwait(false);
            return ws;
        }
        catch(WebSocketException) when(token==null&&retries>0&&ws.HttpStatusCode==HttpStatusCode.ServiceUnavailable)
        {
            ws.Dispose();
            await Task.Delay(250,cancel).ConfigureAwait(false);
            return await Connect(null,cancel,retries-1).ConfigureAwait(false);
        }
        catch{ws.Dispose();throw;}
    }
}

public sealed class RelaySettings
{
    public required RelayRoute Route {get;init;}
    public required string Token {get;init;}
    internal static RelaySettings Create(string server,string token,RelaySettings? existing)
    {
        if(token.Length==0&&existing!=null&&existing.Route.Server==server.TrimEnd('/'))token=existing.Token;
        if(token.Length!=64||!token.All(Uri.IsHexDigit))
            throw new ArgumentException("Ключ Relay должен содержать 64 шестнадцатеричных символа.");
        var route=RelayRoute.Parse(server,existing?.Route.Room??Convert.ToHexString(RandomNumberGenerator.GetBytes(32)));
        return new(){Route=route,Token=token};
    }
}

// One idle outbound socket per desktop. A new one is opened as soon as the
// broker matches a phone. Only the local, pinned HTTPS service is bridged.
internal sealed class RelayTunnel(RelaySettings settings,IPEndPoint target):IDisposable
{
    readonly CancellationTokenSource stop=new();
    readonly SemaphoreSlim capacity=new(12);
    internal volatile string Status="Подключение…";
    internal void Start()=>_=Task.Run(Listen);
    static async Task<byte> Signal(ClientWebSocket socket,CancellationToken cancel)
    {
        var data=new byte[1];
        var r=await socket.ReceiveAsync(data,cancel);
        if(r.MessageType!=WebSocketMessageType.Binary||!r.EndOfMessage||r.Count!=1)
            throw new IOException("Relay недоступен.");
        return data[0];
    }
    async Task Listen()
    {
        var token=stop.Token;
        int delay=1;
        while(!token.IsCancellationRequested)
        {
            ClientWebSocket? ws=null;
            try
            {
                ws=await settings.Route.Connect(settings.Token,token);
                using var wait=CancellationTokenSource.CreateLinkedTokenSource(token);
                wait.CancelAfter(TimeSpan.FromSeconds(10));
                if(await Signal(ws,wait.Token)!=1)throw new IOException();
                delay=1;Status="Подключён";
                wait.CancelAfter(TimeSpan.FromSeconds(75));
                byte action=await Signal(ws,wait.Token);
                if(action==3)continue;
                if(action!=2)throw new IOException();
                if(capacity.Wait(0)){_=Bridge(ws,token);ws=null;}
            }
            catch(Exception) when(!token.IsCancellationRequested)
            {
                Status="Нет связи. Проверьте адрес и ключ Relay";
                await Task.Delay(TimeSpan.FromSeconds(delay),token);
                delay=Math.Min(20,delay*2);
            }
            catch(Exception) when(token.IsCancellationRequested){return;}
            finally{ws?.Dispose();}
        }
    }
    async Task Bridge(ClientWebSocket ws,CancellationToken cancel)
    {
        try
        {
            using var tcp=new TcpClient(target.AddressFamily);
            await tcp.ConnectAsync(target.Address,target.Port,cancel);
            using var remote=WebSocketStream.Create(ws,WebSocketMessageType.Binary,false);
            using var local=tcp.GetStream();
            using var linked=CancellationTokenSource.CreateLinkedTokenSource(cancel);
            var receive=remote.CopyToAsync(local,32768,linked.Token);
            var send=local.CopyToAsync(remote,32768,linked.Token);
            await Task.WhenAny(receive,send);
            linked.Cancel();ws.Abort();tcp.Close();
            await Task.WhenAll(receive,send);
        }
        catch(Exception e) when(e is IOException or OperationCanceledException or SocketException or WebSocketException or ObjectDisposedException){}
        finally{ws.Dispose();capacity.Release();}
    }
    public void Dispose()=>stop.Cancel();
}
