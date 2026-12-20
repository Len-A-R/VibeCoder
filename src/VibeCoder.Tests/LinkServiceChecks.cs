using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using VibeCoder;
using VibeCoder.Runtime;

// A Jira Server that lives in memory. It never leaves the process, so no real issue is touched.
sealed class FakeJira:HttpMessageHandler
{
    internal sealed class Item
    {
        public string Key="",Title="",Status="Открыта",Category="new",Assignee="";
        public string[] Versions=[];
        public JsonObject Properties=new();
        // Not yet in the search index, as right after creation on a busy server.
        public bool Unindexed;
    }
    internal readonly Dictionary<string,Item> Issues=new(StringComparer.OrdinalIgnoreCase);
    internal readonly List<string> Log=[];
    internal int Searches,Created,Moved,Deleted,Next=100;
    internal bool Offline,LoseCreate,LoseMove,Strict,SlowIndex,NoProperties;
    internal string Reject="";
    // Created by someone else with the same title right after ours.
    internal string Decoy="";
    internal TimeSpan Delay;
    internal JsonNode? Body;
    internal bool Authorized;

    internal Item Add(string key,string title,string status="Открыта",string category="new",string assignee="")
    {
        var item=new Item{Key=key,Title=title,Status=status,Category=category,Assignee=assignee};
        lock(Issues)Issues[key]=item;
        return item;
    }
    static HttpResponseMessage Json(JsonNode? node,HttpStatusCode code=HttpStatusCode.OK)=>
        new(code){Content=new StringContent(node?.ToJsonString()??"{}",Encoding.UTF8,"application/json")};
    static HttpResponseMessage Refuse(string field,string text)=>
        Json(new JsonObject{["errorMessages"]=new JsonArray(),["errors"]=new JsonObject{[field]=text}},HttpStatusCode.BadRequest);
    static JsonObject Row(Item i)=>new()
    {
        ["key"]=i.Key,
        ["fields"]=new JsonObject
        {
            ["summary"]=i.Title,
            ["status"]=new JsonObject{["name"]=i.Status,["statusCategory"]=new JsonObject{["key"]=i.Category}},
            ["assignee"]=i.Assignee==""?null:new JsonObject{["displayName"]=i.Assignee},
            ["priority"]=new JsonObject{["name"]="Средний"},
            ["updated"]="2026-12-18T10:00:00.000+0300",
            ["project"]=new JsonObject{["key"]=i.Key.Split('-')[0]},
            ["issuetype"]=new JsonObject{["name"]="Задача"},
            ["fixVersions"]=new JsonArray(i.Versions.Select(v=>(JsonNode)new JsonObject{["name"]=v}).ToArray())
        }
    };
    static JsonObject Step(string id,string name,string status,string category,JsonObject fields)=>new()
    {
        ["id"]=id,["name"]=name,["to"]=new JsonObject{["name"]=status,["statusCategory"]=new JsonObject{["key"]=category}},["fields"]=fields
    };
    // The workflow belongs to the server: which steps exist depends on the current status.
    static JsonArray Steps(Item i)
    {
        var list=new JsonArray();
        if(i.Status=="Открыта")list.Add(Step("11","Начать работу","В работе","indeterminate",new()));
        if(i.Status!="Закрыта")list.Add(Step("21","Закрыть","Закрыта","done",new JsonObject
        {
            ["resolution"]=new JsonObject
            {
                ["required"]=true,["name"]="Решение",["schema"]=new JsonObject{["type"]="resolution"},
                ["allowedValues"]=new JsonArray(new JsonObject{["id"]="1",["name"]="Готово"})
            }
        }));
        return list;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancel)
    {
        string path=request.RequestUri!.AbsolutePath.Trim('/'),method=request.Method.Method;
        string text=request.Content==null?"":await request.Content.ReadAsStringAsync(cancel);
        if(Delay>TimeSpan.Zero)await Task.Delay(Delay,cancel);
        lock(Issues)
        {
            Log.Add(method+" "+path);
            if(request.Headers.Authorization!=null)Authorized=true;
            if(Offline)throw new HttpRequestException(HttpRequestError.ConnectionError,"Нет соединения с сервером.");
            var body=text==""?null:JsonNode.Parse(text);
            if(method=="DELETE"){Deleted++;return new(HttpStatusCode.NoContent);}
            if(method=="POST"&&path=="rest/api/2/search")
            {
                Searches++;
                string jql=body!["jql"]!.GetValue<string>();
                var quoted=Regex.Matches(jql,"\"([^\"]*)\"").Select(m=>m.Groups[1].Value).ToArray();
                IEnumerable<Item> rows;
                if(jql.StartsWith("key in")||jql.StartsWith("key ="))
                {
                    if(Strict&&quoted.Any(k=>!Issues.ContainsKey(k)))return Refuse("jql","Задача не существует.");
                    rows=quoted.Where(Issues.ContainsKey).Select(k=>Issues[k]);
                }
                else if(jql.StartsWith("project ="))rows=Issues.Values.Where(i=>i.Key.StartsWith(quoted[0]+"-")&&!i.Unindexed).Reverse();
                else rows=Issues.Values.Where(i=>quoted.Any(q=>i.Title.Contains(q,StringComparison.OrdinalIgnoreCase)||i.Key.Equals(q,StringComparison.OrdinalIgnoreCase)));
                var found=rows.ToArray();
                return Json(new JsonObject{["total"]=found.Length,["issues"]=new JsonArray(found.Select(i=>(JsonNode)Row(i)).ToArray())});
            }
            if(method=="POST"&&path=="rest/api/2/issue")
            {
                if(Reject!="")return Refuse("summary",Reject);
                if(NoProperties&&body!["properties"]!=null)return Refuse("properties","Field 'properties' is not supported.");
                var fields=body!["fields"]!;
                string project=fields["project"]!["key"]!.GetValue<string>(),key=project+"-"+Next++;
                var item=Issues[key]=new Item{Key=key,Title=fields["summary"]!.GetValue<string>(),Unindexed=SlowIndex};
                foreach(var p in body["properties"]?.AsArray()??[])item.Properties[p!["key"]!.GetValue<string>()]=p["value"]!.DeepClone();
                Created++;Body=body;
                if(Decoy!=""){string other=project+"-"+Next++;Issues[other]=new Item{Key=other,Title=Decoy};Decoy="";}
                if(LoseCreate){LoseCreate=false;throw new HttpRequestException("Соединение разорвано.");}
                return Json(new JsonObject{["key"]=key},HttpStatusCode.Created);
            }
            if(path=="rest/api/2/project")return Json(new JsonArray(new JsonObject{["key"]="OKP",["name"]="Планирование"}));
            if(path=="rest/api/2/issue/createmeta/OKP/issuetypes")
                return Json(new JsonObject{["values"]=new JsonArray(new JsonObject{["id"]="10001",["name"]="Задача",["subtask"]=false},
                    new JsonObject{["id"]="10002",["name"]="Подзадача",["subtask"]=true},new JsonObject{["id"]="10003",["name"]="Заявка",["subtask"]=false})});
            if(path=="rest/api/2/issue/createmeta/OKP/issuetypes/10003")
                return Json(new JsonObject{["values"]=new JsonArray(
                    new JsonObject{["fieldId"]="customfield_10012",["name"]="Площадка",["required"]=true,
                        ["schema"]=new JsonObject{["type"]="option-with-child",["custom"]="com.atlassian.jira.plugin.system.customfieldtypes:cascadingselect"},
                        ["allowedValues"]=new JsonArray(new JsonObject{["id"]="7",["value"]="Склад",
                            ["children"]=new JsonArray(new JsonObject{["id"]="71",["value"]="Приёмка"})})},
                    new JsonObject{["fieldId"]="customfield_10013",["name"]="Тип запроса",["required"]=true,
                        ["schema"]=new JsonObject{["type"]="sd-customerrequesttype",["custom"]="com.atlassian.servicedesk:vp-origin"}},
                    new JsonObject{["fieldId"]="customfield_10014",["name"]="Начало",["required"]=true,["schema"]=new JsonObject{["type"]="datetime"}})});
            if(path=="rest/api/2/issue/createmeta/OKP/issuetypes/10001")
                return Json(new JsonObject{["values"]=new JsonArray(
                    new JsonObject{["fieldId"]="summary",["name"]="Тема",["required"]=true,["schema"]=new JsonObject{["type"]="string"}},
                    new JsonObject{["fieldId"]="priority",["name"]="Приоритет",["schema"]=new JsonObject{["type"]="priority"},
                        ["allowedValues"]=new JsonArray(new JsonObject{["id"]="2",["name"]="Высокий"},new JsonObject{["id"]="3",["name"]="Средний"})},
                    new JsonObject{["fieldId"]="fixVersions",["name"]="Версия",["schema"]=new JsonObject{["type"]="array",["items"]="version"},
                        ["allowedValues"]=new JsonArray(new JsonObject{["id"]="500",["name"]="1.4.0"},new JsonObject{["id"]="400",["name"]="1.3.0",["released"]=true})},
                    new JsonObject{["fieldId"]="customfield_10010",["name"]="Подсистема",["required"]=true,
                        ["schema"]=new JsonObject{["type"]="option",["custom"]="com.atlassian.jira.plugin.system.customfieldtypes:select"},
                        ["allowedValues"]=new JsonArray(new JsonObject{["id"]="7",["value"]="Склад"})},
                    new JsonObject{["fieldId"]="customfield_10011",["name"]="Команда",["required"]=true,["hasDefaultValue"]=true,
                        ["schema"]=new JsonObject{["type"]="string"}})});
            const string prefix="rest/api/2/issue/";
            if(path.StartsWith(prefix))
            {
                var parts=path[prefix.Length..].Split('/');
                if(!Issues.TryGetValue(parts[0],out var item))return new(HttpStatusCode.NotFound);
                if(parts.Length==1&&method=="GET")return Json(Row(item));
                if(parts is [_,"properties",var name]&&method=="GET")
                    return item.Properties[name] is {} value?Json(new JsonObject{["key"]=name,["value"]=value.DeepClone()}):new(HttpStatusCode.NotFound);
                if(parts is [_,"transitions"]&&method=="GET")return Json(new JsonObject{["transitions"]=Steps(item)});
                if(parts is [_,"transitions"]&&method=="POST")
                {
                    string id=body!["transition"]!["id"]!.GetValue<string>();
                    if(Steps(item).FirstOrDefault(s=>s!["id"]!.GetValue<string>()==id) is not {} step)return Refuse("transition","Переход недоступен.");
                    if(id=="21"&&body["fields"]?["resolution"]==null)return Refuse("resolution","Укажите решение.");
                    item.Status=step["to"]!["name"]!.GetValue<string>();
                    item.Category=step["to"]!["statusCategory"]!["key"]!.GetValue<string>();
                    Moved++;Body=body;
                    if(LoseMove){LoseMove=false;throw new HttpRequestException("Соединение разорвано.");}
                    return new(HttpStatusCode.NoContent);
                }
            }
            return new(HttpStatusCode.NotFound);
        }
    }
}

// The service side of bindings: files, several Git repositories, Jira and links between maps,
// as a computer answers them to its own window and to connected devices.
internal static partial class LinkChecks
{
    static string Git(string folder,params string[] command)
    {
        var info=new ProcessStartInfo("git"){WorkingDirectory=folder,RedirectStandardOutput=true,RedirectStandardError=true,UseShellExecute=false,
            StandardOutputEncoding=Encoding.UTF8};
        foreach(string part in new[]{"-c","commit.gpgsign=false","-c","tag.gpgsign=false","-c","core.autocrlf=false"}.Concat(command))info.ArgumentList.Add(part);
        foreach(var (name,value) in new[]{("GIT_AUTHOR_NAME","Проверка"),("GIT_AUTHOR_EMAIL","check@example.org"),
            ("GIT_COMMITTER_NAME","Проверка"),("GIT_COMMITTER_EMAIL","check@example.org")})info.Environment[name]=value;
        using var process=Process.Start(info)!;
        string output=process.StandardOutput.ReadToEnd(),error=process.StandardError.ReadToEnd();
        process.WaitForExit();
        return process.ExitCode==0?output.Trim():throw new IOException("git "+string.Join(' ',command)+": "+error);
    }
    static string Repository(string path,string file,string message)
    {
        Directory.CreateDirectory(path);
        Git(path,"init","-q","-b","main");
        File.WriteAllText(Path.Combine(path,file),"начало\n");
        Git(path,"add","-A");Git(path,"commit","-q","-m","Начальное состояние");
        File.AppendAllText(Path.Combine(path,file),"правка\n");
        Git(path,"add","-A");Git(path,"commit","-q","-m",message);
        return Git(path,"rev-parse","HEAD");
    }
    // Everything a careless navigation could disturb: the checked-out branch, the index, the working copy and the references.
    static string Fingerprint(string path)=>string.Join("|",Git(path,"symbolic-ref","HEAD"),Git(path,"rev-parse","HEAD"),
        Git(path,"status","--porcelain"),Git(path,"for-each-ref"),Git(path,"stash","list"));

    internal static async Task Service(string root,Action<bool,string> check)
    {
        string path=Path.Combine(root,"link-fixture");
        string project=Directory.CreateDirectory(Path.Combine(path,"Project")).FullName;
        var prefs=new Preferences{Folder=project,Jira="https://jira.test"};
        var fake=new FakeJira();
        Jira.Connect=_=>new HttpClient(fake,false){BaseAddress=new("https://jira.test/")};
        try{await Service(path,project,prefs,fake,check);}
        finally{Jira.Connect=null;}
    }

    static async Task Service(string path,string project,Preferences prefs,FakeJira fake,Action<bool,string> check)
    {
        const string file="src/Orders/OrderService.cs";
        string full=Path.Combine(project,"src","Orders","OrderService.cs");
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        var lines=Enumerable.Range(1,200).Select(i=>"    int value"+i+"=Compute("+i+");").ToList();
        string source=string.Join("\n",lines);
        File.WriteAllText(full,source);
        string orders=Path.Combine(project,"services","orders"),tools=Path.Combine(project,"tools");
        string sha=Repository(orders,"orders.txt","Исправлена проверка остатков");
        Repository(tools,"tool.txt","Сборочный сценарий");
        Git(orders,"branch","feature/OKP-12345");
        Git(orders,"tag","-a","v1.4.0","-m","Выпуск 1.4.0");
        Git(orders,"update-ref","refs/remotes/origin/main","HEAD");

        await using var host=new WorkspaceService(path,prefs);
        var device=new DeviceRights(2,false,false);
        async Task<Reply> Ok(Task<Reply> pending)
        {
            var reply=await pending;
            return reply.Error==""?reply:throw new IOException(reply.Error);
        }
        Task<Reply> Open(string id)=>Ok(host.Call(new("board-open",BoardId:id)));
        async Task<Reply> Edit(string id,MapEdit edit)
        {
            var open=await Open(id);
            return await Ok(host.Call(new("board-edit",BoardId:id,Version:open.Board!.Info.Version,Text:open.Board.Stamp,Map:edit)));
        }
        async Task<string> Board(string title,params string[] topics)
        {
            string id=(await Ok(host.Call(new("board-create",Title:title,Sources:[])))).Id;
            foreach(string topic in topics)await Edit(id,new("create",0,Style:new(topic)));
            return id;
        }
        async Task<Dictionary<string,LinkState>> States(string id,bool refresh=false,DeviceRights? rights=null,bool observer=false)
        {
            var request=new Request("link-state",BoardId:id,Link:new(Refresh:refresh)){Rights=rights};
            var reply=await Ok(rights==null&&!observer?host.Call(request):host.Execute(request,observer,default));
            return reply.Link!.States!.ToDictionary(s=>s.Id);
        }
        Task<Reply> Link(string action,LinkQuery query,bool accept=false,bool observer=false,string board="")
        {
            var request=new Request(action,BoardId:board,Accept:accept,Link:query);
            return observer?host.Execute(request,true,default):host.Call(request);
        }

        // ---- Source code ----
        string plan=await Board("План","Заказы","Склад","Выпуск");
        var code=CodeAnchor.Capture(file,source,145,182);
        var whole=new MapBinding(Id(),"code",file);
        await Edit(plan,new("bind",1,Binding:code));
        var bound=await Edit(plan,new("bind",1,Binding:whole));
        check(Of(bound.Map!,1).Length==2&&(await Open(plan)).Map!.Styles[1].Details!.Bindings!.Length==2,"the service stores several code bindings of one node");
        var state=await States(plan);
        check(state[code.Id] is {Broken:false,Note:"",First:0}&&state[whole.Id] is {Broken:false},"an untouched fragment resolves to its recorded lines");
        File.WriteAllText(full,"// a\n// b\n// c\n"+source);
        state=await States(plan);
        check(state[code.Id] is {Note:"moved",First:148,Last:185,Broken:false}&&state[code.Id].Caption.Contains("148–185"),
            "inserted lines shift the fragment and the binding follows it");
        var replaced=lines.ToList();
        for(int i=120;i<195;i++)replaced[i]="    Rewritten("+i+");";
        File.WriteAllText(full,string.Join("\n",replaced));
        state=await States(plan);
        check(state[code.Id] is {Note:"changed",Broken:false,First:0},"a rewritten fragment is reported, never silently moved to another place");
        string block=string.Join("\n",lines.Skip(139).Take(48));
        File.WriteAllText(full,"// start\n"+block+"\n"+block+"\n");
        state=await States(plan);
        check(state[code.Id] is {Note:"ambiguous",First:0},"a fragment found twice asks the user instead of guessing");
        var denied=await States(plan,rights:device);
        check(denied[code.Id].Tip.Contains("Нет права чтения")&&!denied[code.Id].Broken&&
            (await host.Execute(new Request("read-file",Text:file){Rights=device},false,default)).Error!="",
            "a device without the file permission learns nothing about file contents");
        string renamed=Path.Combine(project,"src","Orders","Ordering.cs");
        File.WriteAllText(full,source);File.Move(full,renamed);
        state=await States(plan);
        check(state[code.Id].Broken&&state[whole.Id].Broken&&state[code.Id].Tip.Contains("удалён"),"a deleted or renamed file marks its bindings broken");
        await Edit(plan,new("rebind",1,Binding:code with{Target="src/Orders/Ordering.cs"}));
        state=await States(plan);
        check(state[code.Id] is {Broken:false,Note:""}&&state[whole.Id].Broken,"a broken binding is repaired by pointing it to the renamed file");
        var viewer=new Request("board-edit",BoardId:plan,Version:(await Open(plan)).Board!.Info.Version,Text:(await Open(plan)).Board!.Stamp,
            Map:new("bind",2,Binding:new MapBinding(Id(),"code",file)));
        check((await host.Execute(viewer,true,default)).Error!=""&&(await States(plan,observer:true)).Count==2,
            "an observer sees bindings and cannot add one");

        // ---- Git: two independent repositories below the project root ----
        string before=Fingerprint(orders)+Fingerprint(tools);
        var repos=(await Ok(Link("link-repos",new()))).Link!.Repos!;
        check(repos.Select(r=>r.Id).SequenceEqual(["services/orders","tools"])&&repos.All(r=>r.Branch=="main"),
            "independent repositories in subfolders are found and addressed by relative path");
        var refs=(await Ok(Link("link-refs",new(Repo:"services/orders")))).Link!.Refs!;
        check(refs.Any(r=>r is {Kind:"branch",Name:"refs/heads/feature/OKP-12345"})&&refs.Any(r=>r is {Kind:"remote",Name:"refs/remotes/origin/main"})&&
            refs.Single(r=>r.Kind=="tag") is {Name:"refs/tags/v1.4.0"} tag&&tag.Hash==sha,"local branches, remote branches and tags are listed with full names");
        var search=(await Ok(Link("link-commits",new(Repo:"services/orders",Text:"остатков")))).Revisions!;
        var byHash=(await Ok(Link("link-commits",new(Repo:"services/orders",Text:sha[..8])))).Revisions!;
        var history=(await Ok(Link("link-commits",new(Repo:"services/orders",Key:"refs/heads/feature/OKP-12345")))).Revisions!;
        check(search is [{Full:var hit}]&&hit==sha&&byHash[0].Full==sha&&history.Length==2&&
            (await Ok(Link("link-commits",new(Repo:"tools")))).Revisions!.All(r=>r.Full!=sha),"commits are found by text and hash inside the chosen repository");
        check((await Link("link-refs",new(Repo:""))).Error!=""&&(await Link("link-refs",new(Repo:"../Project/tools"))).Error!=""&&
            (await Link("link-refs",new(Repo:"src"))).Error!=""&&(await Link("link-commits",new(Repo:"tools",Key:"--all"))).Error!=""&&
            (await Link("link-commits",new(Repo:"tools",Key:"refs/heads/a b"))).Error!="","foreign folders and option-like revisions are refused");
        var branch=new MapBinding(Id(),"branch","refs/heads/feature/OKP-12345",Repo:"services/orders");
        var remote=new MapBinding(Id(),"remote","refs/remotes/origin/main",Repo:"services/orders");
        var mark=new MapBinding(Id(),"tag","refs/tags/v1.4.0",Repo:"services/orders");
        var commit=new MapBinding(Id(),"commit",sha,"Исправлена проверка остатков",Repo:"services/orders");
        var repo=new MapBinding(Id(),"repo","",Repo:"tools");
        var lost=new MapBinding(Id(),"branch","refs/heads/main",Repo:"archive/old");
        foreach(var b in new[]{branch,remote,mark,commit,repo,lost})await Edit(plan,new("bind",2,Binding:b));
        state=await States(plan);
        check(new[]{branch,remote,mark,commit,repo}.All(b=>!state[b.Id].Broken)&&state[lost.Id].Broken&&state[commit.Id].Tip.Contains(sha)&&
            state[branch.Id].Tip.Contains("services/orders"),"bindings of every Git kind resolve in their own repository");
        Git(orders,"branch","-D","feature/OKP-12345");Git(orders,"tag","-d","v1.4.0");
        before=Fingerprint(orders)+Fingerprint(tools);
        state=await States(plan);
        check(state[branch.Id].Broken&&state[mark.Id].Broken&&!state[commit.Id].Broken&&!state[remote.Id].Broken&&state[branch.Id].Tip.Contains("удалена"),
            "a deleted branch or tag is shown as broken while the commit stays reachable");
        await Link("link-commits",new(Repo:"services/orders",Key:sha));
        var commitView=await Ok(Link("link-commit",new(Repo:"services/orders",Key:sha)));
        var patch=await Ok(Link("link-commit-diff",new(Repo:"services/orders",Key:sha,Text:"orders.txt")));
        var hidden=await host.Execute(new Request("link-commit-diff",Link:new(Repo:"services/orders",Key:sha,Text:"orders.txt")){Rights=device},false,default);
        check(commitView.Changes is [{Path:"orders.txt"}]&&commitView.Live.Contains("Исправлена проверка остатков")&&patch.Diff.Contains("+правка")&&
            hidden.Error.Contains("доступ к файлам")&&(await Link("link-commit",new(Repo:"tools",Key:sha))).Error!=""&&
            (await Link("link-commit-diff",new(Repo:"services/orders",Key:sha,Text:"../secret"))).Error!="",
            "a commit opens with its message, files and diffs in its own repository, and diffs need the file permission");
        check(Fingerprint(orders)+Fingerprint(tools)==before,"resolving and browsing Git bindings never changes a repository");

        // ---- Links between maps ----
        string design=await Board("Архитектура","Сервисы");
        await Edit(design,new("create",1,Style:new("Склад")));
        string anchor=Id();
        await Edit(design,new("anchor",2,Label:anchor));
        var toNode=new MapBinding(Id(),"map",design,"Склад",Node:anchor);
        var toMap=new MapBinding(Id(),"map",design,"Архитектура");
        var cycle=new MapBinding(Id(),"map",plan,"План");
        await Edit(plan,new("bind",3,Binding:toNode));await Edit(plan,new("bind",3,Binding:toMap));
        await Edit(design,new("bind",1,Binding:cycle));
        state=await States(plan);
        check(state[toNode.Id] is {Broken:false,Caption:"Архитектура › Склад"}&&state[toMap.Id] is {Broken:false,Caption:"Архитектура"}&&
            !(await States(design))[cycle.Id].Broken,"links address a map or its node, and cycles are allowed");
        await Edit(design,new("style",2,Style:new("Остатки склада")));
        await Edit(design,new("create",0,Style:new("Новый раздел")));
        await Edit(design,new("reparent",2,3));
        var opened=await Open(design);
        await Ok(host.Call(new("board-rename",BoardId:design,Version:opened.Board!.Info.Version,Title:"Архитектура 2")));
        state=await States(plan);
        check(state[toNode.Id] is {Broken:false,Caption:"Архитектура 2 › Остатки склада"}&&state[toMap.Id].Caption=="Архитектура 2"&&
            (await Open(design)).Map!.FindAnchor(anchor)==2,"links survive renaming the map, renaming the node and moving it");
        var back=(await Ok(Link("link-back",new(),board:design))).Link!.Back!;
        var forth=(await Ok(Link("link-back",new(),board:plan))).Link!.Back!;
        check(back.Length==2&&back.All(b=>b.Board==plan&&b.NodeTitle=="Выпуск")&&back.Select(b=>b.Node).ToHashSet().SetEquals([toNode.Id,toMap.Id])&&
            back.Single(b=>b.Node==toNode.Id).Target==anchor&&forth is [{Board:var from,Target:""}]&&from==design,
            "back links list the nodes of other maps that point here");
        var planView=await Open(plan);
        var piece=planView.Board!.Build().CopyBranches(planView.Map!,[3]);
        var split=new Request("board-branch",Title:"Выпуск",Map:new("paste",Fragment:piece));
        check((await host.Execute(split,true,default)).Error!="","an observer cannot split a branch into a new map");
        var grown=await Ok(host.Call(split));
        var carried=grown.Map!.Bindings().Select(x=>x.Binding).ToArray();
        check(grown.Id!=plan&&carried.Length==2&&carried.All(b=>b.Target==design)&&
            (await States(grown.Id)).Values.All(s=>!s.Broken),"a branch becomes a new map and keeps its bindings");
        await Edit(design,new("delete",2));
        state=await States(plan);
        check(state[toNode.Id].Broken&&state[toNode.Id].Tip.Contains("удалён")&&!state[toMap.Id].Broken,"a deleted target node breaks only the link to it");
        opened=await Open(design);
        await Ok(host.Call(new("board-delete",BoardId:design,Version:opened.Board!.Info.Version,Accept:true)));
        state=await States(plan);
        check(state[toNode.Id].Broken&&state[toMap.Id].Broken&&state[toMap.Id].Tip.Contains("Карта удалена")&&(await Open(plan)).Map!.Bindings().Count()==10,
            "a deleted map leaves broken links that the user can fix or remove");

        // ---- Jira ----
        fake.Add("OKP-1","Расчёт остатков");
        fake.Add("OKP-2","Резерв под заказ","В работе","indeterminate","Иванов И.");
        fake.Add("OKP-3","Выгрузка");
        string tasks=await Board("Задачи","Первая","Вторая","Третья","Потерянная");
        var jira=new[]{"OKP-1","OKP-2","OKP-3","OKP-999"}.Select(k=>new MapBinding(Id(),"jira",k,"Название из карты")).ToArray();
        for(int i=0;i<jira.Length;i++)await Edit(tasks,new("bind",i+1,Binding:jira[i]));
        check((await States(tasks)).Values.All(s=>s.Status==""&&!s.Broken)&&fake.Log.Count==0,"opening a map without refresh sends nothing to Jira");
        state=await States(tasks,true);
        check(fake.Searches==1&&state[jira[0].Id] is {Status:"Открыта",Tone:"new"}&&state[jira[1].Id] is {Status:"В работе",Tone:"indeterminate"}&&
            state[jira[1].Id].Tip.Contains("Иванов И.")&&state[jira[3].Id].Broken,"one batch request refreshes every bound issue");
        await States(tasks,true);await States(tasks,true,observer:true);
        check(fake.Searches==1&&fake.Log.Count==1&&!fake.Authorized,"fresh issue details come from the cache");
        fake.Strict=true;
        using(var http=Jira.Open(prefs))
        {
            var mixed=await Jira.Links(http,["OKP-1","OKP-404"],default);
            check(mixed is [{Key:"OKP-1",Missing:false,Status:"Открыта"},{Key:"OKP-404",Missing:true}],"a server that rejects a list with a lost key is asked key by key");
        }
        fake.Strict=false;
        var found=(await Ok(Link("link-issues",new(Text:"заказ")))).Link!.Issues!;
        check(found is [{Key:"OKP-2",Assignee:"Иванов И."}]&&(await Ok(Link("link-issues",new(Text:"okp-3")))).Link!.Issues!.Single().Key=="OKP-3",
            "existing issues are found by title and by key");

        var form=(await Ok(Link("link-jira-form",new(Project:"OKP")))).Link!.Form!;
        check(form.Projects is [{Id:"OKP"}]&&form.Types is [{Id:"10001"},{Id:"10003"}]&&form.Priorities.Length==2&&form.Versions is [{Id:"500"}]&&
            form.Fields is [{Id:"customfield_10010",Kind:"option",Required:true,Options:[{Id:"7",Name:"Склад"}]}],
            "the create form takes types, versions and required custom fields from Jira");
        var draft=new JiraDraft("OKP","10001","Проверка остатков","Описание из узла",Priority:"2",Versions:["500"],Fields:[new("customfield_10010","option","7")]);
        string token=Guid.NewGuid().ToString("N");
        int quiet=fake.Log.Count;
        check((await Link("link-jira-create",new(Token:token,Draft:draft))).Error!=""&&
            (await Link("link-jira-create",new(Token:token,Draft:draft),true,true)).Error!=""&&
            (await Link("link-jira-create",new(Token:"1",Draft:draft),true)).Error!=""&&fake.Log.Count==quiet,
            "creating an issue needs edit rights and an explicit confirmation");
        fake.Delay=TimeSpan.FromMilliseconds(150);
        // Requests released together from several threads contend inside the dictionary of running creations.
        var start=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var crowd=Enumerable.Range(0,16).Select(_=>Task.Run(async ()=>{await start.Task;return await Link("link-jira-create",new(Token:token,Draft:draft),true);})).ToArray();
        start.SetResult();
        var twice=await Task.WhenAll(crowd);
        fake.Delay=TimeSpan.Zero;
        var again=await Ok(Link("link-jira-create",new(Token:token,Draft:draft),true));
        string created=twice[0].Link!.Issue!.Key;
        check(fake.Created==1&&twice.All(r=>r.Link?.Issue?.Key==created)&&again.Link!.Issue!.Key==created&&again.Link.Issue.Title=="Проверка остатков",
            "a double click, 16 simultaneous requests and a repeat create one issue");
        check(fake.Body!["fields"]!["project"]!["key"]!.GetValue<string>()=="OKP"&&fake.Body["fields"]!["customfield_10010"]!["id"]!.GetValue<string>()=="7"&&
            fake.Body["fields"]!["fixVersions"]![0]!["id"]!.GetValue<string>()=="500"&&fake.Body["fields"]!["description"]!.GetValue<string>()=="Описание из узла",
            "the new issue carries the fields of the form");
        check(fake.Body!["properties"]![0]!["key"]!.GetValue<string>()==Jira.RequestProperty&&
            fake.Body["properties"]![0]!["value"]!["token"]!.GetValue<string>()==token,"the new issue carries the token of its form");
        fake.Add("OKP-90","Потерянный ответ");
        fake.LoseCreate=true;fake.Decoy="Потерянный ответ";
        var survived=await Ok(Link("link-jira-create",new(Token:Guid.NewGuid().ToString("N"),Draft:draft with{Summary="Потерянный ответ",Description="Другое описание"}),true));
        var mine=survived.Link!.Issue!.Key;
        check(fake.Created==2&&mine!="OKP-90"&&fake.Issues[mine].Properties.Count==1&&fake.Issues.Values.Count(i=>i.Title=="Потерянный ответ")==3,
            "after a lost reply only the issue with the request's token is bound, never an older or newer one with the same title");
        // The issue was created, but the search index does not show it yet.
        string lagToken=Guid.NewGuid().ToString("N");
        var lagging=draft with{Summary="Ещё не в индексе"};
        fake.LoseCreate=true;fake.SlowIndex=true;
        var pending=await Ok(Link("link-jira-create",new(Token:lagToken,Draft:lagging),true));
        fake.SlowIndex=false;
        var recheck=await Ok(Link("link-jira-create",new(Token:lagToken,Draft:lagging),true));
        check(pending.Link is {Conflict:true,Issue:null}&&pending.Link.Notice.Contains("не подтверждено")&&
            recheck.Link is {Conflict:true,Issue:null}&&recheck.Link.Notice.Contains("не найдена")&&fake.Created==3,
            "an unconfirmed creation is reported, and checking again never sends the issue a second time");
        foreach(var i in fake.Issues.Values)i.Unindexed=false;
        var indexed=await Ok(Link("link-jira-create",new(Token:lagToken,Draft:lagging),true));
        check(indexed.Link!.Issue!.Title=="Ещё не в индексе"&&fake.Created==3&&fake.Issues.Values.Count(i=>i.Title=="Ещё не в индексе")==1,
            "checking again after indexing finds the issue created by the lost request");
        fake.NoProperties=true;
        var plain=await Ok(Link("link-jira-create",new(Token:Guid.NewGuid().ToString("N"),Draft:draft with{Summary="Старый сервер"}),true));
        fake.NoProperties=false;
        check(plain.Link!.Issue!.Title=="Старый сервер"&&fake.Created==4&&fake.Body!["properties"]==null,
            "a server without issue properties still creates the issue once");
        string refusedToken=Guid.NewGuid().ToString("N");
        var third=draft with{Summary="Отклонённая"};
        fake.Reject="Поле «Тема» заполнено неверно.";
        var refused=await Link("link-jira-create",new(Token:refusedToken,Draft:third),true);
        fake.Reject="";
        var wrongField=await Link("link-jira-create",new(Token:Guid.NewGuid().ToString("N"),Draft:third with{Fields=[new("reporter","user","name:root")]}),true);
        check(refused.Error.Contains("заполнено неверно")&&wrongField.Error!=""&&fake.Created==4,"a refusal from Jira is shown as is and nothing is created");
        check((await Ok(Link("link-jira-create",new(Token:refusedToken,Draft:third),true))).Link!.Issue!.Title=="Отклонённая"&&fake.Created==5,
            "the corrected form is accepted after a refusal");
        fake.Offline=true;
        string offlineToken=Guid.NewGuid().ToString("N");
        var fourth=draft with{Summary="Без сети"};
        var offline=await Link("link-jira-create",new(Token:offlineToken,Draft:fourth),true);
        await Edit(tasks,new("create",0,Style:new("Пятая")));
        var late=new MapBinding(Id(),"jira","OKP-3","Выгрузка");
        var unseen=new MapBinding(Id(),"jira",created,"Проверка остатков");
        await Edit(tasks,new("bind",5,Binding:unseen));
        fake.Add("OKP-50","Ещё не запрошенная");
        var fresh=new MapBinding(Id(),"jira","OKP-50");
        await Edit(tasks,new("bind",5,Binding:fresh));
        var cut=await Ok(host.Call(new("link-state",BoardId:tasks,Link:new(Refresh:true))));
        check(offline.Error.Contains("Jira недоступна")&&fake.Created==5&&cut.Link!.Notice.Contains("Jira недоступна")&&
            cut.Link.States!.Single(s=>s.Id==jira[1].Id).Status=="В работе"&&
            (await Link("link-jira-moves",new(Key:"OKP-1"))).Error.Contains("Jira недоступна"),
            "without a connection the saved details stay visible and the reason is stated");
        fake.Offline=false;
        check((await Ok(Link("link-jira-create",new(Token:offlineToken,Draft:fourth),true))).Link!.Issue!.Title=="Без сети"&&fake.Created==6&&
            fake.Issues.Values.Count(i=>i.Title=="Без сети")==1,"a retry after a connection that never opened creates the issue exactly once");

        var request=(await Ok(Link("link-jira-form",new(Project:"OKP",Type:"10003")))).Link!.Form!;
        check(request.Fields is [{Id:"customfield_10012",Kind:"cascade",Options:[{Id:"7",Name:"Склад"},{Id:"7/71",Name:"Склад › Приёмка"}]},
            {Id:"customfield_10013",Kind:"json",Required:true},{Id:"customfield_10014",Kind:"datetime"}],
            "a cascading list, a date with time and a field of unknown type can all be filled in by the form");
        var special=new JiraDraft("OKP","10003","Заявка на площадку",Fields:[new("customfield_10012","cascade","7/71"),
            new("customfield_10013","json","{\"value\":\"Доступ\"}"),new("customfield_10014","datetime","2026-12-20 14:30")]);
        int issuesBefore=fake.Created;
        var badJson=await Link("link-jira-create",new(Token:Guid.NewGuid().ToString("N"),Draft:special with{Fields=[..special.Fields!.SkipLast(2),
            new("customfield_10013","json","{value"),special.Fields![2]]}),true);
        check(badJson.Error.Contains("формате JSON")&&fake.Created==issuesBefore,"malformed JSON is refused before anything is sent to Jira");
        await Ok(Link("link-jira-create",new(Token:Guid.NewGuid().ToString("N"),Draft:special),true));
        var sent=fake.Body!["fields"]!;
        check(sent["customfield_10012"]!.ToJsonString()=="{\"id\":\"7\",\"child\":{\"id\":\"71\"}}"&&
            sent["customfield_10013"]!["value"]!.GetValue<string>()=="Доступ"&&
            Regex.IsMatch(sent["customfield_10014"]!.GetValue<string>(),@"^2026-12-20T14:30:00\.000[+-]\d{4}$")&&fake.Created==issuesBefore+1,
            "special fields reach Jira in the format of its REST API");

        // ---- Any bound issue can be opened ----
        var card=(await Ok(Link("link-jira-issue",new(Key:"OKP-3")))).Link!;
        var lostCard=(await Ok(Link("link-jira-issue",new(Key:"OKP-404")))).Link!;
        check(card.Issue is {Key:"OKP-3",Missing:false}&&card.Notice.Contains("Статус: Открыта")&&lostCard.Issue!.Missing&&
            (await Link("link-jira-issue",new(Key:"not a key"))).Error!="","the card of any bound issue comes from the computer, not only from the saved filter");

        // ---- Status changes ----
        var moves=(await Ok(Link("link-jira-moves",new(Key:"OKP-1")))).Link!;
        check(moves.Issue!.Status=="Открыта"&&moves.Moves is [{Id:"11",Status:"В работе",Fields.Length:0},{Id:"21",Status:"Закрыта",Category:"done",
            Fields:[{Id:"resolution",Required:true,Kind:"option",Options:[{Id:"1"}]}]}],"available transitions and their required fields come from Jira");
        quiet=fake.Log.Count;
        check((await Link("link-jira-move",new(Key:"OKP-1",Move:"11",Expected:"Открыта"))).Error!=""&&
            (await Link("link-jira-move",new(Key:"OKP-1",Move:"11",Expected:"Открыта"),true,true)).Error!=""&&fake.Log.Count==quiet&&fake.Moved==0,
            "changing a status needs edit rights and an explicit confirmation");
        fake.Issues["OKP-1"].Status="В работе";fake.Issues["OKP-1"].Category="indeterminate";fake.Issues["OKP-1"].Title="Расчёт остатков по складам";
        var conflict=await Ok(Link("link-jira-move",new(Key:"OKP-1",Move:"21",Expected:"Открыта",Fields:[new("resolution","option","1")]),true));
        check(conflict.Link is {Conflict:true,Issue.Status:"В работе"}&&conflict.Link.Notice.Contains("уже изменён")&&fake.Moved==0,
            "a status changed by someone else stops the transition and refreshes the details");
        var gone=await Ok(Link("link-jira-move",new(Key:"OKP-1",Move:"11",Expected:"В работе"),true));
        check(gone.Link is {Conflict:true,Moves:[{Id:"21"}]}&&fake.Moved==0,"a transition that is no longer available is not sent");
        var incomplete=await Link("link-jira-move",new(Key:"OKP-1",Move:"21",Expected:"В работе"),true);
        check(incomplete.Error.Contains("Укажите решение")&&fake.Issues["OKP-1"].Status=="В работе","a transition refused by Jira reports the reason");
        var closed=await Ok(Link("link-jira-move",new(Key:"OKP-1",Move:"21",Expected:"В работе",Fields:[new("resolution","option","1")]),true));
        check(closed.Link is {Conflict:false,Issue:{Status:"Закрыта",Category:"done"}}&&fake.Moved==1&&
            fake.Body!["fields"]!["resolution"]!["id"]!.GetValue<string>()=="1","a transition with a required field changes the status in Jira");
        fake.LoseMove=true;
        var unsure=await Ok(Link("link-jira-move",new(Key:"OKP-2",Move:"21",Expected:"В работе",Fields:[new("resolution","option","1")]),true));
        check(unsure.Link!.Issue!.Status=="Закрыта"&&fake.Moved==2,"a transition whose reply was lost is verified instead of repeated");
        fake.Offline=true;
        var down=await Link("link-jira-move",new(Key:"OKP-3",Move:"11",Expected:"Открыта"),true);
        fake.Offline=false;
        check(down.Error.Contains("Jira недоступна")&&fake.Issues["OKP-3"].Status=="Открыта","a status change without a connection fails with a clear message");
        var view=await Open(tasks);
        state=await States(tasks);
        check(state[jira[0].Id] is {Status:"Закрыта",Tone:"done"}&&state[jira[0].Id].Tip.Contains("Расчёт остатков по складам")&&
            view.Map!.Styles[1].Title=="Первая"&&Of(view.Map,1).Single().Label=="Название из карты",
            "details from Jira update the binding and never overwrite the node title");
        quiet=fake.Log.Count;
        await Edit(tasks,new("unbind",1,Label:jira[0].Id));
        await Edit(tasks,new("delete",2));
        check(fake.Log.Count==quiet&&fake.Deleted==0&&fake.Issues.ContainsKey("OKP-1")&&fake.Issues.ContainsKey("OKP-2")&&
            (await Open(tasks)).Map!.Bindings().All(x=>x.Binding.Id!=jira[0].Id&&x.Binding.Id!=jira[1].Id),
            "unbinding and deleting a node leave the Jira issues untouched");
        check(late.Target=="OKP-3"&&fake.Log.All(l=>!l.StartsWith("DELETE")&&!l.StartsWith("PUT")),"no request ever deletes or rewrites an issue");
    }
}
