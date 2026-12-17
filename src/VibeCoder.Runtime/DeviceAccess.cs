using System.Security.Cryptography;

namespace VibeCoder.Runtime;

public sealed record DeviceClaim(string Invitation,string Session,string Platform,string Address);
public sealed record DeviceRights(int Mode,bool Git,bool Files=false)
{
    public bool Observer=>Mode==0;
    public bool Edit=>Mode==2;
}

public sealed class LinkedDevice
{
    internal string Session {get;set;}="";
    public string Id {get;}=Guid.NewGuid().ToString("N");
    public string Name {get;internal set;}="";
    public string Address {get;internal set;}="";
    public DateTime LastSeen {get;internal set;}
    public DeviceRights Rights {get;internal set;}=new(0,false);
    public bool Online=>DateTime.UtcNow-LastSeen<TimeSpan.FromSeconds(15);
    public string Status=>Online?"В сети":"Последняя связь "+LastSeen.ToLocalTime().ToString("dd.MM HH:mm");
}

// Only the desktop owns the grant table. The shared transport key by itself grants no access.
// Each one-use invitation is bound to an independent client secret on its first list request.
public sealed class DeviceAccess
{
    readonly Dictionary<string,LinkedDevice> grants=[];
    readonly string transport;
    string pending="";
    internal DeviceAccess(string transport)=>this.transport=transport;
    public string Code=>pending==""?"":transport+"|"+pending;
    public LinkedDevice[] Devices=>grants.Values.Where(x=>x.Session!="").ToArray();
    public DeviceRights? Pending=>grants.GetValueOrDefault(pending)?.Rights;
    public event Action? Changed;
    static DeviceRights Rights(int mode,bool git,bool files)=>new(Math.Clamp(mode,0,2),mode>0&&git,files);
    public string Invite(int mode,bool git=false,bool files=false)
    {
        if(pending!="")grants.Remove(pending);
        pending=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        grants[pending]=new LinkedDevice{Rights=Rights(mode,git,files)};
        Changed?.Invoke();
        return Code;
    }
    public void Cancel()
    {
        grants.Remove(pending);pending="";Changed?.Invoke();
    }
    public void Change(string id,int mode,bool git,bool files=false)
    {
        if(Devices.FirstOrDefault(x=>x.Id==id) is not {} device)return;
        device.Rights=Rights(mode,git,files);
        Changed?.Invoke();
    }
    public void Revoke(string id)
    {
        var key=grants.FirstOrDefault(x=>x.Value.Id==id).Key;
        if(key==null)return;
        grants.Remove(key);
        if(pending==key)pending="";
        Changed?.Invoke();
    }
    internal LinkedDevice? Authorize(DeviceClaim? claim,string action)
    {
        if(claim==null||!grants.TryGetValue(claim.Invitation,out var entry))return null;
        bool first=entry.Session=="";
        if(first)
        {
            if(action!="list"||pending!=claim.Invitation)return null;
            entry.Session=claim.Session;
            entry.Name=claim.Platform;
            pending="";
        }
        else if(entry.Session!=claim.Session)return null;
        entry.Address=claim.Address;
        entry.LastSeen=DateTime.UtcNow;
        if(first)Changed?.Invoke();
        return entry;
    }
    internal void Clear(){grants.Clear();pending="";Changed?.Invoke();}
}
