using FluentFTP;
using System.ComponentModel;
using System.Net;
using System.Runtime.InteropServices;

namespace VibeCoder;

// Credentials only live in the tabs that use the connection. Paths, history and UI
// labels never contain the password.
internal sealed class FtpSite(string host,int port,bool tls,NetworkCredential credentials)
{
    internal string Address=>$"{(tls?"ftps":"ftp")}://{(host.Contains(':')?"["+host+"]":host)}"+(port==21?"":":"+port);
    public override string ToString()=>Address;
    internal AsyncFtpClient Client()=>new(host,credentials,port,new FtpConfig{
        EncryptionMode=tls?FtpEncryptionMode.Explicit:FtpEncryptionMode.None,
        DataConnectionEncryption=tls,DataConnectionType=FtpDataConnectionType.AutoPassive,
        ConnectTimeout=12000,ReadTimeout=30000,DataConnectionConnectTimeout=12000,DataConnectionReadTimeout=30000});
}

internal sealed record FileLocation(string Path,FtpSite? Site=null)
{
    internal string Address=>Site==null?Path:Site.Address+Path;
    internal bool IsServer=>Site==null&&Path.StartsWith(@"\\")&&!Path[2..].Contains('\\');
    internal bool Network=>Site!=null||Path.StartsWith(@"\\");
    internal string Name=>Site!=null?(Path=="/"?Site.Address:Path[(Path.LastIndexOf('/')+1)..]):
        IsServer?Path:System.IO.Path.GetFileName(Path.TrimEnd('\\')) is {Length:>0} name?name:Path;
    internal FileLocation? Parent
    {
        get
        {
            if(Site!=null)return Path=="/"?null:new(Path[..Math.Max(1,Path.LastIndexOf('/'))],Site);
            if(IsServer)return null;
            var up=System.IO.Path.GetDirectoryName(Path);
            if(!string.IsNullOrEmpty(up))return Local(up);
            if(Network)return new(Path[..Path.IndexOf('\\',2)]);
            return null;
        }
    }

    internal static FileLocation Local(string raw)
    {
        if(!OperatingSystem.IsWindows())
        {
            if(!System.IO.Path.IsPathFullyQualified(raw))throw new IOException("Введите полный путь.");
            return new(System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(raw)));
        }
        var path=raw.Trim().Replace('/','\\');
        if(path.StartsWith(@"\\?\")||path.StartsWith(@"\\.\")||path.Any(char.IsControl))
            throw new IOException("Недопустимый путь.");
        if(path.TrimEnd('\\').Length==0)throw new IOException("Введите полный путь.");
        if(path.StartsWith(@"\\")&&!path.TrimEnd('\\')[2..].Contains('\\'))
        {
            var server=path.TrimEnd('\\');
            if(server.Length<3||server[2..].IndexOfAny(System.IO.Path.GetInvalidFileNameChars())>=0)
                throw new IOException("Укажите имя сетевого компьютера.");
            return new(server);
        }
        if(!System.IO.Path.IsPathFullyQualified(path))throw new IOException("Введите полный путь к каталогу.");
        return new(System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(path)));
    }
    internal static FileLocation Connect(string address,string user,string password)
    {
        if(!Uri.TryCreate(address,UriKind.Absolute,out var url)||url.Scheme is not ("ftp" or "ftps")||
           url.Host==""||url.UserInfo!=""||url.Query!=""||url.Fragment!=""||url.Port==0)
            throw new IOException("Введите ftp://сервер[:порт]/папка без логина и пароля.");
        if(user.Any(char.IsControl)||password.Any(char.IsControl))throw new IOException("Проверьте учётные данные.");
        var site=new FtpSite(url.IdnHost,url.Port<0?21:url.Port,url.Scheme=="ftps",
            new NetworkCredential(user==""?"anonymous":user,password));
        var location=new FileLocation("/",site);
        foreach(var part in url.AbsolutePath.Split('/',StringSplitOptions.RemoveEmptyEntries))
            location=location.Child(Uri.UnescapeDataString(part));
        return location;
    }
    internal FileLocation Child(string name)
    {
        if(string.IsNullOrWhiteSpace(name)||name is "." or ".."||name.IndexOfAny(['/','\\'])>=0||name.Any(char.IsControl)||
           Site==null&&OperatingSystem.IsWindows()&&(name.IndexOfAny(System.IO.Path.GetInvalidFileNameChars())>=0||name.EndsWith(' ')||name.EndsWith('.')||
           System.Text.RegularExpressions.Regex.IsMatch(name,@"(?i)^(?:CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(?:\.|$)")))
            throw new IOException("Недопустимое имя файла или папки.");
        return new(Site==null?System.IO.Path.Combine(Path,name):Path.TrimEnd('/')+"/"+name,Site);
    }
    internal bool SameDrive(FileLocation other)=>Site==other.Site&&(Site!=null||
        string.Equals(System.IO.Path.GetPathRoot(Path),System.IO.Path.GetPathRoot(other.Path),StringComparison.OrdinalIgnoreCase));
    internal bool Contains(FileLocation other)
    {
        if(!string.Equals(Site?.Address,other.Site?.Address,StringComparison.OrdinalIgnoreCase))return false;
        char slash=Site==null?System.IO.Path.DirectorySeparatorChar:'/';
        return (other.Path.TrimEnd(slash)+slash).StartsWith(Path.TrimEnd(slash)+slash,
            Site==null&&OperatingSystem.IsWindows()?StringComparison.OrdinalIgnoreCase:StringComparison.Ordinal);
    }
}

internal sealed class FileMark:INotifyPropertyChanged
{
    public bool Marked {get;private set;}
    public string Symbol=>Marked?"✓  ":"";
    public event PropertyChangedEventHandler? PropertyChanged;
    internal void Set(bool value)
    {
        if(value==Marked)return;
        Marked=value;
        PropertyChanged?.Invoke(this,new(nameof(Marked)));
        PropertyChanged?.Invoke(this,new(nameof(Symbol)));
    }
}

internal sealed record FileRow(FileLocation Location,bool Directory,long Size,DateTime Modified,bool Link=false,bool Up=false)
{
    public string Name=>Up?"..":Location.Name;
    public FileMark Mark {get;}=new();
    public string Extension=>Directory?"":Path.GetExtension(Name).TrimStart('.');
    public string BriefName=>Directory?"["+Name+"]":Extension==""?Name:Path.GetFileNameWithoutExtension(Name);
    public string Length=>Directory?"":Size<0?"—":Size.ToString("N0");
    public string Date=>Modified==DateTime.MinValue?"":Modified.ToString("dd.MM.yyyy HH:mm");
#if WINDOWS
    public string Glyph=>Up?"\uE74A":Directory?"\uE8B7":Results.Format(Name) switch{
        "png" or "jpg" or "gif" or "bmp" or "webp" or "svg"=>"\uEB9F","pdf"=>"\uEA90",
        "mp4" or "webm"=>"\uE714","mp3" or "wav"=>"\uE8D6",_=>MainWindow.Syntax(Name)!=""?"\uE943":"\uE8A5"};
#endif
    public string Address=>Location.Address;
    public bool CanChange=>!Up&&!Link&&Location.Parent is {IsServer:false};
}

internal static class WindowsShare
{
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct Resource
    {
        internal int Scope,Type,Display,Usage;
        internal string? Local,Remote,Comment,Provider;
    }
    [DllImport("mpr.dll",CharSet=CharSet.Unicode)]
    static extern int WNetAddConnection2(ref Resource resource,string password,string user,int flags);
    internal static void Login(FileLocation location,string user,string password)
    {
        if(location.Site!=null||location.IsServer||!location.Network)throw new IOException("Укажите сетевую папку \\\\сервер\\ресурс.");
        var resource=new Resource{Type=1,Remote=Path.GetPathRoot(location.Path)!.TrimEnd('\\')};
        int error=WNetAddConnection2(ref resource,password,user,4);
        if(error!=0)throw new Win32Exception(error);
    }

    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct Share {internal string Name;internal uint Type;internal string? Remark;}
    [DllImport("Netapi32.dll",CharSet=CharSet.Unicode)]
    static extern int NetShareEnum(string server,int level,out IntPtr buffer,int size,out int count,out int total,ref int resume);
    [DllImport("Netapi32.dll")]
    static extern int NetApiBufferFree(IntPtr buffer);
    internal static List<FileRow> Shares(FileLocation server)
    {
        var rows=new List<FileRow>();
        int resume=0,rc;
        do
        {
            rc=NetShareEnum(server.Path,1,out var buffer,-1,out int count,out _,ref resume);
            try
            {
                if(rc is not (0 or 234))throw new Win32Exception(rc);
                for(int i=0;i<count;i++)
                {
                    var item=Marshal.PtrToStructure<Share>(buffer+i*Marshal.SizeOf<Share>());
                    if(item.Type==0&&!item.Name.EndsWith('$'))rows.Add(new(server.Child(item.Name),true,0,default));
                }
            }
            finally{if(buffer!=IntPtr.Zero)NetApiBufferFree(buffer);}
        }while(rc==234);
        return rows;
    }
}
