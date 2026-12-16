using static VibeCoder.MainWindow;

namespace VibeCoder;

internal sealed record GitCheckout(string Branch,string Head,string GitDir)
{
    internal string Name=>Branch==""?"HEAD":Branch;
    internal string? Operation
    {
        get
        {
            bool Exists(string name)=>Path.Exists(Path.Combine(GitDir,name));
            if(Exists("rebase-merge")||Exists("rebase-apply"))return "rebase";
            if(Exists("MERGE_HEAD"))return "merge";
            if(Exists("CHERRY_PICK_HEAD"))return "cherry-pick";
            if(Exists("REVERT_HEAD"))return "revert";
            return Exists("sequencer")?"sequencer":null;
        }
    }

    internal static async Task<GitCheckout> Read(string folder,CancellationToken cancel)
    {
        var branch=(await GitRead(folder,cancel,"branch","--show-current")).TrimEnd();
        var values=(await GitRead(folder,cancel,"rev-parse","--absolute-git-dir","HEAD")).TrimEnd().Split('\n');
        return new(branch,values[1].TrimEnd(),values[0].TrimEnd());
    }

    internal async Task Verify(string root,CancellationToken cancel,string? operation=null)
    {
        await GitOperations.RequireHead(root,Branch,Head,cancel);
        if(Operation!=operation)throw new IOException("Состояние Git изменилось. Обновите граф и проверьте незавершённые операции.");
    }
}

internal static partial class GitOperations
{
    internal enum ResetMode { Soft, Mixed, Hard }

    internal static async Task ResetTo(string root,GitCheckout state,string hash,ResetMode mode,CancellationToken cancel)
    {
        var flag=mode switch{ResetMode.Soft=>"--soft",ResetMode.Mixed=>"--mixed",ResetMode.Hard=>"--hard",
            _=>throw new ArgumentOutOfRangeException(nameof(mode))};
        await state.Verify(root,cancel);
        await GitRead(root,cancel,"reset",flag,hash,"--");
    }

    internal static async Task DetachAt(string root,GitCheckout state,string hash,CancellationToken cancel)
    {
        await state.Verify(root,cancel);
        await GitRead(root,cancel,"switch","--detach",hash);
    }

    internal static async Task ApplyCommit(string root,GitCheckout state,GitCommit commit,bool revert,int parent,CancellationToken cancel)
    {
        await state.Verify(root,cancel);
        List<string> args=[revert?"revert":"cherry-pick","--no-edit"];
        if(commit.IsMerge)
        {
            if(parent<1||parent>commit.Parents.Length)throw new IOException("Выберите основного родителя коммита слияния.");
            args.AddRange(["-m",parent.ToString()]);
        }
        args.Add(commit.Hash);
        await GitRead(root,cancel,args.ToArray());
    }

    internal static async Task FinishCommit(string root,GitCheckout state,string action,bool abort,CancellationToken cancel)
    {
        if(action is not ("cherry-pick" or "revert"))throw new ArgumentException(nameof(action));
        await state.Verify(root,cancel,action);
        await GitRead(root,cancel,"-c","core.editor=true",action,abort?"--abort":"--continue");
    }

    internal static async Task<string> RebaseBase(string root,GitCheckout state,GitCommit commit,bool include,CancellationToken cancel)
    {
        await state.Verify(root,cancel);
        if(state.Branch=="")throw new IOException("Для Rebase переключитесь на локальную ветку.");
        if((await GitRead(root,cancel,"merge-base",commit.Hash,state.Head)).Trim()!=commit.Hash)
            throw new IOException("Выбранный коммит не входит в историю текущей ветки.");
        if(!include)return commit.Hash;
        return commit.Parents.Length==0?"--root":commit.Parents[0];
    }

    internal static async Task SavePatch(string root,string hash,string path,CancellationToken cancel)
    {
        // Git writes the bytes directly. Console output is decoded and capped by GitProcess.
        var temp=Path.Combine(Path.GetDirectoryName(path)!,".vibecoder-"+Guid.NewGuid().ToString("N")+".tmp");
        try
        {
            await GitRead(root,cancel,"show","--format=email","--root","--diff-merges=first-parent","--binary",
                "--full-index","--no-show-signature","--no-ext-diff","--no-textconv","--no-color","--no-relative",
                "--src-prefix=a/","--dst-prefix=b/","--output="+temp,hash,"--");
            cancel.ThrowIfCancellationRequested();
            if(new FileInfo(temp).Length==0)throw new IOException("Не удалось создать патч.");
            File.Move(temp,path,true);
        }
        finally{if(File.Exists(temp))File.Delete(temp);}
    }

    internal static async Task<string> CommitInfo(string root,string hash,CancellationToken cancel)
    {
        var info=await GitRead(root,cancel,"show","-s","--no-show-signature","--no-notes",
            "--format=Commit: %H%nParents: %P%nAuthor: %an <%ae>%nDate: %aI%n%n%B",hash,"--");
        return info.TrimEnd();
    }
}
