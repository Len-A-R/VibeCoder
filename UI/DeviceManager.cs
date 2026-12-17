using System.Windows.Threading;
using VibeCoder.Runtime;

namespace VibeCoder;

public partial class MainWindow
{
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
        var summary=Text("Новые проекты появятся на устройствах автоматически. Закрытие этого окна сохраняет связь до выхода из VibeCoder или отключения доступа.",13,"Muted");
        body.Children.Add(summary);
        var addresses=DeviceAddress.Available(link?.Address);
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
        body.Children.Add(roster);
        var actions=new DockPanel{Margin=new Thickness(0,15,0,0)};
        actions.Place(Btn("Закрыть",dialog.Close,"Tile"),System.Windows.Controls.Dock.Right);
        var stop=Btn("Отключить всех и выключить доступ",()=>{});
        stop.Foreground=Paint("Error");stop.HorizontalAlignment=HorizontalAlignment.Left;
        actions.Children.Add(stop);body.Children.Add(actions);
        string[] levels=["Только просмотр","Управление и ответы","Правки с подтверждением"];
        var labels=new List<(LinkedDevice Device,TextBlock Text)>();
        bool starting=false;
        string stamp="";
        stop.Click+=(_,_)=>{link?.Dispose();Message("");Refresh();};
        string Stamp()=>link?.Devices is {} d?d.Pending+"|"+string.Join(",",d.Devices.Select(x=>x.Id+x.Rights)):"off";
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
            var button=Btn(caption,()=>apply(role.SelectedIndex,git.IsChecked==true,files.IsChecked==true),caption=="Применить"?"Tile":"Solid");
            row.Place(button,System.Windows.Controls.Dock.Right);row.Place(git,System.Windows.Controls.Dock.Right);
            row.Place(files,System.Windows.Controls.Dock.Right);row.Children.Add(role);parent.Children.Add(row);
        }
        void Message(string value,bool error=false)
        {
            feedback.Text=value;
            feedback.Foreground=Paint(error?"Error":"Brand");
        }
        async Task Enable(int mode,bool git,bool files)
        {
            if(starting||address.SelectedItem is not DeviceAddress network)return;
            if(!ComponentSetup.Ensure(dialog,ComponentKind.Sharing))return;
            starting=true;address.IsEnabled=invite.IsEnabled=false;
            try
            {
                if(link==null)
                {
                    var item=new DeviceLink(this,network.Ip,mode>0,mode==2,git:git,files:files);
                    link=item;await item.Start();
                    foreach(var window in session.Windows)window.QueueNav();
                }
                else link.Devices?.Invite(mode,git,files);
                Message("");
            }
            catch(Exception ex){Message(ex.Message.Short(160),true);}
            finally{starting=false;invite.IsEnabled=true;if(dialog.IsVisible)Refresh();}
        }
        void Refresh()
        {
            stamp=Stamp();invite.Children.Clear();roster.Children.Clear();labels.Clear();
            var access=link?.Devices;
            bool enabled=link?.Running==true&&access!=null;
            status.Text=enabled?"●  Доступ включён":"Доступ выключен";
            status.Foreground=Paint(enabled?"Brand":"Muted");
            stop.Visibility=enabled?Visibility.Visible:Visibility.Collapsed;
            address.IsEnabled=!enabled&&!starting;
            if(enabled)address.SelectedItem=addresses.FirstOrDefault(a=>a.Ip==link!.Address);
            else if(!starting)address.SelectedIndex=0;
            if(access?.Pending is {} policy)
            {
                invite.Children.Add(Text("Приглашение на одно устройство",15,"Ink",true));
                invite.Children.Add(Text(levels[policy.Mode]+(policy.Git?"  ·  Git и Push":"")+(policy.Files?"  ·  Чтение файлов":""),13,"Muted"));
                var line=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(0,8,0,6)};
                line.Children.Add(Btn("Копировать строку",()=>{
                    if(access.Code=="")return;
                    try{Clipboard.SetText(access.Code);Message("Скопировано. Вставьте строку в «Связь → Подключить компьютер».");}
                    catch(System.Runtime.InteropServices.COMException){Message("Буфер обмена занят.",true);}
                },"Solid"));
                line.Children.Add(Btn("Отменить приглашение",()=>{access.Cancel();Message("");Refresh();}));
                invite.Children.Add(line);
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
                var remove=Btn("Отозвать доступ",()=>{access!.Revoke(device.Id);Message("Доступ устройства отозван.");Refresh();});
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
