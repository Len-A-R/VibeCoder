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
        if(tab==4)DrawList();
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
            var item=Item(c.Label,c.Service==local?"На этом устройстве":"Служба проекта",()=>_=Run(()=>Use(c.Service)),service==c.Service);
            if(c.Service==local){devices.Children.Add(item);continue;}
            var forget=Click("×",()=>_=Run(async ()=>{
                ForgetFiles(c.Service);connections.Remove(c);
                savedDrafts.Remove(c.Service);savedEdits.Remove(c.Service);
                if(c.Service==service)
                {
                    ResetTabs();StopAlerts();
                    service=null;state=null;repositoryView=null;offline=false;revision++;
                    drafts=[];edits=[];
                }
                await c.Service.DisposeAsync();
                if(service==null&&local!=null)await Use(local);
                else Navigate(4);
                Notice("Компьютер отключён");
            }));
            ToolTip.SetTip(forget,"Отключить компьютер и забыть ключ сеанса");
            devices.Children.Add(Columns("*,Auto",item,forget));
        }
        devices.Children.Add(Click("Подключить компьютер",()=>Show("server"),true));
        if(!device)
        {
            devices.Children.Add(Click("Создать или клонировать Git",()=>Show("git-setup")));
            devices.Children.Add(Click("Открыть папку",()=>_=Run(async ()=>{
                var top=TopLevel.GetTopLevel(this);
                if(top==null)return;
                var folders=await top.StorageProvider.OpenFolderPickerAsync(new(){Title="Выберите папку проекта"});
                if(folders.FirstOrDefault()?.TryGetLocalPath() is {} dir)await Local(dir);
            })));
        }
        devices.Children.Add(Click("API и Jira",()=>Show("settings")));
        if(service!=null&&PortableApp.Notifications!=null)
        {
            devices.Children.Add(Click(subscription==null?"Включить уведомления":"Отключить уведомления",()=>_=Run(ToggleAlerts)));
            devices.Children.Add(Text("Вопросы и завершение задач на выбранном устройстве.",12,Muted));
        }
        if(!device&&local!=null)devices.Children.Add(Click(sharing==null?"Доступ с телефона":"Устройства · доступ включён",()=>Show("share")));
        devices.Children.Add(Text("Ключи и строки подключения хранятся в памяти до выхода.",12,Muted));
        list.Child=Scroll(devices);
    }
    void Setup()
    {
        var fields=new StackPanel{Spacing=13,MaxWidth=610,HorizontalAlignment=HorizontalAlignment.Stretch};
        if(selected=="share"&&local!=null&&!device)
        {
            fields.Children.Add(DetailHeading("Доступ с телефона"));
            fields.Children.Add(Text(project,14,Accent,true));
            fields.Children.Add(Text("Выберите IP-адрес доверенной сети или VPN. Адрес 127.0.0.1 доступен только на этом компьютере.",14,Muted));
            var address=Select(DesktopRelay.Addresses());
            var role=Select(["Только просмотр","Управление и подтверждение правок"]);
            fields.Children.Add(address);fields.Children.Add(role);
            var git=new CheckBox{Content="Разрешить запись Git и Push",IsChecked=sharing!=null&&local.ShareGit,IsEnabled=false};
            role.SelectionChanged+=(_,_)=>git.IsEnabled=role.SelectedIndex==1&&sharing==null;
            fields.Children.Add(git);
            fields.Children.Add(Text("Строка подключения даёт доступ к переписке, заметкам, Git и задачам Jira. Управление также позволяет запускать агентов от вашего имени. Передайте строку только на своё устройство.",13,Warn));
            if(sharing is {Running:true} relay)
            {
                address.SelectedItem=new Uri(relay.Code.Split('|')[0]).Host;
                role.SelectedIndex=relay.InitialMode==2?1:0;
                address.IsEnabled=role.IsEnabled=false;
                var code=Field("",relay.Code);code.IsReadOnly=true;
                fields.Children.Add(Columns("*,Auto",code,Click("Копировать",()=>_=Run(async ()=>{
                    var clipboard=TopLevel.GetTopLevel(this)?.Clipboard;
                    if(clipboard!=null)await clipboard.SetTextAsync(relay.Code);
                }))));
                fields.Children.Add(Click("Отключить устройства",relay.Dispose));
            }
            else
            {
                var button=Click("Включить доступ",()=>{},true);
                button.Click+=async (_,_)=>{
                    if(sharing!=null)return;
                    button.IsEnabled=false;
                    try
                    {
                        var relay=new DesktopRelay(local,(string)address.SelectedItem!,role.SelectedIndex==1){InitialMode=role.SelectedIndex==1?2:0,InitialGit=git.IsChecked==true};
                        var shared=local;shared.ShareGit=role.SelectedIndex==1&&git.IsChecked==true;
                        sharing=relay;
                        relay.Closed+=()=>{
                            if(sharing!=relay)return;
                            sharing=null;shared.ShareGit=false;
                            if(!disposed&&tab==4&&selected=="share"){DrawList();DrawDetail();}
                        };
                        await relay.Start();
                        if(!disposed&&tab==4&&selected=="share"){DrawList();DrawDetail();}
                    }
                    catch(Exception ex){Notice(ex.Message,true);}
                    finally{button.IsEnabled=true;}
                };
                fields.Children.Add(button);
            }
        }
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
                    local.SetJira(settings);
                    await Use(local);
                }
                else Navigate(4);
                Notice("Локальные настройки обновлены");
            }),true));
        }
        else
        {
            fields.Children.Add(DetailHeading("Подключить компьютер"));
            fields.Children.Add(Heading("Ваши проекты рядом","Запустите VibeCoder.Server в папке проекта и вставьте выданную строку подключения."));
            var address=Field("https://адрес:порт | отпечаток | ключ",secret:true);
            fields.Children.Add(address);
            var feedback=Text("",13,Warn);
            fields.Children.Add(Click("Подключиться",()=>_=Run(async ()=>{
                RemoteWorkspace? remote=null;
                try
                {
                    feedback.Text="Проверяю подключение…";
                    remote=new RemoteWorkspace(address.Text??"");
                    var reply=await remote.Call(new("list"));
                    if(reply.State==null)throw new IOException(reply.Error);
                    connections.Add((remote,reply.State.Project));
                    address.Text="";
                    await Use(remote);remote=null;
                }
                catch(Exception ex)
                {
                    if(remote!=null)
                    {
                        connections.RemoveAll(x=>x.Service==remote);
                        await remote.DisposeAsync();
                    }
                    feedback.Text=ex.Message;
                }
            }),true));
            fields.Children.Add(feedback);
            fields.Children.Add(Box(Stack(Text("Что останется на компьютере",15,Accent,true),
                Text("Агенты, репозиторий и ключи подключений. При обрыве связи выполнение продолжится. Повторно подключитесь, чтобы увидеть результат.",14,Muted)),Panel,17));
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
            rows.Children.Add(Click("Подключения",()=>Navigate(4)));
            return;
        }
        async Task Load()
        {
            var result=await Call(new(git?"git":"jira"));
            if(load!=listVersion||service!=target||section!=tab)return;
            rows.Children.Clear();
            if(result==null)
            {
                rows.Children.Add(Text("Данные недоступны.",13,Muted));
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
                foreach(var i in result.Issues??[])
                    rows.Children.Add(Item(i.Key+"   "+i.Title,i.Status,()=>Display(i.Key,Stack(Text(i.Title,18,Ink,true),Text(i.Status,14,Accent),Paragraph(i.Body)))));
                if(rows.Children.Count==0)rows.Children.Add(Text("Задач не найдено.",13,Muted));
            }
        }
        _=Run(Load);
    }
    void Display(string title,Control view)
    {
        repositoryTitle=title;repositoryView=view;showDetail=true;
        RepositoryDetail();Visibility();
    }
    void RepositoryDetail()
    {
        if(repositoryView?.Parent is ScrollViewer old)old.Content=null;
        detail.Child=repositoryView==null?Heading(tab==2?"Обзор репозитория":"Мои задачи",
            tab==2?"Выберите изменённый файл или коммит.":"Откройте задачу из списка."):
            Rows("Auto,*",DetailHeading(repositoryTitle),Scroll(repositoryView));
    }
}
