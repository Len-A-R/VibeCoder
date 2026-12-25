using System.Windows.Threading;
using VibeCoder.Runtime;

namespace VibeCoder;

public partial class MainWindow
{
    async Task RestoreDeviceAccess()
    {
        try{session.Pairing??=new(App.DataDir);}
        catch(Exception){session.PairingError="Не удалось прочитать сохранённые привязки устройств.";return;}
        var token=session.AgentsLifetime.Token;
        while(!token.IsCancellationRequested)
        {
            if(link==null&&session.Pairing is {Enabled:true,Address:{} ip} pairing)
            {
                try
                {
                    if(WindowsComponents.VersionOf(ComponentKind.Sharing)==null)
                        throw new IOException("Требуется компонент подключения устройств.");
                    if(!DeviceAddress.Available().Any(a=>a.Ip==ip))
                        throw new IOException("Ожидание сети или VPN · "+ip);
                    var item=new DeviceLink(session.Main,ip,false,false,pairing:pairing,resume:true);
                    link=item;await item.Start();
                    session.PairingError="";
                    foreach(var window in session.Windows)window.QueueNav();
                }
                catch(Exception ex){session.PairingError=ex.Message.Short(150);}
            }
            try{await Task.Delay(15000,token);}catch(OperationCanceledException){return;}
        }
    }

    internal void DeviceDialog()
    {
        const string title="Диспетчер устройств";
        if(session.Windows.SelectMany(w=>w.OwnedWindows.Cast<Window>()).FirstOrDefault(w=>w.Title==title) is {} open)
        {open.Activate();return;}
        var dialog=Dialog(this,title,690,710);
        dialog.MinWidth=590;
        var body=new StackPanel{Margin=new Thickness(24,18,24,18)};
        dialog.Content=new ScrollViewer{Content=body,Background=Paint("Paper"),VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        var heading=new DockPanel();
        var status=Text("",13,"Brand",true);
        status.VerticalAlignment=VerticalAlignment.Center;
        heading.Place(status,System.Windows.Controls.Dock.Right);
        heading.Children.Add(Text("Устройства",23,"Ink",true));
        body.Children.Add(heading);
        var scope=Text("Доступ ко всем открытым проектам · "+Pref.OpenProjects.Count,14,"Ink",true);
        scope.Margin=new Thickness(0,12,0,3);body.Children.Add(scope);
        var summary=Text("Приглашение нужно один раз. После перезапуска и обновления доступ восстановится автоматически. Чтобы забыть устройство, отзовите доступ.",13,"Muted");
        body.Children.Add(summary);
        var pairing=session.Pairing;
        var addresses=DeviceAddress.Available(link?.Address??pairing?.Address);
        var address=new ComboBox{ItemsSource=addresses,DisplayMemberPath=nameof(DeviceAddress.Label),SelectedIndex=0};
        Field(body,"IP-адрес компьютера в локальной сети или VPN",address);
        var hint=Text("",12,"Warning");
        hint.Margin=new Thickness(0,5,0,8);
        void Explain()=>hint.Text=(address.SelectedItem as DeviceAddress)?.Hint??"";
        address.SelectionChanged+=(_,_)=>Explain();Explain();body.Children.Add(hint);
        body.Children.Add(Text("Передавайте приглашение только своему устройству. Управление разрешает запуск агентов от вашего имени.",12,"Muted"));
        var invite=new StackPanel();
        var roster=new StackPanel();
        body.Children.Add(invite);
        var feedback=Text("",13,"Brand");body.Children.Add(feedback);
        var inspect=AddNetworkChecks(dialog,body,address);
        body.Children.Add(roster);
        var actions=new DockPanel{Margin=new Thickness(0,15,0,0)};
        actions.Place(Btn("Закрыть",dialog.Close,"Tile"),System.Windows.Controls.Dock.Right);
        var stop=Btn("Приостановить доступ",()=>{});
        stop.Foreground=Paint("Error");stop.HorizontalAlignment=HorizontalAlignment.Left;
        actions.Children.Add(stop);body.Children.Add(actions);
        string[] levels=["Только просмотр","Управление и ответы","Правки с подтверждением"];
        var labels=new List<(LinkedDevice Device,TextBlock Text)>();
        bool starting=false;
        string stamp="";
        void Apply(Action action)
        {
            try{action();}catch(Exception){Message("Не удалось сохранить привязки. Проверьте доступ к каталогу данных.",true);}
        }
        var relayState=Text("",13,"Muted");
        void RelayState()=>relayState.Text=pairing?.Relay==null?"Relay не настроен":
            pairing.Relay.Route.Server+"  ·  "+(link?.RelayStatus??"Ожидание запуска службы");
        if(pairing!=null)
        {
            var options=new StackPanel{Margin=new Thickness(8)};
            options.Children.Add(relayState);
            var url=new TextBox{Text=pairing.Relay?.Route.Server??"",MaxLength=250};
            Field(options,"HTTPS-адрес вашего сервера Relay",url);
            options.Children.Add(Text("Ключ сервера · оставьте пустым, чтобы сохранить текущий",12,"Muted"));
            var secret=new PasswordBox{MaxLength=64,Margin=new Thickness(0,4,0,6)};
            options.Children.Add(secret);
            var controls=new WrapPanel();
            void Set(bool clear)
            {
                if(!clear&&string.IsNullOrWhiteSpace(url.Text)){Message("Введите адрес Relay.",true);return;}
                try
                {
                    pairing.SetRelay(clear?"":url.Text,secret.Password);
                    if(clear)url.Clear();
                    secret.Clear();link?.ReloadRelay();
                    RelayState();Refresh();
                    Message(clear?"Relay отключён.":"Relay настроен. Подключённые устройства получат адрес при следующем обновлении.");
                }
                catch(ArgumentException e){Message(e.Message,true);}
                catch(Exception){Message("Не удалось сохранить настройки Relay.",true);}
            }
            controls.Children.Add(Btn("Сохранить",()=>Set(false),"Solid"));
            controls.Children.Add(Btn("Отключить Relay",()=>Set(true)));
            options.Children.Add(controls);
            options.Children.Add(Text("Для работы только через Relay выберите 127.0.0.1 до включения доступа. С адресом локальной сети Relay будет запасным способом подключения.",12,"Muted"));
            body.Children.Insert(body.Children.IndexOf(roster),new Expander{Header="Подключение через интернет · Relay",Content=options,Margin=new Thickness(0,4,0,8)});
            RelayState();
        }
        stop.Click+=(_,_)=>Apply(()=>{
            pairing?.Pause();link?.Dispose();session.PairingError="";Message("Доступ выключен. Привязки сохранены.");Refresh();_=inspect(false);
        });
        string Stamp()=>link?.Devices is {} d?d.Review?.Code+"|"+d.Pending+"|"+string.Join(",",d.Devices.Select(x=>x.Id+x.Rights)):link!=null?"starting":"off"+session.PairingError;
        void Rights(Panel parent,DeviceRights rights,string caption,Action<int,bool,bool> apply)
        {
            var row=new DockPanel{Margin=new Thickness(0,8,0,2)};
            var role=new ComboBox{ItemsSource=levels,SelectedIndex=rights.Mode,MinWidth=185};
            var files=new CheckBox{Content="Файлы",ToolTip="Просмотр файлов всех открытых проектов, включая конфигурацию",IsChecked=rights.Files,Margin=new Thickness(10,0,0,0),VerticalAlignment=VerticalAlignment.Center};
            var git=new CheckBox{Content="Git и Push",IsChecked=rights.Git,IsEnabled=rights.Mode!=0,Margin=new Thickness(12,0,12,0),VerticalAlignment=VerticalAlignment.Center};
            role.SelectionChanged+=(_,_)=>{
                git.IsEnabled=role.SelectedIndex>0;
                if(!git.IsEnabled)git.IsChecked=false;
            };
            var button=Btn(caption,()=>Apply(()=>apply(role.SelectedIndex,git.IsChecked==true,files.IsChecked==true)),caption=="Применить"?"Tile":"Solid");
            row.Place(button,System.Windows.Controls.Dock.Right);row.Place(git,System.Windows.Controls.Dock.Right);
            row.Place(files,System.Windows.Controls.Dock.Right);row.Children.Add(role);parent.Children.Add(row);
        }
        void Message(string value,bool error=false)
        {
            feedback.Text=value;
            feedback.Foreground=Paint(error?"Error":"Brand");
        }
        async Task Enable(int mode,bool git,bool files,bool resume=false)
        {
            if(starting||address.SelectedItem is not DeviceAddress network)return;
            if(!ComponentSetup.Ensure(dialog,ComponentKind.Sharing))return;
            starting=true;address.IsEnabled=invite.IsEnabled=false;
            try
            {
                if(link==null)
                {
                    await inspect(true);
                    if(!dialog.IsVisible||link!=null)return;
                    var item=new DeviceLink(this,network.Ip,mode>0,mode==2,git:git,files:files,pairing:pairing,resume:resume);
                    link=item;await item.Start();
                    _=inspect(false);
                    foreach(var window in session.Windows)window.QueueNav();
                }
                else if(!resume)link.Devices?.Invite(mode,git,files);
                session.PairingError="";
                Message("");
            }
            catch(Exception ex){Message(ex.Message.Short(160),true);}
            finally{starting=false;invite.IsEnabled=true;if(dialog.IsVisible)Refresh();}
        }
        void Refresh()
        {
            stamp=Stamp();invite.Children.Clear();roster.Children.Clear();labels.Clear();
            var access=link?.Devices??pairing?.Offline;
            bool enabled=link?.Running==true&&link.Devices!=null;
            bool waiting=link!=null&&!enabled;
            invite.IsEnabled=roster.IsEnabled=!waiting&&(pairing!=null||testing);
            stop.IsEnabled=!waiting;
            if(!enabled&&session.PairingError!="")Message(session.PairingError,true);
            status.Text=enabled?"●  Доступ включён":waiting?"Запуск…":pairing?.Enabled==true?"Ожидание сети":"Доступ выключен";
            status.Foreground=Paint(enabled?"Brand":"Muted");
            stop.Visibility=enabled||pairing?.Enabled==true?Visibility.Visible:Visibility.Collapsed;
            address.IsEnabled=!enabled&&!starting&&!waiting;
            if(enabled)address.SelectedItem=addresses.FirstOrDefault(a=>a.Ip==link!.Address);
            else if(pairing?.Address is {} ip)address.SelectedItem=addresses.FirstOrDefault(a=>a.Ip==ip);
            if(!enabled&&pairing?.Address!=null)
                invite.Children.Add(Btn("Возобновить доступ",()=>_=Enable(0,false,false,true),"Solid"));
            else if(access?.Review is {} join&&access.Pending is {} suggested)
            {
                invite.Children.Add(Text("Запрос подключения · "+join.Name+" · "+join.Address,16,"Ink",true));
                invite.Children.Add(Text(join.Code,30,"Brand",true));
                invite.Children.Add(Text("Сверьте код на телефоне. Подтверждайте только своё устройство.",13,"Muted"));
                Rights(invite,suggested,"Подтвердить",(mode,git,files)=>{
                    access.Approve(join,mode,git,files);Message("Устройство подключено.");Refresh();
                });
                invite.Children.Add(Btn("Отклонить и отменить приглашение",()=>Apply(()=>{access.Reject(join);Refresh();})));
            }
            else if(access?.Pending is {} policy)
            {
                var panel=new DockPanel{Margin=new Thickness(0,6,0,8)};
                var qr=PairingQr.Draw(access.Code);
                var bitmap=System.Windows.Media.Imaging.BitmapSource.Create(qr.Size,qr.Size,96,96,
                    System.Windows.Media.PixelFormats.Bgra32,null,qr.Pixels,qr.Size*4);
                bitmap.Freeze();
                var picture=new System.Windows.Controls.Image{Source=bitmap,Width=220,Height=220,Margin=new Thickness(0,0,18,0)};
                System.Windows.Media.RenderOptions.SetBitmapScalingMode(picture,System.Windows.Media.BitmapScalingMode.NearestNeighbor);
                panel.Place(picture,System.Windows.Controls.Dock.Left);
                var line=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
                line.Children.Add(Text("Подключить телефон",17,"Ink",true));
                line.Children.Add(Text("В VibeCoder на телефоне откройте «Подключения → Подключить компьютер → Сканировать QR-код». Затем сверьте код здесь.",13,"Muted"));
                line.Children.Add(Text(levels[policy.Mode]+(policy.Git?"  ·  Git и Push":"")+(policy.Files?"  ·  Чтение файлов":""),13,"Brand"));
                line.Children.Add(Btn("Копировать строку",()=>{
                    if(access.Code=="")return;
                    try{Clipboard.SetText(access.Code);Message("Скопировано. Вставьте строку в «Связь → Подключить компьютер».");}
                    catch(System.Runtime.InteropServices.COMException){Message("Буфер обмена занят.",true);}
                },"Solid"));
                line.Children.Add(Btn("Отменить приглашение",()=>Apply(()=>{access.Cancel();Message("");Refresh();})));
                panel.Children.Add(line);invite.Children.Add(panel);
            }
            else
            {
                invite.Children.Add(Text("Права нового устройства",14,"Ink",true));
                Rights(invite,new(0,false),enabled?"Добавить устройство":"Включить доступ",(mode,git,files)=>_=Enable(mode,git,files));
            }
            var devices=access?.Devices??[];
            var count=Text("Подключённые устройства · "+devices.Length,16,"Ink",true);
            count.Margin=new Thickness(0,16,0,9);roster.Children.Add(count);
            if(devices.Length==0)roster.Children.Add(Text("После первого подключения здесь появятся устройство и его права.",13,"Muted"));
            foreach(var device in devices)
            {
                var card=new StackPanel();
                var row=new DockPanel();
                var remove=Btn("Отозвать доступ",()=>Apply(()=>{access!.Revoke(device.Id);Message("Доступ устройства отозван.");Refresh();}));
                remove.Foreground=Paint("Error");
                row.Place(remove,System.Windows.Controls.Dock.Right);
                var info=new StackPanel();
                info.Children.Add(Text(device.Name+"  ·  "+device.Address+"  ·  "+device.Id[..6],14,"Ink",true));
                var seen=Text(device.Status,12,device.Online?"Brand":"Muted");
                labels.Add((device,seen));info.Children.Add(seen);row.Children.Add(info);
                card.Children.Add(row);
                Rights(card,device.Rights,"Применить",(mode,git,files)=>{
                    access!.Change(device.Id,mode,git,files);Message("Права устройства обновлены.");Refresh();
                });
                roster.Children.Add(new Border{Child=card,CornerRadius=new CornerRadius(12),Padding=new Thickness(13),
                    Background=Paint("Rail"),Margin=new Thickness(0,0,0,8)});
            }
        }
        var poll=new DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};
        poll.Tick+=(_,_)=>{
            RelayState();
            if(starting)return;
            if(stamp!=Stamp()){Message("");Refresh();return;}
            foreach(var (device,label) in labels)
            {
                label.Text=device.Status;label.Foreground=Paint(device.Online?"Brand":"Muted");
            }
        };
        Refresh();poll.Start();
        try{dialog.ShowDialog();}finally{poll.Stop();}
    }
}
