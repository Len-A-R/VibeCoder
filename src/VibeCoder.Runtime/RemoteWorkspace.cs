using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Net.Http.Json;
using System.Security.Cryptography;

namespace VibeCoder.Runtime;

public sealed class RemoteWorkspace : IWorkspace
{
    readonly HttpClient http;
    readonly System.Collections.Concurrent.ConcurrentDictionary<string,RemoteWorkspace> projects;
    public RemoteWorkspace Connection {get;}
    public string ProjectId {get;private set;}="";
    public ProjectChoice[]? Projects {get;private set;}
    RemoteWorkspace(RemoteWorkspace parent,string id)
    {
        http=parent.http;Connection=parent.Connection;projects=parent.projects;ProjectId=id;
        Projects=parent.Projects;
    }
    public RemoteWorkspace Select(string id)
    {
        if(id==ProjectId)return this;
        if(id=="")return new RemoteWorkspace(this,id);
        return projects.GetOrAdd(id,key=>new RemoteWorkspace(this,key));
    }
    readonly string? direct;
    volatile RelayRoute? route;
    internal string? Invitation=>direct==null?null:direct+(route is {} via?"|"+via.Server+"|"+via.Room:"");
    public bool ViaRelay=>Connection.relayActive;
    volatile bool relayActive;
    internal bool RouteChanged;
    internal string? Session {get;}
    public string Host=>http.BaseAddress!.Host;
    public RemoteWorkspace(string connection):this(connection,null){}
    internal RemoteWorkspace(string connection,string? session)
    {
        Connection=this;projects=[];
        string[] fields=connection.Trim().Split('|',StringSplitOptions.TrimEntries);
        if(fields.Length is not (3 or 4 or 6)||fields.Length>=4&&(fields[3].Length!=64||!fields[3].All(Uri.IsHexDigit))||!Uri.TryCreate(fields[0],UriKind.Absolute,out var address)||
            address.Scheme!=Uri.UriSchemeHttps||address.UserInfo!=""||address.AbsolutePath!="/"||address.Query!=""||address.Fragment!=""||
            fields[1].Length!=64||fields[2].Length!=64||!fields[1].All(Uri.IsHexDigit)||!fields[2].All(Uri.IsHexDigit))
            throw new ArgumentException("Нужна строка подключения, выданная службой VibeCoder.");
        var pin=Convert.FromHexString(fields[1]);
        var handler=new SocketsHttpHandler{AllowAutoRedirect=false,UseProxy=false,UseCookies=false,ConnectTimeout=TimeSpan.FromSeconds(7)};
        handler.SslOptions.RemoteCertificateValidationCallback=(_,cert,_,_)=>cert!=null&&
            CryptographicOperations.FixedTimeEquals(pin,SHA256.HashData(cert.GetRawCertData()));
        if(fields.Length==6)route=RelayRoute.Parse(fields[4],fields[5]);
        if(fields.Length>=4&&!OperatingSystem.IsBrowser())
        {
            handler.ConnectTimeout=TimeSpan.FromSeconds(18);
            handler.ConnectCallback=OpenStream;
        }
        http=new HttpClient(handler){BaseAddress=address,Timeout=TimeSpan.FromSeconds(45),MaxResponseContentBufferSize=32*1024*1024};
        if(fields.Length>=4)
        {
            direct=string.Join("|",fields.Take(4));
            Session=session??Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            if(Session.Length!=64||!Session.All(Uri.IsHexDigit))throw new InvalidDataException("Ошибка ключа устройства.");
            http.DefaultRequestHeaders.Add("X-VC-Invitation",fields[3]);
            http.DefaultRequestHeaders.Add("X-VC-Session",Session);
            http.DefaultRequestHeaders.Add("X-VC-Platform",OperatingSystem.IsAndroid()?"Android":OperatingSystem.IsIOS()?"iOS":
                OperatingSystem.IsMacOS()?"macOS":OperatingSystem.IsLinux()?"Linux":"Windows");
        }
        http.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",fields[2]);
    }
    async ValueTask<Stream> OpenStream(SocketsHttpConnectionContext context,CancellationToken cancel)
    {
        var via=route;
        var endpoint=context.DnsEndPoint;
        if(via==null||!http.BaseAddress!.IsLoopback)
        {
            var tcp=new Socket(SocketType.Stream,ProtocolType.Tcp){NoDelay=true};
            try
            {
                using var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancel);
                timeout.CancelAfter(TimeSpan.FromSeconds(via==null?7:2));
                await tcp.ConnectAsync(endpoint,timeout.Token).ConfigureAwait(false);
                relayActive=false;return new NetworkStream(tcp,true);
            }
            catch(Exception e)
            {
                tcp.Dispose();
                if(via==null||cancel.IsCancellationRequested||e is not (SocketException or OperationCanceledException))throw;
            }
        }
        var socket=await via.Connect(null,cancel).ConfigureAwait(false);
        relayActive=true;
        return WebSocketStream.Create(socket,WebSocketMessageType.Binary,true);
    }
    async Task<HttpResponseMessage> Send(Request command,CancellationToken cancel)
    {
        var host=http.BaseAddress!.Host;
        var hint=Connection.route==null?"Проверьте доступ и диагностику сети на ПК. Вне домашней сети нужен VPN или Relay.":
            "Проверьте доступ к проектам на ПК и состояние Relay в диспетчере устройств.";
        try{return await http.PostAsJsonAsync(Protocol.Route,command,cancel).ConfigureAwait(false);}
        catch(OperationCanceledException ex) when(!cancel.IsCancellationRequested)
        {
            throw new TimeoutException($"Компьютер {host} не ответил вовремя. "+hint,ex);
        }
        catch(HttpRequestException ex) when(ex.HttpRequestError is HttpRequestError.ConnectionError or HttpRequestError.NameResolutionError)
        {
            throw new HttpRequestException(ex.HttpRequestError,$"Не удалось подключиться к {host}. "+hint,ex);
        }
        catch(HttpRequestException ex) when(ex.HttpRequestError==HttpRequestError.SecureConnectionError)
        {
            throw new HttpRequestException(ex.HttpRequestError,$"Не удалось подтвердить защищённое соединение с {host}. Получите новое приглашение на компьютере.",ex);
        }
    }

    public async Task<Reply> Pair(Action<string> showCode,CancellationToken cancel)
    {
        string? code=null;
        while(true)
        {
            var result=await Call(new("list"),cancel);
            if(result.PairingCode is not {} current)return result;
            if(code==null){code=current;showCode(code);}
            else if(current!=code)throw new IOException("Срок подтверждения истёк. Повторите подключение.");
            await Task.Delay(1000,cancel);
        }
    }

    public async Task<Reply> Call(Request command,CancellationToken cancel=default)
    {
        if(command.ProjectId=="")command=command with {ProjectId=ProjectId};
        using var response=await Send(command,cancel).ConfigureAwait(false);
        if(response.StatusCode==HttpStatusCode.Unauthorized)return new(Error:"Доступ отклонён. Получите новую строку на компьютере.",Revoked:true);
        response.EnsureSuccessStatusCode();
        var result=await response.Content.ReadFromJsonAsync<Reply>(cancel).ConfigureAwait(false)??throw new IOException("Служба вернула пустой ответ.");
        if(command.Action=="list"&&result.RelayKnown&&!result.Revoked&&result.Relay!=Connection.route)
        {
            Connection.route=result.Relay is {} via?RelayRoute.Parse(via.Server,via.Room):null;
            Connection.RouteChanged=true;
        }
        if(command.Action=="list"&&result.Projects!=null)
        {
            Projects=result.Projects;
            if(ProjectId==""&&result.ProjectId!="")
            {
                ProjectId=result.ProjectId;
                projects.TryAdd(ProjectId,this);
            }
        }
        return result;
    }

    public ValueTask DisposeAsync(){http.Dispose();return ValueTask.CompletedTask;}
}
