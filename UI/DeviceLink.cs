using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using VibeCoder.Runtime;

namespace VibeCoder;

public partial class MainWindow
{
    internal sealed class DeviceLink : IDisposable
    {
        readonly MainWindow window;
        readonly string folder;
        readonly bool control,edit;
        readonly Process server;
        readonly CancellationTokenSource stop=new();
        readonly string epoch=Guid.NewGuid().ToString("N");
        internal string Address {get;}
        internal int Mode=>edit?2:control?1:0;
        internal ConnectionInfo? Access {get;private set;}
        internal readonly Dictionary<string,(Prompt Request,Action<Request> Complete)> Prompts=[];
        internal string Code=>control?Access?.Control??"":Access?.View??"";
        internal bool CanAnswer(PageState page)=>control&&SameFolder(folder,page.Folder)&&
            (page.Access==AgentAccess.ReadOnly||edit&&page.Access==AgentAccess.Ask);
        internal bool Running=>!stop.IsCancellationRequested&&!server.HasExited;
        internal DeviceLink(MainWindow owner,string address,bool control,bool edit,int port=58439)
        {
            window=owner;folder=owner.Pref.Folder;Address=address;this.control=control;this.edit=edit&&control;
            var executable=Path.Combine(AppContext.BaseDirectory,"Server","VibeCoder.Server.exe");
            if(!File.Exists(executable))throw new IOException("Служба не установлена. Нужна папка Server рядом с VibeCoder.exe.");
            var info=new ProcessStartInfo(executable){UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=Path.GetDirectoryName(executable)!,
                RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardInputEncoding=new UTF8Encoding(false),
                StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8};
            info.ArgumentList.Add("--desktop");info.ArgumentList.Add(IPAddress.Parse(address).ToString());info.ArgumentList.Add(port.ToString());
            server=Process.Start(info)??throw new IOException("Не удалось запустить службу.");
            server.ErrorDataReceived+=(_,_)=>{};server.BeginErrorReadLine();
        }

        internal async Task Start()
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
                    if(stop.IsCancellationRequested||!SameFolder(folder,window.Pref.Folder))break;
                    Reply reply;
                    try
                    {
                        var command=JsonSerializer.Deserialize<LocalCommand>(line)!;
                        reply=await Execute(command.Command,command.Observer||!control);
                    }
                    catch(Exception){reply=new(Error:"Действие недоступно. Проверьте состояние проекта на компьютере.");}
                    if(!stop.IsCancellationRequested)await server.StandardInput.WriteLineAsync(JsonSerializer.Serialize(reply));
                }
            }
            catch(Exception) when(stop.IsCancellationRequested||server.HasExited){}
            catch(Exception ex){if(!window.stopping)window.Info("Подключение закрыто · "+ex.Message.Short());}
            finally{Dispose();}
        }

        async Task<Reply> Execute(Request request,bool observer)
        {
            if(observer&&!Protocol.ReadAction(request.Action))return new(Error:"Доступно только чтение.");
            var chats=window.Conversations.Where(p=>SameFolder(p.Folder,folder)).ToArray();
            var doc=chats.FirstOrDefault(c=>c.Id==request.Id);
            switch(request.Action)
            {
                case "list":
                    string version=epoch+"-"+window.session.DeviceRevision;
                    if(request.Version==version)return new();
                    var tools=Agents.Select(name=>new Tool(name,AgentProcess.Resolve(name,window.Pref)!="",
                        Credentials.Read(Api.Key(name))!="")).ToArray();
                    var conversations=chats.OrderByDescending(c=>c.Updated).Select(c=>new Conversation(c.Id,c.Agent,c.Model,c.Title,
                        c.Status,c.Activity,c.Busy,c.Direct,c.Access==AgentAccess.Ask,c.Updated,
                        observer?null:Prompts.GetValueOrDefault(c.Id).Request)).ToArray();
                    var notes=window.ProjectPages.Where(p=>p.Kind==Kind.Note).OrderByDescending(p=>p.Updated)
                        .Select(p=>new Runtime.Note(p.Id,p.Title,p.Body,p.Updated.Ticks.ToString())).ToArray();
                    return new(State:new Snapshot(Path.GetFileName(folder),version,tools,conversations,notes,
                        edit,window.Pref.Jira!="",false,observer));
                case "chat" when doc!=null:
                    return new(doc.Id,Messages:doc.History.TakeLast(200).Select(e=>new Message(e.Role,e.Text,e.At)).ToArray(),Live:doc.Live);
                case "git":
                case "diff":
                    var root=window.CurrentRepository?.Root??folder;
                    if(!SameFolder(root,folder)&&!Results.InDirectory(root,folder))return new(Error:"Корень Git вне выбранного проекта.");
                    return await WorkspaceService.Git(root,request,stop.Token);
                case "jira":
                    // Share only the Jira cache for this project. Network sync remains a local user action.
                    return new(Issues:window.ProjectPages.Where(p=>p.Kind==Kind.Issue&&p.Site==window.Pref.Jira)
                        .Select(p=>new Runtime.Issue(p.Ticket,p.Title,p.Status,p.Body)).ToArray());
                case "note":
                    if(string.IsNullOrWhiteSpace(request.Title)||request.Title.Length>256||request.Text.Length>500_000)
                        return new(Error:"Проверьте название и размер заметки.");
                    var note=window.ProjectPages.FirstOrDefault(x=>x.Kind==Kind.Note&&x.Id==request.Id);
                    if(request.Id!=""&&(note==null||request.Version!=note.Updated.Ticks.ToString()))
                        return new(Error:"Заметка уже изменилась. Откройте свежую версию.");
                    note??=window.Add(new PageState{Kind=Kind.Note});
                    note.Title=request.Title;note.Body=request.Text;window.Flush();
                    return new(note.Id);
                case "stop" when doc!=null&&doc.Busy:
                    doc.Stop?.Cancel();return new(doc.Id);
                case "answer" when doc!=null&&CanAnswer(doc):
                    if(!Prompts.TryGetValue(doc.Id,out var decision)||decision.Request.Id!=request.QuestionId)
                        return new(Error:"Запрос уже закрыт или заменён.");
                    if(request.Accept&&decision.Request.Questions.Any(q=>request.Answers==null||
                        !request.Answers.TryGetValue(q.Key,out var values)||!values.Any(v=>!string.IsNullOrWhiteSpace(v))))
                        return new(Error:"Заполните все ответы.");
                    Prompts.Remove(doc.Id);decision.Complete(request);return new(doc.Id);
                case "send":
                    if(string.IsNullOrWhiteSpace(request.Text)||request.Text.Length>100_000)return new(Error:"Проверьте длину сообщения.");
                    if(doc==null)
                    {
                        if(request.Id!=""||!Agents.Contains(request.Agent)||request.Model==null||request.Effort==null||
                           request.Model.Length>160||request.Effort.Length>36||request.Model.StartsWith('-')||request.Effort.StartsWith('-')||
                           request.Model.Any(char.IsControl)||request.Effort.Any(char.IsControl))return new(Error:"Проверьте параметры агента.");
                        if(request.Edit&&(!edit||request.Direct))return new(Error:"Правки отключены.");
                        if(request.Direct&&Credentials.Read(Api.Key(request.Agent))=="")return new(Error:"На компьютере нет ключа API.");
                        doc=window.Add(new PageState{Kind=Kind.Chat,Title="Новый диалог",Agent=request.Agent,Direct=request.Direct,
                            Model=request.Direct&&request.Model==""?Api.Suggestions(request.Agent)[0]:request.Model,Effort=request.Effort,
                            Access=request.Edit?AgentAccess.Ask:AgentAccess.ReadOnly});
                    }
                    if(doc.ReadOnlyHistory||doc.Busy||!CanAnswer(doc)||doc.Draft!=""||doc.Attachment!=null)
                        return new(Error:"Диалог занят, имеет черновик или требует другого уровня доступа. Проверьте его на компьютере.");
                    if(doc.Direct&&Credentials.Read(Api.Key(doc.Agent))=="")return new(Error:"На компьютере нет ключа API.");
                    if(doc.Access!=AgentAccess.ReadOnly&&chats.Any(c=>c.Busy&&c.Access!=AgentAccess.ReadOnly))
                        return new(Error:"С проектом уже работает агент с правом изменений.");
                    doc.Draft=request.Text;
                    _=window.Send(doc);
                    return new(doc.Id);
                default:return new(Error:"Действие недоступно.");
            }
        }

        public void Dispose()
        {
            if(stop.IsCancellationRequested)return;
            stop.Cancel();Access=null;Prompts.Clear();
            if(window.link==this)window.link=null;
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
            if(!window.stopping)window.QueueNav();
        }
    }

    internal DeviceLink? link;

    internal void DeviceDialog()
    {
        var dialog=Dialog(this,"Подключение устройства",565,515);
        var body=new StackPanel{Margin=new Thickness(22,16,22,18)};
        dialog.Content=new ScrollViewer{Content=body,Background=Paint("Paper"),VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        body.Children.Add(Text("Доступ к текущему проекту",19,"Ink",true));
        body.Children.Add(Text(Pref.Folder,13,"Muted"));
        var addresses=NetworkInterface.GetAllNetworkInterfaces().Where(n=>n.OperationalStatus==OperationalStatus.Up)
            .SelectMany(n=>n.GetIPProperties().UnicastAddresses).Select(a=>a.Address)
            .Where(a=>a.AddressFamily==AddressFamily.InterNetwork&&!IPAddress.IsLoopback(a))
            .Select(a=>a.ToString()).Distinct().Prepend("127.0.0.1").ToArray();
        var address=new ComboBox{ItemsSource=addresses,SelectedIndex=0};
        Field(body,"IP-адрес этого компьютера  ·  127.0.0.1 доступен только локально",address);
        var mode=new ComboBox{ItemsSource=new[]{"Только просмотр","Управление и ответы","Управление с правками по подтверждению"},SelectedIndex=0};
        Field(body,"Права устройства",mode);
        var hint=Text("Выберите адрес доверенной сети или VPN. Владелец строки увидит диалоги, заметки, Git и задачи Jira проекта. Управление также позволяет запускать агентов от вашего имени. Доступ отключится при смене проекта.",13,"Muted");
        hint.Margin=new Thickness(0,14,0,8);body.Children.Add(hint);
        var code=Box();code.IsReadOnly=true;
        var copy=Btn("Копировать",()=>{
            if(link?.Code is not {Length:>0} key)return;
            try{Clipboard.SetText(key);}
            catch(System.Runtime.InteropServices.COMException){Info("Буфер обмена занят. Повторите копирование.");}
        },"Tile");
        var line=new DockPanel();line.Place(copy,System.Windows.Controls.Dock.Right);line.Children.Add(code);
        body.Children.Add(line);
        var error=Text("",12,"Error");body.Children.Add(error);
        var action=new Button{Style=(Style)FindResource("Solid"),HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,14,0,0)};
        body.Children.Add(action);
        void Refresh()
        {
            var active=link?.Running==true;
            code.Text=link?.Code??"";
            code.IsEnabled=copy.IsEnabled=active;
            if(active)
            {
                address.SelectedItem=link!.Address;
                mode.SelectedIndex=link.Mode;
            }
            address.IsEnabled=mode.IsEnabled=!active;
            action.Content=active?"Отключить устройства":"Включить доступ";
        }
        action.Click+=async (_,_)=>{
            if(link!=null){link.Dispose();Refresh();return;}
            action.IsEnabled=address.IsEnabled=mode.IsEnabled=false;
            try
            {
                var item=new DeviceLink(this,(string)address.SelectedItem,mode.SelectedIndex>0,mode.SelectedIndex==2);
                link=item;
                await item.Start();
                if(link==item){QueueNav();error.Text="";}
            }
            catch(Exception ex){error.Text=ex.Message.Short(150);}
            finally{action.IsEnabled=true;Refresh();}
        };
        Refresh();dialog.ShowDialog();
    }
}
