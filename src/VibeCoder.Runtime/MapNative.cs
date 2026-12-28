using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace VibeCoder.Runtime;

internal sealed class MapNative(MapBuildSpec spec,Func<MapCommand,CancellationToken,Task<MapReceipt>> send,MapTool[]? catalog=null)
{
    readonly SemaphoreSlim gate=new(1,1);
    public readonly MapTool[] Tools=catalog??spec.Tools.Distinct().Select(k=>MapTools.All[k]).ToArray();
    internal MapServerLaunch Launch(string file,string token)=>new(file,token,Tools.Select(t=>t.Name).ToArray());
    public int Count {get;private set;}
    internal TaskCompletionSource Listed {get;}=new(TaskCreationOptions.RunContinuationsAsynchronously);
    public async Task<MapReceipt> Invoke(string id,string name,JsonObject args,CancellationToken cancel)
    {
        await gate.WaitAsync(cancel);
        try
        {
            if(!spec.Tools.Contains(name))return new(id,false,0,Error:new("DENIED","Инструмент не разрешён.",0));
            var receipt=await send(new(spec.Session,id,Count+1,name,args),cancel);
            if(receipt.Error?.Code!="SEQUENCE"&&delivered.Add(id))Count++;
            return receipt;
        }
        finally{gate.Release();}
    }
    readonly HashSet<string> delivered=[];
}

// The stdio child has no database, UI, project path or credentials. It can reach only
// the private pipe of its own turn. Untrusted payloads still pass through MapCommandSession.
public static class MapMcp
{
    internal static string Executable
    {
        get
        {
            string file=OperatingSystem.IsWindows()?"VibeCoder.Server.exe":"VibeCoder.Server";
            var nested=Path.Combine(AppContext.BaseDirectory,"Server",file);
            return File.Exists(nested)?nested:Path.Combine(AppContext.BaseDirectory,file);
        }
    }
    static readonly UTF8Encoding Utf8=new(false,true);
    public static async Task<int> Relay(string name)
    {
        if(!Guid.TryParseExact(name,"N",out _))return 2;
        using var pipe=new NamedPipeClientStream(".","vc-map-"+name,PipeDirection.InOut,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
        await pipe.ConnectAsync(10000);
        using var stop=new CancellationTokenSource();
        var input=Console.OpenStandardInput();var output=Console.OpenStandardOutput();
        var write=input.CopyToAsync(pipe,stop.Token);
        var read=pipe.CopyToAsync(output,stop.Token);
        await Task.WhenAny(read,write);stop.Cancel();return 0;
    }
    internal static async Task<string> Start(Turn turn,MapNative bridge)
    {
        if(!File.Exists(Executable))throw new IOException("Служба MCP не установлена. Выберите JSON Lines или сборку с папкой Server.");
        string name=Guid.NewGuid().ToString("N");
        using var stop=CancellationTokenSource.CreateLinkedTokenSource(turn.Cancel);
        var service=Serve(name,bridge,stop.Token);
        var agent=AgentExecution.Create(turn.Doc);
        try
        {
            await agent.Run(turn with{MapServer=bridge.Launch(Executable,name)});
            if(bridge.Count==0)throw new IOException("CLI не вызвал инструменты карты. Попробуйте режим JSON Lines.");
            return turn.Doc.Live;
        }
        finally
        {
            stop.Cancel();
            try{await service;}catch(OperationCanceledException){}catch(IOException){}
        }
    }

    internal static async Task Serve(string token,MapNative bridge,CancellationToken cancel)
    {
        while(!cancel.IsCancellationRequested)
        {
            using var pipe=new NamedPipeServerStream("vc-map-"+token,PipeDirection.InOut,1,PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
            await pipe.WaitForConnectionAsync(cancel);
            using var input=new StreamReader(pipe,Utf8,false,4096,true);
            using var output=new StreamWriter(pipe,Utf8,4096,true){AutoFlush=true};
            bool ready=false;
            var server=new{name="VibeCoder.MindMap",version="1.0.0"};
            string[] versions=["2025-11-25","2025-06-18","2025-03-26","2024-11-05"];
            using var disconnected=CancellationTokenSource.CreateLinkedTokenSource(cancel);
            var active=new System.Collections.Concurrent.ConcurrentDictionary<string,CancellationTokenSource>();
            var writes=new SemaphoreSlim(1);
            async Task Reply(object data)
            {
                await writes.WaitAsync(disconnected.Token);
                try{await output.WriteLineAsync(JsonSerializer.Serialize(data,MapTools.Json).AsMemory(),disconnected.Token);}
                finally{writes.Release();}
            }
            async Task Invoke(JsonNode id,JsonNode? p,CancellationTokenSource op)
            {
                try
                {
                    if(p?["arguments"] is not JsonObject args)throw new JsonException();
                    var result=await bridge.Invoke("mcp-"+id,p.Str("name"),args,op.Token);
                    if(!op.IsCancellationRequested)await Reply(new{jsonrpc="2.0",id,result=new{isError=!result.Success,
                        content=new[]{new{type="text",text=JsonSerializer.Serialize(result,MapTools.Json)}},structuredContent=result}});
                }
                catch(OperationCanceledException){}
                catch(Exception e) when(e is IOException or InvalidOperationException or JsonException)
                {
                    if(!op.IsCancellationRequested)await Reply(new{jsonrpc="2.0",id,error=new{code=-32602,message="Invalid tool request"}});
                }
                finally{active.TryRemove(id.ToString(),out _);op.Dispose();}
            }
            var pending=new List<Task>();
            try
            {
                while(await input.ReadLineAsync(cancel) is {} line)
                {
                    if(line.Length>MapTools.Limit+2048)break;
                    JsonObject msg;
                    try{msg=JsonNode.Parse(line) as JsonObject??throw new JsonException();}
                    catch(JsonException){await Reply(new{jsonrpc="2.0",id=(object?)null,error=new{code=-32700,message="Parse error"}});continue;}
                    var method=msg.Str("method");var p=msg["params"] as JsonObject;
                    if(method=="notifications/cancelled")
                    {
                        if(active.TryGetValue(p.Str("requestId"),out var item))try{item.Cancel();}catch(ObjectDisposedException){}
                        continue;
                    }
                    if(msg["id"] is not JsonValue id)continue;
                    object? payload=null;
                    if(method=="initialize")
                    {
                        string version=p.Str("protocolVersion");ready=true;
                        payload=new{protocolVersion=versions.Contains(version)?version:versions[0],capabilities=new{tools=new{listChanged=false}},serverInfo=server};
                    }
                    else if(method=="ping")payload=new{};
                    else if(ready&&method=="tools/list")payload=new{tools=bridge.Tools.Select(t=>new{name=t.Name,
                        description=t.Description+" Returns commandId, success, revision, nodeId/data or error.",inputSchema=t.Schema})};
                    else if(ready&&method=="tools/call"&&active.Count<8&&id.ToString().Length<=96)
                    {
                        pending.RemoveAll(t=>t.IsCompleted);
                        var op=CancellationTokenSource.CreateLinkedTokenSource(disconnected.Token);
                        if(active.TryAdd(id.ToString(),op)){pending.Add(Invoke(id,p,op));continue;}
                        op.Dispose();
                    }
                    if(ready&&method=="tools/list")bridge.Listed.TrySetResult();
                    if(payload!=null)await Reply(new{jsonrpc="2.0",id,result=payload});
                    else await Reply(new{jsonrpc="2.0",id,error=new{code=-32601,message="Unsupported method or uninitialized session"}});
                }
            }
            catch(IOException){}
            finally
            {
                disconnected.Cancel();
                try{await Task.WhenAll(pending);}catch(OperationCanceledException){}catch(IOException){}
                writes.Dispose();
            }
        }
    }
}
