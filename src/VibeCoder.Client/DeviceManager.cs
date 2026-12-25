using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
using VibeCoder.Runtime;

namespace VibeCoder.Client;

public sealed partial class WorkspaceView
{
    string? listenAddress;
    DevicePairing? pairing;
    SavedComputers? computers;
    RemoteWorkspace? reconnect;
    DateTime nextRetry;
    bool restoring;

    void RestoreDevices()
    {
        try
        {
            if(!device)pairing=new DevicePairing(data);
            computers=new SavedComputers(data);
            foreach(var (remote,label) in computers.All)connections.Add((remote,label));
            reconnect=computers.Active;
            if(section==4)DrawList();
            RetryDevices();
        }
        catch(Exception){Notice("Не удалось загрузить привязки устройств.",true);}
    }

    void RetryDevices()
    {
        if(restoring||DateTime.UtcNow<nextRetry)return;
        nextRetry=DateTime.UtcNow.AddSeconds(12);
        if(!device&&sharing==null&&pairing is {Enabled:true,Address:{} ip}&&DeviceAddress.Available().Any(a=>a.Ip==ip))
            _=Run(()=>Share(ip,0,false,resume:true));
        if(reconnect is not {} target||service!=null&&tab!=HomePage)return;
        restoring=true;
        _=Run(async ()=>{
            try
            {
                var reply=await target.Call(new("list"));
                if(disposed||reconnect!=target||service!=null&&tab!=HomePage)return;
                await Use(target,reply);
            }
            catch(HttpRequestException){if(reconnect==target)Notice("Компьютер пока недоступен. Повторяю подключение…");}
            catch(TimeoutException){if(reconnect==target)Notice("Ожидание сети или VPN…");}
            finally{restoring=false;}
        });
    }
    async Task Share(string address,int mode,bool git,int port=58439,bool files=false,bool resume=false)
    {
        if(sharing!=null)return;
        if(pairing==null)throw new IOException("Хранилище привязок недоступно.");
        sharedProjects=new ProjectDirectory(()=>folders.Keys.ToArray(),()=>project,
            (folder,request,observer,cancel)=>request.Action is "work-watch" or "work-control"?
                Task.FromResult(AnswerMapPane.WorkRequest(folder,request,observer)):request.Action=="presentation"?
                Task.FromResult(MapPitch.Remote(folder,request,observer)):folders[folder].Execute(request,observer,cancel));
        var relay=new DesktopRelay(sharedProjects,address,mode>0,port,pairing){RequireConfirmation=port!=0,Resume=resume,InitialMode=mode,InitialGit=git,InitialFiles=files};
        sharing=relay;listenAddress=address;
        void RefreshAccess()
        {
            if(!disposed&&tab==4&&selected=="share"){DrawList();DrawDetail();}
        }
        relay.Closed+=()=>{
            if(sharing!=relay)return;
            sharing=null;sharedProjects=null;RefreshAccess();
        };
        await relay.Start();
        if(relay.Devices is {} access)
        {
            access.Changed+=()=>Dispatcher.UIThread.Post(()=>{if(sharing==relay)RefreshAccess();});
            access.Requested+=join=>Notice(join.Name+" ожидает подтверждения в диспетчере устройств");
        }
        RefreshAccess();
    }

    void DeviceManager(StackPanel fields)
    {
        var access=sharing?.Devices??pairing?.Offline;
        fields.Children.Add(DetailHeading("Диспетчер устройств"));
        fields.Children.Add(Text((sharing==null?"Доступ выключен":"●  Доступ включён")+"   ·   Открытых проектов "+folders.Count,14,Accent,true));
        fields.Children.Add(Text("Устройства видят все открытые локальные проекты. После перезапуска и обновления привязки и права сохраняются.",13,Muted));
        var active=sharing==null?pairing?.Address:listenAddress;
        var networks=DeviceAddress.Available(active);
        var address=Select(networks.Select(n=>n.Label),Math.Max(0,Array.FindIndex(networks,n=>n.Ip==active)));
        address.IsEnabled=sharing==null;
        fields.Children.Add(address);
        var hint=Text(networks[address.SelectedIndex].Hint,13,Warn);
        address.SelectionChanged+=(_,_)=>{if(address.SelectedIndex>=0)hint.Text=networks[address.SelectedIndex].Hint;};
        fields.Children.Add(hint);
        string[] levels=["Только просмотр","Управление и ответы","Правки с подтверждением"];
        Control Rights(DeviceRights initial,string caption,Func<int,bool,bool,Task> apply)
        {
            var role=Select(levels,initial.Mode);
            var files=new CheckBox{Content="Чтение файлов всех проектов",IsChecked=initial.Files};
            var git=new CheckBox{Content="Git и Push",IsChecked=initial.Git,IsEnabled=initial.Mode!=0};
            role.SelectionChanged+=(_,_)=>{git.IsEnabled=role.SelectedIndex>0;if(!git.IsEnabled)git.IsChecked=false;};
            var button=Click(caption,()=>{},true);
            button.Click+=(_,_)=>_=Run(async ()=>{
                button.IsEnabled=false;
                try{await apply(role.SelectedIndex,git.IsChecked==true,files.IsChecked==true);}
                finally{button.IsEnabled=true;}
            });
            return Stack(role,files,Columns("*,Auto",git,button));
        }
        if(sharing==null&&pairing?.Address!=null)
            fields.Children.Add(Click("Возобновить доступ",()=>_=Run(()=>Share(networks[address.SelectedIndex].Ip,0,false,resume:true)),true));
        else if(access?.Review is {} join&&access.Pending is {} suggested)
        {
            fields.Children.Add(Text("Запрос подключения · "+join.Name+" · "+join.Address,16,Ink,true));
            fields.Children.Add(Text(join.Code,28,Accent,true));
            fields.Children.Add(Text("Сверьте код с телефоном перед подтверждением.",13,Muted));
            fields.Children.Add(Rights(suggested,"Подтвердить",(mode,git,files)=>{
                access.Approve(join,mode,git,files);return Task.CompletedTask;
            }));
            fields.Children.Add(Click("Отклонить и отменить приглашение",()=>_=Run(()=>{access.Reject(join);return Task.CompletedTask;})));
        }
        else if(access?.Pending is {} pending)
        {
            var qr=PairingQr.Draw(access.Code);
            var bitmap=new Avalonia.Media.Imaging.WriteableBitmap(new PixelSize(qr.Size,qr.Size),new Vector(96,96),
                Avalonia.Platform.PixelFormat.Bgra8888,Avalonia.Platform.AlphaFormat.Opaque);
            using(var pixels=bitmap.Lock())
                for(int y=0;y<qr.Size;y++)System.Runtime.InteropServices.Marshal.Copy(qr.Pixels,y*qr.Size*4,pixels.Address+y*pixels.RowBytes,qr.Size*4);
            var picture=new Image{Source=bitmap,Width=240,Height=240};
            Avalonia.Media.RenderOptions.SetBitmapInterpolationMode(picture,Avalonia.Media.Imaging.BitmapInterpolationMode.None);
            fields.Children.Add(picture);
            fields.Children.Add(Text("В VibeCoder на телефоне выберите «Подключения → Подключить компьютер → Сканировать QR-код».",13,Muted));
            fields.Children.Add(Text("Приглашение сохранено до подключения или отмены · "+levels[pending.Mode]+(pending.Git?" · Git и Push":"")+(pending.Files?" · Файлы":""),14,Ink,true));
            var buttons=new WrapPanel();
            buttons.Children.Add(Click("Копировать строку",()=>_=Run(async ()=>{
                if(TopLevel.GetTopLevel(this)?.Clipboard is not {} clipboard||access.Code=="")return;
                await clipboard.SetTextAsync(access.Code);Notice("Строка приглашения скопирована");
            }),true));
            buttons.Children.Add(Click("Отменить",()=>_=Run(()=>{access.Cancel();return Task.CompletedTask;})));
            fields.Children.Add(buttons);
        }
        else fields.Children.Add(Box(Rights(new(0,false),sharing==null?"Включить доступ":"Добавить устройство",async (level,git,files)=>{
            if(access!=null)access.Invite(level,git,files);
            else if(address.SelectedIndex>=0)await Share(networks[address.SelectedIndex].Ip,level,git,files:files);
        })));
        if(pairing!=null)
        {
            var url=Field("https://relay.example.org",pairing.Relay?.Route.Server??"");
            var token=Field("Ключ сервера · оставьте пустым, чтобы сохранить",secret:true);
            token.MaxLength=64;
            var status=Text("",13,Muted);
            void Update()=>status.Text=pairing.Relay==null?"Не настроен":sharing?.RelayStatus??"Ожидание запуска службы";
            var tick=new DispatcherTimer{Interval=TimeSpan.FromSeconds(2)};
            tick.Tick+=(_,_)=>Update();
            status.AttachedToVisualTree+=(_,_)=>{Update();tick.Start();};
            status.DetachedFromVisualTree+=(_,_)=>tick.Stop();
            void Set(bool clear)
            {
                if(!clear&&string.IsNullOrWhiteSpace(url.Text)){Notice("Введите адрес Relay.",true);return;}
                try
                {
                    pairing.SetRelay(clear?"":url.Text!,token.Text??"");
                    token.Text="";sharing?.ReloadRelay();DrawDetail();
                    Notice(clear?"Relay отключён":"Настройки Relay сохранены");
                }
                catch(Exception e){Notice(e.Message,true);}
            }
            fields.Children.Add(new Expander{Header="Подключение через интернет · Relay",Content=Stack(status,url,token,
                Text("Выберите 127.0.0.1 для доступа только через Relay. С адресом локальной сети Relay будет запасным способом подключения.",12,Muted),
                Click("Сохранить",()=>Set(false),true),Click("Отключить Relay",()=>Set(true)))});
        }
        var devices=access?.Devices??[];
        fields.Children.Add(Text("Подключённые устройства · "+devices.Length,16,Ink,true));
        foreach(var entry in devices)
        {
            var status=Text(entry.Status,13,Muted);
            var clock=new DispatcherTimer{Interval=TimeSpan.FromSeconds(2)};
            clock.Tick+=(_,_)=>status.Text=entry.Status;
            status.AttachedToVisualTree+=(_,_)=>clock.Start();
            status.DetachedFromVisualTree+=(_,_)=>clock.Stop();
            var remove=Click("Отозвать",()=>_=Run(()=>{
                access!.Revoke(entry.Id);if(sharing==null)DrawDetail();return Task.CompletedTask;
            }));remove.Foreground=Warn;
            var caption=Stack(Text(entry.Name+"  ·  "+entry.Address+"  ·  "+entry.Id[..6],14,Ink,true),status);
            fields.Children.Add(Box(Stack(Columns("*,Auto",caption,remove),Rights(entry.Rights,"Применить",(level,git,files)=>{
                access!.Change(entry.Id,level,git,files);Notice("Права устройства обновлены");return Task.CompletedTask;
            }))));
        }
        if(sharing!=null||pairing?.Enabled==true)
            fields.Children.Add(Click("Приостановить доступ",()=>_=Run(()=>{
                pairing?.Pause();sharing?.Dispose();DrawList();DrawDetail();return Task.CompletedTask;
            })));
    }
}
