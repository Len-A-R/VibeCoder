using static VibeCoder.MainWindow;

namespace VibeCoder;

internal static partial class GitOperations
{
    internal static async Task RequireHead(string root,string branch,string head,CancellationToken token)
    {
        if((await GitRead(root,token,"branch","--show-current")).TrimEnd()!=branch||
            (await GitRead(root,token,"rev-parse","HEAD")).TrimEnd()!=head)
            throw new IOException("Текущая ветка или коммит изменились. Обновите дерево и повторите операцию.");
    }

    static async Task CheckBranch(string root,string name,CancellationToken token)
    {
        if(name.Length==0||name.StartsWith('-')||name=="HEAD")throw new IOException("Недопустимое имя ветки.");
        try{await GitRead(root,token,"check-ref-format","refs/heads/"+name);}
        catch(IOException){throw new IOException("Проверьте имя ветки.");}
    }

    internal static async Task CreateBranch(string root,string name,string source,bool checkout,bool track,CancellationToken token)
    {
        await CheckBranch(root,name,token);
        var mode=track?"--track":"--no-track";
        if(checkout)await GitRead(root,token,"switch",mode,"-c",name,source);
        else await GitRead(root,token,"branch",mode,"--",name,source);
    }
    internal static async Task Checkout(string root,string name,CancellationToken token)
    {
        await CheckBranch(root,name,token);
        await GitRead(root,token,"switch","--no-guess","--",name);
    }
    internal static async Task Worktree(string root,string path,GitTarget source,string? local,CancellationToken token)
    {
        if(!Path.IsPathFullyQualified(path))throw new IOException("Укажите полный путь к новой рабочей папке.");
        path=Path.GetFullPath(path);
        if(File.Exists(path)||Directory.Exists(path)&&Directory.EnumerateFileSystemEntries(path).Any())
            throw new IOException("Выберите новую или пустую папку.");
        if(local==null)await GitRead(root,token,"worktree","add","--",path,source.Name);
        else
        {
            await CheckBranch(root,local,token);
            await GitRead(root,token,"worktree","add","--track","-b",local,"--",path,source.Revision);
        }
    }

    internal static async Task FastForward(string root,string local,string upstream,bool active,CancellationToken token)
    {
        if(active)await GitRead(root,token,"merge","--no-edit","--ff-only","--",upstream);
        else await GitRead(root,token,"fetch","--no-write-fetch-head","--no-tags","--",".",upstream+":refs/heads/"+local);
    }
    internal static async Task RenameBranch(string root,string previous,string name,CancellationToken token)
    {
        await CheckBranch(root,name,token);
        await GitRead(root,token,"branch","-m","--",previous,name);
    }
    internal static Task<string> Track(string root,string local,string? upstream,CancellationToken token)=>
        GitRead(root,token,"branch",upstream==null?"--unset-upstream":"--set-upstream-to="+upstream,"--",local);

    internal static async Task DeleteBranch(string root,string name,string? remote,CancellationToken token)
    {
        if(remote==null)await GitRead(root,token,"branch","-d","--",name);
        else
        {
            await RemoteAddress(root,remote,token);
            await GitRead(root,token,"push","--porcelain","--delete","--",remote,"refs/heads/"+name);
        }
    }
}
