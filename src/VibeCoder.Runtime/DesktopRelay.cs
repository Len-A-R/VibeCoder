using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace VibeCoder.Runtime;

// The desktop service is optional. Only explicit user action can start the companion executable.
public sealed class DesktopRelay : IDisposable
{
    public static string[] Addresses()=>NetworkInterface.GetAllNetworkInterfaces().Where(n=>n.OperationalStatus==OperationalStatus.Up)
        .SelectMany(n=>n.GetIPProperties().UnicastAddresses).Select(a=>a.Address)
        .Where(a=>a.AddressFamily==AddressFamily.InterNetwork&&!IPAddress.IsLoopback(a))
        .Select(a=>a.ToString()).Distinct().Prepend("127.0.0.1").ToArray();

    readonly IProjectEndpoint endpoint;
    readonly bool control;
    readonly Process server;
    readonly CancellationTokenSource stop=new();
    public event Action? Closed;
    public ConnectionInfo? Access {get;private set;}
    public bool Running=>!stop.IsCancellationRequested&&!server.HasExited;
    public string Code=>control?Access?.Control??"":Access?.View??"";

    public DesktopRelay(IProjectEndpoint endpoint,string address,bool control,int port=58439)
    {
        this.endpoint=endpoint;this.control=control;
        var executable=Path.Combine(AppContext.BaseDirectory,"Server",OperatingSystem.IsWindows()?"VibeCoder.Server.exe":"VibeCoder.Server");
        if(!File.Exists(executable))throw new IOException("Служба не установлена. Нужна папка Server рядом с VibeCoder.exe.");
        var info=new ProcessStartInfo(executable){UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=Path.GetDirectoryName(executable)!,
            RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardInputEncoding=new UTF8Encoding(false),
            StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8};
        info.ArgumentList.Add("--desktop");info.ArgumentList.Add(IPAddress.Parse(address).ToString());info.ArgumentList.Add(port.ToString());
        server=Process.Start(info)??throw new IOException("Не удалось запустить службу.");
        server.ErrorDataReceived+=(_,_)=>{};server.BeginErrorReadLine();
    }

    public async Task Start()
    {
        try
        {
            var response=await server.StandardOutput.ReadLineAsync(stop.Token).AsTask().WaitAsync(TimeSpan.FromSeconds(15));
            if(response==null)throw new IOException("Служба не запустилась. Проверьте адрес и порт 58439.");
            Access=JsonSerializer.Deserialize<ConnectionInfo>(response)??throw new IOException("Нет данных подключения.");
            _=Pump();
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
                    reply=await endpoint.Execute(command.Command,command.Observer||!control,stop.Token);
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
        stop.Cancel();Access=null;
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
