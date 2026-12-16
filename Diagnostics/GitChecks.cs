using AvalonDock.Layout;
using System.Windows.Input;

namespace VibeCoder;

internal static partial class SelfTest
{
    static async Task GitChecks(MainWindow w,CancellationToken cancel)
    {
        var root=Path.Combine(App.DataDir,"git-check");
        var project=Directory.CreateDirectory(Path.Combine(root,"Проект")).FullName;
        Task<string> Git(params string[] args)=>MainWindow.GitRead(root,cancel,
            ["-c","user.name=VibeCoder Test","-c","user.email=test@example.test","-c","commit.gpgSign=false",
             "-c","core.hooksPath="+Path.Combine(root,"no-hooks"),..args]);
        await Git("init","--quiet","-b","test-sidebar");
        w.Switch(project);
        void Press(Button button)=>button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        IEnumerable<TreeViewItem> Nodes(ItemsControl parent)
        {
            foreach(var item in parent.Items.OfType<TreeViewItem>())
            {
                yield return item;
                if(item.IsExpanded)foreach(var child in Nodes(item))yield return child;
            }
        }
        TreeViewItem? Node(string key)=>Nodes(w.GitTree).FirstOrDefault(n=>n.Tag as string==key);
        TreeViewItem[] Rows(string name)=>Nodes(w.GitTree).Where(n=>System.Windows.Automation.AutomationProperties.GetName(n)==name).ToArray();
        void Activate(TreeViewItem node)
        {
            node.IsSelected=true;
            node.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(w),0,Key.Enter){RoutedEvent=Keyboard.KeyDownEvent});
        }
        bool Label(string value)=>Descendants<TextBlock>(w.GitTree).Any(t=>t.Text==value);
        string Diff()=>(w.Dock.ActiveContent as GitPanel)?.Comparison?.Patch??"";
        async Task Expect(Func<bool> ready,string description)
        {
            for(int i=0;i<240&&!ready();i++)await Task.Delay(25,cancel);
            Check(ready(),description);
        }
        var git=w.Categories.Children.OfType<Button>().Single(b=>b.Tag as string=="git");
        w.SelectCategory("files",false);
        Press(git);
        await Expect(()=>w.ListTitle.Text=="Контроль версий"&&w.GitTree.IsVisible&&!w.ExplorerTree.IsVisible&&
            Label("test-sidebar")&&Node("changes") is {HasItems:false},"Git tree opens with unborn branch and clean status");
        await Expect(()=>w.Dock.ActiveContent is GitGraph g&&g.Notice.Text.Contains("нет коммитов"),"Git opens an empty commit graph");
        var graph=(GitGraph)w.Dock.ActiveContent;

        var tracked=Path.Combine(project,"тест [1].txt");
        File.WriteAllText(tracked,"staged\n");
        await Git("add","--","Проект");
        File.AppendAllText(tracked,"working\n");
        var other=Path.Combine(project,"новый файл.txt");
        File.WriteAllText(other,"new\n");
        File.WriteAllText(Path.Combine(root,"outside.txt"),"outside\n");
        Press(w.CategoryAction);
        await Expect(()=>Node("changes")?.HasItems==true,"Git changes group after refresh");
        Node("changes")!.IsExpanded=true;
        await Expect(()=>Rows("тест [1].txt").Length==2&&Rows("новый файл.txt").Length==1&&Rows("outside.txt").Length==0,
            "Git refresh separates staged, working and untracked changes within the project");
        Activate(Rows("тест [1].txt")[0]);
        await Expect(()=>Diff().Contains("+staged")&&!Diff().Contains("working"),"Git staged diff with literal UTF-8 path");
        Activate(Rows("тест [1].txt")[1]);
        await Expect(()=>Diff().Contains("+working")&&!Diff().Contains("+staged"),"Git working diff replaces staged diff");
        await Expect(()=>Rows("тест [1].txt")[1].IsSelected&&!Rows("тест [1].txt")[0].IsSelected,
            "Git selection distinguishes the same path in two groups");
        await Capture(w,"git-sidebar");
        Check(Nodes(w.GitTree).All(node=>TreeCommands(node).Length>0),"context actions for files, folders and unborn branch");
        w.Search.Text="НОВЫЙ";
        await Expect(()=>Rows("тест [1].txt").Length==0&&Rows("новый файл.txt").Length==1,"Git path filter");
        Activate(Rows("новый файл.txt").Single());
        await Expect(()=>w.CurrentPage?.FilePath==other,"Git untracked file opens from repository subfolder");
        Press(w.GitButton);
        await Expect(()=>w.Dock.ActiveContent is GitPanel p&&p.Staged.HasItems&&p.Working.HasItems&&p.Comparison!=null,"Git full overview");
        var changes=(GitPanel)w.Dock.ActiveContent;
        await Expect(()=>changes.Stage.IsEnabled||changes.Unstage.IsEnabled,"local changes actions ready");
        if(changes.Selection?.Group==MainWindow.GitGroup.Staged)
            Activate(Rows("тест [1].txt").Last());
        changes.Filter.Text="тест [1]";
        await Expect(()=>changes.Stage.IsEnabled&&Diff().Contains("+working"),"path filter keeps separate working selection");
        Press(changes.Stage);
        await Expect(()=>!changes.Working.HasItems&&changes.Unstage.IsEnabled&&Diff().Contains("+working")&&Diff().Contains("+staged"),
            "stage literal path refreshes both sides");
        Check(!(await Git("diff","--cached","--name-only")).Contains("outside.txt"),"stage does not include unrelated paths");
        Press(changes.Unstage);
        await Expect(()=>!changes.Staged.HasItems&&changes.Stage.IsEnabled&&Diff().Contains("+working"),"unstage before the first commit preserves the file");
        changes.Filter.Clear();
        await Expect(()=>changes.Working.HasItems,"restore untracked files");
        Press(git);
        Check(w.Pref.RailHidden,"Git sidebar collapses");

        await Git("add","--","Проект");
        await Git("commit","-qm","Добавить файлы проекта");
        await Git("tag","v1.0");
        await Git("checkout","-qb","feature/ui/graph");
        File.AppendAllText(tracked,"feature\n");
        await Git("commit","-qam","Показать связи между коммитами");
        await Git("checkout","-q","test-sidebar");
        File.AppendAllText(other,"main\n");
        await Git("commit","-qam","Обновить просмотр файлов");
        await Git("merge","--quiet","--no-ff","feature/ui/graph","-m","Объединить изменения интерфейса");
        await Git("update-ref","refs/remotes/origin/main","HEAD");
        File.AppendAllText(other,"stashed\n");
        await Git("stash","push","-q","-m","Незавершённое изменение");
        var head=await Git("rev-parse","HEAD");
        Press(git);
        await Expect(()=>w.Dock.ActiveContent==graph&&graph.Commits.Items.Count>=6&&Node("remote/origin")!=null&&w.Search.Text=="",
            "reopening the Git tree reuses graph for all refs");
        Check(w.Dock.Layout.Descendents().OfType<LayoutDocument>().Count(x=>x.ContentId=="git-graph")==1,"one graph document");
        var commits=graph.Commits.Items.Cast<GitCommit>().ToList();
        var merge=commits.Single(c=>c.Hash==head.Trim());
        Check(merge.IsMerge&&merge.Lines.Count(s=>s.FromCommit)==2&&commits.Any(c=>c.Lane>0),"graph contains a real merge and parallel lanes");
        graph.Commits.SelectedItem=merge;
        var details=graph.Details;
        await Expect(()=>details.Files.Count==1&&details.Header?.Subject.Contains("Объединить")==true,"merge details compare against first parent");
        details.Files[0].Expanded=true;
        GitDiffViewer? Inline()=>Descendants<GitDiffViewer>(details.Overview).FirstOrDefault(d=>d.IsVisible&&d.Inline);
        await Expect(()=>Inline()?.Comparison?.Right.Any(l=>l.Text=="feature"&&l.Kind=="new")==true,"inline merge diff from nested project");
        Check(Inline()!.Before.Text.Contains(merge.Parents[0][..8]),"left side identifies first parent");
        Check(details.Files[0].Request.Source.EncodingKey==GitEncoding.Key(root,"Проект/тест [1].txt"),
            "same encoding key for history in nested projects and local changes at worktree root");
        await Capture(w,"git-inline");
        Press(details.ChangesTab);
        await Expect(()=>details.Diff.Comparison?.Patch.Contains("+feature")==true,"changes tab reuses the same comparison");
        Press(details.CommitTab);Press(details.ToggleAll);
        Node("heads/feature")!.IsExpanded=true;
        Node("heads/feature/ui")!.IsExpanded=true;
        Node("remote/origin")!.IsExpanded=true;
        Node("tags")!.IsExpanded=true;
        Node("stash")!.IsExpanded=true;
        await Capture(w,"git-graph");
        Check(Rows("graph").Length==1&&Rows("main").Length==1&&Rows("v1.0").Length==1&&
              Nodes(w.GitTree).Any(n=>n.Tag is GitTarget t&&t.Name.Contains("Незавершённое")),"nested local and remote branches, tag and stash");
        Activate(Rows("graph").Single());
        await Expect(()=>graph.Commits.Items.Count==2&&graph.Target?.Name=="feature/ui/graph","branch scopes the graph");
        Activate(Rows("v1.0").Single());
        await Expect(()=>graph.Commits.Items.Count==1&&graph.Target?.Name=="v1.0","tag history");
        Activate(Rows("main").Single());
        await Expect(()=>graph.Target?.Name=="origin/main"&&graph.Commits.Items.Count==4,"remote branch reads local tracking history");
        Activate(Nodes(w.GitTree).Single(n=>n.Tag is GitTarget t&&t.Name.Contains("Незавершённое")));
        await Expect(()=>graph.Target?.Name.Contains("Незавершённое")==true&&graph.Commits.Items.Count==6,"stash opens its own history");
        Check(head==await Git("rev-parse","HEAD")&&(await Git("branch","--show-current")).Trim()=="test-sidebar","reading refs leaves HEAD and checkout intact");
        w.Search.Text="FEATURE/ui";
        await Expect(()=>Node("tags")==null&&Rows("graph").Length==1,"branch search reveals matching path");
        w.Search.Clear();
        await Expect(()=>Node("history")!=null,"clear Git filter");
        Activate(Node("history")!);
        await Expect(()=>graph.Commits.Items.Count==commits.Count&&graph.Target==null,"all commits restores graph");
        await LongGitHistory(root,cancel);
        Press(w.CategoryAction);
        await Expect(()=>graph.Commits.Items.Count==GitHistory.Batch&&graph.More.IsVisible,"first page of a long history");
        var savedSelection=graph.Commits.SelectedItem;
        graph.Filter.Text="Revision";
        Check(graph.Commits.Items.Count>0&&graph.Commits.Items.Cast<GitCommit>().All(c=>c.Subject.Contains("Revision")),
            "show matches in loaded commits immediately while reading older history");
        graph.Filter.Text="Revision 000";
        await Expect(()=>graph.Commits.Items.Count==1&&graph.Commits.SelectedItem is GitCommit {Subject:"Revision 000"},
            "filter finds a commit outside the first page");
        graph.Filter.Text="Demo";
        Check(graph.Commits.Items.Count==210&&!graph.More.IsVisible&&graph.Matches.Text=="210"&&
            graph.Commits.Items.Cast<GitCommit>().Select(x=>x.Hash).Distinct().Count()==210,
            "all matching commits are available without pagination, gaps or duplicates");
        graph.Filter.Clear();
        Check(graph.Commits.Items.Count==GitHistory.Batch&&graph.More.IsEnabled&&graph.More.IsVisible&&
            graph.Commits.SelectedItem==savedSelection,"clearing search restores normal pagination and selection");
        Press(graph.More);
        await Expect(()=>graph.Commits.Items.Count==commits.Count+210,"next page appends older commits");
        var all=graph.Commits.Items.Cast<GitCommit>().ToArray();
        Check(all.Select(c=>c.Hash).Distinct().Count()==all.Length&&all[199].Parents.Single()==all[200].Hash&&
            all[200].FromAbove&&all[199].Color==all[200].Color,"continuous lanes and unique commits across page boundary");
        w.Pref.Dark=true;w.ApplyTheme();
        w.SelectCategory("git",false);
        w.Sidebar.Width=new GridLength(w.Sidebar.MinWidth);
        await Expect(()=>graph.Commits.Items.Count==GitHistory.Batch,"graph refresh after changing theme");
        await Capture(w,"git-graph-dark");
        await GitOperationsChecks(w,cancel);
        await LocalChangesChecks(w,cancel);
        await CommitViewerChecks(w,cancel);
        await CommitActionChecks(w,cancel);
        Press(w.CategoryAction);
        w.Switch(Directory.CreateDirectory(Path.Combine(App.DataDir,"empty-project")).FullName);
        w.SelectCategory("git",false);
        await Expect(()=>Node("changes")==null&&Label("В выбранной папке нет репозитория Git."),
            "Git project switch discards previous results and shows non-repository message");
        Check(w.GitButton.IsVisible,"Git overview remains available under version control");
    }

    static async Task LongGitHistory(string root,CancellationToken cancel)
    {
        // Generate a second, older lineage in the disposable test repository.
        var info=new System.Diagnostics.ProcessStartInfo("git.exe","fast-import --quiet")
        {
            WorkingDirectory=root,CreateNoWindow=true,UseShellExecute=false,RedirectStandardInput=true,
            StandardInputEncoding=new System.Text.UTF8Encoding(false)
        };
        using var import=System.Diagnostics.Process.Start(info)!;
        using(var input=import.StandardInput)
        {
            for(int i=0;i<210;i++)
                await input.WriteAsync($"commit refs/heads/archive\ncommitter Demo <demo@example.test> {1600000000+i} +0000\ndata 12\nRevision {i:000}\n\n");
            await input.WriteAsync("done\n");
        }
        await import.WaitForExitAsync(cancel);
        Check(import.ExitCode==0,"generated history fixture");
    }
}
