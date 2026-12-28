using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace VibeCoder.Runtime;

// Direct APIs speak function calling. Keep a single MCP client for the whole turn,
// including multiple streamed tool calls, with the same server and validation as CLI.
internal sealed class AnalysisMcp(string token):IDisposable
{
    readonly NamedPipeClientStream pipe=new(".","vc-map-"+token,PipeDirection.InOut,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
    StreamReader input=null!;
    StreamWriter output=null!;
    int sequence;
    public void Dispose(){output?.Dispose();input?.Dispose();pipe.Dispose();}
    async Task<JsonNode> Call(string method,object args,CancellationToken cancel)
    {
        var line=JsonSerializer.Serialize(new{jsonrpc="2.0",id=++sequence,method,@params=args},MapTools.Json);
        await output.WriteLineAsync(line.AsMemory(),cancel);
        var msg=JsonNode.Parse(await input.ReadLineAsync(cancel)??throw new EndOfStreamException());
        if(msg?["id"]?.GetValue<int>()!=sequence||msg["result"]==null)throw new IOException("Сервер анализа отклонил запрос.");
        return msg["result"]!;
    }
    internal async Task<MapNative> Connect(CancellationToken cancel)
    {
        await pipe.ConnectAsync(5000,cancel);
        input=new(pipe,new UTF8Encoding(false));output=new(pipe,new UTF8Encoding(false)){AutoFlush=true};
        await Call("initialize",new{protocolVersion="2025-11-25",capabilities=new{},clientInfo=new{name="VibeCoder",version="1"}},cancel);
        await output.WriteLineAsync("""{"jsonrpc":"2.0","method":"notifications/initialized"}""");
        var tools=await Call("tools/list",new{},cancel);
        var catalog=tools.Items("tools").Select(n=>new MapTool(n.Str("name"),n.Str("description"),MapGrant.Read,n!["inputSchema"]!.AsObject())).ToArray();
        Dictionary<string,MapReceipt> delivered=[];
        async Task<MapReceipt> Invoke(MapCommand command,CancellationToken ct)
        {
            if(delivered.TryGetValue(command.CommandId,out var previous))return previous;
            var result=await Call("tools/call",new{name=command.Tool,arguments=command.Arguments},ct);
            return delivered[command.CommandId]=result["structuredContent"]!.Deserialize<MapReceipt>(MapTools.Json)! with{CommandId=command.CommandId};
        }
        return new(new(token,"","","",catalog.Select(t=>t.Name).ToArray()),Invoke,catalog);
    }
}

internal interface IAnalysisPeer:IAgent
{
    Task Run(Turn turn,MapNative tools);
}
