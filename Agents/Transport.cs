using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace VibeCoder;

public static class J
{
    public static string Str(this JsonNode? j,string k)=>j?[k]?.ToString()??"";
    public static JsonArray Items(this JsonNode? j,string k)=>j?[k] as JsonArray ?? [];
    public static string Short(this string value,int count=350)=>value.Length>count?value[..count]+"…":value;
}

public sealed class AgentProcess : IDisposable
{
    readonly Process process;
    readonly CancellationTokenRegistration registration;
    readonly CancellationToken ct;
    readonly StringBuilder errors = new();
    int next;
    public Action<string,JsonNode?> Event = (_,_)=>{};
    internal Func<JsonNode?,Task<object>>? UserInput {get;set;}
    public Func<string,JsonNode?,object?> Request = (_,_)=>null;

    static string Home=>Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    static string Local=>Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    public static string Resolve(string agent,Preferences prefs)
    {
        if(prefs.Paths.TryGetValue(agent,out var file)&&!string.IsNullOrWhiteSpace(file))return file;
        string? found;
        bool windows=OperatingSystem.IsWindows();
        if(windows&&agent=="Codex"&&CodexInstall.Find(Local) is {} codex)return codex;
        var dirs=(Environment.GetEnvironmentVariable("PATH")??"").Split(Path.PathSeparator)
            .Prepend(Path.Combine(Home,".local","bin")).Where(Path.IsPathFullyQualified);
        found=dirs.Select(x=>Path.Combine(x,agent.ToLowerInvariant()+(windows?".exe":""))).FirstOrDefault(File.Exists);
        if(found!=null)return found;
        if(!windows)return "";
        if(agent=="Claude")
        {
            var ext=Path.Combine(Home,@".vscode\extensions");
            if(Directory.Exists(ext))
                return Directory.GetDirectories(ext,"anthropic.claude-code-*-win32-x64")
                    .Select(x=>Path.Combine(x,@"resources\native-binary\claude.exe")).Where(File.Exists)
                    .OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault()??"";
        }
        if(agent=="Kimi" && File.Exists(found=Path.Combine(Local,@"VibeCoder\Tools\Kimi\2.10.0\package\dist\main.mjs")))return found;
        return "";
    }
    public AgentProcess(string agent,Preferences prefs,string cwd,CancellationToken cancel,params string[] args)
    {
        ct=cancel;
        ct.ThrowIfCancellationRequested();
        var exe=Resolve(agent,prefs);
        if(!File.Exists(exe))throw new FileNotFoundException($"Укажите путь к CLI {agent} в настройках.");
        if(!Directory.Exists(cwd))throw new DirectoryNotFoundException("Папка проекта недоступна: "+cwd);
        var utf=new UTF8Encoding(false);
        var info=new ProcessStartInfo(exe) { UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=cwd,
            RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,
            StandardInputEncoding=utf,StandardOutputEncoding=utf,StandardErrorEncoding=utf };
        if(exe.EndsWith(".mjs",StringComparison.OrdinalIgnoreCase))
        {
            var node=Path.Combine(Home,@".cache\codex-runtimes\codex-primary-runtime\dependencies\node\bin\node.exe");
            info.FileName=!OperatingSystem.IsWindows()?"node":File.Exists(node)?node:"node.exe";
            info.ArgumentList.Add(exe);
        }
        foreach(var arg in args)info.ArgumentList.Add(arg);
        // Keep the installed client in charge of authentication. Never pass keys from the API profile here.
        process=Process.Start(info)??throw new InvalidOperationException("Не удалось запустить "+agent);
        process.ErrorDataReceived+=(_,e)=>{if(e.Data!=null)lock(errors){if(errors.Length<3000)errors.AppendLine(e.Data);}};
        process.BeginErrorReadLine();
        registration=ct.Register(Kill);
    }
    public async Task Send(object msg)
    {
        ct.ThrowIfCancellationRequested();
        await process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(msg));
        await process.StandardInput.FlushAsync(ct);
    }
    public async Task<JsonNode> Read()
    {
        while(true)
        {
            var line=await process.StandardOutput.ReadLineAsync(ct);
            ct.ThrowIfCancellationRequested();
            if(line==null)
            {
                string message; lock(errors)message=errors.ToString();
                throw new IOException("Клиент завершил работу. "+message.Short(800));
            }
            if(line.TrimStart().StartsWith('{') && JsonNode.Parse(line) is JsonObject node)return node;
        }
    }
    public async Task<JsonNode> Call(string method,object args)
    {
        var id=++next;
        await Send(new {jsonrpc="2.0",id,method,@params=args});
        while(true)
        {
            var m=await Read();
            if(m["method"]!=null){await Dispatch(m);continue;}
            if(m.Str("id")!=id.ToString())continue;
            if(m["error"]!=null)throw new InvalidOperationException(method+" — "+m["error"].Str("message")+" "+m["error"].Str("data").Short());
            return m["result"]??new JsonObject();
        }
    }
    public async Task Dispatch(JsonNode m)
    {
        var method=m.Str("method");
        if(m["id"]==null){Event(method,m["params"]);return;}
        var answer=method=="item/tool/requestUserInput"&&UserInput!=null?await UserInput(m["params"]):Request(method,m["params"]);
        if(answer!=null)await Send(new {jsonrpc="2.0",id=m["id"],result=answer});
        else await Send(new {jsonrpc="2.0",id=m["id"],error=new {code=-32601,message="Unsupported request"}});
    }
    void Kill(){try{if(!process.HasExited)process.Kill(true);}catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}}
    public void Dispose()
    {
        registration.Dispose();
        try { process.StandardInput.Close(); }catch(IOException){}
        if(!process.HasExited && !process.WaitForExit(150))Kill();
        process.Dispose();
    }
}

public record Turn(PageState Doc, Preferences Settings, string Prompt, CancellationToken Cancel,
    Func<string,bool> Approve, Action<string> SaveSession)
{
    public void Append(string text) => Doc.Live+=text;
    public ResultFile? Image { get; init; }
    internal ResultFile[]? ExtraImages {get;init;}
    internal SideContext? Context { get; init; }
    internal Func<AgentQuestion[],Task<Dictionary<string,string[]>?>>? Ask { get; init; }
    internal Action? Offered {get;init;}
    internal bool PendingQuestion { get; set; }
    public object[] Content()
    {
        var content=new List<object>();
        if(Prompt!="")content.Add(new {type="text",text=Prompt});
        if(Image!=null)content.Add(Image.ImageInput(Doc.Agent,false));
        foreach(var file in ExtraImages??[])content.Add(file.ImageInput(Doc.Agent,false));
        return content.ToArray();
    }
    public void Tool(string text) {Doc.Activity=text.Short(180);}
}

public interface IAgent
{
    Task Run(Turn turn);
}
