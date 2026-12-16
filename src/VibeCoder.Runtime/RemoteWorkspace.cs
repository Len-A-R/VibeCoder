using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;

namespace VibeCoder.Runtime;

public sealed class RemoteWorkspace : IWorkspace
{
    readonly HttpClient http;
    public RemoteWorkspace(string connection)
    {
        string[] fields=connection.Trim().Split('|',StringSplitOptions.TrimEntries);
        if(fields.Length!=3||!Uri.TryCreate(fields[0],UriKind.Absolute,out var address)||
            address.Scheme!=Uri.UriSchemeHttps||address.UserInfo!=""||address.AbsolutePath!="/"||address.Query!=""||address.Fragment!=""||
            fields[1].Length!=64||fields[2].Length!=64||!fields[1].All(Uri.IsHexDigit)||!fields[2].All(Uri.IsHexDigit))
            throw new ArgumentException("Нужна строка подключения, выданная службой VibeCoder.");
        var pin=Convert.FromHexString(fields[1]);
        var handler=new SocketsHttpHandler{AllowAutoRedirect=false,UseProxy=false,UseCookies=false,ConnectTimeout=TimeSpan.FromSeconds(7)};
        handler.SslOptions.RemoteCertificateValidationCallback=(_,cert,_,_)=>cert!=null&&
            CryptographicOperations.FixedTimeEquals(pin,SHA256.HashData(cert.GetRawCertData()));
        http=new HttpClient(handler){BaseAddress=address,Timeout=TimeSpan.FromSeconds(45),MaxResponseContentBufferSize=32*1024*1024};
        http.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",fields[2]);
    }
    public async Task<Reply> Call(Request command,CancellationToken cancel=default)
    {
        using var response=await http.PostAsJsonAsync(Protocol.Route,command,cancel).ConfigureAwait(false);
        if(response.StatusCode==HttpStatusCode.Unauthorized)return new(Error:"Доступ отклонён. Проверьте строку подключения.");
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<Reply>(cancel).ConfigureAwait(false)??throw new IOException("Служба вернула пустой ответ.");
    }

    public ValueTask DisposeAsync(){http.Dispose();return ValueTask.CompletedTask;}
}
