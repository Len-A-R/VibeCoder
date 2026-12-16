using System.Text.RegularExpressions;
using static VibeCoder.GitClient;

namespace VibeCoder;

internal static class GitSetup
{
    internal static string Source(string input)
    {
        input=input.Trim();
        if(input==""||input.StartsWith('-')||input.Any(char.IsControl))throw new IOException("Укажите источник клонирования.");
        if(Path.IsPathFullyQualified(input)&&Directory.Exists(input))return Path.GetFullPath(input);
        if(Regex.IsMatch(input,@"^(?:[\w.-]+@)?[\w.-]+:[^:/\\][^\r\n]*$")&&!input.Contains("::")&&!input.StartsWith("https:"))return input;
        if(Uri.TryCreate(input,UriKind.Absolute,out var url)&&url.Query==""&&url.Fragment=="")
        {
            if(url.Scheme=="file"&&Directory.Exists(url.LocalPath))return url.LocalPath;
            if(url.Scheme=="https"&&url.UserInfo==""&&url.Host!="")return url.AbsoluteUri;
            if(url.Scheme=="ssh"&&url.Host!=""&&Regex.IsMatch(url.UserInfo,@"^[\w.-]*$"))return url.AbsoluteUri;
        }
        throw new IOException("Введите HTTPS-адрес без пароля и токена, SSH-адрес или путь к локальному репозиторию.");
    }

    internal static string Target(string path,bool clone)
    {
        if(!Path.IsPathFullyQualified(path))throw new IOException("Укажите полный путь к папке.");
        path=Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        if(File.Exists(path)||Directory.GetParent(path)==null||Path.GetFileName(path).Equals(".git",StringComparison.OrdinalIgnoreCase))
            throw new IOException("Выберите отдельную рабочую папку.");
        if(Directory.Exists(path)&&clone&&Directory.EnumerateFileSystemEntries(path).Any())
            throw new IOException("Для клонирования нужна новая или пустая папка.");
        for(var dir=new DirectoryInfo(path);dir!=null;dir=dir.Parent)
        {
            if(dir.Name.Equals(".git",StringComparison.OrdinalIgnoreCase))
                throw new IOException("Выберите папку вне служебного каталога Git.");
            if(dir.FullName==path&&(Path.Exists(Path.Combine(path,".git"))||
                File.Exists(Path.Combine(path,"HEAD"))&&Directory.Exists(Path.Combine(path,"objects"))))
                throw new IOException("В папке уже есть репозиторий.");
        }
        return path;
    }

    internal static async Task CheckBranch(GitConfig config,string branch,CancellationToken cancel)
    {
        if(branch==""||branch=="HEAD"||branch.StartsWith('-'))throw new IOException("Проверьте имя ветки.");
        try{await GitWith(config,Platform.DataDirectory,cancel,"check-ref-format","refs/heads/"+branch);}
        catch(IOException){throw new IOException("Проверьте имя ветки.");}
    }

    internal static async Task Initialize(GitConfig config,string path,string branch,CancellationToken cancel)
    {
        path=Target(path,false);
        await CheckBranch(config,branch,cancel);
        await GitWith(config,Platform.DataDirectory,cancel,"init","--quiet","--initial-branch="+branch,"--",path);
    }

    internal static async Task Clone(GitConfig config,string input,string path,string branch,bool shallow,bool modules,CancellationToken cancel)
    {
        var source=Source(input);
        path=Target(path,true);
        List<string> args=["clone","--quiet","--no-hardlinks"];
        if(branch!="")
        {
            await CheckBranch(config,branch,cancel);
            args.AddRange(["--branch",branch]);
        }
        if(shallow)args.AddRange(["--depth","1","--no-local"]);
        if(modules)args.Add("--recurse-submodules");
        args.AddRange(["--",source,path]);
        await GitWith(config,Platform.DataDirectory,cancel,args.ToArray());
    }

    internal static async Task<string> Author(GitConfig config,string folder,CancellationToken cancel)
    {
        var value=await GitWith(config,folder,cancel,"var","GIT_AUTHOR_IDENT");
        var end=value.LastIndexOf('>');
        return end<0?value.Trim():value[..(end+1)];
    }

    internal static async Task TestConnection(GitConfig config,string input,CancellationToken cancel)
    {
        await GitWith(config,Platform.DataDirectory,cancel,"ls-remote","--symref","--",Source(input),"HEAD");
    }
}
