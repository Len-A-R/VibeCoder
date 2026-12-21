using AvalonDock.Layout;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using System.Windows.Automation;
using System.Windows.Threading;
using VibeCoder.Runtime;
using static VibeCoder.GitClient;

namespace VibeCoder;

internal static partial class SelfTest
{
    // Jira Server inside the process. The check never reaches a real issue.
    sealed class DemoJira:HttpMessageHandler
    {
        internal readonly Dictionary<string,(string Title,string Status,string Category,string Person)> Issues=new()
        {
            ["OKP-12345"]=("Исправить расчёт остатков","В работе","indeterminate","Иванов И."),
            ["OKP-12346"]=("Резерв под заказ","Открыта","new",""),
            ["OKP-12347"]=("Подготовить выпуск 1.4","Закрыта","done","Петрова А.")
        };
        internal int Created;
        static HttpResponseMessage Json(JsonNode node,HttpStatusCode code=HttpStatusCode.OK)=>
            new(code){Content=new StringContent(node.ToJsonString(),Encoding.UTF8,"application/json")};
        JsonObject Row(string key)=>new()
        {
            ["key"]=key,
            ["fields"]=new JsonObject
            {
                ["summary"]=Issues[key].Title,
                ["status"]=new JsonObject{["name"]=Issues[key].Status,["statusCategory"]=new JsonObject{["key"]=Issues[key].Category}},
                ["assignee"]=Issues[key].Person==""?null:new JsonObject{["displayName"]=Issues[key].Person},
                ["priority"]=new JsonObject{["name"]="Высокий"},["updated"]="2026-12-18T10:00:00.000+0300",
                ["project"]=new JsonObject{["key"]="OKP"},["issuetype"]=new JsonObject{["name"]="Задача"},
                ["fixVersions"]=new JsonArray(new JsonObject{["name"]="1.4.0"})
            }
        };
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancel)
        {
            string path=request.RequestUri!.AbsolutePath.Trim('/');
            string text=request.Content==null?"":await request.Content.ReadAsStringAsync(cancel);
            lock(Issues)
            {
                if(path=="rest/api/2/issue/OKP-12000")
                {
                    var epic=Row("OKP-12345");epic["key"]="OKP-12000";
                    epic["fields"]!["issuetype"]!["name"]="Epic";epic["fields"]!["summary"]="Управление заказами";
                    return Json(epic);
                }
                if(path=="rest/agile/1.0/epic/OKP-12000/issue")
                {
                    var task=Row("OKP-12345");
                    task["fields"]!["issuelinks"]=JsonNode.Parse("""[{"type":{"outward":"blocks"},"outwardIssue":{"key":"OKP-12346"}}]""");
                    return Json(new JsonObject{["startAt"]=0,["total"]=3,["issues"]=new JsonArray(task,Row("OKP-12346"),Row("OKP-12347"))});
                }
                if(path=="rest/api/2/search")
                {
                    string jql=JsonNode.Parse(text)!["jql"]!.GetValue<string>();
                    var keys=Issues.Keys.Where(k=>jql.Contains("\""+k+"\"")||!jql.StartsWith("key")&&!jql.StartsWith("project")).ToArray();
                    return Json(new JsonObject{["total"]=keys.Length,["issues"]=new JsonArray(keys.Select(k=>(JsonNode)Row(k)).ToArray())});
                }
                if(path=="rest/api/2/issue"&&request.Method==HttpMethod.Post)
                {
                    string key="OKP-"+(12400+Created++);
                    Issues[key]=(JsonNode.Parse(text)!["fields"]!["summary"]!.GetValue<string>(),"Открыта","new","");
                    return Json(new JsonObject{["key"]=key},HttpStatusCode.Created);
                }
                if(path=="rest/api/2/project")return Json(new JsonArray(new JsonObject{["key"]="OKP",["name"]="Планирование производства"}));
                if(path=="rest/api/2/issue/createmeta/OKP/issuetypes")
                    return Json(new JsonObject{["values"]=new JsonArray(new JsonObject{["id"]="1",["name"]="Задача"},new JsonObject{["id"]="2",["name"]="Ошибка"})});
                if(path.StartsWith("rest/api/2/issue/createmeta/OKP/issuetypes/"))
                    return Json(new JsonObject{["values"]=new JsonArray(
                        new JsonObject{["fieldId"]="summary",["required"]=true,["schema"]=new JsonObject{["type"]="string"}},
                        new JsonObject{["fieldId"]="description",["schema"]=new JsonObject{["type"]="string"}},
                        new JsonObject{["fieldId"]="assignee",["schema"]=new JsonObject{["type"]="user"}},
                        new JsonObject{["fieldId"]="priority",["schema"]=new JsonObject{["type"]="priority"},
                            ["allowedValues"]=new JsonArray(new JsonObject{["id"]="2",["name"]="Высокий"},new JsonObject{["id"]="3",["name"]="Средний"})},
                        new JsonObject{["fieldId"]="fixVersions",["schema"]=new JsonObject{["type"]="array",["items"]="version"},
                            ["allowedValues"]=new JsonArray(new JsonObject{["id"]="500",["name"]="1.4.0"},new JsonObject{["id"]="501",["name"]="1.5.0"})},
                        new JsonObject{["fieldId"]="customfield_10010",["name"]="Подсистема",["required"]=true,
                            ["schema"]=new JsonObject{["type"]="option",["custom"]="com.atlassian.jira.plugin.system.customfieldtypes:select"},
                            ["allowedValues"]=new JsonArray(new JsonObject{["id"]="7",["value"]="Склад"},new JsonObject{["id"]="8",["value"]="Заказы"})})});
                const string prefix="rest/api/2/issue/";
                if(path.StartsWith(prefix))
                {
                    var parts=path[prefix.Length..].Split('/');
                    if(!Issues.ContainsKey(parts[0]))return new(HttpStatusCode.NotFound);
                    if(parts.Length==1)return Json(Row(parts[0]));
                    JsonObject To(string id,string name,string status,string category,JsonObject fields)=>new()
                    {["id"]=id,["name"]=name,["to"]=new JsonObject{["name"]=status,["statusCategory"]=new JsonObject{["key"]=category}},["fields"]=fields};
                    return Json(new JsonObject{["transitions"]=new JsonArray(
                        To("31","Отправить на проверку","На проверке","indeterminate",new()),
                        To("21","Закрыть","Закрыта","done",new JsonObject{["resolution"]=new JsonObject{["required"]=true,["name"]="Решение",
                            ["schema"]=new JsonObject{["type"]="resolution"},
                            ["allowedValues"]=new JsonArray(new JsonObject{["id"]="1",["name"]="Готово"},new JsonObject{["id"]="2",["name"]="Отклонено"})}}),
                        To("41","Вернуть в очередь","Открыта","new",new()))});
                }
                return new(HttpStatusCode.NotFound);
            }
        }
    }

    static async Task LinkChecks(MainWindow w,CancellationToken cancel)
    {
        async Task Layout(){await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);w.UpdateLayout();}
        var project=Directory.CreateDirectory(Path.Combine(App.DataDir,"Linked")).FullName;
        const string file="src/Orders/OrderService.cs";
        string full=Path.Combine(project,"src","Orders","OrderService.cs");
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        string source="namespace Orders;\n\npublic sealed class OrderService\n{\n"+string.Join("\n",Enumerable.Range(5,200).Select(i=>
            i%12==0?"":"    decimal Step"+i+"(decimal stock)=>stock-Reserved("+i+");"))+"\n}\n";
        File.WriteAllText(full,source);
        File.WriteAllText(Path.Combine(project,"src","Orders","StockCheck.cs"),"namespace Orders;\n\npublic static class StockCheck\n{\n}\n");
        File.WriteAllText(Path.Combine(project,"readme.md"),"# Заказы\n");
        string repo=Directory.CreateDirectory(Path.Combine(project,"services","orders")).FullName;
        Task<string> Git(params string[] command)=>GitRun(repo,cancel,null,false,
            ["-c","user.name=Проверка","-c","user.email=check@example.org","-c","commit.gpgsign=false","-c","tag.gpgsign=false",..command]);
        await Git("init","-q","-b","main");
        File.WriteAllText(Path.Combine(repo,"orders.txt"),"остатки\n");
        await Git("add","-A");await Git("commit","-q","-m","Исправлена проверка остатков");
        await Git("branch","feature/OKP-12345");await Git("tag","v1.4.0");
        string sha=(await GitRead(repo,cancel,"rev-parse","HEAD")).Trim();
        string head=(await GitRead(repo,cancel,"symbolic-ref","HEAD")).Trim();

        var jira=new DemoJira();
        Jira.Connect=_=>new HttpClient(jira,false){BaseAddress=new("https://jira.invalid/")};
        try
        {
            w.Switch(project);w.Pref.Dark=false;w.ApplyTheme();w.Width=1440;w.Height=860;w.Pref.Jira="https://jira.invalid";
            var service=w.BoardService(project);
            async Task<Reply> Ok(Request request)
            {
                var reply=await service.Call(request,cancel);
                return reply.Error==""?reply:throw new IOException(reply.Error);
            }
            string design=(await Ok(new("board-create",Title:"Архитектура",Sources:[]))).Id;
            string plan=(await Ok(new("board-create",Title:"План выпуска 1.4",Sources:[]))).Id;
            w.SelectCategory("maps",false);
            async Task<BoardPanel> Show(string id)
            {
                var panel=await w.MapLinks.OpenBoard!(id)??throw new Exception("The map did not open");
                await WaitForRepo(()=>panel.Pane!=null,"open map "+id[..12],cancel);
                await Layout();
                return panel;
            }
            var target=await Show(design);
            var far=target.Pane!.Scene;
            await far.Edit(new("create",0,Style:new("Сервисы")));
            await far.Edit(new("create",1,Style:new("Сервис остатков")));
            await far.Edit(new("create",0,Style:new("Хранилище")));
            string anchor=MapBinding.NewId();
            await far.Edit(new("anchor",2,Label:anchor));

            var board=await Show(plan);
            var pane=board.Pane!;var scene=pane.Scene;
            var fragment=await MapMaterial.Load(service,new("file",file),20,34,cancel);
            var projectTree=await MapMaterial.Load(service,new("folder","src/Orders"),cancel:cancel);
            var commits=await MapMaterial.Load(service,new("git","services/orders"),cancel:cancel);
            var diagram=await MapMaterial.Load(service,new("board",design),cancel:cancel);
            Check(fragment.First==20&&fragment.Text.Split('\n').Length==15&&projectTree.Text.Contains("StockCheck.cs")&&
                commits.Text.Contains(sha)&&diagram.Text.Contains("Сервис остатков"),"map source picker reads verified code ranges, folder, Git and another map");
            var verified=await pane.VerifyBuildBinding(new(MapBinding.NewId(),"commit",sha,Repo:"services/orders"),cancel);
            Check(verified.Target==sha&&verified.Label.Contains("проверка остатков"),"agent binding checked against actual test commit");
            foreach(string title in new[]{"Проверка остатков","Сервис заказов","Выпуск 1.4","Связанные схемы"})
                await scene.Edit(new("create",0,Style:new(title)));
            await scene.Edit(new("create",1,Style:new("Сверить резерв с адресным хранением")));
            var issue=new MapBinding(MapBinding.NewId(),"jira","OKP-12345","Исправить расчёт остатков");
            var code=CodeAnchor.Capture(file,source,145,182);
            var branch=new MapBinding(MapBinding.NewId(),"branch","refs/heads/feature/OKP-12345",Repo:"services/orders");
            var toNode=new MapBinding(MapBinding.NewId(),"map",design,"Сервис остатков",Node:anchor);
            var many=new[]{
                CodeAnchor.Capture(file,source,20,34),new MapBinding(MapBinding.NewId(),"code","src/Orders/StockCheck.cs"),
                new MapBinding(MapBinding.NewId(),"jira","OKP-12346","Резерв под заказ"),
                new MapBinding(MapBinding.NewId(),"commit",sha,"Исправлена проверка остатков",Repo:"services/orders"),
                new MapBinding(MapBinding.NewId(),"repo","",Repo:"services/orders"),
                new MapBinding(MapBinding.NewId(),"map",design,"Архитектура"),
                new MapBinding(MapBinding.NewId(),"branch","refs/heads/feature/removed",Repo:"services/orders")};
            foreach(var b in new[]{issue,code,branch})await scene.Edit(new("bind",1,Binding:b));
            foreach(var b in many)await scene.Edit(new("bind",2,Binding:b));
            await scene.Edit(new("bind",3,Binding:new(MapBinding.NewId(),"tag","refs/tags/v1.4.0",Repo:"services/orders")));
            await scene.Edit(new("bind",3,Binding:new(MapBinding.NewId(),"jira","OKP-12347","Подготовить выпуск 1.4")));
            await scene.Edit(new("bind",4,Binding:toNode));
            await pane.RefreshLinks(true);
            scene.Frame();await Layout();

            Check(scene.LinkOf(issue.Id) is {Status:"В работе",Tone:"indeterminate",Broken:false}&&scene.LinkOf(many[6].Id)?.Broken==true&&
                scene.LinkOf(toNode.Id)?.Caption=="Архитектура › Сервис остатков","binding states arrive from the project service");
            Check(scene.Card(1).Chips is [{Binding.Kind:"jira"},..]&&scene.Card(1).Chips.Count==3&&scene.Card(2).Chips.Count==MapBinding.Visible&&
                scene.Card(2).Chips[^1].Binding==null,"a node shows its issue first and folds many bindings into «Ещё N»");
            static bool Cross(CardBox a,CardBox b)=>a.X<b.X+b.Width&&b.X<a.X+a.Width&&a.Y<b.Y+b.Height&&b.Y<a.Y+a.Height;
            bool Clear()
            {
                var ids=scene.Map.Nodes.Where(n=>!n.Omitted).Select(n=>n.Id).ToArray();
                var boxes=ids.Select(scene.Box).ToArray();
                for(int i=0;i<boxes.Length;i++)
                {
                    for(int j=i+1;j<boxes.Length;j++)if(boxes[i].IntersectsWith(boxes[j]))return false;
                    var chips=scene.Card(ids[i]).Chips;
                    if(chips.Any(c=>c.Box.X<0||c.Box.Y<0||c.Box.X+c.Box.Width>boxes[i].Width+.5||c.Box.Y+c.Box.Height>boxes[i].Height+.5))return false;
                    for(int a=0;a<chips.Count;a++)
                        for(int b=a+1;b<chips.Count;b++)if(Cross(chips[a].Box,chips[b].Box))return false;
                }
                return true;
            }
            Check(Clear(),"cards grow to hold their bindings and never overlap");
            foreach(string axis in new[]{"mind","vertical","outline","tree"})
            {
                await scene.Edit(new("arrange",Label:axis));await Layout();
                Check(Clear(),"cards with bindings do not overlap · "+axis);
            }
            scene.Frame();scene.Select(1);await Layout();
            var actions=pane.ObjectActions();
            Check(actions.Single(a=>a.Title=="Привязать").Children!.Where(a=>a.Title!="").Select(a=>a.Title).Take(8).SequenceEqual(
                    ["Исходный код…","Задачу Jira…","Ветку Git…","Коммит Git…","Тег Git…","Репозиторий Git…","Лист или задачу…","Другую карту…"])&&
                actions.Single(a=>a.Title=="Jira").Children!.Where(a=>a.Title!="").Select(a=>a.Title).Take(6).SequenceEqual(
                    ["Создать задачу…","Привязать существующую задачу…","Открыть задачу","Изменить статус…","Обновить сведения","Отвязать"])&&
                !actions.Any(a=>a.Title.Contains("Свойства")),"the context menu offers every kind of binding and the Jira actions");
            await Capture(w,"map-links");
            w.Pref.Dark=true;w.ApplyTheme();await Layout();
            Check(Clear(),"bindings keep their layout in the dark theme");
            await Capture(w,"map-links-dark");
            w.Pref.Dark=false;w.ApplyTheme();await Layout();

            async Task Sheet(string name,Action open,Func<bool> ready)
            {
                open();
                await WaitForRepo(ready,"open "+name,cancel);
                await Layout();await Capture(w,name);
            }
            bool Shown(string text)=>Descendants<TextBlock>(board).Any(t=>t.IsVisible&&t.Text.Contains(text))||
                Descendants<TextBox>(board).Any(t=>t.IsVisible&&t.Text.Contains(text))||
                Descendants<Button>(board).Any(b=>b.IsVisible&&(AutomationProperties.GetName(b)+" "+(b.Content as string)).Contains(text));
            Button Named(string label)=>Descendants<Button>(board).Last(b=>b.IsVisible&&(AutomationProperties.GetName(b)==label||b.Content as string==label));
            void Press(string label)=>Named(label).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Sheet("map-link-code",()=>pane.CodePicker(1,code),()=>Descendants<CodeLinesView>(board).Any(v=>v is {First:145,Last:182}));
            Check(Named("Заменить на строки 145–182").IsEnabled,"re-pointing a fragment opens the file with the old range selected");
            pane.CloseOverlay();

            // New code: Quick Open, lines chosen in the gutter, fragments collected and bound in one edit.
            pane.CodePicker(3);
            await WaitForRepo(()=>Shown("НЕДАВНИЕ")&&Shown("Найти файл по имени"),"the code picker offers recent files and a search hint",cancel);
            Descendants<TextBox>(board).First(t=>AutomationProperties.GetName(t)=="Поиск файла по имени").Text="OrderServ";
            await WaitForRepo(()=>Descendants<Button>(board).Any(b=>b.IsVisible&&AutomationProperties.GetName(b)=="OrderService.cs\nsrc/Orders"),
                "files are found by name",cancel);
            Press("OrderService.cs\nsrc/Orders");
            await WaitForRepo(()=>Descendants<CodeLinesView>(board).Any(v=>v.Count>200),"a found file opens with its lines",cancel);
            var lines=Descendants<CodeLinesView>(board).Single();
            await WaitForRepo(()=>lines.Colors.Values.Any(l=>l.Any(t=>t.Style=="SyntaxKeyword")),"the chosen file is highlighted",cancel);
            Check(Named("Привязать весь файл").IsEnabled,"without a selection the whole file is offered");
            lines.Select(20,24);await Layout();
            Check(Named("Привязать строки 20–24").IsEnabled&&Named("Строки 20–24  ·  Добавить").IsVisible,"the selected lines show a hint next to them");
            await Capture(w,"map-link-code-new");
            Press("Строки 20–24  ·  Добавить");await Layout();
            Check(lines.First==0&&Shown("Фрагменты:")&&Named("Показать фрагмент OrderService.cs:20–24")!=null&&lines.Marked.Any(m=>m==(20,24)),
                "an added fragment goes to the list and stays marked in the gutter");
            lines.Select(60,61);await Layout();
            Press("Привязать 2 фрагмента");
            await WaitForRepo(()=>scene.State.Styles[3].Details?.Bindings?.Count(b=>b.Kind=="code")==2,"bind the collected fragments",cancel);
            Check(scene.State.Styles[3].Details!.Bindings!.Where(b=>b.Kind=="code").Select(b=>(b.First,b.Last)).SequenceEqual([(20,24),(60,61)])&&
                !Descendants<CodeLinesView>(board).Any(),"several fragments are bound and the picker closes");
            await scene.Undo();await Layout();
            Check(scene.State.Styles[3].Details?.Bindings?.Any(b=>b.Kind=="code")!=true,"one undo removes all fragments bound together");
            await Sheet("map-link-git",()=>pane.GitPicker(1,"branch"),()=>Shown("feature/OKP-12345"));
            pane.CloseOverlay();
            await Sheet("map-link-commit",()=>pane.GitPicker(1,"commit"),()=>Shown("Исправлена проверка остатков"));
            pane.CloseOverlay();
            await Sheet("map-link-map",()=>pane.MapPicker(1),()=>Shown("Архитектура"));
            pane.CloseOverlay();
            await Sheet("map-link-list",()=>pane.BindingList(2),()=>Shown("StockCheck.cs"));
            pane.CloseOverlay();
            await Sheet("map-link-jira-move",()=>pane.MoveIssue(issue),()=>Shown("Отправить на проверку"));
            pane.CloseOverlay();
            await Sheet("map-link-jira-find",()=>pane.IssuePicker(3),()=>Shown("OKP-12347"));
            Check(Shown("В РАБОТЕ")&&Shown("ЗАКРЫТА")&&Shown("Иванов И.")&&Shown("Недавно обновлённые · 3")&&
                Descendants<Button>(board).Single(b=>AutomationProperties.GetName(b)?.StartsWith("OKP-12347")==true) is {IsEnabled:false}&&Shown("✓ уже привязана"),
                "issue rows show the status, the assignee and which issue the node already has");
            pane.CloseOverlay();
            await Sheet("map-link-jira-create",()=>pane.CreateIssue(5),()=>Shown("Подсистема")&&Named("Создать").IsEnabled);
            Check(Descendants<TextBox>(board).Any(t=>t.Text=="Сверить резерв с адресным хранением"),"the new issue takes its title from the node");
            Named("Создать").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));await Layout();
            Check(jira.Created==0&&Shown("Заполните поле «Подсистема»"),"a required Jira field stops the form before anything is sent");
            var choice=Descendants<ComboBox>(board).Last(c=>c.IsVisible);
            choice.SelectedIndex=choice.Items.Count-1;await Layout();
            var submit=Named("Создать");
            submit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));submit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitForRepo(()=>scene.State.Styles.GetValueOrDefault(5)?.Details?.Bindings?.Length==1,"bind the created issue",cancel);
            await pane.RefreshLinks(false);await Layout();
            var made=scene.State.Styles[5].Details!.Bindings![0];
            Check(jira.Created==1&&made is {Kind:"jira",Target:"OKP-12400"}&&scene.LinkOf(made.Id)?.Status=="Открыта",
                "a double click creates one issue and binds it to the node");
            await scene.Undo();
            Check(scene.State.Styles.GetValueOrDefault(5)?.Details?.Bindings is null or []&&jira.Issues.ContainsKey("OKP-12400"),
                "undo removes the binding and leaves the issue in Jira");
            await scene.Redo();
            Check(scene.State.Styles[5].Details!.Bindings!.Single().Id==made.Id,"redo restores the same binding");

            await pane.Follow(4,toNode);
            await WaitForRepo(()=>ReferenceEquals(w.Dock.ActiveContent,target)&&far.Selected==2,"follow a link to a node of another map",cancel);
            Check(w.MapLinks.Trail.CanBack,"following a link records where to return");
            await Layout();await Capture(w,"map-link-follow");
            var back=w.MapLinks.Trail.Step(-1);
            Check(back?.Board==plan&&w.MapLinks.Trail.CanForward,"Back returns to the map the link was followed from");
            board=await Show(plan);
            scene.Select(3);await Layout();
            Check(board.CodeTarget?.StartsWith("Выпуск 1.4")==true,"the selected node is offered as the target for code from the viewer");
            string attached=await board.AttachCode(file,source,60,64);
            Check(attached==""&&scene.State.Styles[3].Details!.Bindings!.Any(b=>b is {Kind:"code",First:60,Last:64}),
                "lines chosen in the file viewer are bound to the selected node");
            await pane.Follow(1,code);
            await WaitForRepo(()=>w.Dock.ActiveContent is not BoardPanel,"open the bound source lines",cancel);
            await Layout();await Capture(w,"map-link-open-code");
            await pane.Follow(1,branch);
            await Task.Delay(600);await Layout();
            Check((await GitRead(repo,cancel,"symbolic-ref","HEAD")).Trim()==head&&(await GitRead(repo,cancel,"status","--porcelain")).Trim()=="",
                "following a branch binding does not check anything out");
            await Capture(w,"map-link-open-git");

            // The commit picker hands over to the real graph of the Git section and comes back with the chosen commit.
            board=await Show(plan);scene.Select(4);await Layout();
            pane.GitPicker(4,"commit");
            await WaitForRepo(()=>Shown("Выбрать в графе коммитов"),"the commit picker offers the commit graph",cancel);
            Named("Выбрать в графе коммитов…").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitForRepo(()=>w.Dock.ActiveContent is GitGraph {Picking:true} g&&g.Commits.Items.Cast<GitCommit>().Any(c=>c.Hash==sha),
                "the graph opens in picking mode for the repository of the map",cancel);
            var graph=(GitGraph)w.Dock.ActiveContent;
            graph.Commits.SelectedItem=graph.Commits.Items.Cast<GitCommit>().First(c=>c.Hash==sha);
            await Layout();await Capture(w,"map-link-pick-commit");
            await graph.PickSelected();
            Check(!graph.Picking&&scene.State.Styles[4].Details!.Bindings!.Any(b=>b is {Kind:"commit",Repo:"services/orders"}&&b.Target==sha)&&
                (await GitRead(repo,cancel,"symbolic-ref","HEAD")).Trim()==head,"a commit chosen in the graph is bound to the node and nothing is checked out");

            // Without a graph of its own a window opens the commit inside the map: message, files and their changes.
            board=await Show(plan);
            _=pane.GitSheet(many[3]);
            await WaitForRepo(()=>Shown("Изменённые файлы")&&Shown("orders.txt"),"a bound commit opens with its files",cancel);
            await Layout();await Capture(w,"map-link-commit-card");
            Descendants<Button>(board).Last(b=>b.IsVisible&&b.ToolTip is string t&&t.StartsWith("orders.txt")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitForRepo(()=>Shown("+остатки"),"a file of the commit shows its changes",cancel);
            pane.CloseOverlay();

            // The refresh timer lives only while the map is on screen.
            Check(pane.AutoRefreshing,"an open map refreshes its bindings on a timer");
            w.Dock.Layout!.Descendents().OfType<LayoutDocument>().Single(d=>ReferenceEquals(d.Content,board)).Close();
            await Layout();
            Check(!pane.AutoRefreshing,"closing the map tab stops its refresh timer");
            string epicId=(await Ok(new("board-create",Title:"Карта Jira",Sources:[]))).Id;
            var tree=(await Show(epicId)).Pane!;
            var rootBinding=new MapBinding(MapBinding.NewId(),"jira","OKP-12000","План");
            await tree.Scene.Edit(new("bind",0,Binding:rootBinding));
            var request=new MapTask(new("Codex","",false),
                "Изучи вот этот эпик https://jira.invalid/browse/OKP-12000 и построй дерево связей между подчинёнными билетами со статусами и процентами.");
            int rev=tree.Scene.State.Revision;
            await tree.RunBuild(request);
            Check(tree.Scene.State.Revision==rev+1&&tree.Scene.Map.Nodes.Count==4&&tree.Scene.State.Links.Count==1,
                "explicit epic prompt adds the whole tree in one undoable edit without a model");
            Check(tree.Scene.State.Styles[0].Details!.Issue is {Children:3,Percent:50}&&tree.Scene.State.Bindings().Count()==4,
                "Jira status, estimates and bindings on the same board");
            await Layout();await Capture(w,"map-jira-tree");
            await tree.Scene.Undo();
            Check(tree.Scene.Map.Nodes.Count==1&&tree.Scene.State.Bindings().Single().Binding.Id==rootBinding.Id,"undo preserves the original Jira root");
            await tree.Scene.Redo();
            await tree.RunBuild(request);
            Check(tree.Scene.Map.Nodes.Count==4&&tree.Scene.State.Links.Count==1&&tree.Scene.State.Bindings().Count()==4,"Jira refresh without duplicates");
            Check((await Ok(new("board-open",BoardId:epicId))).Map!.Parents.Count==3,"reopen persisted epic tree");
        }
        finally{Jira.Connect=null;}
    }
}
