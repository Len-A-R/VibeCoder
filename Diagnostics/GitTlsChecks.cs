using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace VibeCoder;

internal static partial class SelfTest
{
    // A disposable, read-only dumb-HTTP remote on loopback. No credential challenge.
    static async Task VerifyGitTls(GitConfig config,X509Certificate2 certificate,CancellationToken cancel)
    {
        // Windows Schannel requires a key handle that it can reopen while serving TLS.
        using var serverCert=X509CertificateLoader.LoadPkcs12(certificate.Export(X509ContentType.Pfx),null);
        using var listener=new TcpListener(IPAddress.Loopback,0);
        listener.Start();
        var url="https://127.0.0.1:"+((IPEndPoint)listener.LocalEndpoint).Port;
        var profile=config.Accounts.Single() with {Server=url,Login="",Manager=false};
        profile.Validate();
        using var stop=CancellationTokenSource.CreateLinkedTokenSource(cancel);
        stop.CancelAfter(TimeSpan.FromSeconds(12));
        int requests=0;
        async Task Serve()
        {
            while(!stop.IsCancellationRequested)
            {
                using var client=await listener.AcceptTcpClientAsync(stop.Token);
                await using var stream=new SslStream(client.GetStream());
                await stream.AuthenticateAsServerAsync(new SslServerAuthenticationOptions{ServerCertificate=serverCert},stop.Token);
                using var input=new StreamReader(stream,Encoding.ASCII,leaveOpen:true);
                var first=await input.ReadLineAsync(stop.Token);
                while(await input.ReadLineAsync(stop.Token) is {Length:>0}){}
                string body=first?.Contains("info/refs")==true?new string('1',40)+"\trefs/heads/main\n":"ref: refs/heads/main\n";
                var response=$"HTTP/1.1 200 OK\r\nContent-Type: text/plain\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n{body}";
                await stream.WriteAsync(Encoding.ASCII.GetBytes(response),stop.Token);
                requests++;
            }
        }
        var server=Serve();
        try{await GitSetup.TestConnection(config with {Accounts=[profile]},url+"/test.git",stop.Token);}
        finally
        {
            stop.Cancel();
            try{await server;}catch(OperationCanceledException){}
        }
        Check(requests>0,"Git verified local HTTPS remote with temporary PEM trust");
    }
}
