namespace VibeCoder;

internal static partial class SelfTest
{
    static async Task CommitActionChecks(MainWindow w,CancellationToken cancel)
    {
        var root=Directory.CreateDirectory(Path.Combine(App.DataDir,"CommitActions")).FullName;
        Task<string> Git(params string[] args)=>MainWindow.GitRead(root,cancel,args);
        await Git("init","-q","-b","main");
        await Git("config","--local","user.name","Test Author");
        await Git("config","--local","user.email","test@example.test");
        await Git("config","--local","commit.gpgSign","false");
        await Git("config","--local","core.hooksPath",Path.Combine(root,"no-hooks"));
        var file=Path.Combine(root,"тест [1].txt");
        File.WriteAllText(file,"before\n");
        await Git("add","-A");await Git("commit","-qm","Начало");
        var first=await GitCheckout.Read(root,cancel);
        File.WriteAllText(file,"after\n");
        var bytes=new byte[1_100_000];new Random(17).NextBytes(bytes);bytes[0]=0;
        File.WriteAllBytes(Path.Combine(root,"asset.bin"),bytes);
        await Git("add","-A");await Git("commit","-qm","Обновить","-m","Тело коммита");
        var last=await GitCheckout.Read(root,cancel);
        var history=await GitHistory.Read(root,null,0,cancel);
        var change=history[0];var initial=history[1];
        Check(last.Branch=="main"&&last.Head==change.Hash&&last.Operation==null,"checkout state of active branch");
        Check(await GitOperations.RebaseBase(root,last,initial,true,cancel)=="--root"&&
            await GitOperations.RebaseBase(root,last,change,true,cancel)==initial.Hash&&
            await GitOperations.RebaseBase(root,last,initial,false,cancel)==initial.Hash,"interactive rebase boundaries");
        var info=await GitOperations.CommitInfo(root,change.Hash,cancel);
        Check(info.Contains(change.Hash)&&info.Contains(first.Head)&&info.Contains("Test Author")&&info.Contains("Тело коммита"),"copy full commit information");
        var patch=Path.Combine(App.DataDir,"файл [1].patch");
        await GitOperations.SavePatch(root,change.Hash,patch,cancel);
        Check(new FileInfo(patch).Length>1_000_000,"patch export preserves large binary changes");
        await GitOperations.CreateBranch(root,"snapshot",last.Head,false,false,cancel);
        await GitOperations.CreateTag(root,"base","",initial.Hash,cancel);
        Check((await Git("rev-parse","base")).Trim()==initial.Hash,"tag at selected revision");
        await GitOperations.ResetTo(root,last,initial.Hash,GitOperations.ResetMode.Soft,cancel);
        Check((await Git("diff","--cached","--name-only")).Contains("asset.bin")&&(await Git("diff","--name-only"))=="","soft reset preserves staged changes");
        bool stale=false;
        try{await GitOperations.ResetTo(root,last,initial.Hash,GitOperations.ResetMode.Hard,cancel);}
        catch(IOException){stale=true;}
        Check(stale&&File.ReadAllText(file).Trim()=="after","stale HEAD refuses hard reset");
        await GitOperations.ResetTo(root,first,first.Head,GitOperations.ResetMode.Mixed,cancel);
        Check((await Git("diff","--cached","--name-only"))==""&&(await Git("diff","--name-only")).Contains("тест"),"mixed reset keeps working files");
        var changes=await GitHistory.Worktree(root,initial.Hash,cancel);
        Check(changes.Any(f=>f.Code=="?"&&f.Path=="asset.bin")&&changes.Any(f=>f.Code=="M"&&f.Path=="тест [1].txt"),"comparison includes untracked and modified files");
        var comparison=await GitComparison.Read(new(root,"тест [1].txt",initial.ShortHash,"Рабочая папка",WorktreeBase:initial.Hash),3,GitEncoding.All[0],cancel);
        Check(comparison.Left.Any(x=>x.Text=="before")&&comparison.Right.Any(x=>x.Text=="after"),"compare local file with selected revision literally");
        await Git("add","asset.bin");
        await GitOperations.ResetTo(root,first,initial.Hash,GitOperations.ResetMode.Hard,cancel);
        Check(File.ReadAllText(file).Trim()=="before"&&(await Git("status","--short"))=="","hard reset checks out selected tree");
        await Git("apply","--check",patch);
        Check(true,"exported patch applies cleanly to parent");
        await GitOperations.ApplyCommit(root,first,change,false,0,cancel);
        Check(File.ReadAllBytes(Path.Combine(root,"asset.bin")).SequenceEqual(bytes),"cherry-pick restores binary blob");
        await GitOperations.ApplyCommit(root,await GitCheckout.Read(root,cancel),change,true,0,cancel);
        Check(File.ReadAllText(file).Trim()=="before"&&!File.Exists(Path.Combine(root,"asset.bin")),"revert creates inverse commit");
        await GitOperations.DetachAt(root,await GitCheckout.Read(root,cancel),last.Head,cancel);
        Check((await GitCheckout.Read(root,cancel)) is {Branch:""} detached&&detached.Head==last.Head,"detached checkout by hash");
        await Git("switch","main");
        File.WriteAllText(file,"conflicting version\n");
        await Git("commit","-qam","Локальная версия");
        var local=await GitCheckout.Read(root,cancel);
        async Task Conflict()
        {
            try{await GitOperations.ApplyCommit(root,local,change,false,0,cancel);}
            catch(IOException) when(local.Operation=="cherry-pick"){return;}
            throw new InvalidOperationException("Expected a cherry-pick conflict");
        }
        await Conflict();
        await GitOperations.FinishCommit(root,local,"cherry-pick",true,cancel);
        Check(local.Operation==null&&File.ReadAllText(file).Trim()=="conflicting version","abort conflicted cherry-pick");
        await Conflict();
        File.WriteAllText(file,"resolved\n");await Git("add","-A");
        await GitOperations.FinishCommit(root,local,"cherry-pick",false,cancel);
        Check(local.Operation==null&&(await Git("status","--short"))=="","continue cherry-pick with staged conflict resolution");
        var beforeMerge=await GitCheckout.Read(root,cancel);
        await Git("switch","-c","side");
        File.WriteAllText(Path.Combine(root,"side.txt"),"side\n");
        await Git("add","-A");await Git("commit","-qm","Side");
        await Git("switch","main");await Git("merge","--no-ff","-qm","Merge side","side");
        var merge=(await GitHistory.Read(root,null,0,cancel))[0];
        await GitOperations.ApplyCommit(root,await GitCheckout.Read(root,cancel),merge,true,1,cancel);
        Check(merge.IsMerge&&(await Git("diff",beforeMerge.Head,"HEAD","--"))=="","revert merge relative to selected parent");
    }
}
