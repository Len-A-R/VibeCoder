using System.Net;
using VibeCoder;
using VibeCoder.Runtime;
using VibeCoder.Server;

var root=Directory.CreateTempSubdirectory("vc-test-").FullName;
var folder=Directory.CreateDirectory(Path.Combine(root,"Тест")).FullName;
var prefs=new Preferences{Folder=folder};
Platform.DataDirectory=root;
int count=0;
void Check(bool ok,string label)
{
    if(!ok)throw new InvalidOperationException(label);
    Console.WriteLine("OK "+label);
    count++;
}

async Task<Snapshot> Until(IWorkspace host,Func<Snapshot,bool> condition)
{
    for(int i=0;i<180;i++)
    {
        var state=(await host.Call(new("list"))).State;
        if(state!=null&&condition(state))return state;
        await Task.Delay(35);
    }
    throw new Exception("Timeout waiting for host");
}

async Task<string> Git(params string[] args)=>await GitClient.GitRead(folder,default,args);
try
{
    var noteId="";
    await Git("init","-q","-b","main");
    await Git("config","--local","user.name","Test");
    await Git("config","--local","user.email","test@example.test");
    await Git("config","--local","commit.gpgSign","false");
    await Git("config","--local","core.hooksPath",Path.Combine(root,"no-hooks"));
    var name=Path.Combine(folder,"Проверка [1].txt");
    File.WriteAllText(name,"before\n");await Git("add","-A");await Git("commit","-qm","Первый");
    File.WriteAllText(name,"after\n");
    if(OperatingSystem.IsLinux())
    {
        Check(WorkspaceService.Storage(root,"/tmp/Foo")!=WorkspaceService.Storage(root,"/tmp/foo"),"case-sensitive project keys");
        Check(LocalHistory.Normalize("/mnt/d/test")=="/mnt/d/test","WSL paths untouched on Linux");
        File.WriteAllBytes(Path.Combine(folder,"sample.png"),[1]);
        Check(Results.Local("sample.png",folder)!=null&&Results.Local("../sample.png",folder)==null,"Linux result scope");
        File.Delete(Path.Combine(folder,"sample.png"));
    }
    await using(var host=new WorkspaceService(root,prefs,true,false,_=>new Probe()))
    await using(var server=new WorkspaceServer(host,IPAddress.Loopback,0))
    {
        await server.Start();
        await using var control=new RemoteWorkspace(server.Connection());
        await using var observer=new RemoteWorkspace(server.Connection(true));
        var state=(await control.Call(new("list"))).State!;
        Check(state.Project=="Тест"&&!state.Observer&&state.AllowChanges,"pinned TLS connection");
        Check((await control.Call(new("list",Version:state.Version))).State==null,"skip unchanged snapshot");
        var bad=server.Connection().Split('|');
        bad[2]=new string('0',64);
        await using var invalid=new RemoteWorkspace(string.Join('|',bad));
        Check((await invalid.Call(new("list"))).Error!="","wrong token rejected");
        bad[1]=new string('0',64);
        await using var wrongCertificate=new RemoteWorkspace(string.Join('|',bad));
        bool rejected=false;
        try{await wrongCertificate.Call(new("list"));}catch(HttpRequestException){rejected=true;}
        Check(rejected,"certificate mismatch rejected");
        Check((await observer.Call(new("send",Text:"test"))).Error!="","observer cannot launch an agent");
        Check((await observer.Call(new("models"))).Error!="","observer cannot start CLI model discovery");
        Check((await control.Call(new("models",Direct:true))).Models!.Length>0,"API model suggestions available to controller");
        Check((await observer.Call(new("note",Title:"x",Text:"test"))).Error!="","observer cannot write notes");
        var note=await control.Call(new("note",Title:"Заметка",Text:"**Markdown**"));
        noteId=note.Id;
        var saved=(await observer.Call(new("list"))).State!.Notes.Single();
        Check(saved.Id==note.Id&&saved.Body.Contains("Markdown"),"note reaches another device");
        Check((await control.Call(new("note",Id:note.Id,Title:"conflict",Text:"bad",Version:"old"))).Error!="","concurrent note update refused");
        var git=await control.Call(new("git"));
        Check(git.Branch=="main"&&git.Revisions!.Single().Subject=="Первый"&&git.Changes!.Length==1,"real Git history and working tree");
        Check((await control.Call(new("diff",Text:"../x",Title:"Working"))).Error!="","diff restricted to project changes");
        Check((await control.Call(new("diff",Text:"Проверка [1].txt",Title:"Working"))).Diff.Contains("+after"),"literal UTF-8 diff");
        var cursor=(await observer.Call(new("watch"))).Id;
        var watching=observer.Call(new("watch",Version:cursor));
        string id;
        await using(var transient=new RemoteWorkspace(server.Connection()))
            id=(await transient.Call(new("send",Text:"hello",Edit:true))).Id;
        state=await Until(control,s=>s.Chats.Any(c=>c.Prompt!=null));
        var pending=state.Chats.Single().Prompt!;
        var initialEvent=await watching.WaitAsync(TimeSpan.FromSeconds(5));
        Check(initialEvent.Events!.Single() is {Question:true} questionEvent&&questionEvent.Chat==id,
            "background subscription receives an approval event");
        Check(pending.Details=="test approval"&&(await control.Call(new("chat",Id:id))).Live=="stream","disconnect preserves partial reply and approval");
        Check((await observer.Call(new("list"))).State!.Chats.Single().Prompt==null,"approval details excluded for observer");
        var answer=new Request("answer",Id:id,QuestionId:pending.Id,Accept:true);
        Check((await observer.Call(answer)).Error!="","observer cannot grant permission");
        Check((await control.Call(answer)).Error=="","approve on second connection");
        Check((await control.Call(answer)).Error!="","no replay of previous approval");
        var question=(await Until(control,s=>s.Chats.Single().Prompt?.Questions.Length==1)).Chats.Single().Prompt!;
        Check((await control.Call(new("answer",Id:id,QuestionId:question.Id,Accept:true,Answers:new(){["color"]=["green"]}))).Error=="","answer a structured question");
        await Until(control,s=>!s.Chats.Single().Busy);
        var replay=await observer.Call(new("watch",Version:initialEvent.Id));
        Check(replay.Events is [{Question:true},{Question:false}]&&replay.Events.All(e=>e.Chat==id),
            "request and completion are replayed in order after reconnect");
        Check((await control.Call(new("chat",Id:id))).Messages!.Last().Text=="streamgreen","final answer persisted");
        var next=await control.Call(new("send",Id:id,Text:"again"));
        Check(next.Id==id,"resume existing session");
        await Until(control,s=>s.Chats.Single().Prompt!=null);
        await control.Call(new("stop",Id:id));
        await Until(control,s=>s.Chats.Single().Status=="Остановлен");
        Check(true,"cancel while awaiting permission");
    }
    await using(var host=new WorkspaceService(root,prefs))
    {
        var state=(await host.Call(new("list"))).State!;
        Check(state.Notes.Single().Id==noteId&&state.Chats.Count(c=>!c.Busy)==1,"restart restores notes and history");
        Check((await host.Call(new("send",Text:"edit",Edit:true))).Error!="","write access disabled by default");
        if(args.Contains("--codex-models"))
        {
            var models=await host.Call(new("models"));
            Check(models.Models?.Length>0,"Codex CLI handshake and model list · "+models.Models?.Length);
        }
        var executable=Path.Combine(AppContext.BaseDirectory,"Server",OperatingSystem.IsWindows()?"VibeCoder.Server.exe":"VibeCoder.Server");
        if(File.Exists(executable))
        {
            using var relay=new DesktopRelay(host,"127.0.0.1",false,0);
            await relay.Start();
            await using var remote=new RemoteWorkspace(relay.Code);
            Check((await remote.Call(new("list"))).State!.Notes.Single().Id==noteId,"desktop shares the live store");
            Check((await remote.Call(new("note",Title:"x",Text:"bad"))).Error!="","read-only companion rejects note changes");
            relay.Dispose();
            Check(!relay.Running,"desktop relay stops");
        }
    }
    Console.WriteLine($"PASS {count} · {System.Runtime.InteropServices.RuntimeInformation.RuntimeIdentifier}");
}
finally
{
    if(Directory.GetParent(root)?.FullName==Path.TrimEndingDirectorySeparator(Path.GetTempPath())&&
       Path.GetFileName(root).StartsWith("vc-test-",StringComparison.Ordinal))
    {
        // Git marks object files read-only on Windows.
        if(OperatingSystem.IsWindows())
            foreach(var file in Directory.EnumerateFiles(root,"*",new EnumerationOptions{RecurseSubdirectories=true,AttributesToSkip=FileAttributes.ReparsePoint}))
                File.SetAttributes(file,FileAttributes.Normal);
        Directory.Delete(root,true);
    }
}

sealed class Probe:IAgent
{
    public Task Run(Turn turn)
    {
        turn.SaveSession("mock-session");
        turn.Append("stream");
        if(turn.Approve("test approval"))
        {
            var answer=turn.Ask!([new AgentQuestion("color","","Цвет?",[("green","")],false,false)]);
            turn.Append(answer!["color"][0]);
        }
        return Task.CompletedTask;
    }
}
