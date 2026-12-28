using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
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

// A named group runs alone while it is being developed. The full run always includes it.
if(args is ["codex-map",var codexCli,var mapServer])
{
    await CodexMapChecks.Run(folder,codexCli,mapServer,Check);
    Console.WriteLine($"PASS {count} · codex-map");return;
}
if(args.Length==0||args is ["live-analysis"])
{
    await LiveAnalysisChecks.Run(root,Check);
    if(args.Length>0){Console.WriteLine($"PASS {count} · live-analysis");return;}
}
if(args.Length==0||args is ["agent-limits"])
{
    AgentLimitChecks.Run(Check);
    if(args.Length>0){Console.WriteLine($"PASS {count} · agent-limits");return;}
}
if(args.Length==0||args is ["timeline-spacing"])
{
    TimelineSpacingChecks.Run(Check);
    if(args.Length>0){Console.WriteLine($"PASS {count} · timeline-spacing");return;}
}
if(args.Length==0||args is ["summary-layout"])
{
    SummaryLayoutChecks.Run(Check);
    if(args.Length>0){Console.WriteLine($"PASS {count} · summary-layout");return;}
}
if(args.Length==0||args is ["map-project"])
{
    await MapProjectChecks.Run(root,Check);
    if(args.Length>0){Console.WriteLine($"PASS {count} · map-project");return;}
}
if(args.Length==0||args is ["sheets"])
{
    await SheetChecks.Run(root,Check);
    if(args.Length>0){Console.WriteLine($"PASS {count} · sheets");return;}
}
if(args.Length==0||args is ["jira-tree"])
{
    await JiraTreeChecks.Run(Check);
    if(args.Length>0){Console.WriteLine($"PASS {count} · jira-tree");return;}
}
if(args.Length==0||args is ["map-work"])
{
    await MapWorkChecks.Run(root,Check);
    await MapConversationChecks.Run(root,Check);
    if(args.Length>0){Console.WriteLine($"PASS {count} · map-work");return;}
}
if(args is ["map-catalog"])
{
    Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(MapTools.All.Values,new System.Text.Json.JsonSerializerOptions(MapTools.Json){WriteIndented=true}));
    return;
}
if(args.Length>0&&args[0] is "map-native" or "map-probe")
{
    await MapNativeChecks.Run(folder,Check,args[1],args[0]=="map-probe");
    Console.WriteLine($"PASS {count} · {args[0]}");return;
}
if(args.Length==0||args[0]=="map-tools")
{
    await MapCommandChecks.Run(root,Check);
    if(args.Length>0){Console.WriteLine($"PASS {count} · map-tools");return;}
}
if(args is ["scenarios",..])
{
    ScenarioChecks.Run(Check);
    Console.WriteLine($"PASS {count} · scenarios");
    return;
}
if(args is ["links",..])
{
    LinkChecks.Model(Check);LinkChecks.Fragments(Check);LinkChecks.Cards(Check);
    await LinkChecks.Service(root,Check);
    Console.WriteLine($"PASS {count} · links");
    return;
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
    var markdown="# Проверка\n\n## Риски\n\n- **Дубль**\n  - Импорт\n- Повтор\n\n## Решение\n\n1. Индекс\n2. Повтор\n\n"+
        "| Тест | Статус |\n|---|---|\n| Дубль | OK |\n\n~~~sql\nSELECT 1;\n~~~";
    var tree=new AnswerMap(markdown,DateTime.UnixEpoch,"Codex");
    var rootNode=tree.Nodes[0];
    Check(rootNode.Title=="Проверка"&&rootNode.Children.Count==2,"Markdown heading hierarchy");
    var duplicate=tree.Nodes.First(n=>n.Title=="Дубль");
    var child=tree.Nodes.First(n=>n.Title=="Импорт");
    var solution=tree.Nodes.First(n=>n.Title=="Индекс");
    Check(child.Parent==duplicate.Id&&tree.Nodes.Count(n=>n.Title=="Повтор")==2&&
        tree.Nodes.Where(n=>n.Title=="Повтор").Select(n=>n.Start).Distinct().Count()==2,"nested lists and independent duplicate titles");
    Check(tree.Nodes.Any(n=>n.Title.Contains("Дубль · OK"))&&tree.Nodes.Any(n=>n.Title=="Код · sql")&&
        tree.Source.Substring(child.Start,child.Length).Contains("Импорт"),"table, code and exact Markdown source span");
    var savedMap=tree.Apply(tree.Initial(),new("link",duplicate.Id,solution.Id,"требует"));
    savedMap=tree.Apply(savedMap,new("move",solution.Id,X:23,Y:-12));
    var folded=tree.Apply(savedMap,new("fold",duplicate.Id));
    Check(!tree.Layout(folded).ContainsKey(child.Id)&&tree.Layout(savedMap).ContainsKey(child.Id)&&folded.Links.Count==1,
        "fold hides descendants without losing a cross-link");
    Check(tree.Apply(savedMap,new("layout")).Offsets.Count==0&&tree.Apply(savedMap,new("unlink",duplicate.Id,solution.Id)).Links.Count==0,
        "reset layout and remove connection independently");
    foreach(var badEdit in new[]{new MapEdit("link",0,0),new MapEdit("link",solution.Id,duplicate.Id),new MapEdit("move",200000)})
    {
        bool rejectedMap=false;
        try{tree.Apply(savedMap,badEdit);}catch(IOException){rejectedMap=true;}
        Check(rejectedMap,"invalid map operation rejected");
    }
    Check(new AnswerMap("Простой ответ",DateTime.UnixEpoch,"Kimi").Nodes.Count==2,"plain text fallback");
    var large=new AnswerMap("# Ответ\n"+string.Join("\n",Enumerable.Range(1,30).Select(i=>$"## Раздел {i}\n- Пункт {i}\n  - Детали {i}")),DateTime.UtcNow,"Claude");
    var small=large.Initial();
    Check(large.Nodes.Count==91&&large.Layout(small).Count==31&&large.Layout(large.Apply(small,new("expand")),true).Count==91,
        "long responses start folded and expand in a compact layout");
    var sources=new MapSource[]{new(markdown,DateTime.UnixEpoch,3),new("# Второй\n\n- Повтор",DateTime.UnixEpoch,6)};
    var combined=AnswerMap.Create(sources,"Codex");
    var endNode=combined.Nodes.Last();
    Check(combined.Nodes[0].Children.Count==2&&endNode.SourceIndex==1&&combined.Excerpt(endNode)=="Повтор"&&
        combined.Sources[endNode.SourceIndex].Index==6&&combined.Key!=tree.Key,"combined map retains exact source and offsets");
    Check(combined.Key==AnswerMap.Create(sources,"Codex").Key&&combined.Key!=AnswerMap.Create(sources.Reverse().ToArray(),"Codex").Key,
        "map identities preserve the selected set and document order");
    using(var mapDb=new Store(Directory.CreateDirectory(Path.Combine(root,"map-test")).FullName))
    {
        AnswerMaps.Save(mapDb,"x",tree,new("link",duplicate.Id,solution.Id,"требует"));
        var inherited=AnswerMaps.Load(mapDb,"x",combined);
        Check(inherited.Links.Single()==new MapLink(1+duplicate.Id,1+solution.Id,"требует"),"copy source links into a new map");
        AnswerMaps.Save(mapDb,"x",combined,new("link",1+solution.Id,endNode.Id,"проверяется"));
        Check(AnswerMaps.Load(mapDb,"x",combined).Links.Count==2&&AnswerMaps.Load(mapDb,"x",tree).Links.Count==1&&
            AnswerMaps.Load(mapDb,"y",combined).Links.Count==0,"separate edits per map and chat");
    }
    var synthetic="""
        {"links":[{"from":2,"to":4,"label":"проверяет","reason":"Проверка результата"},
            {"from":4,"to":2,"label":"дубль","reason":"..."},
            {"from":2,"to":2,"label":"петля","reason":"..."},
            {"from":1,"to":2,"label":"родитель","reason":"..."},
            {"from":777,"to":4,"label":"вне карты","reason":"..."},
            {"from":2,"to":3,"label":"недопустимо\\n","reason":false}]}
        """;
    var testMap=AnswerMap.Create([new("Один",DateTime.UnixEpoch),new("Два",DateTime.UnixEpoch)],"Codex");
    var suggestions=MapAnalysis.Parse("~~~json\n"+synthetic+"\n~~~",testMap,testMap.Initial());
    Check(suggestions is [{From:2,To:4,Label:"проверяет"}],"ignore invalid, duplicate, self and ancestor suggestions");
    var accepted=testMap.Apply(testMap.Initial(),new("accept",2,4,suggestions[0].Label));
    Check(accepted.Links.Single().Ai&&MapAnalysis.Parse(synthetic,testMap,accepted).Length==0,"accepted AI links keep provenance and skip duplicates");
    var batch=new MapEdit("accept-all",Expected:accepted.Revision,ProposedLinks:[new(1,3,"связь"),new(1,4,"следующая")]);
    var all=testMap.Apply(accepted,batch);
    Check(all.Revision==accepted.Revision+1&&all.Links.Count==3&&all.Links.All(l=>l.Ai),"AI suggestions are accepted as a single edit");
    foreach(var invalid in new[]{batch with{Expected=0},batch with{ProposedLinks=[new(1,3,"новая"),new(4,2,"дубль")]},
        batch with{ProposedLinks=[new(1,3,"новая"),new(3,1,"обратная")]},batch with{ProposedLinks=[new(1,3,"новая"),new(3,99,"ошибка")]}})
    {
        bool rejected=false;
        try{testMap.Apply(accepted,invalid);}catch(IOException){rejected=true;}
        Check(rejected&&accepted.Links.Count==1,"invalid or stale acceptance cannot partially change the map");
    }
    bool invalidOutput=false;
    try{MapAnalysis.Parse("не JSON",testMap,accepted);}catch(IOException){invalidOutput=true;}
    Check(invalidOutput,"reject malformed model output");
    using(var mapDb=new Store(Directory.CreateDirectory(Path.Combine(root,"map-job")).FullName))
    using(var worker=new MapJobs())
    {
        var testChat=new PageState{Agent="Codex",Model="model-x",Access=AgentAccess.Full,Session="keep",Folder=folder};
        var entries=testMap.Sources.Select(m=>new Entry(testChat.Agent,m.Text,m.At)).ToArray();
        var run=new Request("map-analyze",Id:testChat.Id,Text:testMap.Key,MapKeys:testMap.Keys,Model:testChat.Model,Accept:true);
        var delayed=new DelayedAnalysis();
        Reply SendMap(Request req)=>worker.Handle(mapDb,testChat,entries,req,prefs,false,false,delayed);
        Check(SendMap(run with {Model="bad model"}).Error!=""&&SendMap(run with {Model="--flag"}).Error!=""&&SendMap(run with {Agent="Other"}).Error!=""&&
            SendMap(run with {Accept=false}).Error!=""&&
            SendMap(run with {Rights=new DeviceRights(1,false)}).Error!="","require a known agent, a valid model, confirmation and permissions");
        using(var chosen=new MapJobs())
        {
            var other=new DelayedAnalysis();
            var picked=chosen.Handle(mapDb,testChat,entries,run with{Agent="Claude",Model="model-y"},prefs,false,false,other);
            await other.Started.Task.WaitAsync(TimeSpan.FromSeconds(4));
            Check(picked.Error==""&&picked.Id!=""&&other.Model=="model-y"&&other.Agent=="Claude"&&testChat is {Model:"model-x",Agent:"Codex",Session:"keep"},
                "a map request runs on the agent and model chosen for it and leaves the dialog alone");
        }
        var job=SendMap(run);
        if(job.Error!="")throw new Exception(job.Error);
        await delayed.Started.Task.WaitAsync(TimeSpan.FromSeconds(4));
        var stop=run with {Action="map-stop",QuestionId=job.Id};
        Check(SendMap(run).Error!=""&&SendMap(stop with {QuestionId="x"}).Error!=""&&SendMap(stop).Error=="",
            "analysis job cannot be duplicated or stopped without its id");
        await delayed.Stopped.Task.WaitAsync(TimeSpan.FromSeconds(4));
        Check(testChat.Session=="keep"&&testChat.History.Count==0&&testChat.Access==AgentAccess.Full,"cancel isolated analysis without changing the source chat");
    }
    await BoardChecks.Run(root,folder,Check);
    SourceCitationChecks.Run(root,Check);
    LinkChecks.Model(Check);LinkChecks.Fragments(Check);LinkChecks.Cards(Check);
    await LinkChecks.Service(root,Check);
    var wifi=DeviceAddress.Describe(IPAddress.Parse("192.168.0.147"),"Wi-Fi","Realtek",NetworkInterfaceType.Wireless80211,true);
    var wsl=DeviceAddress.Describe(IPAddress.Parse("172.27.48.1"),"vEthernet (WSL (Hyper-V firewall))","Hyper-V",NetworkInterfaceType.Ethernet,false);
    var vbox=DeviceAddress.Describe(IPAddress.Parse("192.168.56.1"),"Ethernet 2","VirtualBox Host-Only Ethernet Adapter",NetworkInterfaceType.Ethernet,false);
    var vpn=DeviceAddress.Describe(IPAddress.Parse("10.8.0.2"),"My VPN","WireGuard",NetworkInterfaceType.Ethernet,false);
    var choices=DeviceAddress.Ordered([wsl,vbox,vpn,wifi,wifi],null);
    Check(choices.First()==wifi&&choices.Count(a=>a.Ip==wifi.Ip)==1,"prefer Wi-Fi over VM interfaces and deduplicate addresses");
    Check(choices.Contains(vpn)&&vpn.Hint.Contains("VPN")&&wsl.Label.Contains("WSL")&&vbox.Label.Contains("виртуальная"),"identify host-only networks and retain VPN addresses");
    var missing=DeviceAddress.Ordered([wsl,vbox],wifi.Ip);
    Check(missing.First().Ip=="127.0.0.1"&&missing.Last().Ip==wifi.Ip,"keep the active binding visible when an adapter disappears");
    Check(DeviceAddress.Available().Any(a=>a.Ip=="127.0.0.1"),"local-only access remains available");
    using(var stalled=new TcpListener(IPAddress.Loopback,0))
    {
        stalled.Start();
        var token=new string('A',64);
        await using var waiting=new RemoteWorkspace($"https://{stalled.LocalEndpoint}|{token}|{token}");
        using var cancel=new CancellationTokenSource();
        cancel.Cancel();
        bool cancelled=false,timeout=false;
        try{await waiting.Call(new("list"),cancel.Token);}
        catch(OperationCanceledException){cancelled=true;}
        Check(cancelled,"explicit cancellation is not a network timeout");
        try{await waiting.Call(new("list"));}
        catch(TimeoutException ex){timeout=ex.Message.Contains("127.0.0.1")&&ex.Message.Contains("VPN")&&!ex.Message.Contains(token);}
        Check(timeout,"stalled TLS handshake explains network access without revealing the invitation");
    }
    var noteId="";
    await LocalRepository.Init(folder,"main",default);
    Check(Directory.Exists(Path.Combine(folder,".git")),"initialize a repository from desktop client");
    await Git("config","--local","user.name","Test");
    await Git("config","--local","user.email","test@example.test");
    await Git("config","--local","commit.gpgSign","false");
    await Git("config","--local","core.hooksPath",Path.Combine(root,"no-hooks"));
    var name=Path.Combine(folder,"Проверка [1].txt");
    File.WriteAllText(name,"before\n");await Git("add","-A");await Git("commit","-qm","Первый");
    string clone=Path.Combine(root,"clone");
    await LocalRepository.Clone(folder,clone,"",default);
    Check(File.Exists(Path.Combine(clone,Path.GetFileName(name))),"clone a local repository");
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
        Check(!state.Browse&&(await control.Call(new("folder"))).Error!="","standalone token cannot browse files");
        Check((await host.Call(new("list"))).State!.Browse&&(await host.Call(new("folder"))).Entries!.Single().Path==Path.GetFileName(name),
            "local file browser hides Git internals");
        Check((await host.Call(new("read-file",Text:Path.GetFileName(name)))).Live.Contains("after"),"read file in selected project");
        Check((await host.Call(new("read-reference",Text:name))).Live.Contains("after")&&
            (await host.Call(new("read-reference",Text:Path.Combine(root,"other.md")))).Error!=""&&
            (await observer.Call(new("read-reference",Text:name))).Error!="","chat links respect the file grant and project boundary");
        var download=new Request("read-reference",Text:name,Title:"download");
        Check((await host.Call(download)).Data is {} fileBytes&&fileBytes.SequenceEqual(File.ReadAllBytes(name))&&
            (await observer.Call(download)).Data==null&&(await host.Call(download with{Text=Path.Combine(root,"other.md")})).Data==null,
            "chat file download preserves bytes and enforces the project file grant");
        var progress="Проверяю файлы.\n\n";
        var projected=Materials.Messages([new Entry("Codex",progress+"Ответ\n:codex-file-citation{path=\"notes.md\"}",DateTime.Now)
            {AnswerStart=progress.Length}],folder).Single();
        Check(projected.Text=="Ответ"&&projected.Progress==progress.Trim(),"project progress separately and omit citation markers");
        foreach(var invalidPath in new[]{"../hidden","folder/../hidden",".git/config",Path.GetFullPath(name)})
            Check((await host.Call(new("read-file",Text:invalidPath))).Error!="","reject unsafe file path");
        if(OperatingSystem.IsLinux())
        {
            var link=Path.Combine(folder,"shortcut");
            File.CreateSymbolicLink(link,name);
            Check((await host.Call(new("read-file",Text:"shortcut"))).Error!="","do not follow symbolic links");
            File.Delete(link);
        }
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
        Check((await observer.Call(new("git",Version:git.Repo!.Version))).Repo==null,"skip unchanged Git state");
        Check((await observer.Call(new("history",Text:"test"))).Revisions!.Single().Subject=="Первый","history filter by author");
        Check((await observer.Call(new("history",Text:"not present"))).Revisions!.Length==0,"history excludes unrelated commits");
        Check((await observer.Call(new("diff",Text:Path.GetFileName(name),Title:"Working",Git:new("diff","",Context:0)))).Diff.Contains("+after"),"custom diff context");
        var path=Path.GetFileName(name);
        var stage=new Request("change",Accept:true,Git:new("stage",git.Repo!.Version,path,"Working"));
        Check((await control.Call(stage)).Error!="","remote write requires extra Git permission");
        host.ShareGit=true;
        Check((await observer.Call(stage)).Error!="","view key cannot stage changes");
        Check((await control.Call(stage with {Accept=false})).Error!="","Git operation requires explicit acceptance");
        Check((await control.Call(stage)).Error=="","stage a literal UTF-8 path");
        Check((await control.Call(stage)).Error!="","reject obsolete repository version");
        async Task<Reply> Mutate(string verb,string value="",string file="",string group="")
        {
            var snapshot=await control.Call(new("git"));
            return await control.Call(new("change",Accept:true,Git:new(verb,snapshot.Repo!.Version,file,group,value)));
        }
        Check((await Mutate("unstage",file:path,group:"Staged")).Error==""&&(await Git("diff","--cached","--name-only"))=="","unstage keeps working copy");
        await Mutate("stage",file:path,group:"Working");
        Check((await Mutate("commit","Второй")).Error==""&&(await Git("log","-1","--format=%s")).Trim()=="Второй","commit index on host");
        var after=(await control.Call(new("git"))).Revisions![0];
        var details=await control.Call(new("commit-files",Id:after.Full));
        Check(details.Changes!.Single().Path==path&&(await control.Call(new("commit-diff",Id:after.Full,Text:path))).Diff.Contains("+after"),
            "inspect committed patch on remote device");
        Check((await Mutate("branch","topic")).Error==""&&(await Mutate("tag","portable")).Error=="","new branch and tag from HEAD");
        await Mutate("switch","topic");
        File.WriteAllText(name,"incoming\n");await Git("commit","-qam","Other");
        await Mutate("switch","main");
        File.WriteAllText(name,"ours\n");await Git("commit","-qam","Local");
        Check((await Mutate("merge","topic")).Error!="","merge reports conflicts");
        var snapshot=(await control.Call(new("git"))).Repo!;
        var conflict=(await control.Call(new("resolve",Text:path,Title:"Conflict"))).Conflict!;
        Check(conflict.Parts.Single().Left.Contains("ours")&&conflict.Parts[0].Right.Contains("incoming"),"sides available to merge editor");
        var choice=new Request("change",Accept:true,Git:new("resolve",snapshot.Version,path,"Conflict",Hash:conflict.Token,Decisions:["text:joined\n"]));
        var original=File.ReadAllText(name);File.AppendAllText(name,"external\n");
        Check((await control.Call(choice)).Error!=""&&File.ReadAllText(name).EndsWith("external\n"),"concurrent resolution protected");
        File.WriteAllText(name,original);
        Check((await control.Call(choice)).Error==""&&File.ReadAllText(name).Trim()=="joined"&&(await Git("ls-files","-u"))=="","save only resolved file");
        Check((await Mutate("commit","Merge topic")).Error=="","complete merge commit");
        host.ShareGit=false;
        byte[] image=Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jRZkAAAAASUVORK5CYII=");
        Check((await control.Call(new("send",Text:"bad",Images:[[1,2]]))).Error!="","reject invalid attachment");
        Check(Materials.Import([image,image,image,image,image])==null,"reject too many pictures");
        var html=new Entry("Codex","```html\n<button>Click</button>\n```",DateTime.Now);
        var material=Materials.Messages([html],folder).Single().Files!.Single();
        Check(material.Format=="html"&&System.Text.Encoding.UTF8.GetString(Materials.Read([html],folder,material.Key).Data!).Contains("<button>"),"HTML from a fenced message");
        Check(Materials.Read([],folder,material.Key).Error!="","material is bound to chat history");
        var privatePath=Path.Combine(root,"private.png");File.WriteAllBytes(privatePath,image);
        Check(Materials.Messages([new Entry("Codex","",DateTime.Now,File:new("private.png","png",privatePath))],folder)[0].Files==null,
            "exclude attachments outside shared project");
        var cursor=(await observer.Call(new("watch"))).Id;
        var watching=observer.Call(new("watch",Version:cursor));
        string id;
        var create=new Request("catalog",Catalog:new("create",Name:"Группа 1",Ticket:"demo-17",Color:"#2966D3",Icon:ChatEdit.Icons[1]));
        Check((await observer.Call(create)).Error!="","viewers cannot create chat folders");
        var group=(await control.Call(create)).Id;
        Check(group!=""&&(await control.Call(create)).Error!="","unique chat folder and duplicate check");
        Check((await control.Call(new("send",Text:"bad",ChatGroup:"unknown"))).Error!="","reject new chat in an unknown group");
        await using(var transient=new RemoteWorkspace(server.Connection()))
            id=(await transient.Call(new("send",Text:"hello",Edit:true,Images:[image],ChatGroup:group))).Id;
        state=await Until(control,s=>s.Chats.Any(c=>c.Prompt!=null));
        var pending=state.Chats.Single().Prompt!;
        var queued=new Request("input",Id:id,Text:"queued",Input:new("enqueue"));
        Check((await observer.Call(queued)).Error!=""&&(await observer.Call(new("chat",Id:id))).Inputs==null,"observer cannot inspect or edit queue");
        var firstInput=(await control.Call(queued)).Inputs!.Items.Single();
        var secondInput=(await control.Call(queued with {Text="next",Images=[image]})).Inputs!.Items.Last();
        var moveInput=queued with {Input=new("up",secondInput.Id)};
        Check((await control.Call(moveInput)).Inputs!.Items.First().Images==1&&
            (await host.Call(new("chat",Id:id))).Inputs!.Items.Last().Id==firstInput.Id,"remote reorder including image");
        foreach(var queuedItem in new[]{firstInput,secondInput})await control.Call(queued with {Input=new("remove",queuedItem.Id)});
        Check((await control.Call(moveInput)).Error!=""&&(await host.Call(new("chat",Id:id))).Inputs!.Items.Length==0,"reject stale queue item");
        var attached=(await observer.Call(new("chat",Id:id))).Messages!.First().Files!.Single();
        Check(attached.Format=="png"&&(await observer.Call(new("material",Id:id,Text:attached.Key))).Data!.SequenceEqual(image),
            "image round trip via shared chat");
        Check((await observer.Call(new("material",Id:id,Text:privatePath))).Error!="","material endpoint never accepts paths");
        var item=state.Chats.Single();
        Check(item.Info?.Group==group&&item.Info.Ticket=="DEMO-17"&&state.Library!.Groups.Single().Color=="#2966D3",
            "chat inherits selected group, ticket and group appearance");
        Check((await control.Call(new("catalog",Id:id,Catalog:new("trash")))).Error!="","cannot trash running chat");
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
        var targetAnswer=(await control.Call(new("chat",Id:id))).Messages!.Last();
        var mapCall=new Request("map",Id:id,Text:AnswerMap.KeyFor(targetAnswer.At,targetAnswer.Text));
        var mapWrite=mapCall with {Action="map-edit",Map=new("move",1,X:15,Y:22)};
        Check((await observer.Call(mapWrite)).Error!=""&&(await control.Call(mapWrite with {Text=new string('0',64)})).Error!="",
            "map edits require control and an existing answer");
        Check((await control.Call(mapWrite)).Map?.Offsets[1].Y==22&&(await observer.Call(mapCall)).Map?.Offsets[1].X==15,
            "map positions synchronized through the device service");
        var next=await control.Call(new("send",Id:id,Text:"again"));
        Check(next.Id==id,"resume existing session");
        await Until(control,s=>s.Chats.Single().Prompt!=null);
        await control.Call(new("stop",Id:id));
        await Until(control,s=>s.Chats.Single().Status=="Остановлен");
        Check(true,"cancel while awaiting permission");
        await control.Call(new("send",Id:id,Text:"async survey"));
        var surveyState=await Until(control,s=>s.Chats.Single() is {Busy:false,Prompt:not null});
        var poll=surveyState.Chats.Single().Prompt!;
        Check(poll.Questions.Single().Options.SequenceEqual(["One","Two"]),"completed async survey retains its choices");
        var selection=new Request("answer",Id:id,QuestionId:poll.Id,Accept:true,Answers:new(){["0"]=["Two"]});
        Check((await observer.Call(selection)).Error!=""&&(await control.Call(selection)).Error=="","only controller can answer a deferred survey");
        await Until(control,s=>!s.Chats.Single().Busy);
        Check((await control.Call(selection)).Error!=""&&(await control.Call(new("chat",Id:id))).Messages!.Last().Text=="received Two",
            "deferred answer resumes once");
        var fromChat=(await control.Call(new("chat",Id:id))).Messages!.Where(m=>m.Role==targetAnswer.Role&&m.Text!="").ToArray();
        var secondAnswer=fromChat.Last();
        var pair=AnswerMap.Create([new(targetAnswer.Text,targetAnswer.At),new(secondAnswer.Text,secondAnswer.At)],targetAnswer.Role);
        var appendAnswer=mapCall with{Action="map-append",Accept=true,Map=new("append",Expected:1),Sources=[new("answer",id,pair.Keys![1])]};
        Check((await observer.Call(appendAnswer)).Error!=""&&
            (await control.Call(appendAnswer with{Sources=[new("answer",id,"forged")]})).Error!="",
            "reject unauthorized or fabricated dialogue additions");
        var appended=await control.Call(appendAnswer);
        if(appended.Error!="")throw new IOException(appended.Error);
        Check(appended.Map?.Offsets[2].Y==22&&(await control.Call(appendAnswer)).Error!=""&&
            (await control.Call(mapCall)).Map?.Offsets[1].Y==22,"extend a map over the wire without duplicating responses or overwriting prior maps");
        var pairRequest=new Request("map",Id:id,Text:pair.Key,MapKeys:pair.Keys);
        Check((await control.Call(pairRequest with {Action="map-edit",Map=new("link",2,4,"дополняет")})).Map?.Links.Count==1&&
            (await observer.Call(pairRequest)).Map?.Links.Count==1,"shared map across messages with device read access");
        Check((await control.Call(pairRequest with {MapKeys=[pair.Keys![1],pair.Keys![0]]})).Error!=""&&
            (await control.Call(pairRequest with {MapKeys=[mapCall.Text,mapCall.Text]})).Error!=""&&
            (await control.Call(pairRequest with {MapKeys=[mapCall.Text,new string('X',64)]})).Error!="","reject invalid map sources");
        var askMap=pairRequest with {Action="map-analyze",Accept=true};
        Check((await observer.Call(askMap)).Error!=""&&(await control.Call(askMap with {Text=new string('a',64)})).Error!="",
            "observer or forged content cannot start analysis");
        var savedPair=(await control.Call(pairRequest)).Map!;
        var expandTask=new MapQuestion("expand",2,savedPair.Revision);
        var expansion=await MapJobs.RequestTopic(control,id,pair,new("Codex","",false),expandTask,default);
        Check(expansion.Ideas is [{Title:"Проверка",Children.Length:1}]&&
            (await control.Call(pairRequest)).Map!.Revision==savedPair.Revision,"review expanded branch without mutating the source map");
        var expanded=pair.Apply(savedPair,MapAnalysis.Expand(2,expansion.Ideas));
        Check(expanded.Revision==savedPair.Revision+1&&pair.Edited(expanded).Nodes[^1].Parent==pair.Nodes.Count,
            "apply nested AI subtopics as a single transaction");
        var denied=await control.Call(askMap with{MapQuestion=expandTask with{Revision=-1}});
        Check(denied.Error!="","reject outdated branch requests before invoking the agent");
        var materialBoard=await control.Call(new("board-create",Title:"Тест ИИ",Sources:[new BoardRef("answer",id,pair.Keys![0])]));
        if(materialBoard.Board==null)throw new IOException(materialBoard.Error);
        var additions=await control.Call(new("board-new-answers",BoardId:materialBoard.Id));
        Check(additions.Options!.Any(o=>o.Ref.Key==pair.Keys[1])&&additions.Options!.All(o=>o.Ref.Key!=pair.Keys[0]),
            "project update discovers only later replies from the source dialogue");
        materialBoard=await control.Call(new("board-append",BoardId:materialBoard.Id,Version:materialBoard.Board.Info.Version,
            Sources:[new BoardRef("answer",id,pair.Keys[1])]));
        Check((await control.Call(new("board-new-answers",BoardId:materialBoard.Id))).Options?.Length==0,
            "project update cannot import the same reply twice");
        if(materialBoard.Board==null)throw new IOException(materialBoard.Error);
        var topicAnswer=await MapJobs.RequestTopic(control,id,materialBoard.Board.Build(),materialBoard.Board.Engine!,
            new("explain",2,materialBoard.Map!.Revision),default,materialBoard.Board);
        Check(topicAnswer.Explanation=="**Проверка** узла"&&materialBoard.Map.Links.Count==0,
            "poll node explanation for named board by board ID and source stamp");
        await control.Call(new("board-delete",BoardId:materialBoard.Id,Version:materialBoard.Board.Info.Version,Accept:true));
        var priorJob=await control.Call(askMap);
        await Task.Delay(150);
        var proposals=await MapJobs.RequestSuggestions(control,id,pair,new("Codex","",false),default);
        Check((await control.Call(askMap with {Action="map-poll",QuestionId=priorJob.Id})).Suggestions?.Length==1,
            "a later device analysis preserves an uncollected result");
        Check(proposals is [{From:2,To:3,Label:"уточняет"}]&&(await control.Call(pairRequest)).Map?.Links.Count==1&&
            (await control.Call(new("chat",Id:id))).Messages!.Last().Text==secondAnswer.Text,"review suggestions over the wire without altering chat or map");
        Check((await control.Call(pairRequest with {Action="map-edit",Map=new("accept",2,3,proposals[0].Label)})).Map?.Links.Last().Ai==true,
            "accept one reviewed link over the wire");
        Task<Reply> Edit(ChatEdit action)=>control.Call(new("catalog",Id:id,Catalog:action));
        Check((await Edit(new("pin",Enabled:true))).Error==""&&(await Edit(new("favorite",Enabled:true))).Error=="",
            "pin and favorite a conversation");
        await Edit(new("rename",Name:"Чат с агентом"));
        await Edit(new("ticket",Ticket:"demo-22"));
        Check((await Edit(new("move",Group:"outside"))).Error!="","reject move to unknown group");
        await Edit(new("archive"));
        Check((await host.Call(new("list"))).State!.Chats.Single().Info!.Section==ChatSection.Archive&&
            (await control.Call(new("find-messages",Text:"received Two"))).Hits!.Length==0,"archive hidden in search");
        await Edit(new("restore"));
        await Edit(new("trash"));
        var deleted=(await control.Call(new("list"))).State!;
        Check(deleted.Chats.Length==0&&deleted.Library!.Trash.Single().Id==id&&
            (await observer.Call(new("list"))).State!.Library!.Trash.Length==0,"trash metadata only for controller");
        Check((await control.Call(new("chat",Id:id))).Error!=""&&(await control.Call(new("send",Id:id,Text:"again"))).Error!=""&&
            (await observer.Call(new("catalog",Id:id,Catalog:new("restore")))).Error!="","trashed chat cannot be read, resumed or restored by viewer");
        await Edit(new("restore"));
        Check((await control.Call(new("chat",Id:id))).Messages!.Last().Text=="received Two","restore preserves messages");
        var extra=(await control.Call(new("catalog",Catalog:new("create",Name:"Другие задачи")))).Id;
        await Edit(new("move",Group:extra));
        Check((await host.Call(new("list"))).State!.Chats.Single().Info!.Group==extra,"changes synchronized to host");
        await control.Call(new("catalog",Catalog:new("dissolve",Group:extra)));
        Check((await host.Call(new("list"))).State!.Chats.Single().Info!.Group==ChatEdit.Loose,"dissolve keeps dialogs");
        await Edit(new("move",Group:group));
        prefs.Jira="https://jira.example.test";host.SetJira(prefs);
        var sampleIssue=new PageState{Kind=Kind.Issue,Folder=folder,Site=prefs.Jira,Ticket="TEST-8",Title="Review"};
        var issueId=host.CacheIssues([sampleIssue]).Issues!.Single().Id;
        var attach=new Request("catalog",Id:noteId,Catalog:new("attach",Group:group));
        Check((await observer.Call(attach)).Error!=""&&(await control.Call(attach)).Error==""&&
            (await control.Call(attach with {Id=issueId})).Error==""&&(await control.Call(attach with {Id=id})).Error!="","only controllers can attach notes and issues");
        Check((await observer.Call(new("list"))).State!.Library!.Links?.Length==2,"folder links shared with observer");
        var purge=new Request("catalog",Accept:true,Catalog:new("purge",Ids:[id]));
        Check((await control.Call(purge)).Error!="","cannot purge a live chat");
        host.SaveChatView(group,new HashSet<string>{ChatEdit.Loose});
    }
    await using(var host=new WorkspaceService(root,prefs))
    {
        var state=(await host.Call(new("list"))).State!;
        Check(state.Chats.Single() is {Title:"Чат с агентом",Info:{Pinned:true,Favorite:true,Ticket:"DEMO-22"}} chat&&
            chat.Info.Group==state.Library!.Groups.Single().Id&&host.ChatView().Selection==chat.Info.Group&&
            host.ChatView().Collapsed.Contains(ChatEdit.Loose),"catalog state survives restart");
        Check(state.Notes.Single().Id==noteId&&state.Chats.Count(c=>!c.Busy)==1,"restart restores notes and history");
        var links=state.Library!.Links!;
        Check(links.Length==2&&(await host.Call(new("jira",Id:links.Single(l=>l.Kind==Kind.Issue).Id))).Issues!.Single().Key=="TEST-8",
            "restored linked Jira opens from cache");
        Check((await host.Call(new("send",Text:"edit",Edit:true))).Error!="","write access disabled by default");
        if(args.Contains("--codex-models"))
        {
            var models=await host.Call(new("models"));
            Check(models.Models?.Length>0,"Codex CLI handshake and model list · "+models.Models?.Length);
        }
        var executable=Path.Combine(AppContext.BaseDirectory,"Server",OperatingSystem.IsWindows()?"VibeCoder.Server.exe":"VibeCoder.Server");
        if(File.Exists(executable))
        {
            using var relay=new DesktopRelay(host,"127.0.0.1",false,0){RequireConfirmation=false};
            await relay.Start();
            await using var remote=new RemoteWorkspace(relay.Code);
            Check((await remote.Call(new("list"))).State!.Notes.Single().Id==noteId,"desktop shares the live store");
            Check((await remote.Call(new("note",Title:"x",Text:"bad"))).Error!="","read-only companion rejects note changes");
            relay.Dispose();
            Check(!relay.Running,"desktop relay stops");
        }
    }
    await using(var host=new WorkspaceService(root,prefs))
    {
        var id=(await host.Call(new("list"))).State!.Chats.Single().Id;
        await host.Call(new("catalog",Id:id,Catalog:new("trash")));
        var delete=new Request("catalog",Catalog:new("purge",Ids:[id]));
        Check((await host.Call(delete)).Error!=""&&(await host.Execute(delete with {Accept=true},true,default)).Error!="","purge requires confirmation and write access");
        Check((await host.Call(delete with {Accept=true})).Error==""&&(await host.Call(new("list"))).State!.Library!.Trash.Length==0,"confirmed purge");
    }
    await using(var host=new WorkspaceService(root,prefs))
        Check((await host.Call(new("list"))).State is {Chats.Length:0,Notes.Length:1,Library.Trash.Length:0},"purge survives restart without deleting notes");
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

sealed class DelayedAnalysis:IAgent
{
    internal TaskCompletionSource Started=new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal TaskCompletionSource Stopped=new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal string Model="",Agent="";
    public async Task Run(Turn turn)
    {
        Model=turn.Doc.Model;Agent=turn.Doc.Agent;
        Started.SetResult();
        try{await Task.Delay(Timeout.Infinite,turn.Cancel);}
        finally{Stopped.SetResult();}
    }
}

sealed class Probe:IAgent
{
    public async Task Run(Turn turn)
    {
        if(turn.Prompt.StartsWith("Раскрой выбранную ветвь")||turn.Prompt.StartsWith("Объясни выбранный узел"))
        {
            if(turn.Doc.Session!=""||turn.Doc.Access!=AgentAccess.ReadOnly||turn.Approve("tool")||turn.Doc.History.Count!=1)
                throw new InvalidOperationException("Non-isolated map question");
            turn.Append(turn.Prompt.StartsWith("Раскрой")?
                """{"ideas":[{"title":"Проверка","children":["Детали","Детали"]},{"title":"проверка"},{"title":""}]}""":"**Проверка** узла");
            return;
        }
        if(turn.Prompt.Contains("перекрёстных связей"))
        {
            if(turn.Doc.Session!=""||turn.Doc.Access!=AgentAccess.ReadOnly||turn.Approve("tool")||
               turn.Doc.History.Count!=1||turn.Prompt.Contains("async survey")||!turn.Prompt.Contains("streamgreen"))
                throw new InvalidOperationException("Non-isolated analysis turn");
            turn.Append("""{"links":[{"from":2,"to":3,"label":"уточняет","reason":"Уточнение результата"}]}""");
            return;
        }
        turn.SaveSession("mock-session");
        if(turn.Prompt=="async survey")
        {
            AsyncQuestions.Received(turn,System.Text.Json.Nodes.JsonNode.Parse("""{"id":"q1","questions":[{"title":"Choose","options":["One","Two"]}]}""")!,false);
            turn.Append("\n\nWork complete");return;
        }
        if(turn.Prompt.EndsWith("Two")){turn.Append("received Two");return;}
        turn.Append("stream");
        if(turn.Approve("test approval"))
        {
            var answer=await turn.Ask!([new AgentQuestion("color","","Цвет?",[new("green","")],false,false)]);
            turn.Append(answer!["color"][0]);
        }
    }
}
