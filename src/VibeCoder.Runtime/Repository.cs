using System.Security.Cryptography;
using System.Text;
using static VibeCoder.GitClient;

namespace VibeCoder.Runtime;

// All mutations are typed, operate on the selected worktree and require the version displayed by the client.
public static class Repository
{
    static readonly SemaphoreSlim writes=new(1,1);
    public static bool Handles(string action)=>action is "git" or "diff" or "change" or "resolve" or "history" or "commit-files" or "commit-diff";
    static string Version(string root,GitStatus status)
    {
        string input=string.Join('\0',root,status.Branch,status.Head,status.Index,status.Tracking,status.Merge?.Parents,status.Merge?.Text,
            string.Join('\0',status.Changes.Select(x=>$"{x.Group}:{x.Code}:{x.Path}")));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(input)));
    }
    static string[] Lines(string value)=>value.Split(['\r','\n'],StringSplitOptions.RemoveEmptyEntries);

    static Revision Project(GitCommit c)=>new(c.ShortHash,c.Author,c.Subject,c.Labels.Details,c.Time,c.Hash,c.Lane,c.Color,c.Parents,
        c.Lines.Select(l=>new Edge(l.From,l.To,l.Color,l.FromCommit)).ToArray(),c.FromAbove,c.Labels.Remote);
    public static async Task<Reply> Execute(string folder,Request request,bool write,CancellationToken cancel)
    {
        bool mutation=request.Action=="change";
        if(mutation&&(!write||!request.Accept))return new(Error:"Изменения Git требуют разрешения и подтверждения.");
        if(!Path.Exists(Path.Combine(folder,".git")))return new(Error:"Откройте корневую папку репозитория Git.");
        if(mutation&&!await writes.WaitAsync(0,cancel))return new(Error:"Операция Git уже выполняется.");
        try
        {
            if(request.Action=="history")
            {
                string query=request.Text.Trim();
                if(query.Length is 0 or >256)return new(Error:"Введите до 256 символов для поиска.");
                var matches=(await GitHistory.Read(folder,null,0,cancel,true)).Where(c=>c.Matches(query)||
                    c.Time.ToString("g").Contains(query,StringComparison.OrdinalIgnoreCase)).Take(501);
                return new(Revisions:matches.Select(Project).ToArray());
            }
            var status=await ReadGitStatus(folder,cancel);
            var checkout=status.Head!=""&&(mutation||request.Action=="git")?await GitCheckout.Read(folder,cancel):null;
            if(checkout?.Operation=="merge")status=status with{Merge=ReadMergeMessage(checkout.GitDir)};
            string version=Version(folder,status);
            if(request.Action=="git"&&request.Version==version)return new();
            var git=request.Git;
            string context="-U"+Math.Clamp(git?.Context??5,0,100);
            if(mutation)
            {
                if(git==null||git.Value==null||git.Path==null||git.Hash==null||git.Version!=version||status.Truncated)
                    return new(Error:"Список изменений устарел или неполон. Обновите Git.");
                await Apply(folder,status,git,cancel);
                return new(Id:"done");
            }
            if(request.Action is "commit-files" or "commit-diff")
            {
                var hash=request.Id;
                if(hash.Length is not (40 or 64)||!hash.All(Uri.IsHexDigit))return new(Error:"Укажите полный SHA.");
                var details=await GitHistory.Details(folder,hash,cancel);
                if(request.Action=="commit-files")
                    return new(Changes:details.Files.Select(f=>new Change(f.Code,f.Path)).ToArray(),Live:details.Message);
                if(!details.Files.Any(f=>f.Path==request.Text))return new(Error:"Нет такого изменения.");
                return new(Diff:await GitRead(folder,cancel,"show","--format=","--root","--diff-merges=first-parent",
                    "--no-show-signature","--no-color","--no-textconv","--no-ext-diff","--no-renames",context,hash,"--",":(top,literal)"+request.Text));
            }
            if(request.Action is "diff" or "resolve")
            {
                var file=status.Changes.FirstOrDefault(c=>c.Path==request.Text&&c.Group.ToString()==request.Title);
                if(file==null)return new(Error:"Обновите список изменений.");
                if(request.Action=="resolve")
                {
                    if(!write||file.Group!=GitGroup.Conflict)return new(Error:"Нет доступа к разрешению конфликта.");
                    var merge=await GitMerge.Open(folder,file.Path,cancel);
                    var encoding=GitEncoding.All.FirstOrDefault(e=>e.Label==git?.Encoding)??GitEncoding.All[0];
                    MergeDocument doc;
                    try{doc=merge.Decode(encoding);}
                    catch(DecoderFallbackException) when(git==null){encoding=GitEncoding.All[1];doc=merge.Decode(encoding);}
                    var blocks=doc.Blocks.Select(b=>new MergePart(b.Ours,b.Theirs,doc.Result.Substring(b.Start,b.Length),
                        1+doc.Result.AsSpan(0,b.Start).Count('\n'))).ToArray();
                    return new(Conflict:new(merge.Fingerprint,encoding.Label,doc.LeftDeleted,doc.RightDeleted,blocks,doc.Result,
                        doc.Blocks.Select(b=>b.Start).ToArray(),doc.Blocks.Select(b=>b.Length).ToArray()));
                }
                List<string> args=["diff","--no-textconv","--no-ext-diff","--no-color",context];
                if(file.Group==GitGroup.Untracked)
                {
                    if(!Results.InDirectory(Path.GetFullPath(file.Path,folder),folder))return new(Error:"Ссылки на внешние файлы недоступны.");
                    args.AddRange(["--no-index","--","/dev/null",file.Path]);
                }
                else
                {
                    if(file.Group==GitGroup.Staged)args.Add("--cached");
                    if(file.Group==GitGroup.Conflict)args.Add("--ours");
                    args.Add("--");
                    if(file.From!=null)args.Add(":(top,literal)"+file.From);
                    args.Add(":(top,literal)"+file.Path);
                }
                return new(Diff:await GitRun(folder,cancel,null,file.Group==GitGroup.Untracked,args.ToArray()));
            }
            var history=await GitHistory.Read(folder,null,0,cancel);
            var lanes=new GitLanes();
            foreach(var item in history)lanes.Add(item);
            var local=Lines(await GitRead(folder,cancel,"branch","--format=%(refname:strip=2)"));
            var remote=Lines(await GitRead(folder,cancel,"branch","-r","--format=%(refname:strip=2)"));
            var tags=Lines(await GitRead(folder,cancel,"tag","--list"));
            var stashes=Lines(await GitRead(folder,cancel,"stash","list","--format=%H %gs"));
            var servers=Lines(await GitRead(folder,cancel,"remote"));
            string operation=checkout?.Operation??"";
            return new(Branch:status.Branch,Changes:status.Changes.Select(f=>new Change(f.Group.ToString(),f.Path)).ToArray(),
                Revisions:history.Take(GitHistory.Batch).Select(Project).ToArray(),Repo:new(version,local,remote,tags,stashes,servers,write&&!status.Truncated,status.Tracking,operation,write?status.Merge?.Text??"":""));
        }
        catch(Exception ex) when(ex is IOException or ArgumentException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {return new(Error:GitOperations.Error(ex).Short(500));}
        finally{if(mutation)writes.Release();}
    }

    static async Task Apply(string root,GitStatus status,GitAction action,CancellationToken cancel)
    {
        var file=status.Changes.SingleOrDefault(f=>f.Path==action.Path&&f.Group.ToString()==action.Group);
        var value=action.Value.Trim();
        if(value.Contains('\0'))throw new IOException("Недопустимый параметр.");
        if(action.Action=="resolve"&&file?.Group==GitGroup.Conflict)
        {
            var merge=await GitMerge.Open(root,file.Path,cancel);
            if(merge.Fingerprint!=action.Hash)throw new IOException("Конфликт уже изменён. Откройте его заново.");
            var encoding=GitEncoding.All.SingleOrDefault(e=>e.Label==action.Encoding)??throw new IOException("Неизвестная кодировка.");
            var doc=merge.Decode(encoding);
            if(action.Decisions==null||action.Decisions.Length!=doc.Blocks.Count)throw new IOException("Проверьте все блоки.");
            for(int i=0;i<action.Decisions.Length;i++)
            {
                var part=doc.Blocks[i];
                var decision=action.Decisions[i];
                if(decision==null)throw new IOException("Не все блоки проверены.");
                if(decision=="delete"&&(doc.LeftDeleted||doc.RightDeleted))doc.Choose(i,doc.LeftDeleted?MergeChoice.Ours:MergeChoice.Theirs);
                else if(decision.StartsWith("text:",StringComparison.Ordinal))
                {
                    doc.Edit(part.Start,part.Length,decision[5..].ReplaceLineEndings("\r\n"),i);
                    doc.Choose(i,MergeChoice.Manual);
                }
                else throw new IOException("Выберите решение для каждого блока.");
            }
            await merge.Save(doc,cancel);return;
        }
        if(action.Action is "stage" or "unstage"&&file!=null&&file.Group!=GitGroup.Conflict)
        {
            bool undo=action.Action=="unstage";
            if(undo!=(file.Group==GitGroup.Staged))throw new IOException("Файл переместился. Обновите список.");
            var paths=file.Code=='R'&&file.From!=null?new[]{file.From,file.Path}:[file.Path];
            await GitRun(root,cancel,string.Join('\0',paths)+"\0",false,"--literal-pathspecs",undo?"reset":"add",
                undo?"-q":"-A","--pathspec-from-file=-","--pathspec-file-nul");return;
        }
        var state=status.Head==""?null:await GitCheckout.Read(root,cancel);
        if(action.Action=="commit")
        {
            if(value.Length==0||value.Length>8000||status.Changes.Any(f=>f.Group==GitGroup.Conflict)||
                !status.Changes.Any(f=>f.Group==GitGroup.Staged)&&state?.Operation!="merge")
                throw new IOException("Проверьте заголовок, индекс и оставшиеся конфликты.");
            if(state?.Operation is not (null or "merge"))throw new IOException("Сначала завершите начатую операцию.");
            if(state?.Operation=="merge")
                await GitRun(root,cancel,value+"\n",false,"commit","--cleanup=strip","-F","-");
            else await GitRun(root,cancel,value+"\n",false,"commit","-F","-");
            return;
        }
        if(action.Action=="fetch"){await GitOperations.Fetch(root,cancel);return;}
        if(state==null)throw new IOException("В репозитории пока нет коммитов.");
        if(action.Action=="continue"&&state.Operation is "rebase" or "cherry-pick" or "revert")
        {
            if(status.Changes.Any(f=>f.Group==GitGroup.Conflict))throw new IOException("Остались конфликты.");
            await GitRead(root,cancel,"-c","core.editor=true",state.Operation,"--continue");return;
        }
        if(state.Operation!=null)throw new IOException("Завершите начатую операцию Git.");
        var revision=action.Hash==""?status.Head:action.Hash;
        if(revision.Length is not (40 or 64)||!revision.All(Uri.IsHexDigit))throw new IOException("Ожидается SHA коммита.");
        switch(action.Action)
        {
            case "pull":case "push":
                var branch=await GitOperations.Current(root,cancel);
                if(branch.Remote==""||branch.Upstream=="")throw new IOException("Нет отслеживаемой удалённой ветки.");
                await GitOperations.Transfer(root,branch,action.Action=="push",branch.Remote,branch.Upstream,false,cancel);break;
            case "branch":await GitOperations.CreateBranch(root,value,revision,false,false,cancel);break;
            case "tag":await GitOperations.CreateTag(root,value,"",revision,cancel);break;
            case "switch":await GitOperations.Checkout(root,value,cancel);break;
            case "merge":
                if(!Lines(await GitRead(root,cancel,"branch","--format=%(refname:strip=2)")).Contains(value))
                    throw new IOException("Выберите локальную ветку.");
                await GitRead(root,cancel,"merge","--no-edit","--","refs/heads/"+value);break;
            case "stash":await GitOperations.Stash(root,value,false,cancel);break;
            case "apply":
                if(!Lines(await GitRead(root,cancel,"stash","list","--format=%H")).Contains(revision))
                    throw new IOException("Запись Stash не найдена.");
                await GitOperations.Apply(root,new GitTarget("stash",revision),cancel);break;
            case "cherry-pick":case "revert":
                var details=(await GitHistory.Read(root,new GitTarget(revision,revision),0,cancel)).First();
                if(details.IsMerge)throw new IOException("Для слияния укажите родителя в клиенте Windows.");
                await GitOperations.ApplyCommit(root,state,details,action.Action=="revert",0,cancel);break;
            default:throw new IOException("Операция Git не поддерживается.");
        }
    }
}
