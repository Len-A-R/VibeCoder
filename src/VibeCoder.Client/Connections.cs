using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using VibeCoder.Runtime;

namespace VibeCoder.Client;

public sealed partial class WorkspaceView
{
    Control? repositoryView;
    string repositoryTitle="";
    int listVersion;
    DesktopRelay? sharing;
    EventSubscription? subscription;
    async Task ToggleAlerts()
    {
        var target=service;
        if(target==null||PortableApp.Notifications==null)return;
        if(subscription!=null)
        {
            StopAlerts();Notice("Уведомления отключены");
        }
        else
        {
            if(!await PortableApp.Notifications(true)){Notice("Нет разрешения на уведомления.",true);return;}
            if(target!=service||disposed){await PortableApp.Notifications(false);return;}
            Subscribe(target);
        }
        if(section==4)DrawList();
    }
    void Subscribe(IWorkspace target)
    {
        PortableApp.OpenAlert=id=>Avalonia.Threading.Dispatcher.UIThread.Post(()=>_ = Run(async ()=>{
            if(target!=service||disposed)return;
            var reply=await Call(new("list"));
            if(reply?.State is not {} snapshot||snapshot.Chats.All(c=>c.Id!=id))return;
            state=snapshot;version=snapshot.Version;
            Activate(this);Navigate(0);Show(id);
        }));
        subscription=new EventSubscription(target,e=>PortableApp.Alert?.Invoke(e),message=>
            Avalonia.Threading.Dispatcher.UIThread.Post(()=>{if(!disposed&&target==service)Notice(message);}));
    }
    void StopAlerts()
    {
        if(subscription==null)return;
        subscription.Dispose();subscription=null;
        PortableApp.OpenAlert=null;
        if(PortableApp.Notifications!=null)_=PortableApp.Notifications(false);
    }
    void Connections()
    {
        var devices=Stack(Text("Подключения",19,Ink,true));
        foreach(var c in connections)
        {
            bool here=c.Service is WorkspaceService;
            bool active=service!=null&&Computer(service)==c.Service;
            string label=active&&state!=null?state.Project:c.Label;
            var item=Item(label,c.Service is RemoteWorkspace computer?(computer.ViaRelay?"Через Relay":"Компьютер · "+computer.Host):"На этом устройстве",()=>{
                reconnect=null;
                if(active&&c.Service is RemoteWorkspace {Projects:not null})ChooseProject();
                else _=Run(()=>Use(c.Service));
            },active);
            if(here&&device){devices.Children.Add(item);continue;}
            var forget=Click(here?"×":"Забыть",()=>_=Run(async ()=>{
                if(here&&(await c.Service.Call(new("list"))).State!.Chats.Any(x=>x.Busy))
                {Notice("Дождитесь завершения активных агентов.",true);return;}
                await RemoveComputer(c.Service,here?"Проект закрыт":"Компьютер отключён");
            }));
            ToolTip.SetTip(forget,here?"Закрыть проект":"Отключить компьютер и удалить сохранённую привязку");
            devices.Children.Add(Columns("*,Auto",item,forget));
        }
        devices.Children.Add(Click("Подключить компьютер",()=>OpenSettings("server"),true));
        if(!device)
        {
            devices.Children.Add(Click("Создать или клонировать Git",()=>OpenSettings("git-setup")));
            devices.Children.Add(Click("Открыть папку",()=>_=Run(async ()=>{
                var top=TopLevel.GetTopLevel(this);
                if(top==null)return;
                var folders=await top.StorageProvider.OpenFolderPickerAsync(new(){Title="Выберите папку проекта"});
                if(folders.FirstOrDefault()?.TryGetLocalPath() is {} dir)await Local(dir);
            })));
        }
        devices.Children.Add(Click("API и Jira",()=>OpenSettings("settings")));
        if(service!=null&&PortableApp.Notifications!=null)
        {
            devices.Children.Add(Click(subscription==null?"Включить уведомления":"Отключить уведомления",()=>_=Run(ToggleAlerts)));
            devices.Children.Add(Text("Вопросы и завершение задач на выбранном устройстве.",12,Muted));
        }
        if(!device&&(local!=null||sharing!=null))devices.Children.Add(Click(sharing==null?"Диспетчер устройств":"Устройства · доступ включён",()=>OpenSettings("share")));
        devices.Children.Add(Text("Привязки к компьютерам сохраняются после обновления. Последнее активное подключение восстанавливается автоматически.",12,Muted));
        list.Child=Scroll(devices);
    }
    void Setup()
    {
        var fields=new StackPanel{Spacing=13,MaxWidth=610,HorizontalAlignment=HorizontalAlignment.Stretch};
        if(selected=="share"&&(local!=null||sharing!=null)&&!device)DeviceManager(fields);
        else if(selected=="git-setup"&&!device)RepositorySetup(fields);
        else if(selected=="settings")
        {
            fields.Children.Add(DetailHeading("Локальные настройки"));
            var keys=new Dictionary<string,TextBox>();
            foreach(string a in Protocol.Agents)
            {
                fields.Children.Add(Text(a+" · API",13,Muted,true));
                var field=Field("Ключ для текущего запуска",secrets.GetValueOrDefault(Api.Key(a),""),true);
                keys[a]=field;fields.Children.Add(field);
            }
            fields.Children.Add(Text("Jira",15,Ink,true));
            var site=Field("https://jira.example.org",settings.Jira);
            var user=Field("Логин для Basic, пусто для Bearer",settings.User);
            var password=Field("Ключ или пароль",secret:true);
            fields.Children.Add(site);fields.Children.Add(user);fields.Children.Add(password);
            fields.Children.Add(Click("Применить",()=>_=Run(async ()=>{
                var url=site.Text?.Trim()??"";
                if(url!="")url=Jira.Site(url).AbsoluteUri.TrimEnd('/');
                settings.Jira=url;settings.User=user.Text?.Trim()??"";
                settings.JiraAuth=settings.User==""?"Bearer":"Basic";
                if(url!="")secrets[Platform.JiraKey(settings)]=password.Text??"";
                foreach(var (name,box) in keys)secrets[Api.Key(name)]=box.Text?.Trim()??"";
                if(local!=null)
                {
                    foreach(var folder in folders.Values)folder.SetJira(settings);
                    await Use(local);
                }
                else Navigate(4);
                Notice("Локальные настройки обновлены");
            }),true));
        }
        else
        {
            fields.Children.Add(DetailHeading("Подключить компьютер"));
            fields.Children.Add(Heading("Ваши проекты рядом","Отсканируйте QR-код или вставьте приглашение из диспетчера устройств. Сверьте код и подтвердите подключение на компьютере."));
            fields.Children.Add(Text("Вне домашней сети используйте VPN или настройте Relay на компьютере. Если прямой адрес недоступен, приложение попробует Relay.",13,Muted));
            var address=Field("https://адрес:порт | отпечаток | ключ",secret:true);
            var feedback=Text("",13,Warn);
            var connect=Click("Подключиться",()=>{},true);
            var scan=Click("Сканировать QR-код",()=>{},true);
            var abort=Click("Отменить подключение",()=>{});
            abort.IsVisible=false;
            CancellationTokenSource? connecting=null;
            abort.Click+=(_,_)=>connecting?.Cancel();
            fields.DetachedFromVisualTree+=(_,_)=>connecting?.Cancel();
            async Task Connect(bool camera)
            {
                if(connecting!=null)return;
                connect.IsEnabled=scan.IsEnabled=false;
                using var stop=connecting=new CancellationTokenSource();
                RemoteWorkspace? remote=null;
                try
                {
                    string value=address.Text??"";
                    if(camera)
                    {
                        if(PortableApp.ScanInvitation==null||await PortableApp.ScanInvitation() is not {} result)return;
                        value=PairingQr.Parse(result);
                    }
                    stop.Token.ThrowIfCancellationRequested();
                    abort.IsVisible=true;
                    feedback.Text="Проверяю подключение…";
                    remote=new RemoteWorkspace(value);
                    var reply=await remote.Pair(code=>feedback.Text="Код "+code+" · Сверьте и подтвердите в диспетчере устройств на компьютере.",stop.Token);
                    if(reply.State==null)throw new IOException(reply.Error);
                    if(computers==null)throw new IOException("Хранилище подключений недоступно.");
                    computers.Select(remote,reply.State.Project);
                    connections.Add((remote,reply.State.Project));
                    address.Text="";
                    await Use(remote,reply);remote=null;
                }
                catch(Exception ex)
                {
                    if(remote!=null)
                    {
                        connections.RemoveAll(x=>x.Service==remote);
                        await remote.DisposeAsync();
                    }
                    feedback.Text=stop.IsCancellationRequested?"Подключение отменено.":ex.Message;
                }
                finally{connecting=null;abort.IsVisible=false;connect.IsEnabled=scan.IsEnabled=true;}
            }
            scan.Click+=(_,_)=>_=Run(()=>Connect(true));
            connect.Click+=(_,_)=>_=Run(()=>Connect(false));
            if(PortableApp.ScanInvitation!=null)fields.Children.Add(scan);
            fields.Children.Add(address);
            fields.Children.Add(connect);
            fields.Children.Add(abort);
            fields.Children.Add(feedback);
            fields.Children.Add(Box(Stack(Text("Что останется на компьютере",15,Accent,true),
                Text("Агенты, репозиторий и ключи подключений. При обрыве связи выполнение продолжится. Приложение повторит подключение автоматически.",14,Muted)),Panel,17));
            if(!device)fields.Children.Add(Click("Открыть папку на этом устройстве",()=>_=Run(async ()=>{
                var path=await TopLevel.GetTopLevel(this)!.StorageProvider.OpenFolderPickerAsync(new(){Title="Папка проекта"});
                if(path.FirstOrDefault()?.TryGetLocalPath() is {} dir)await Local(dir);
            })));
        }
        detail.Child=Scroll(fields);
    }
    void DrawRepositoryList()
    {
        gitVersion="";
        var target=service;int section=tab;
        int load=++listVersion;
        bool git=section==2;
        var rows=Stack(Text("Загрузка…",13,Muted));rows.Spacing=3;
        var refresh=Click("Обновить",DrawRepositoryList);
        list.Child=Rows("Auto,*",Columns("*,Auto",Text(git?"Git":"Jira",19,Ink,true),refresh),Scroll(rows));
        if(state==null)return;
        if(git&&state.Mobile||!git&&!state.Jira)
        {
            rows.Children.Clear();
            rows.Children.Add(Text(git?"Для просмотра репозитория подключите компьютер.":"Jira не настроена.",14,Muted));
            var problem=git?"Подключите компьютер для работы с Git.":"Для списка задач нужна Jira.";
            detail.Child=Stack(Heading(git?"Git":"Jira",problem),Click("Подключения",()=>host.OpenSidebar(4)));
            rows.Children.Add(Click("Подключения",()=>host.OpenSidebar(4)));
            return;
        }
        async Task Load()
        {
            var result=await Call(new(git?"git":"jira",Id:git?"":selected));
            if(load!=listVersion||service!=target||section!=tab)return;
            rows.Children.Clear();
            if(result==null)
            {
                rows.Children.Add(Text("Данные недоступны.",13,Muted));
                if(repositoryView==null)
                    detail.Child=Stack(Heading(git?"Git":"Jira",host.notice.Text??"Нет данных"),Click("Повторить",DrawRepositoryList));
                if(git&&!device&&service==local)rows.Children.Add(Click("Создать или клонировать",()=>{host.ConnectionsTab();host.Show("git-setup");}));
                return;
            }
            if(git)
            {
                gitVersion=result.Repo?.Version??"";
                RenderGit(rows,result);
            }
            else
            {
                RenderJira(rows,result.Issues??[]);
            }
        }
        _=Run(Load);
    }
    void Display(string title,Control view)
    {
        repositoryTitle=title;repositoryView=view;showDetail=true;
        RepositoryDetail();Visibility();
    }
    void BackToOverview()
    {
        revision++;repositoryView=null;repositoryTitle="";showDetail=true;
        if(tab==3&&selected!=""){selected="";overview=null;DrawRepositoryList();}
        RepositoryDetail();Visibility();
    }
    void RepositoryDetail()
    {
        if(repositoryView?.Parent is ScrollViewer old)old.Content=null;
        if(repositoryView==null)
        {
            detail.Child=overview??Text("Загрузка…",13,Muted);return;
        }
        var heading=Columns("Auto,*",ToolButton(Glyph(10),"Назад к списку",BackToOverview),Single(repositoryTitle,17,Ink,true));
        detail.Child=Rows("Auto,*",heading,Scroll(repositoryView));
    }
}
