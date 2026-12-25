using VibeCoder.Runtime;
using AvalonDock.Layout;
using System.Windows.Threading;

namespace VibeCoder;

internal static partial class SelfTest
{
    static async Task CheckRemotePresentation(MainWindow w,string folder,RemoteWorkspace phone,
        RemoteWorkspace different,RemoteWorkspace viewer,DeviceAccess devices,CancellationToken cancel)
    {
        var scene=new AnswerMapScene(new AnswerMap("# Доклад\n## Клиент\n## Сервер",DateTime.UnixEpoch,"Codex"),
            new(),false,_=>throw new NotSupportedException());
        var pane=new AnswerMapPane(scene,()=>false,key=>(Brush)w.FindResource(key),_=>new TextBlock(),_=>{},null)
            {PresentationFolder=folder};
        var host=new Window{Owner=w,Width=850,Height=550,Content=new Border{Child=pane},ShowInTaskbar=false};
        host.Show();host.UpdateLayout();
        var grant=devices.Devices.First();
        var original=grant.Rights;
        try
        {
            Request Command(string action,Guid session=default,int step=0)=>new("presentation",Pitch:new(action,session,step));
            pane.Present();var live=pane.Pitch!;
            var first=await phone.Call(Command("status"),cancel);
            Check(first.Pitch is {Step:0,Titles.Length:5,Count:5},"desktop relay publishes the active presentation");
            var id=first.Pitch!.Session;
            Check((await different.Call(Command("status",id),cancel)).Error!="","another project cannot see the presentation");
            Check((await viewer.Call(Command("next",id),cancel)).Error!=""&&live.Index==0,"read-only device cannot control a presentation");
            Check((await phone.Call(Command("next"),cancel)).Error!=""&&live.Index==0,"control requires the active session id");
            Check((await phone.Call(Command("next",id),cancel)).Pitch?.Step==1&&live.Index==1,"phone advances a slide");
            Check((await phone.Call(Command("previous",id),cancel)).Pitch?.Step==0,"phone goes back");
            Check((await phone.Call(Command("go",id,3),cancel)).Pitch?.Step==3,"phone jumps to a specified step");
            Check((await phone.Call(Command("go",id,50),cancel)).Error!=""&&live.Index==3,"invalid step rejected");
            Check((await phone.Call(Command("pause",id),cancel)).Pitch?.Paused==true&&live.Paused,"phone pauses the running timer");
            devices.Change(grant.Id,0,false);
            Check((await phone.Call(Command("finish",id),cancel)).Error!=""&&live.Running,"downgrade blocks further control immediately");
            devices.Change(grant.Id,1,false);
            Check((await phone.Call(Command("resume",id),cancel)).Pitch?.Paused==false,"management right is sufficient for resume");
            Check((await phone.Call(Command("finish",id),cancel)).Error==""&&!live.Running&&pane.Pitch==null,"phone terminates presentation");
            pane.PresentationFiles=true;pane.Present();
            Check((await phone.Call(Command("status"),cancel)).Error!="","file maps require the file grant");
            devices.Change(grant.Id,1,false,true);
            Check((await phone.Call(Command("finish",id),cancel)).Error!=""&&pane.Pitch!.Running,"stale session cannot stop another presentation");
            Check((await phone.Call(Command("status"),cancel)).Pitch is {} fresh&&fresh.Session!=id,"a new presentation has a fresh id");
            await using var revoked=new RemoteWorkspace(devices.Invite(1,false,true));
            await revoked.Call(new("list"),cancel);
            var controller=revoked.Select(phone.ProjectId);
            var active=(await controller.Call(Command("status"),cancel)).Pitch;
            Check(active!=null,"new controller selects the project where the show is running");
            devices.Revoke(devices.Devices.Last().Id);
            Check((await controller.Call(Command("finish",active!.Session),cancel)).Revoked&&pane.Pitch!.Running,"revoked remote cannot end the active show");
        }
        finally
        {
            devices.Change(grant.Id,original.Mode,original.Git,original.Files);pane.Pitch?.Exit();host.Close();
        }
    }

    static async Task CheckWorkRemote(MainWindow w,string folder,RemoteWorkspace phone,RemoteWorkspace viewer,CancellationToken cancel)
    {
        var service=w.BoardService(folder);
        var board=await MapAttachment.Create(service,"Наблюдение с телефона");
        var editor=await new MapAttachment(board).Open(w.MapLinks.OpenBoard!);
        await using var producer=new GateAgent{Ask=true};editor.BuildService=producer;
        var task=editor.RunBuild(new(new("Codex","",false),"Проверка синхронизации"));
        await producer.Paused.Task.WaitAsync(TimeSpan.FromSeconds(10),cancel);
        Request Query(MapWatch q,bool control=false)=>new(control?"work-control":"work-watch",BoardId:board.Id,Work:q);
        var initial=(await viewer.Call(Query(new()),cancel)).Feed!;
        var remote=initial.Agents.Single();
        Check(remote.Node==1&&initial.Full?.Parents.Count==1,"view-only device receives task, pointer and snapshot");
        var cursor=new MapWatch(initial.Stream,initial.Sequence,initial.Revision,remote.Id);
        Check((await viewer.Call(Query(cursor with{Action="stop"},true),cancel)).Error!=""&&!task.IsCompleted,"view-only control rejected");
        var pause=await phone.Call(Query(cursor with{Action="pause"},true),cancel);
        Check(pause.Feed?.Agents.Single().Paused==true,"remote pause");
        var wrong=await phone.Call(Query(cursor with{Action="resume",Stream=Guid.NewGuid()},true),cancel);
        Check(wrong.Error!="","stale stream rejected");
        await phone.Call(Query(cursor with{Action="resume"},true),cancel);
        producer.Continue.TrySetResult();
        await WaitForRepo(()=>editor.ActiveRun?.Waiting!=null,"agent requests clarification",cancel);
        var waiting=(await phone.Call(Query(cursor),cancel)).Feed!.Agents.Single();
        Check(waiting.Question=="Добавить сервер?"&&waiting.QuestionId!=default,"remote clarification visible");
        w.Dock.Layout.Descendents().OfType<AvalonDock.Layout.LayoutDocument>().Single(t=>t.ContentId==board.Id).Close();
        var answer=await phone.Call(Query(cursor with{Action="clarify",Text="Да",Question=waiting.QuestionId},true),cancel);
        Check(answer.Error=="","phone replies after editor tab closes");
        await task.WaitAsync(TimeSpan.FromSeconds(10),cancel);
        var missed=(await viewer.Call(Query(cursor),cancel)).Feed!;
        var restored=missed.Apply(editor.Scene.Map,initial.Full!);
        Check(missed.Full==null&&missed.Changes.Length==2&&restored.Parents.Count==4&&restored.Links.Count==1&&missed.Agents.Length==0,
            "replay missed increments after disconnect, independent of map tab lifetime");
        var reload=(await viewer.Call(Query(cursor with{Since=long.MaxValue}),cancel)).Feed!;
        Check(reload.Full?.Revision==restored.Revision,"full reload after feed mismatch");
        Check((await service.Call(new("board-open",BoardId:board.Id),cancel)).Map?.Parents.Count==4,"background edits persisted after tab close");
    }
    static async Task DeviceChecks(MainWindow w,CancellationToken cancel)
    {
        var folder=Directory.CreateDirectory(Path.Combine(App.DataDir,"Подключение")).FullName;
        var other=Directory.CreateDirectory(Path.Combine(App.DataDir,"Другой")).FullName;
        w.Switch(folder);
        var page=w.Add(new PageState{Agent="Codex",Kind=Kind.Chat,Title="Проверка с телефона",Access=AgentAccess.Ask});
        page.Add("Вы","Посмотри изменения");
        var image=Path.Combine(folder,"Пример.png");
        using(var stream=System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/Assets/vibe.png"))!.Stream)
        using(var target=File.Create(image))stream.CopyTo(target);
        page.Add("Codex","**Результаты**\n\n![Пример](Пример.png)\n\n~~~html\n<button style='font-size:30px' onclick=\"this.innerText=42\">6 × 7</button>\n~~~");
        var hidden=w.Add(new PageState{Kind=Kind.Note,Folder=other,Title="Другой проект",Body="Private"});
        w.Note("Проверить клиент","","План тестирования");
        async Task Manager(string name)=>await w.Dispatcher.InvokeAsync(()=>{
            var close=w.Dispatcher.InvokeAsync(async ()=>{
                var dialog=w.OwnedWindows.Cast<Window>().First(x=>x.Title=="Диспетчер устройств");
                try{await Capture(dialog,name);}finally{dialog.Close();}
            },DispatcherPriority.ApplicationIdle);
            w.DeviceDialog();
        });
        await CheckSavedDevices(w,cancel);
        await Manager("devices");
        Check(w.link==null,"dialog stays offline until explicitly enabled");
        using var link=w.link=new MainWindow.DeviceLink(w,"127.0.0.1",true,true,0);
        await link.Start();
        if(Environment.GetCommandLineArgs().Contains("--device-preview"))
        {
            if(!Console.IsOutputRedirected)throw new IOException("Для проверки устройства нужен перенаправленный вывод.");
            w.Switch(other);w.Switch(folder);
            // The test runner holds one ephemeral capability on loopback, never written to test reports.
            Console.WriteLine(link.Code);
            Console.Out.Flush();
            if(Environment.GetCommandLineArgs().Contains("--wait-for-phone"))
                await Task.Delay(TimeSpan.FromSeconds(25),cancel);
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(110));
            using var abort=timeout.Token.Register(()=>w.Dispatcher.InvokeAsync(()=>{
                foreach(Window dialog in w.OwnedWindows.Cast<Window>().ToArray())dialog.Close();
            }));
            page.Draft="Проверь, как работает мобильный клиент.";
            bool approved=false;
            await w.Send(page,new SignallingAgent(turn=>{
                turn.Append("Мобильный клиент подключён. Жду подтверждения на телефоне.");
                approved=turn.Approve("Завершить проверку подключения? Файлы проекта останутся без изменений.");
                if(approved)turn.Append("\n\nПодтверждение получено. Проверка завершена.");
            }));
            await Task.Delay(4000,cancel);
            Check(approved,"Android device completed a Windows approval");
            return;
        }
        var code=link.Code;
        await using var remote=new RemoteWorkspace(code);
        var first=await remote.Call(new("list"),cancel);
        var devices=link.Devices!;
        await using var replay=new RemoteWorkspace(code);
        Check((await replay.Call(new("list"),cancel)).Revoked,"invitation cannot be reused by another client");
        await using var watch=new RemoteWorkspace(devices.Invite(0));
        var list=first.State!;
        await watch.Call(new("list"),cancel);
        await Manager("devices-online");
        Check(link.Running&&(await remote.Call(new("list"),cancel)).State!=null,"closing device manager preserves the connection");
        Check(list.Project=="Подключение"&&list.Chats.Single().Id==page.Id&&list.Notes.Single().Title=="План тестирования",
            "desktop bridge scoped to the current folder");
        Check((await remote.Call(new("note",Id:hidden.Id,Text:"bad",Title:"x",Version:hidden.Updated.Ticks.ToString()),cancel)).Error!=""&&
            hidden.Body=="Private","cross-project note update refused");
        var files=(await watch.Call(new("chat",Id:page.Id),cancel)).Messages!.Last().Files!;
        Check(files.Length==2&&files.Any(x=>x.Format=="html"),"desktop publishes chat mockups and images");
        var preview=await watch.Call(new("material",Id:page.Id,Text:files.Single(x=>x.Format=="png").Key),cancel);
        Check(preview.Data!.SequenceEqual(File.ReadAllBytes(image)),"device can read the referenced image");
        var note=await remote.Call(new("note",Text:"С телефона",Title:"Список"),cancel);
        Check(w.Lookup(note.Id)?.Body=="С телефона","remote note available on Windows");
        page.Draft="Черновик";
        Check((await remote.Call(new("send",Id:page.Id,Text:"test"),cancel)).Error!=""&&page.Draft=="Черновик","do not overwrite local drafts");
        async Task Decide(bool question)
        {
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancel);
            timeout.CancelAfter(TimeSpan.FromSeconds(7));
            try
            {
                var snapshot=(await remote.Call(new("list"),timeout.Token)).State!;
                var pending=snapshot.Chats.Single().Prompt!;
                var answer=new Request("answer",Id:page.Id,QuestionId:pending.Id,Accept:true,
                    Answers:question?new(){["key"]=["Вариант"]}:null);
                Check((await watch.Call(answer,timeout.Token)).Error!="","view key cannot grant permission");
                Check((await remote.Call(answer,timeout.Token)).Error=="","linked device can answer active request");
                Check((await remote.Call(answer,timeout.Token)).Error!="","a used prompt cannot be answered twice");
            }
            finally
            {
                if(link.Prompts.Count!=0)
                    foreach(var dialog in w.OwnedWindows.OfType<Window>().ToArray())dialog.Close();
            }
        }
        var cursor=(await watch.Call(new("watch"),cancel)).Id;
        foreach(bool question in new[]{false,true})
        {
            page.Draft="Запрос";bool accepted=false;
            var decision=w.Dispatcher.InvokeAsync(()=>Decide(question),DispatcherPriority.ApplicationIdle).Task.Unwrap();
            await w.Send(page,new QuestionAgent(async turn=>{
                turn.Append("Ответ");
                accepted=question?(await turn.Ask!([new AgentQuestion("key","","Выбор",[],false,false)]))?["key"][0]=="Вариант":
                    turn.Approve("Проверить доступ");
            }));
            await decision;
            Check(accepted&&!page.Busy&&!page.Waiting,"desktop receives device answer");
            var notifications=await watch.Call(new("watch",Version:cursor),cancel);
            Check(notifications.Events is [{Question:true},{Question:false}]&&notifications.Events.All(e=>e.Chat==page.Id),
                "phone receives desktop signals even when the Windows sound is off");
            cursor=notifications.Id;
        }
        var messages=(await remote.Call(new("chat",Id:page.Id),cancel)).Messages!;
        Check(messages.Last().Text=="Ответ","remote history refreshed after the turn");
        await CheckWorkRemote(w,folder,remote,watch,cancel);
        w.Switch(other);
        var updated=await remote.Call(new("list",Version:list.Version),cancel);
        Check(w.link==link&&link.Running&&updated.Projects!.Any(p=>p.Id==first.ProjectId),"switching project keeps access");
        var second=remote.Select(updated.Projects!.Single(p=>p.Name=="Другой").Id);
        var data=(await second.Call(new("list"),cancel)).State!;
        await CheckRemotePresentation(w,folder,remote,second,watch,devices,cancel);
        Check(data.Notes.Single().Title=="Другой проект"&&data.Chats.Length==0,"select a separate project on the phone");
        Check((await second.Call(new("chat",Id:page.Id),cancel)).Error!="","cross-project chat read refused");
        Check((await remote.Call(new("find-messages",Text:"Посмотри изменения"),cancel)).Hits!.Single().Chat==page.Id&&
            (await second.Call(new("find-messages",Text:"Посмотри изменения"),cancel)).Hits!.Length==0,
            "message search stays inside the selected project");
        var background=await remote.Call(new("note",Title:"Фон",Text:"Запись в фоне"),cancel);
        Check(w.Pages.Single(p=>p.Id==background.Id).Folder==folder&&w.Pref.Folder==other,"background write does not switch desktop");
        var createGroup=new Request("catalog",Catalog:new("create",Name:"Проверка каталога",Ticket:"DEMO-99"));
        Check((await watch.Call(createGroup,cancel)).Error!="","viewer cannot change WPF chat groups");
        var group=(await remote.Call(createGroup,cancel)).Id;
        Check(group!=""&&w.Catalog.Find(folder,group)?.Ticket=="DEMO-99"&&
            (await second.Call(new("list"),cancel)).State!.Library!.Groups.Length==0,"phone folder only in the selected WPF project");
        var move=new Request("catalog",Id:page.Id,Catalog:new("move",Group:group));
        Check((await second.Call(move,cancel)).Error!=""&&(await remote.Call(move,cancel)).Error==""&&
            w.Catalog.GroupOf(page)==group,"move chat through desktop bridge with project isolation");
        Check((await remote.Call(new("catalog",Id:page.Id,Catalog:new("trash")),cancel)).Error==""&&
            (await remote.Call(new("chat",Id:page.Id),cancel)).Error!=""&&
            (await remote.Call(new("list"),cancel)).State!.Library!.Trash.Single().Id==page.Id,
            "WPF trash blocks history access from the device");
        Check((await remote.Call(new("catalog",Id:page.Id,Catalog:new("restore")),cancel)).Error==""&&
            (await remote.Call(new("list"),cancel)).State!.Chats.Single().Info!.Group==group,"restore WPF dialog to same group");
        var detached=w.DetachProject(folder);
        Check(detached.link==link&&(await remote.Call(new("list"),cancel)).State!.Project=="Подключение","detached project remains reachable");
        detached.Close();
        Check(w.link==link&&link.Running,"closing a project window keeps the service alive");
        w.CloseProject(folder);
        Check((await remote.Call(new("note",Title:"Stale"),cancel)).Error!=""&&
            (await second.Call(new("list"),cancel)).Projects!.All(p=>p.Id!=first.ProjectId),"closed project is removed and old requests rejected");
        var phone=devices.Devices.First();
        var viewer=devices.Devices.Last();
        Check((await second.Call(new("folder"),cancel)).Error!="","file access defaults to disabled");
        devices.Change(phone.Id,1,false,true);
        File.WriteAllText(Path.Combine(other,"Sample.cs"),"// test");
        Check((await second.Call(new("list"),cancel)).State!.Browse&&
            (await second.Call(new("folder"),cancel)).Entries!.Any(x=>x.Path=="Sample.cs")&&
            (await second.Call(new("read-file",Text:"Sample.cs"),cancel)).Live=="// test","browse project with separate file grant");
        Check(phone.Online&&viewer.Online&&viewer.Address=="127.0.0.1","individual device status and address");
        devices.Change(phone.Id,0,false);
        Check((await second.Call(new("read-file",Text:"Sample.cs"),cancel)).Error!="","revoke file access without reconnect");
        Check((await second.Call(new("note",Title:"Blocked"),cancel)).Error!=""&&
            (await second.Call(new("list"),cancel)).State!.Observer,"downgrade applies to every project");
        devices.Change(phone.Id,1,true);
        Check((await second.Call(new("note",Title:"Granted"),cancel)).Id!="","restore control without reconnect");
        var mode=(await second.Call(new("list"),cancel)).State!;
        Check(mode.GitWrite&&!mode.AllowChanges,"Git permission is independent of agent edits");
        devices.Change(phone.Id,1,false);
        Check((await second.Call(new("list",Version:mode.Version),cancel)).State!.GitWrite==false,
            "revoked Git permission refreshes the client");
        devices.Revoke(viewer.Id);
        Check((await watch.Call(new("list"),cancel)).Revoked&&(await second.Call(new("list"),cancel)).State!=null,
            "revoking one device leaves the other connected");
        w.Switch(folder);
        Check((await remote.Call(new("chat",Id:page.Id),cancel)).Error!="","reopening a project does not replay old commands");
    }
}
