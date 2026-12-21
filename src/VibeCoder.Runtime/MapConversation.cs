using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace VibeCoder.Runtime;

// Conversation continuity belongs to the device and project. MCP pipe tokens,
// temporary node aliases and grants are intentionally new for every turn.
internal sealed class MapConversation:IDisposable
{
    internal sealed record Exchange(string Prompt,string Answer);
    internal sealed record Stored(string Session,Exchange[] Pairs);
    sealed class Lane
    {
        internal readonly SemaphoreSlim Gate=new(1,1);
        internal int Users;
    }
    static readonly Dictionary<string,Lane> lanes=[];
    readonly Lane lane;
    readonly string file;
    Stored saved;
    public PageState Page {get;}
    public Entry[] Prior {get;}
    public static string Address(string key,string? chat=null,DeviceRights? remote=null)=>
        JsonSerializer.Serialize(new{key,chat=chat??"",remote});

    MapConversation(string path,Lane owner,string identity,MapEngine engine,Preferences settings)
    {
        file=path;lane=owner;
        saved=File.Exists(file)?JsonSerializer.Deserialize<Stored>(File.ReadAllText(file))??
            throw new IOException("Повреждена сессия агента карты."):new("",[]);
        if(saved.Session==null||saved.Pairs==null||saved.Session.Length>256||saved.Session.StartsWith('-')||saved.Session.Any(char.IsControl))
            throw new IOException("Повреждена сессия агента карты.");
        string cwd=engine.Direct?settings.Folder:Directory.CreateDirectory(Path.Combine(Platform.DataDirectory,"MapWork",identity)).FullName;
        Page=new(){Folder=cwd,Access=AgentAccess.ReadOnly,Agent=engine.Agent,Model=engine.Model,Direct=engine.Direct,
            Session=engine.Direct?"":saved.Session};
        Prior=engine.Direct?saved.Pairs.TakeLast(8).SelectMany(p=>new[]{
            new Entry("Вы",p.Prompt,DateTime.UnixEpoch),new Entry(engine.Agent,p.Answer,DateTime.UnixEpoch)}).ToArray():[];
    }

    internal static async Task<MapConversation> Open(string address,MapEngine engine,Preferences settings,CancellationToken cancel)
    {
        if(string.IsNullOrWhiteSpace(address))throw new IOException("Не выбрана карта.");
        var project=string.IsNullOrEmpty(settings.Folder)?"":Path.TrimEndingDirectorySeparator(Path.GetFullPath(settings.Folder));
        if(OperatingSystem.IsWindows())project=project.ToUpperInvariant();
        string identity=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            JsonSerializer.Serialize(new{project,address,engine.Agent,engine.Direct}))));
        string path=Path.Combine(Directory.CreateDirectory(Path.Combine(Platform.DataDirectory,"MapSessions")).FullName,identity+".json");
        Lane owner;
        lock(lanes)
        {
            if(!lanes.TryGetValue(path,out var found))lanes[path]=found=new();
            owner=found;owner.Users++;
        }
        bool acquired=false;
        try
        {
            await owner.Gate.WaitAsync(cancel);acquired=true;
            return new(path,owner,identity,engine,settings);
        }
        catch{Release(path,owner,acquired);throw;}
    }

    void Save(Stored update)
    {
        var temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
        File.WriteAllText(temp,JsonSerializer.Serialize(update));
        File.Move(temp,file,true);saved=update;
    }
    internal void Remember(string id)
    {
        if(Page.Direct||id==""||id==saved.Session)return;
        if(id.Length>256||id.StartsWith('-')||id.Any(char.IsControl))throw new IOException("Некорректный идентификатор сессии.");
        Page.Session=id;Save(new(id,[]));
    }
    internal string Complete(string request,string result)
    {
        if(Page.Direct&&result.Trim()!="")
        {
            var pair=new Exchange(MapMaterial.Clean(request).Short(1400),MapMaterial.Clean(result).Short(2400));
            Save(new("",[..saved.Pairs.TakeLast(7),pair]));
        }
        return result;
    }
    static void Release(string path,Lane owner,bool acquired)
    {
        if(acquired)owner.Gate.Release();
        lock(lanes)
            if(--owner.Users==0){lanes.Remove(path);owner.Gate.Dispose();}
    }
    public void Dispose()=>Release(file,lane,true);
}
