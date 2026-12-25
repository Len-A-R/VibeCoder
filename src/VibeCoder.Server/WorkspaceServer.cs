using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using VibeCoder.Runtime;

namespace VibeCoder.Server;

public sealed class WorkspaceServer : IAsyncDisposable
{
    readonly WebApplication web;
    readonly X509Certificate2 certificate;
    readonly string pin;
    readonly byte[] controller=RandomNumberGenerator.GetBytes(32),observer=RandomNumberGenerator.GetBytes(32);
    readonly SemaphoreSlim capacity=new(12);
    readonly SemaphoreSlim subscriptions=new(6);
    public string Connection(bool readOnly=false)=>web.Urls.Single()+"|"+pin+"|"+Convert.ToHexString(readOnly?observer:controller);
    public Task Wait(CancellationToken token=default)=>web.WaitForShutdownAsync(token);

    internal DesktopIdentity? Identity {get;}
    static byte[] Issue(IPAddress bind,bool paired)
    {
        using var rsa=RSA.Create(2048);
        var cert=new CertificateRequest("CN=VibeCoder",rsa,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
        var names=new SubjectAlternativeNameBuilder();names.AddIpAddress(bind);cert.CertificateExtensions.Add(names.Build());
        cert.CertificateExtensions.Add(new X509BasicConstraintsExtension(false,false,0,true));
        cert.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature|X509KeyUsageFlags.KeyEncipherment,true));
        using var issued=cert.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-2),paired?DateTimeOffset.UtcNow.AddYears(25):DateTimeOffset.UtcNow.AddDays(90));
        return issued.Export(X509ContentType.Pfx);
    }

    public WorkspaceServer(IProjectEndpoint service,IPAddress bind,int port,DesktopIdentity? identity=null,bool paired=false)
    {
        var pfx=identity?.Certificate??Issue(bind,paired);
        certificate=X509CertificateLoader.LoadPkcs12(pfx,null);
        if(paired)
        {
            if(identity!=null)controller=identity.Controller;
            if(controller.Length!=32||!certificate.HasPrivateKey)throw new InvalidDataException("Ошибка данных привязки.");
            Identity=new(){Certificate=pfx,Controller=controller};
        }
        pin=Convert.ToHexString(SHA256.HashData(certificate.RawData));
        var builder=WebApplication.CreateEmptyBuilder(new WebApplicationOptions{ContentRootPath=AppContext.BaseDirectory});
        builder.Logging.ClearProviders();
        builder.WebHost.UseKestrel(k=>{
            k.AddServerHeader=false;
            k.Limits.MaxRequestBodySize=13_000_000;
            k.Limits.MaxConcurrentConnections=48;
            k.Listen(bind,port,l=>l.UseHttps(certificate));
        });
        builder.Services.AddRouting();
        web=builder.Build();
        web.MapPost(Protocol.Route,async (HttpContext context)=>{
            context.Response.Headers.CacheControl="no-store";
            var auth=context.Request.Headers.Authorization.ToString();
            if(context.Request.Headers.ContainsKey("Origin")||!auth.StartsWith("Bearer ",StringComparison.Ordinal)||
                auth.Length!=71||!auth[7..].All(Uri.IsHexDigit))return Results.Unauthorized();
            var value=Convert.FromHexString(auth[7..]);
            bool readOnly=CryptographicOperations.FixedTimeEquals(value,observer);
            if(!readOnly&&!CryptographicOperations.FixedTimeEquals(value,controller))return Results.Unauthorized();
            DeviceClaim? claim=null;
            if(service is DesktopEndpoint)
            {
                var invite=context.Request.Headers["X-VC-Invitation"].ToString();
                var session=context.Request.Headers["X-VC-Session"].ToString();
                var platform=context.Request.Headers["X-VC-Platform"].ToString();
                if(invite.Length!=64||session.Length!=64||!invite.All(Uri.IsHexDigit)||!session.All(Uri.IsHexDigit))
                    return Results.Unauthorized();
                if(platform is not ("Windows" or "Android" or "iOS" or "Linux" or "macOS"))platform="Устройство";
                claim=new DeviceClaim(invite,Convert.ToHexString(SHA256.HashData(Convert.FromHexString(session))),
                    platform,context.Connection.RemoteIpAddress?.ToString()??"");
            }
            if(!capacity.Wait(0))return Results.StatusCode(429);
            try
            {
                if(!context.Request.HasJsonContentType())return Results.BadRequest();
                var request=await context.Request.ReadFromJsonAsync<Request>(context.RequestAborted);
                if(request==null||request.Id==null||request.Text==null||request.Title==null||
                    request.Answers?.Any(p=>p.Value==null||p.Value.Any(x=>x==null))==true)return Results.BadRequest();
                request=request with {Device=claim};
                bool acceptsImages=request.Action=="send"||request.Action=="input"&&request.Input?.Action is "enqueue" or "steer";
                if(request.Images!=null&&(!acceptsImages||request.Images.Length>4||request.Images.Any(x=>x==null)))return Results.BadRequest();
                if(request.Action=="watch"&&request.Version!="")
                {
                    if(!subscriptions.Wait(0))return Results.StatusCode(429);
                    try
                    {
                        // Keep HTTP open on the server, never hold the desktop pipe while waiting.
                        for(int i=0;i<20;i++)
                        {
                            var update=await service.Execute(request,readOnly,context.RequestAborted);
                            if(update.Events is not {Length:0}||update.Id!=request.Version)return Results.Json(update);
                            await Task.Delay(1000,context.RequestAborted);
                        }
                    }
                    finally{subscriptions.Release();}
                }
                return Results.Json(await service.Execute(request,readOnly,context.RequestAborted));
            }
            catch(JsonException){return Results.BadRequest();}
            catch(OperationCanceledException){return Results.StatusCode(499);}
            catch(Exception){return Results.Json(new Reply(Error:"Ошибка службы. Проверьте доступность проекта."));}
            finally{capacity.Release();}
        });
    }

    public Task Start(CancellationToken cancel=default)=>web.StartAsync(cancel);
    public async ValueTask DisposeAsync()
    {
        await web.DisposeAsync();
        capacity.Dispose();subscriptions.Dispose();certificate.Dispose();
    }
}
