using System.Text.RegularExpressions;
using static VibeCoder.MainWindow;

namespace VibeCoder;

internal static partial class GitOperations
{
    internal record Branch(string Local,string Head,string Remote,string Upstream,string PushRemote,string[] Servers,bool CheckedOut);

    internal static async Task<Branch> Current(string folder,CancellationToken cancel,string? local=null)
    {
        var servers=(await GitRead(folder,cancel,"remote")).Split(['\r','\n'],StringSplitOptions.RemoveEmptyEntries);
        if(servers.Length==0)throw new IOException("В репозитории нет удалённых серверов.");
        var refs=await GitRead(folder,cancel,"for-each-ref",
            "--format=%(HEAD)%00%(refname:strip=2)%00%(objectname)%00%(upstream:remotename)%00%(upstream:remoteref)%00%(push:remotename)","refs/heads");
        var current=refs.Split('\n').Select(s=>s.TrimEnd('\r').Split('\0'))
            .FirstOrDefault(f=>f.Length==6&&(local==null?f[0]=="*":f[1]==local));
        if(current is not {Length:6})throw new IOException("Выберите локальную ветку с коммитами.");
        string upstream=current[4].StartsWith("refs/heads/")?current[4][11..]:current[1];
        return new(current[1],current[2],current[3],upstream,current[5],servers,current[0]=="*");
    }

    internal static async Task Transfer(string folder,Branch branch,bool push,string server,string target,bool track,CancellationToken cancel)
    {
        var now=await Current(folder,cancel,branch.Local);
        if(now.CheckedOut!=branch.CheckedOut||now.Head!=branch.Head)
            throw new IOException("Текущая ветка или её последний коммит изменились. Проверьте ветку и повторите операцию.");
        if(!now.Servers.Contains(server))throw new IOException("Удалённый сервер больше не настроен.");
        var destination="refs/heads/"+target;
        if(target.Length==0||target.StartsWith('-'))throw new IOException("Укажите имя удалённой ветки.");
        try{await GitRead(folder,cancel,"check-ref-format",destination);}
        catch(IOException){throw new IOException("Недопустимое имя удалённой ветки.");}
        if(push)
        {
            var args=new List<string>{"push","--porcelain","--no-force","--no-follow-tags"};
            if(track)args.Add("--set-upstream");
            args.AddRange(["--",server,"refs/heads/"+branch.Local+":"+destination]);
            await GitRead(folder,cancel,args.ToArray());
        }
        else if(branch.CheckedOut)await GitRead(folder,cancel,"pull","--ff-only","--no-rebase","--no-autostash","--",server,destination);
        else await GitRead(folder,cancel,"fetch","--no-tags","--",server,destination+":refs/heads/"+branch.Local);
    }

    internal static async Task<string> RemoteAddress(string root,string server,CancellationToken cancel)=>
        (await GitRead(root,cancel,"remote","get-url","--",server)).TrimEnd('\r','\n');

    internal static async Task FetchOne(string root,string server,CancellationToken cancel,bool background=false)
    {
        await RemoteAddress(root,server,cancel);
        if(background)await GitRead(root,cancel,"-c","credential.interactive=false","fetch","--",server);
        else await GitRead(root,cancel,"fetch","--",server);
    }

    internal static async Task SetRemote(string root,string? previous,string name,string address,string oldAddress,CancellationToken cancel)
    {
        if(string.IsNullOrWhiteSpace(name)||name.StartsWith('-')||name.Contains('/')||string.IsNullOrWhiteSpace(address)||
            address.StartsWith('-')||address.Contains('\n')||address.Contains('\r'))
            throw new IOException("Проверьте имя и адрес сервера.");
        if(previous==null){await GitRead(root,cancel,"remote","add","--",name,address);return;}
        if(await RemoteAddress(root,previous,cancel)!=oldAddress)throw new IOException("Адрес сервера изменился. Обновите дерево.");
        if(name!=previous)await GitRead(root,cancel,"remote","rename","--",previous,name);
        if(address!=oldAddress)await GitRead(root,cancel,"remote","set-url","--",name,address);
    }

    internal static async Task Fetch(string folder,CancellationToken cancel)
    {
        if(string.IsNullOrWhiteSpace(await GitRead(folder,cancel,"remote")))
            throw new IOException("В репозитории нет удалённых серверов.");
        await GitRead(folder,cancel,"fetch","--all");
    }

    internal static async Task CreateTag(string root,string name,string message,string revision,CancellationToken cancel)
    {
        if(name.Length==0||name.StartsWith('-'))throw new IOException("Введите имя тега.");
        var args=new List<string>{"tag"};
        if(message!="")args.AddRange(["-a","-m",message]);
        args.AddRange(["--",name,revision]);
        await GitRead(root,cancel,args.ToArray());
    }

    static string ModulePath(string root,string path)
    {
        var relative=Path.GetRelativePath(root,Path.GetFullPath(path,root)).Replace('\\','/');
        if(Path.IsPathRooted(relative)||relative is "." or ".."||relative.StartsWith("../")||
            relative.Split('/').Contains(".git",StringComparer.OrdinalIgnoreCase))
            throw new IOException("Выберите отдельную папку внутри рабочего дерева.");
        return relative;
    }

    internal static async Task AddModule(string root,string address,string path,CancellationToken cancel)
    {
        if(address.Length==0||address.StartsWith('-')||path.Length==0)throw new IOException("Укажите адрес и папку подмодуля.");
        await GitRead(root,cancel,"submodule","add","--",address,ModulePath(root,path));
    }

    internal static async Task UpdateModules(string root,string? module,CancellationToken cancel)
    {
        List<string> args=["--literal-pathspecs","submodule","update","--init","--recursive","--checkout","--"];
        if(module!=null)args.Add(ModulePath(root,module));
        await GitRead(root,cancel,args.ToArray());
    }

    internal static async Task<bool> Stash(string folder,string message,bool untracked,CancellationToken cancel)
    {
        var args=new List<string>{"stash","push"};
        if(untracked)args.Add("--include-untracked");
        if(!string.IsNullOrWhiteSpace(message))args.AddRange(["--message",message.Trim()]);
        var before=await GitRead(folder,cancel,"stash","list","-1","--format=%H");
        await GitRead(folder,cancel,args.ToArray());
        return before!=await GitRead(folder,cancel,"stash","list","-1","--format=%H");
    }

    internal static Task Apply(string folder,GitTarget stash,CancellationToken cancel)=>
        GitRead(folder,cancel,"stash","apply",stash.Revision);

    internal static string Error(Exception ex)
    {
        var message=Regex.Replace(ex.Message.Trim(),@"(?i)(https?|ssh|git)://[^\s'""<>]+","[сервер]");
        return message.Length==0?"Git не завершил операцию. Проверьте состояние репозитория.":message;
    }
}
