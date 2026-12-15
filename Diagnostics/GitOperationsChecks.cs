namespace VibeCoder;

internal static partial class SelfTest
{
    static async Task GitOperationsChecks(MainWindow w,CancellationToken cancel)
    {
        var repo=Directory.CreateDirectory(Path.Combine(App.DataDir,"Git toolbar")).FullName;
        var remote=Path.Combine(App.DataDir,"local.git");
        var peer=Path.Combine(App.DataDir,"second");
        Task<string> Git(string dir,params string[] args)=>MainWindow.GitRead(dir,cancel,
            ["-c","user.name=Test","-c","user.email=test@example.test","-c","commit.gpgSign=false",
             "-c","core.hooksPath="+Path.Combine(App.DataDir,"no-hooks"),..args]);
        async Task Commit(string dir,string message)
        {
            File.WriteAllText(Path.Combine(dir,"file.txt"),message);
            await Git(dir,"add","file.txt");
            await Git(dir,"commit","-qm",message);
        }
        async Task Wait(Func<bool> ready,string message)
        {
            for(int i=0;i<200&&!ready();i++)await Task.Delay(25,cancel);
            Check(ready(),message);
        }
        await Git(repo,"init","-q","-b","main");
        await Git(repo,"init","--bare","-q","-b","main",remote);
        await GitOperations.SetRemote(repo,null,"test",remote, "",cancel);
        var oldUrl=await GitOperations.RemoteAddress(repo,"test",cancel);
        await GitOperations.SetRemote(repo,"test","origin",remote.Replace('\\','/'),oldUrl,cancel);
        Check((await GitOperations.RemoteAddress(repo,"origin",cancel)).Replace('\\','/')==remote.Replace('\\','/'),"remote add, rename and edit");
        await Commit(repo,"initial");
        var branch=await GitOperations.Current(repo,cancel);
        await GitOperations.Transfer(repo,branch,true,"origin","main",true,cancel);
        branch=await GitOperations.Current(repo,cancel);
        Check(branch.Remote=="origin"&&branch.Upstream=="main"&&branch.Head==(await Git(remote,"rev-parse","HEAD")).Trim(),
            "Push publishes the current branch and sets upstream");
        await Git(repo,"clone","-q",remote,peer);
        await Commit(peer,"upstream");
        await Git(peer,"push","-q","origin","main");
        w.Switch(repo);
        w.SelectCategory("git",false);
        await Wait(()=>w.GitToolbar.IsVisible&&w.GitToolbar.IsEnabled&&w.GitTree.Items.OfType<TreeViewItem>().Any(n=>n.Tag as string=="remote"),"Git toolbar on repository");
        var server=GitItem(w.GitTree,"remote/origin");
        var menu=TreeCommands(server);
        Check(menu.Length==6&&menu[0].Header.ToString()!.Contains("origin"),"origin-specific menu");
        menu[3].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Check(TreeCommands(server)[3].IsChecked,"opt-in auto-fetch setting");
        menu[3].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        await GitOperations.FetchOne(repo,"origin",cancel,true);
        Check(new[]{w.GitFetch,w.GitPull,w.GitPush,w.GitStash}.All(b=>b.IsVisible&&b.ActualWidth>36),"four visible Git commands");
        w.GitFetch.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(w.GitRunning&&!w.GitToolbar.IsEnabled,"one Git action at a time");
        await Wait(()=>!w.GitRunning&&w.GitToolbar.IsEnabled,"Fetch refreshes sidebar");
        Check(await Git(repo,"rev-parse","origin/main")==await Git(peer,"rev-parse","HEAD")&&
            File.ReadAllText(Path.Combine(repo,"file.txt"))=="initial","Fetch updates refs without changing working files");
        await GitOperations.Transfer(repo,branch,false,"origin","main",false,cancel);
        Check(File.ReadAllText(Path.Combine(repo,"file.txt"))=="upstream","Pull fast forwards");
        File.WriteAllText(Path.Combine(repo,"file.txt"),"tracked change");
        var untracked=Path.Combine(repo,"новый.txt");
        File.WriteAllText(untracked,"new");
        Check(await GitOperations.Stash(repo,"проверка",false,cancel)&&File.Exists(untracked)&&
            File.ReadAllText(Path.Combine(repo,"file.txt"))=="upstream","Stash defaults to tracked changes");
        var hash=(await Git(repo,"rev-parse","refs/stash")).Trim();
        await GitOperations.Apply(repo,new("test",hash),cancel);
        Check(File.ReadAllText(Path.Combine(repo,"file.txt"))=="tracked change"&&
            (await Git(repo,"rev-parse","refs/stash")).Trim()==hash,"apply retains stash");
        Check(await GitOperations.Stash(repo,"все файлы",true,cancel)&&!File.Exists(untracked)&&
            !await GitOperations.Stash(repo,"empty",false,cancel),"Stash can include new files and handles a clean worktree");
        await Commit(repo,"local");
        await Commit(peer,"diverged");
        await Git(peer,"push","-q","origin","main");
        branch=await GitOperations.Current(repo,cancel);
        foreach(var push in new[]{false,true})
        {
            bool refused=false;
            try{await GitOperations.Transfer(repo,branch,push,"origin","main",false,cancel);}
            catch(IOException){refused=true;}
            Check(refused&&(await Git(repo,"rev-parse","HEAD")).Trim()==branch.Head&&
                await Git(remote,"rev-parse","HEAD")==await Git(peer,"rev-parse","HEAD"),
                (push?"Push":"Pull")+" refuses divergent history");
        }
        Check(!GitOperations.Error(new IOException("https://test:dummy@example.test/path")).Contains("dummy"),"Git errors omit credentials");
        w.CategoryAction.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Wait(()=>w.GitToolbar.IsEnabled,"Git toolbar refresh completed");
        await Capture(w,"git-toolbar");
        await Git(repo,"remote","remove","--","origin");
        Check(string.IsNullOrWhiteSpace(await Git(repo,"remote")),"remove remote locally");
    }

    static TreeViewItem GitItem(ItemsControl parent,object tag)
    {
        TreeViewItem? Find(ItemsControl container)
        {
            foreach(var node in container.Items.OfType<TreeViewItem>())
            {
                if(Equals(node.Tag,tag))return node;
                if(node.IsExpanded&&Find(node) is {} match)return match;
            }
            return null;
        }
        return Find(parent)??throw new InvalidOperationException("Git tree item missing "+tag);
    }

    static MenuItem[] TreeCommands(TreeViewItem node)
    {
        var menu=(MainWindow.TreeMenu)node.ContextMenu;
        menu.Populate();
        return menu.Items.OfType<MenuItem>().ToArray();
    }
}
