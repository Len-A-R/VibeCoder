using System.Security.Cryptography;

namespace VibeCoder.Runtime;

public sealed record DeviceClaim(string Invitation,string Session,string Platform,string Address);
public sealed record DeviceRights(int Mode,bool Git,bool Files=false)
{
    public bool Observer=>Mode==0;
    public bool Edit=>Mode==2;
}

public sealed record JoinRequest(string Name,string Address,string Code,DateTime Expires);

public sealed class LinkedDevice
{
    internal string Session {get;set;}="";
    public string Id {get;internal init;}=Guid.NewGuid().ToString("N");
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
    readonly Action<SavedGrant[]>? persist;
    internal DeviceAccess(string transport,SavedGrant[]? saved=null,Action<SavedGrant[]>? persist=null)
    {
        this.transport=transport;this.persist=persist;
        foreach(var item in saved??[])
        {
            if(item.Session=="")
            {
                if(pending!="")throw new InvalidDataException("Сохранено несколько приглашений.");
                pending=item.Invitation;
            }
            grants.Add(item.Invitation,new LinkedDevice{Id=item.Id,Name=item.Name,Address=item.Address,
                Session=item.Session,LastSeen=item.LastSeen,Rights=item.Rights});
        }
    }
    void Save()=>persist?.Invoke(grants.Select(p=>
        new SavedGrant(p.Key,p.Value.Session,p.Value.Id,p.Value.Name,p.Value.Address,p.Value.LastSeen,p.Value.Rights)).ToArray());
    internal RelayRoute? Route {get;set;}
    public string Code=>pending==""||transport==""?"":transport+"|"+pending+
        (Route==null?"":"|"+Route.Server+"|"+Route.Room);
    public LinkedDevice[] Devices=>grants.Values.Where(x=>x.Session!="").ToArray();
    public DeviceRights? Pending=>grants.GetValueOrDefault(pending)?.Rights;
    public event Action? Changed;
    public event Action<JoinRequest>? Requested;
    DeviceClaim? candidate;
    JoinRequest? review;
    public JoinRequest? Review=>review?.Expires>DateTime.UtcNow?review:null;
    internal Reply? RequestAccess(DeviceClaim? claim,string action)
    {
        if(pending==""||claim==null||claim.Invitation!=pending||action!="list")return null;
        if(Review==null)
        {
            candidate=claim;
            review=new(claim.Platform,claim.Address,RandomNumberGenerator.GetInt32(100000,1000000).ToString(),
                DateTime.UtcNow.AddMinutes(2));
            Requested?.Invoke(review);Changed?.Invoke();
        }
        if(candidate?.Session!=claim.Session)return new(Error:"Другое устройство уже ожидает подтверждения.");
        return new(Error:"Подтвердите подключение в диспетчере устройств на компьютере.",PairingCode:review!.Code);
    }
    public void Approve(JoinRequest expected,int mode,bool git,bool files)
    {
        if(!ReferenceEquals(Review,expected)||candidate is not {} claim||!grants.TryGetValue(pending,out var entry))
            throw new InvalidOperationException("Срок запроса истёк. Повторите подключение.");
        var previous=entry.Rights;
        entry.Rights=Rights(mode,git,files);
        try{Authorize(claim,"list");}catch{entry.Rights=previous;throw;}
    }
    public void Reject(JoinRequest expected)
    {
        if(ReferenceEquals(review,expected))Cancel();
    }
    static DeviceRights Rights(int mode,bool git,bool files)=>new(Math.Clamp(mode,0,2),mode>0&&git,files);
    public string Invite(int mode,bool git=false,bool files=false)
    {
        ReplacePending(Convert.ToHexString(RandomNumberGenerator.GetBytes(32)),Rights(mode,git,files));
        return Code;
    }
    public void Cancel()
    {
        if(pending!="")ReplacePending("",null);
    }
    void ReplacePending(string next,DeviceRights? rights)
    {
        var previous=pending;
        grants.Remove(previous,out var old);
        pending=next;
        if(rights!=null)grants.Add(next,new LinkedDevice{Rights=rights});
        try{Save();}
        catch
        {
            grants.Remove(next);pending=previous;
            if(old!=null)grants.Add(previous,old);
            throw;
        }
        review=null;candidate=null;Changed?.Invoke();
    }
    public void Change(string id,int mode,bool git,bool files=false)
    {
        if(Devices.FirstOrDefault(x=>x.Id==id) is not {} device)return;
        var old=device.Rights;
        device.Rights=Rights(mode,git,files);
        try{Save();}catch{device.Rights=old;throw;}
        Changed?.Invoke();
    }
    public void Revoke(string id)
    {
        var key=grants.FirstOrDefault(x=>x.Value.Id==id).Key;
        if(key==null)return;
        var old=grants[key];grants.Remove(key);
        try{Save();}catch{grants.Add(key,old);throw;}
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
        if(first)
        {
            try{Save();}
            catch{entry.Session="";pending=claim.Invitation;throw;}
            candidate=null;review=null;
            Changed?.Invoke();
        }
        return entry;
    }
    internal void Clear(){grants.Clear();pending="";candidate=null;review=null;Changed?.Invoke();}
}
