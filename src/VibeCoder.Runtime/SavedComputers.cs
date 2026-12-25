namespace VibeCoder.Runtime;

// Only paired desktop invitations have a device-specific session. Standalone
// console-server passwords remain temporary and are deliberately never saved.
public sealed class SavedComputers
{
    sealed class Entry
    {
        public required string Invitation {get;init;}
        public required string Session {get;init;}
        public required string Label {get;init;}
        public bool Active {get;init;}
    }
    readonly PairingFile<Entry[]> file;
    readonly Dictionary<RemoteWorkspace,string> computers=[];
    public IEnumerable<(RemoteWorkspace Connection,string Label)> All=>computers.Select(p=>(p.Key,p.Value));
    public RemoteWorkspace? Active {get;private set;}
    public SavedComputers(string directory)
    {
        file=new(directory,"computers.v1");
        foreach(var entry in file.Read()??[])
        {
            var remote=new RemoteWorkspace(entry.Invitation,entry.Session);
            computers.Add(remote,entry.Label);
            if(entry.Active)Active=remote;
        }
    }
    public void Select(RemoteWorkspace? remote,string label="")
    {
        remote=remote?.Connection;
        if(remote?.Invitation==null)remote=null;
        if(remote==Active&&remote?.RouteChanged!=true)return;
        bool added=remote!=null&&computers.TryAdd(remote,label);
        try{Save(remote);}
        catch{if(added)computers.Remove(remote!);throw;}
    }
    public void Forget(RemoteWorkspace remote)
    {
        remote=remote.Connection;
        if(!computers.Remove(remote,out var label))return;
        try{Save(Active==remote?null:Active);}
        catch{computers.Add(remote,label);throw;}
    }
    public void Refresh(RemoteWorkspace remote)
    {
        if(remote.Connection.RouteChanged&&computers.ContainsKey(remote.Connection))Save(Active);
    }
    void Save(RemoteWorkspace? active)
    {
        file.Write(computers.Count==0?null:computers.Select(p=>new Entry{Invitation=p.Key.Invitation!,
            Session=p.Key.Session!,Label=p.Value,Active=p.Key==active}).ToArray());
        foreach(var remote in computers.Keys)remote.RouteChanged=false;
        Active=active;
    }
}
