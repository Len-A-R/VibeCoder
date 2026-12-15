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
        await GitOperations.CreateTag(repo,"v2","","HEAD",cancel);
        await GitOperations.CreateTag(repo,"v1","первый выпуск","HEAD",cancel);
        Check((await Git(repo,"cat-file","-t","v1")).Trim()=="tag"&&(await Git(repo,"cat-file","-t","v2")).Trim()=="commit",
            "annotated and lightweight tags");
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
        var graph=(GitGraph)w.Dock.ActiveContent;
        await Wait(()=>graph.Commits.SelectedItem is GitCommit {IsHead:true,Labels:{Remote:"origin/main",Compact:true}},
            "shared local and remote tip retains both markers");
        await Capture(w,"git-same-tip");
        Check(graph.SyncBadge.IsVisible&&graph.SyncBadge.DataContext is GitTracking {Local:"main",Remote:"origin/main",Ahead:0,Behind:0}
              &&graph.Ahead.Text=="↑ 0"&&graph.Behind.Text=="↓ 0","graph shows zero counts when tips match");
        bool Marker(string name,GitCommit row)=>Descendants<FrameworkElement>(graph.Commits)
            .Any(e=>e.Name==name&&ReferenceEquals(e.DataContext,row)&&e.IsVisible&&e.ActualWidth>0);
        var shared=(GitCommit)graph.Commits.SelectedItem;
        Check(Marker("RemoteBadge",shared)&&Marker("CurrentBranch",shared)&&!Marker("RemoteName",shared)&&
            shared.Labels.Local.Contains("◆ v1"),"cloud and check mark on same row keep tags");
        var localOnly=GitLabels.Parse("refs/heads/origin/topic, tag: refs/tags/origin/test");
        Check(localOnly.Remote==""&&localOnly.Local.Contains("origin/topic"),"local names resembling remotes have no cloud");
        var server=GitItem(w.GitTree,"remote/origin");
        var menu=TreeCommands(server);
        CaptureTreeMenu(server,"remote");
        Check(menu.Length==6&&menu[0].Header.ToString()!.Contains("origin"),"origin-specific menu");
        menu[3].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Check(TreeCommands(server)[3].IsChecked,"opt-in auto-fetch setting");
        menu[3].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        await GitOperations.FetchOne(repo,"origin",cancel,true);
        Check(new[]{w.GitFetch,w.GitPull,w.GitPush,w.GitStash}.All(b=>b.IsVisible&&b.ActualWidth>36),"four visible Git commands");
        w.GitFetch.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(w.GitRunning&&!w.GitToolbar.IsEnabled,"one Git action at a time");
        await Wait(()=>!w.GitRunning&&w.GitToolbar.IsEnabled,"Fetch refreshes sidebar");
        await Wait(()=>graph.Commits.Items.Count==2&&graph.Commits.SelectedItem is GitCommit {IsHead:true},"graph refreshed after Fetch");
        await Capture(w,"git-behind");
        await Wait(()=>graph.Behind.Text=="↓ 1"&&graph.Ahead.Text=="↑ 0"&&
              Descendants<TextBlock>(w.GitTree).Any(t=>t.Text=="↓1  ✓"),"behind count updates after Fetch in graph and tree");
        var remoteTip=graph.Commits.Items.Cast<GitCommit>().Single(c=>c.Labels.Remote=="origin/main");
        var localTip=graph.Commits.Items.Cast<GitCommit>().Single(c=>c.IsHead);
        Check(Marker("RemoteBadge",remoteTip)&&Marker("RemoteName",remoteTip)&&!Marker("RemoteBadge",localTip)&&
            Marker("CurrentBranch",localTip),"Fetch separates remote and local markers");
        Check(await Git(repo,"rev-parse","origin/main")==await Git(peer,"rev-parse","HEAD")&&
            File.ReadAllText(Path.Combine(repo,"file.txt"))=="initial","Fetch updates refs without changing working files");
        await GitOperations.Transfer(repo,branch,false,"origin","main",false,cancel);
        Check(File.ReadAllText(Path.Combine(repo,"file.txt"))=="upstream","Pull fast forwards");
        var local=GitItem(w.GitTree,new GitTarget("main","refs/heads/main"));
        var localMenu=TreeCommands(local);
        CaptureTreeMenu(local,"local-branch");
        Check(localMenu.Any(i=>i.Header.ToString()!.Contains("origin/main"))&&
            !localMenu.Single(i=>i.InputGestureText=="Delete").IsEnabled&&localMenu.Any(i=>i.InputGestureText=="F2"),
            "current branch menu shows tracking and disables deletion");
        var origin=GitItem(w.GitTree,"remote/origin");
        origin.IsExpanded=true;
        var tracking=GitItem(w.GitTree,new GitTarget("origin/main","refs/remotes/origin/main"));
        var remoteMenu=TreeCommands(tracking);
        CaptureTreeMenu(tracking,"remote-branch");
        Check(remoteMenu.Any(i=>i.Header.ToString()!.Contains("Pull в"))&&remoteMenu.All(i=>i.InputGestureText!="F2"),
            "remote branch menu targets current branch");
        await GitOperations.CreateBranch(repo,"tmp","HEAD~1",false,false,cancel);
        await GitOperations.RenameBranch(repo,"tmp","feature/view",cancel);
        await GitOperations.Track(repo,"feature/view","refs/remotes/origin/main",cancel);
        var feature=await GitOperations.Current(repo,cancel,"feature/view");
        Check(feature.Upstream=="main"&&!feature.CheckedOut,"rename and track inactive branch");
        await GitOperations.FastForward(repo,"feature/view","refs/remotes/origin/main",false,cancel);
        Check(await Git(repo,"rev-parse","feature/view")==await Git(repo,"rev-parse","HEAD"),"fast forward without switching");
        await GitOperations.Track(repo,"feature/view",null,cancel);
        feature=await GitOperations.Current(repo,cancel,"feature/view");
        Check(feature.Remote=="","remove upstream");
        Check(await GitTracking.ForGraph(repo,new GitTarget("feature/view","refs/heads/feature/view"),cancel)==null&&
            GitTracking.Parse("test","refs/remotes/origin/test","gone")==null,"no false zeroes without a live upstream");
        await GitOperations.Transfer(repo,feature,true,"origin","published",false,cancel);
        Check(await Git(remote,"rev-parse","published")==await Git(repo,"rev-parse","feature/view"),"push selected inactive branch");
        await GitOperations.CreateBranch(repo,"tracking","refs/remotes/origin/published",true,true,cancel);
        Check((await GitOperations.Current(repo,cancel)).Upstream=="published","create tracking branch and check out");
        await GitOperations.Checkout(repo,"main",cancel);
        await GitOperations.DeleteBranch(repo,"tracking",null,cancel);
        await GitOperations.DeleteBranch(repo,"feature/view",null,cancel);
        await GitOperations.DeleteBranch(repo,"published","origin",cancel);
        Check((await Git(remote,"branch","--list","published")).Trim()==""&&(await Git(repo,"branch","--list","feature/view")).Trim()=="","delete only selected branch");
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
        Check(await GitTracking.ForGraph(repo,new GitTarget("main","refs/heads/main"),cancel) is {Ahead:1,Behind:0},
            "local branch ahead of origin");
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
        await Wait(()=>w.GitToolbar.IsEnabled&&w.GitTree.Items.OfType<TreeViewItem>().Any(n=>n.Tag as string=="tags"),"Git toolbar refresh completed");
        await Capture(w,"git-toolbar");
        Check(graph.SyncBadge.DataContext is GitTracking {Ahead:1,Behind:1}&&
              Descendants<TextBlock>(w.GitTree).Any(t=>t.Text=="↑1  ↓1  ✓"),"diverged history shows both counts");
        Check(await GitTracking.ForGraph(repo,new GitTarget("origin/main","refs/remotes/origin/main"),cancel) is {Ahead:1,Behind:1},
            "remote branch scope compares its tracked local branch");
        Check(await GitTracking.ForGraph(repo,new GitTarget("v1","refs/tags/v1"),cancel)==null,"no branch counts for tags");
        await CheckTagMenu(w,Wait);
        await RebaseChecks(w,repo,cancel);
        w.CategoryAction.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Wait(()=>w.GitTree.Items.OfType<TreeViewItem>().Any(n=>n.Tag as string=="modules"),"tree refresh after rebase");
        Check(w.GitTree.Items.OfType<TreeViewItem>().All(n=>TreeCommands(n).Length>0),"all Git tree sections have commands");
        Check(!TreeCommands(GitItem(w.GitTree,"modules"))[1].IsEnabled,"empty module group disables update");
        var sub=Path.Combine(repo,"Module A");
        await Git(repo,"clone","-q",remote,sub);
        await GitOperations.AddModule(repo,remote,"Module A",cancel);
        var revision=await Git(sub,"rev-parse","HEAD");
        await Git(sub,"checkout","-q","--detach","HEAD~1");
        await GitOperations.UpdateModules(repo,sub,cancel);
        Check(await Git(sub,"rev-parse","HEAD")==revision,"update one submodule to recorded revision");
        await Git(sub,"checkout","-q","--detach","HEAD~1");
        await GitOperations.UpdateModules(repo,null,cancel);
        Check(await Git(sub,"rev-parse","HEAD")==revision,"update all submodules");
        w.CategoryAction.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Wait(()=>w.GitTree.Items.OfType<TreeViewItem>().Any(n=>n.Tag as string=="modules"&&n.HasItems),"module group populated");
        GitItem(w.GitTree,"modules").IsExpanded=true;
        Check(TreeCommands(GitItem(w.GitTree,sub)).Length==3,"submodule menu includes open, update and copy");
        CaptureTreeMenu(GitItem(w.GitTree,"modules"),"modules");
        await Git(repo,"remote","remove","--","origin");
        Check(string.IsNullOrWhiteSpace(await Git(repo,"remote")),"remove remote locally");
    }

    static async Task CheckTagMenu(MainWindow w,Func<Func<bool>,string,Task> wait)
    {
        TreeViewItem Tags()=>GitItem(w.GitTree,"tags");
        Tags().IsExpanded=true;
        string? First()=>((Tags().Items[0] as TreeViewItem)?.Tag as GitTarget)?.Name;
        void Sort(int index)=>TreeCommands(Tags())[index].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Check(First()=="v1"&&TreeCommands(Tags())[1].IsChecked,"ascending tag menu");
        Sort(2);
        await wait(()=>First()=="v2"&&TreeCommands(Tags())[2].IsChecked,"descending tag menu");
        var tag=(TreeViewItem)Tags().Items[1];
        tag.IsSelected=true;
        tag.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,PresentationSource.FromVisual(w),
            0,System.Windows.Input.Key.Enter){RoutedEvent=System.Windows.Input.Keyboard.KeyDownEvent});
        Sort(3);
        await wait(()=>First()=="v1"&&TreeCommands(Tags())[3].IsChecked,"recently opened tag first");
        CaptureTreeMenu(Tags(),"tags");
    }

    static void CaptureTreeMenu(TreeViewItem node,string name)
    {
        var menu=(MainWindow.TreeMenu)node.ContextMenu;
        menu.Populate();
        menu.Measure(new Size(900,900));
        menu.Arrange(new Rect(menu.DesiredSize));
        menu.UpdateLayout();
        Check(menu.ActualWidth>120&&menu.ActualHeight>30,"rendered context menu "+name);
        CaptureElement(menu,"menu-"+name);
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
