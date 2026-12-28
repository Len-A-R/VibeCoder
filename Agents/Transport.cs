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
        if(windows&&agent=="Codex"&&AgentInstall.FindCodex(Local) is {} codex)return codex;
        var dirs=(Environment.GetEnvironmentVariable("PATH")??"").Split(Path.PathSeparator)
            .Prepend(Path.Combine(Home,".local","bin")).Where(Path.IsPathFullyQualified);
        found=dirs.Select(x=>Path.Combine(x,agent.ToLowerInvariant()+(windows?".exe":""))).FirstOrDefault(File.Exists);
        return windows?AgentInstall.FindWindows(agent,Home,Local,found):found??"";
    }
    // The Node.js that runs .mjs entry points: the runtime shipped with Codex, otherwise node from PATH.
    internal static string NodePath()
    {
        if(!OperatingSystem.IsWindows())return "node";
        var node=Path.Combine(Home,@".cache\codex-runtimes\codex-primary-runtime\dependencies\node\bin\node.exe");
        return File.Exists(node)?node:"node.exe";
    }
    public AgentProcess(string agent,Preferences prefs,string cwd,CancellationToken cancel,params string[] args)
    {
        ct=cancel;
        ct.ThrowIfCancellationRequested();
        var exe=Resolve(agent,prefs);
        if(!File.Exists(exe))throw new FileNotFoundException(agent=="Kimi"?
            "Kimi Code CLI не установлен. Приложение Kimi Code и расширение VS Code не дают внешним программам доступ к агенту. "+
            "Откройте «Настройки → Агенты» и нажмите «Установить Kimi Code CLI» или укажите путь к CLI.":
            $"Укажите путь к CLI {agent} в настройках.");
        if(!Directory.Exists(cwd))throw new DirectoryNotFoundException("Папка проекта недоступна: "+cwd);
        var utf=new UTF8Encoding(false);
        var info=new ProcessStartInfo(exe) { UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=cwd,
            RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,
            StandardInputEncoding=utf,StandardOutputEncoding=utf,StandardErrorEncoding=utf };
        if(exe.EndsWith(".mjs",StringComparison.OrdinalIgnoreCase))
        {
            info.FileName=NodePath();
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

internal sealed record MapServerLaunch(string File,string Session,string[] Tools)
{
    internal string[] Args=>["--map-mcp",Session];
    internal string[] CodexArgs
    {
        get
        {
            // Map sessions run read-only with interactive approvals disabled. Authorize only
            // this turn's dispatcher tools on the private server, never shell or other MCPs.
            const string server="mcp_servers.vibecoder.";
            var args=new List<string>{"app-server","--listen","stdio://",
                "-c",server+"command="+JsonSerializer.Serialize(File),
                "-c",server+"args="+JsonSerializer.Serialize(Args),
                "-c",server+"required=true","-c",server+"enabled_tools="+JsonSerializer.Serialize(Tools)};
            foreach(string tool in Tools)
            {
                if(!tool.StartsWith("map_",StringComparison.Ordinal)||tool.Any(c=>!char.IsAsciiLetterOrDigit(c)&&c!='_'))
                    throw new InvalidOperationException("Некорректное имя инструмента карты.");
                args.Add("-c");args.Add(server+"tools."+tool+".approval_mode=\"approve\"");
            }
            return args.ToArray();
        }
    }
    internal string ClaudeConfig=>JsonSerializer.Serialize(new{mcpServers=new{vibecoder=new{command=File,args=Args}}});
    internal object[] KimiServers=>[new{name="vibecoder",command=File,args=Args,env=Array.Empty<object>()}];
}

public record Turn(PageState Doc, Preferences Settings, string Prompt, CancellationToken Cancel,
    Func<string,bool> Approve, Action<string> SaveSession)
{
    internal bool Analyzing {get;init;}
    internal bool ExplainOnly {get;init;}
    internal MapServerLaunch? MapServer {get;init;}
    public Action<long>? MapUsage {get;init;}
    internal Entry[]? MapContext {get;init;}
    internal Action<string>? MapOutput {get;init;}
    public void Append(string text)
    {
        if(MapOutput!=null)
        {
            MapOutput(text);
            if(Doc.Live.Length>32768)Doc.Live=Doc.Live[^8192..];
        }
        Doc.Live+=text;
    }
    public ResultFile? Image { get; init; }
    internal ResultFile[]? ExtraImages {get;init;}
    internal SideContext? Context { get; init; }
    internal Func<AgentQuestion[],Task<Dictionary<string,string[]>?>>? Ask { get; init; }
    internal Action? Offered {get;init;}
    internal bool PendingQuestion { get; set; }
    internal int AnswerStart {get;set;}
    internal Entry AtAction(Entry entry)=>entry with{ActionOffset=Doc.Live.Length};
    public object[] Content()
    {
        var content=new List<object>();
        if(Prompt!="")content.Add(new {type="text",text=Prompt});
        if(Image!=null)content.Add(Image.ImageInput(Doc.Agent,false));
        foreach(var file in ExtraImages??[])content.Add(file.ImageInput(Doc.Agent,false));
        return content.ToArray();
    }
    bool RecordTools=>Doc.Busy&&MapContext==null&&(MapServer==null||Analyzing)&&MapOutput==null;
    internal ResultFile[] ToolFiles(IEnumerable<JsonNode?> blocks)
    {
        List<ResultFile> pictures=[];
        foreach(var block in blocks)
        {
            var file=Results.BlockFile(Doc,block);
            if(file?.Picture==true&&RecordTools)pictures.Add(file);
            else Results.Record(Doc,file);
        }
        return pictures.DistinctBy(f=>f.Location).ToArray();
    }

    readonly Dictionary<string,Entry> activeTools=[];
    public void Tool(string text,string id="",string role="Команда")
    {
        if(string.IsNullOrWhiteSpace(text))text=role;
        if(RecordTools)
        {
            var entry=AtAction(new Entry(role,text,DateTime.Now,ExcludeFromApi:true){RunningTool=true});
            activeTools[id]=entry;
            Doc.History.Add(entry);
            Doc.ResearchRun?.Action(entry,"В работе");
        }
        Doc.Activity=text.Short(180);
    }
    internal void ToolDone(string id,string caption="",string output="",string role="Команда",ResultFile[]? pictures=null,string status="Завершено")
    {
        if(!RecordTools)return;
        activeTools.Remove(id,out var active);
        var text=string.IsNullOrWhiteSpace(caption)?active?.Text??"":caption;
        if(text=="")return;
        if(!string.IsNullOrWhiteSpace(output))
            text+="\n\n"+output.Short(65536)+(output.Length>65536?"\n[Вывод сокращён]":"");
        var done=new Entry(active?.Role??role,text,active?.At??DateTime.Now,ExcludeFromApi:true)
            {ImportedPictures=pictures is {Length:>0}?pictures:null};
        int index=active==null?-1:Doc.History.IndexOf(active);
        if(index<0)Doc.History.Add(AtAction(done));else Doc.History[index]=done with{ActionOffset=active!.ActionOffset};
        Doc.ResearchRun?.Action(done,status);
        Doc.Activity=activeTools.Values.LastOrDefault()?.Text.Short(180)??"";
    }
}

public interface IAgent
{
    Task Run(Turn turn);
}
