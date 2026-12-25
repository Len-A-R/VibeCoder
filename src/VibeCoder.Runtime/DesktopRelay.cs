using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;

namespace VibeCoder.Runtime;

// Autostart is only requested for a previously enabled pairing.
public sealed class DesktopRelay : IDisposable
{
    readonly IProjectEndpoint endpoint;
    readonly bool control;
    readonly string address;
    readonly DevicePairing? pairing;
    public bool RequireConfirmation {get;init;}=true;
    public bool Resume {get;init;}
    readonly Process server;
    readonly CancellationTokenSource stop=new();
    public event Action? Closed;
    public DeviceAccess? Devices {get;private set;}
    public int InitialMode {get;init;}=-1;
    public bool InitialFiles {get;init;}
    public bool InitialGit {get;init;}
    public bool Running=>!stop.IsCancellationRequested&&!server.HasExited;
    public string Code=>Devices?.Code??"";
    RelayTunnel? tunnel;
    IPEndPoint? target;
    public string RelayStatus=>tunnel?.Status??"Отключён";
    public void ReloadRelay()
    {
        tunnel?.Dispose();tunnel=null;
        if(Devices==null||target==null||stop.IsCancellationRequested)return;
        Devices.Route=pairing?.Relay?.Route;
        if(pairing?.Relay is {} options)
        {
            tunnel=new RelayTunnel(options,target);
            tunnel.Start();
        }
    }

    public DesktopRelay(IProjectEndpoint endpoint,string address,bool control,int port=58439,DevicePairing? pairing=null,string? serverDirectory=null)
    {
        this.endpoint=endpoint;this.control=control;this.address=address;this.pairing=pairing;
        var executable=Path.Combine(serverDirectory??Path.Combine(AppContext.BaseDirectory,"Server"),OperatingSystem.IsWindows()?"VibeCoder.Server.exe":"VibeCoder.Server");
        if(!File.Exists(executable))throw new IOException("Служба не установлена. Нужна папка Server рядом с VibeCoder.exe.");
        var info=new ProcessStartInfo(executable){UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=Path.GetDirectoryName(executable)!,
            RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardInputEncoding=new UTF8Encoding(false),
            StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8};
        info.ArgumentList.Add("--desktop");info.ArgumentList.Add(IPAddress.Parse(address).ToString());info.ArgumentList.Add(port.ToString());
        if(pairing!=null)info.ArgumentList.Add("--paired");
        server=Process.Start(info)??throw new IOException("Не удалось запустить службу.");
        server.ErrorDataReceived+=(_,_)=>{};server.BeginErrorReadLine();
    }

    public async Task Start()
    {
        try
        {
            if(pairing!=null)
                await server.StandardInput.WriteLineAsync(JsonSerializer.Serialize(pairing.Identity));
            var response=await server.StandardOutput.ReadLineAsync(stop.Token).AsTask().WaitAsync(TimeSpan.FromSeconds(15));
            if(response==null)throw new IOException("Служба не запустилась. Проверьте адрес и порт 58439.");
            var access=JsonSerializer.Deserialize<ConnectionInfo>(response)??throw new IOException("Нет данных подключения.");
            stop.Token.ThrowIfCancellationRequested();
            Devices=pairing?.Attach(address,access)??new DeviceAccess(access.Control);
            if(!Resume)Devices.Invite(InitialMode<0?(control?2:0):InitialMode,InitialGit,InitialFiles);
            target=new IPEndPoint(IPAddress.Parse(address),new Uri(access.Control.Split('|')[0]).Port);
            ReloadRelay();_=Pump();
        }
        catch{Dispose();throw;}
    }

    async Task Pump()
    {
        try
        {
            while(await server.StandardOutput.ReadLineAsync(stop.Token) is {} line)
            {
                if(stop.IsCancellationRequested)break;
                Reply reply;
                try
                {
                    var command=JsonSerializer.Deserialize<LocalCommand>(line)!;
                    var request=command.Command;
                    var denied=new Reply(Error:"Доступ отозван или приглашение уже использовано. Получите новую строку.",Revoked:true);
                    if(RequireConfirmation&&Devices?.RequestAccess(request.Device,request.Action) is {} waiting)reply=waiting;
                    else if(Devices?.Authorize(request.Device,request.Action) is not {} device)reply=denied;
                    else
                    {
                        var rights=device.Rights;
                        if(rights.Observer&&!Protocol.ReadAction(request.Action)||!rights.Git&&request.Action=="change"||
                            !rights.Edit&&request.Action=="send"&&request.Edit)
                            reply=new(Error:"Нет разрешения на это действие.");
                        else
                        {
                            var scoped=request with {Device=null,Rights=rights};
                            reply=await endpoint.Execute(scoped,command.Observer||rights.Observer,stop.Token);
                            if(Devices?.Devices.Contains(device)!=true)reply=denied;
                            else if(device.Rights!=rights)reply=new(Error:"Права доступа изменились. Обновите данные.");
                            else if(request.Action=="list")reply=reply with{RelayKnown=true,Relay=Devices.Route};
                        }
                    }
                }
                catch(Exception){reply=new(Error:"Действие недоступно. Проверьте состояние проекта на компьютере.");}
                if(!stop.IsCancellationRequested)await server.StandardInput.WriteLineAsync(JsonSerializer.Serialize(reply));
            }
        }
        catch(Exception) when(stop.IsCancellationRequested||server.HasExited){}
        catch(IOException){}
        finally{Dispose();}
    }

    public void Dispose()
    {
        if(stop.IsCancellationRequested)return;
        stop.Cancel();tunnel?.Dispose();Devices?.Clear();Devices=null;
        try{server.StandardInput.Close();}catch(IOException){}
        _=Task.Run(async ()=>{
            try
            {
                using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(4));
                await server.WaitForExitAsync(timeout.Token);
            }
            catch(OperationCanceledException){try{if(!server.HasExited)server.Kill();}catch(InvalidOperationException){}}
            finally{server.Dispose();}
        });
        Closed?.Invoke();
    }
}
