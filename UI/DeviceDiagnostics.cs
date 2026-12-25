using VibeCoder.Runtime;
using Result=VibeCoder.DeviceFirewall.Result;

namespace VibeCoder;

public partial class MainWindow
{
    static string ExplainFirewall(Result result)=>result switch
    {
        Result.Allowed=>"Правило разрешает подключение",
        Result.Missing=>"Не найдено разрешение для этой сети",
        Result.UserBlock=>"Windows заблокировала службу после отказа в доступе",
        Result.Blocked=>"Действует блокирующее правило. Обратитесь к администратору",
        Result.Managed=>"Настройки сети управляются администратором",
        Result.Disabled=>"Брандмауэр отключён",
        Result.Untrusted=>"Сеть не отмечена как частная. Правила не изменены",
        Result.NoNetwork=>"Нужна активная локальная сеть с частным IPv4",
        _=>"Не удалось проверить правила Windows"
    };

    static string ServiceFile()=>Path.Combine(WindowsComponents.DeviceHostDirectory()??
        Path.Combine(AppContext.BaseDirectory,"Server"),"VibeCoder.Server.exe");

    static async Task<Result> ConfigureNetwork(Window dialog,string ip,string subnet,bool offer)
    {
        var file=ServiceFile();
        var result=await DeviceFirewall.Check(ip,subnet,file);
        if(!offer||!dialog.IsVisible||result is not (Result.Missing or Result.UserBlock))return result;
        string block=result==Result.UserBlock?
            "Windows ранее заблокировала эту службу. Запрет сохранится для общедоступных сетей.\n\n":"";
        if(MessageBox.Show(dialog,block+"Разрешить подключение к VibeCoder из сети "+subnet+"?\n\n"+
            "Только для частного профиля Windows, адрес "+ip+", TCP 58439. Для доступа к проектам нужна привязка устройства.",
            "Настройка доступа",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return result;
        var applied=await DeviceFirewall.Check(ip,subnet,file,true,result==Result.UserBlock);
        return applied==Result.Allowed?await DeviceFirewall.Check(ip,subnet,file):applied;
    }

    Func<bool,Task> AddNetworkChecks(Window dialog,StackPanel body,ComboBox address)
    {
        var state=Text("",13,"Muted");var fw=Text("",13,"Muted");var note=Text("",12,"Muted");
        var tools=new WrapPanel{Margin=new Thickness(0,6,0,4)};
        var panel=new StackPanel{Margin=new Thickness(8)};
        var expander=new Expander{Header="Диагностика подключения",Content=panel,Margin=new Thickness(0,4,0,8)};
        panel.Children.Add(state);panel.Children.Add(fw);panel.Children.Add(tools);
        var vpn=new StackPanel();
        var input=new TextBox{MinWidth=185,MaxLength=18,ToolTip="Подсеть VPN, например 10.8.0.0/24"};
        var row=new WrapPanel();
        row.Children.Add(input);vpn.Children.Add(Text("Подсеть VPN · сверьте диапазон с настройками VPN-сервера",12,"Muted"));
        vpn.Children.Add(row);vpn.Visibility=Visibility.Collapsed;
        panel.Children.Add(vpn);panel.Children.Add(note);
        body.Children.Add(expander);
        int generation=0;
        var fix=Btn("Настроить доступ",()=>{},"Solid");
        fix.Click+=(_,_)=>_=Check(true);
        async Task Check(bool offer,string? vpnSubnet=null)
        {
            if(address.SelectedItem is not DeviceAddress network)return;
            var ip=network.Ip;
            int current=++generation;
            tools.IsEnabled=vpn.IsEnabled=false;
            try
            {
                bool online=DeviceAddress.Available().Any(a=>a.Ip==ip);
                var listening=DeviceFirewall.Listening(ip);
                bool up=link?.Running==true&&link.Address==ip;
                state.Text=(online?"Сеть доступна":"Нет сети")+"  ·  "+(up?"Служба работает":"Служба выключена")+
                    "  ·  TCP 58439 "+(listening?up?"слушает":"занят":"свободен");
                fix.Visibility=Visibility.Collapsed;
                if(!online||ip=="127.0.0.1"||testing)
                {fw.Text=ip=="127.0.0.1"?"Локальный режим. Для телефона выберите сеть или Relay.":"Сеть недоступна";return;}
                var subnet=vpnSubnet??DeviceFirewall.Network(ip);
                fw.Text="Проверяю правила Windows…";
                var result=subnet==null?Result.NoNetwork:await ConfigureNetwork(dialog,ip,subnet,offer);
                if(current!=generation)return;
                fw.Text="Брандмауэр · "+subnet+" · "+ExplainFirewall(result);
                if(result is Result.Missing or Result.UserBlock)
                {
                    if(vpnSubnet==null)fix.Visibility=Visibility.Visible;
                    expander.IsExpanded=true;
                }
                else if(result!=Result.Allowed)expander.IsExpanded=true;
            }
            catch(System.ComponentModel.Win32Exception e) when(e.NativeErrorCode==1223){fw.Text="Настройка отменена.";expander.IsExpanded=true;}
            catch(Exception){fw.Text="Не удалось проверить доступ. Повторите проверку.";expander.IsExpanded=true;}
            finally{if(current==generation)tools.IsEnabled=vpn.IsEnabled=true;}
        }
        async Task Vpn()
        {
            if(address.SelectedItem is not DeviceAddress network||network.Ip=="127.0.0.1")return;
            vpn.Visibility=Visibility.Visible;
            note.Text="Укажите подсеть вручную или найдите последнюю блокировку после попытки подключения.";
            if(MessageBox.Show(dialog,"Проверить блокировки TCP 58439 за последние 5 минут? Windows запросит права администратора. Правила пока не изменятся.",
                "Диагностика VPN",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;
            try
            {
                var ip=await DeviceFirewall.BlockedPeer(network.Ip);
                if(ip==null){note.Text="Недавних блокировок не найдено. Проверьте маршрут VPN до "+network.Ip+".";return;}
                input.Text=DeviceFirewall.Subnet(ip,24);
                note.Text="Заблокирован "+ip+". Маска /24 предложена как пример. Проверьте её перед применением.";
            }
            catch(Exception){note.Text="Не удалось прочитать журнал. Укажите подсеть вручную.";}
        }
        row.Children.Add(Btn("Разрешить VPN",()=>{
            var parts=input.Text.Trim().Split('/');
            if(parts.Length!=2||!int.TryParse(parts[1],out var prefix)||DeviceFirewall.Subnet(parts[0],prefix) is not {} subnet)
            {note.Text="Укажите частную подсеть в формате 10.8.0.0/24.";return;}
            input.Text=subnet;_=Check(true,subnet);
        }));
        tools.Children.Add(Btn("Проверить",()=>_=Check(false)));
        tools.Children.Add(fix);
        tools.Children.Add(Btn("Не работает VPN",()=>_=Vpn()));
        address.SelectionChanged+=(_,_)=>{vpn.Visibility=Visibility.Collapsed;note.Text="";if(dialog.IsVisible)_=Check(false);};
        dialog.Loaded+=(_,_)=>_=Check(false);
        return offer=>Check(offer);
    }
}
