using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace VibeCoder.Runtime;

public sealed record DeviceAddress(string Ip,string Adapter,string Hint)
{
    public string Label=>Ip+"  ·  "+Adapter;
    internal int Priority {get;init;}
    static readonly DeviceAddress Local=new("127.0.0.1","Локально или только через Relay",
        "Для подключения телефона в этом режиме настройте Relay. Входящие подключения из сети отключены."){Priority=1};

    public static DeviceAddress[] Available(string? active=null)
    {
        var addresses=new List<DeviceAddress>();
        foreach(var adapter in NetworkInterface.GetAllNetworkInterfaces())
        {
            if(adapter.OperationalStatus!=OperationalStatus.Up||adapter.NetworkInterfaceType==NetworkInterfaceType.Loopback)continue;
            try
            {
                var properties=adapter.GetIPProperties();
                bool gateway=false;
                try{gateway=properties.GatewayAddresses.Any(g=>g.Address.AddressFamily==AddressFamily.InterNetwork&&!g.Address.Equals(IPAddress.Any));}
                catch(PlatformNotSupportedException){} // The address is still usable if the OS omits route information.
                catch(NetworkInformationException){}
                foreach(var entry in properties.UnicastAddresses)
                    if(entry.Address.AddressFamily==AddressFamily.InterNetwork&&!IPAddress.IsLoopback(entry.Address)&&!entry.Address.Equals(IPAddress.Any))
                        addresses.Add(Describe(entry.Address,adapter.Name,adapter.Description,adapter.NetworkInterfaceType,gateway));
            }
            catch(NetworkInformationException){} // A VPN interface can disappear during enumeration.
        }
        return Ordered(addresses,active);
    }

    internal static DeviceAddress[] Ordered(IEnumerable<DeviceAddress> addresses,string? active)
    {
        var result=addresses.Append(Local).OrderBy(a=>a.Priority).DistinctBy(a=>a.Ip).ToList();
        if(active!=null&&result.All(a=>a.Ip!=active))
            result.Add(new(active,"Сеть недоступна","Адаптер отключён. Восстановите сеть или выключите доступ и выберите другой адрес."));
        return result.ToArray();
    }

    internal static DeviceAddress Describe(IPAddress ip,string name,string description,NetworkInterfaceType type,bool gateway)
    {
        string adapter=name+" "+description;
        bool Has(string value)=>adapter.Contains(value,StringComparison.OrdinalIgnoreCase);
        if(Has("WSL")||Has("Host-Only")||Has("Default Switch")||Has("Docker")||Has("VMnet")||
            name.StartsWith("virbr",StringComparison.OrdinalIgnoreCase)||name.StartsWith("br-",StringComparison.OrdinalIgnoreCase))
            return new(ip.ToString(),name+" · виртуальная сеть",
                "Это виртуальная сеть. Для телефона выберите Wi-Fi, Ethernet или общий VPN."){Priority=4};
        if(type is NetworkInterfaceType.Tunnel or NetworkInterfaceType.Ppp||Has("Tailscale")||Has("WireGuard")||
            Has("ZeroTier")||Has("VPN")||Has("utun")||name.StartsWith("wg",StringComparison.OrdinalIgnoreCase))
            return new(ip.ToString(),name+" · VPN",
                "Для доступа через мобильный интернет подключите телефон и компьютер к одной сети VPN."){Priority=2};
        var bytes=ip.GetAddressBytes();
        bool lan=bytes[0]==10||bytes[0]==192&&bytes[1]==168||bytes[0]==172&&bytes[1] is >=16 and <=31;
        bool preferred=lan&&gateway&&type is NetworkInterfaceType.Wireless80211 or NetworkInterfaceType.Ethernet;
        return new(ip.ToString(),name+(type==NetworkInterfaceType.Wireless80211?" · Wi-Fi":""),
            "Подключите телефон к той же сети Wi-Fi. Для мобильного интернета выберите адрес, доступный через ваш VPN.")
            {Priority=preferred?0:3};
    }
}
