using System.Diagnostics;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace VibeCoder;

internal sealed record GitIdentity(string Name="",string Email="",string Account="")
{
    internal void Validate()
    {
        if((Name=="")!=(Email=="")||Name.IndexOfAny(['<','>','\r','\n'])>=0||
            Email!=""&&!Regex.IsMatch(Email,@"^[^\s<>@]+@[^\s<>@]+$"))
            throw new IOException("Укажите имя и почту автора вместе или очистите оба поля.");
    }
}

internal enum GitTls { Default, Windows, Pem }

internal sealed record GitAccount(string Id,string Label,string Server,string Login,bool Ssh=false,bool Manager=true,
    GitTls Tls=GitTls.Default,string Ca="",string Certificate="",string PrivateKey="")
{
    public override string ToString()=>Label;
    internal void Validate()
    {
        if(Label==""||Server==""||Login.Any(char.IsControl))throw new IOException("Укажите имя профиля и сервер.");
        if(Ssh)
        {
            if(Uri.CheckHostName(Server)==UriHostNameType.Unknown||!Regex.IsMatch(Server,@"^[a-zA-Z0-9._-]+$")||
                !Regex.IsMatch(Login,@"^[a-zA-Z0-9._-]+$"))
                throw new IOException("Для SSH укажите имя узла без протокола и имя пользователя.");
            if(PrivateKey.IndexOfAny(['%','$','"','\r','\n'])>=0)throw new IOException("Недопустимый путь к ключу SSH.");
            GitConfig.RequireFile(PrivateKey,"Закрытый ключ SSH");
            return;
        }
        if(!Uri.TryCreate(Server,UriKind.Absolute,out var uri)||uri.Scheme!="https"||uri.UserInfo!=""||
            uri.Fragment!=""||uri.Query!=""||uri.AbsolutePath!="/"||Server.Any(char.IsWhiteSpace)||Server.Contains('*'))
            throw new IOException("Укажите адрес HTTPS без логина, пароля и пути, например https://git.example.org.");
        if(Tls==GitTls.Pem)
        {
            GitConfig.RequireFile(Ca,"Файл доверенных сертификатов",true);
            if(Ca!="")
            {
                var certificates=new X509Certificate2Collection();
                try
                {
                    certificates.ImportFromPemFile(Ca);
                    if(certificates.Count==0)throw new IOException("В PEM-файле нет сертификатов.");
                }
                finally{foreach(var certificate in certificates)certificate.Dispose();}
            }
            if((Certificate=="")!=(PrivateKey==""))throw new IOException("Укажите клиентский сертификат и ключ вместе.");
            GitConfig.RequireFile(Certificate,"Сертификат клиента");
            GitConfig.RequireFile(PrivateKey,"Ключ клиента");
        }
    }

    internal void Apply(ProcessStartInfo info,Action<string,string> set)
    {
        if(Ssh)
        {
            // Restrict the key and login to the configured host, even for fetch --all.
            var config=$"Host {Server}\n  User {Login}\n";
            if(PrivateKey!="")config+="  IdentitiesOnly yes\n  IdentityFile \""+PrivateKey.Replace('\\','/')+"\"\n";
            config+="Host *\n  Include ~/.ssh/config\n";
            var path=Path.Combine(Platform.DataDirectory,"ssh-"+Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(config)))+".conf");
            lock(sshLock)
            {
                if(!File.Exists(path)||File.ReadAllText(path)!=config)File.WriteAllText(path,config);
            }
            info.Environment["GIT_SSH_COMMAND"]="ssh -F "+GitConfig.Quote(path.Replace('\\','/'));
            info.Environment["GIT_SSH_VARIANT"]="ssh";
            return;
        }
        var site=new Uri(Server).GetLeftPart(UriPartial.Authority);
        if(Login!="")set($"credential.{site}.username",Login);
        if(Manager)
        {
            set($"credential.{site}.helper","");
            set($"credential.{site}.helper","manager");
            info.Environment["GCM_GUI_PROMPT"]="1";
        }
        info.Environment.Remove("GIT_SSL_NO_VERIFY");
        set($"http.{site}.sslVerify","true");
        if(Tls==GitTls.Default)return;
        set("http.sslBackend",Tls==GitTls.Windows?"schannel":"openssl");
        if(Tls==GitTls.Windows)
        {
            set("http.schannelUseSSLCAInfo","false");
            return;
        }
        if(Ca!="")set($"http.{site}.sslCAInfo",Ca);
        if(Certificate!="")
        {
            set($"http.{site}.sslCert",Certificate);
            set($"http.{site}.sslKey",PrivateKey);
        }
    }
    static readonly object sshLock=new();
}

internal sealed record GitConfig
{
    internal const string Key="git/preferences";
    internal static volatile GitConfig Current=new();
    public string Executable {get;init;}="";
    public GitIdentity Default {get;init;}=new();
    public Dictionary<string,GitIdentity> Repositories {get;init;}=[];
    public List<GitAccount> Accounts {get;init;}=[];
    public string InitialBranch {get;init;}="main";
    public GitTool Diff {get;init;}=new();
    public GitTool Merge {get;init;}=new();
    internal static string RootKey(string root)
    {
        var path=Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        return OperatingSystem.IsWindows()?path.ToUpperInvariant():path;
    }
    internal static string Quote(string value)=>"'"+value.Replace("'","'\\''")+"'";
    internal static void RequireFile(string path,string label,bool required=false)
    {
        if(!required&&path=="")return;
        if(!Path.IsPathFullyQualified(path)||!File.Exists(path))throw new IOException(label+" — файл не найден.");
    }
    internal static GitConfig Load(Store db)
    {
        try{return JsonSerializer.Deserialize<GitConfig>(db.Get(Key)??"{}")??new();}
        catch(JsonException){return new();}
    }
    internal void Save(Store db)
    {
        db.Set(Key,JsonSerializer.Serialize(this));
        Current=this;
    }
    internal static IEnumerable<string> Installations()
    {
        if(!OperatingSystem.IsWindows())return (Environment.GetEnvironmentVariable("PATH")??"").Split(Path.PathSeparator)
            .Where(Path.IsPathFullyQualified).Select(p=>Path.Combine(p,"git")).Where(File.Exists).Distinct(StringComparer.Ordinal);
        var dirs=(Environment.GetEnvironmentVariable("PATH")??"").Split(Path.PathSeparator).Select(p=>p.Trim().Trim('"'))
            .Concat(new[]{Environment.SpecialFolder.ProgramFiles,Environment.SpecialFolder.ProgramFilesX86,Environment.SpecialFolder.LocalApplicationData}
                .SelectMany(f=>new[]{"Git","Programs/Git"}.Select(p=>Path.Combine(Environment.GetFolderPath(f),p,"cmd"))));
        return dirs.Where(Path.IsPathFullyQualified).Select(p=>Path.Combine(p,"git.exe"))
            .Where(File.Exists).Distinct(StringComparer.OrdinalIgnoreCase);
    }
    static Lazy<string?> Automatic=new(()=>Installations().FirstOrDefault());
    internal static void RefreshInstallations()=>Automatic=new(()=>Installations().FirstOrDefault());
    internal string Program=>Executable!=""?Executable:Automatic.Value??
        throw new IOException("Git не найден. Укажите путь к Git в параметрах Git.");
    internal GitIdentity For(string folder)
    {
        if(Repositories.Count==0)return Default;
        for(var dir=new DirectoryInfo(folder);dir!=null;dir=dir.Parent)
        {
            if(Repositories.TryGetValue(RootKey(dir.FullName),out var local))
                return new(local.Name==""?Default.Name:local.Name,local.Email==""?Default.Email:local.Email,
                    local.Account==""?Default.Account:local.Account);
            if(Path.Exists(Path.Combine(dir.FullName,".git")))break;
        }
        return Default;
    }
    internal void Apply(ProcessStartInfo info)
    {
        void Set(string key,string value){info.ArgumentList.Add("-c");info.ArgumentList.Add(key+"="+value);}
        var identity=For(info.WorkingDirectory);
        if(identity.Name!="")
        {
            Set("user.name",identity.Name);Set("user.email",identity.Email);
            foreach(string role in new[]{"AUTHOR","COMMITTER"})
            {
                Set(role.ToLowerInvariant()+".name",identity.Name);
                Set(role.ToLowerInvariant()+".email",identity.Email);
                info.Environment.Remove("GIT_"+role+"_NAME");
                info.Environment.Remove("GIT_"+role+"_EMAIL");
            }
        }
        Accounts.FirstOrDefault(x=>x.Id==identity.Account)?.Apply(info,Set);
    }
    internal GitConfig WithAccount(string id)=>this with {Default=Default with {Account=id},Repositories=[]};
    internal async Task<string> Verify(CancellationToken cancel)
    {
        RequireFile(Executable,"Git");
        if(Executable!=""&&!Path.GetFileName(Executable).Equals(OperatingSystem.IsWindows()?"git.exe":"git",StringComparison.OrdinalIgnoreCase))
            throw new IOException("Выберите исполняемый файл Git.");
        var version=(await GitClient.GitWith(this,Platform.DataDirectory,cancel,"--version")).Trim();
        if(!version.StartsWith("git version "))throw new IOException("Не удалось определить версию Git.");
        return version;
    }
}
