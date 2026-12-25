using System.Security.Cryptography;
using System.Text.Json;

namespace VibeCoder.Runtime;

// The deployment directory (including the extracted Light package) can be replaced
// on every update. Keep pairing material in the application's per-user data only.
internal sealed class PairingFile<T>(string directory,string name) where T:class
{
    readonly string path=Path.Combine(directory,"Devices",name);
    public T? Read()
    {
        byte[] bytes;
        try{bytes=File.ReadAllBytes(path);}
        catch(FileNotFoundException){return null;}
        catch(DirectoryNotFoundException){return null;}
        if(OperatingSystem.IsWindows())bytes=ProtectedData.Unprotect(bytes,null,DataProtectionScope.CurrentUser);
        return JsonSerializer.Deserialize<T>(bytes)??throw new InvalidDataException("Нет данных привязки устройств.");
    }
    public void Write(T? value)
    {
        if(value==null){if(File.Exists(path))File.Delete(path);return;}
        var bytes=JsonSerializer.SerializeToUtf8Bytes(value);
        var folder=Path.GetDirectoryName(path)!;
        var options=new FileStreamOptions{Mode=FileMode.CreateNew,Access=FileAccess.Write,Share=FileShare.None};
        if(OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(folder);
            bytes=ProtectedData.Protect(bytes,null,DataProtectionScope.CurrentUser);
        }
        else
        {
            const UnixFileMode owner=UnixFileMode.UserRead|UnixFileMode.UserWrite;
            Directory.CreateDirectory(folder,owner|UnixFileMode.UserExecute);
            options.UnixCreateMode=owner;
        }
        var tmp=path+"."+Guid.NewGuid().ToString("N");
        try
        {
            using(var output=new FileStream(tmp,options)){output.Write(bytes);output.Flush(true);}
            File.Move(tmp,path,true);
        }
        finally{if(File.Exists(tmp))File.Delete(tmp);}
    }
}

public sealed class DesktopIdentity
{
    public required byte[] Certificate {get;init;}
    public required byte[] Controller {get;init;}
}
internal sealed record SavedGrant(string Invitation,string Session,string Id,string Name,string Address,DateTime LastSeen,DeviceRights Rights);

public sealed class DevicePairing
{
    sealed record SavedHost(DesktopIdentity Identity,string Address,bool Enabled,SavedGrant[] Grants);
    readonly PairingFile<SavedHost> file;
    readonly PairingFile<RelaySettings> relayFile;
    public RelaySettings? Relay {get;private set;}
    public void SetRelay(string server,string token)
    {
        var next=string.IsNullOrWhiteSpace(server)?null:RelaySettings.Create(server.Trim(),token.Trim(),Relay);
        relayFile.Write(next);
        Relay=next;
    }
    SavedHost? saved;
    public string? Address=>saved?.Address;
    public bool Enabled=>saved?.Enabled==true;
    public DeviceAccess? Offline=>saved==null?null:new DeviceAccess("",saved.Grants,grants=>Save(saved! with{Grants=grants}));
    internal DesktopIdentity? Identity=>saved?.Identity;

    public DevicePairing(string directory)
    {
        file=new(directory,"desktop.v1");
        saved=file.Read();
        relayFile=new(directory,"relay.v1");
        if(relayFile.Read() is {} settings)
            Relay=RelaySettings.Create(settings.Route.Server,settings.Token,settings);
    }
    void Save(SavedHost next)
    {
        var value=next.Grants.Length==0?null:next;
        file.Write(value);
        saved=value;
    }
    public void Pause()
    {
        // Explicit pause invalidates outstanding invitations. Ordinary shutdown does not.
        if(saved!=null)Save(saved with{Enabled=false,Grants=saved.Grants.Where(g=>g.Session!="").ToArray()});
    }
    internal DeviceAccess Attach(string address,ConnectionInfo access)
    {
        var identity=access.Identity??throw new IOException("Обновите службу подключения устройств.");
        var host=new SavedHost(identity,address,true,saved?.Grants??[]);
        if(saved!=null)Save(host);
        return new DeviceAccess(access.Control,host.Grants,grants=>Save(host with{Grants=grants}));
    }
}
