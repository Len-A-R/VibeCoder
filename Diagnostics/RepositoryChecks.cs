namespace VibeCoder;

internal static partial class SelfTest
{
    static async Task RepositoryChecks(MainWindow w,CancellationToken cancel)
    {
        var parent=Directory.CreateDirectory(Path.Combine(App.DataDir,"Набор проектов")).FullName;
        var a=Directory.CreateDirectory(Path.Combine(parent,"9.2.0")).FullName;
        var b=Directory.CreateDirectory(Path.Combine(parent,"Taskman","C#")).FullName;
        var hidden=Directory.CreateDirectory(Path.Combine(parent,".agent-work","test")).FullName;
        var sub=Directory.CreateDirectory(Path.Combine(a,"src")).FullName;
        Task<string> Git(string path,params string[] args)=>MainWindow.GitRead(path,cancel,
            ["-c","user.name=Test","-c","user.email=test@example.test","-c","commit.gpgSign=false",
             "-c","core.hooksPath="+Path.Combine(App.DataDir,"no-hooks"),..args]);
        await Git(a,"init","-q","-b","feature/9.2.0");
        await Git(b,"init","-q","-b","csharp","--separate-git-dir",Path.Combine(App.DataDir,"repo-metadata"));
        await Git(hidden,"init","-q");
        var bad=Directory.CreateDirectory(Path.Combine(parent,"missing")).FullName;
        File.WriteAllText(Path.Combine(bad,".git"),"gitdir: ../not-there");
        var found=await Task.Run(()=>GitRepository.Discover(parent,cancel),cancel);
        Check(found.Select(r=>r.Name).SequenceEqual(["9.2.0","Taskman/C#"]),"recursive discovery handles .git files, skips scratch and broken repositories");
        var current=(await GitRepository.Discover(sub,cancel)).Single();
        Check(current.Folder==sub&&current.Root==a,"existing project inside working tree preserves its scope");
        Check((await GitRepository.Discover(Path.GetDirectoryName(b)!,cancel)).Single().Root==b,"only nested repository detected");
        Check((await GitRepository.Discover(a,cancel)).Single().Root==a,"direct repository recognized");
        File.WriteAllText(Path.Combine(a,"Order.txt"),"staged");
        await Git(a,"add","Order.txt");
        File.AppendAllText(Path.Combine(a,"Order.txt")," and working");
        Check(GitRepository.ChangedFiles(await MainWindow.ReadGitStatus(a,cancel))==1,"one file counted once across index and working directory");

        await Git(a,"commit","-qm","Добавить заказ");
        File.WriteAllText(Path.Combine(b,"Order.txt"),"second");
        await Git(b,"add","Order.txt");
        await Git(b,"commit","-qm","Обновить клиент");
        File.WriteAllText(Path.Combine(b,"новый.cs"),"class Client {}");
        w.Switch(parent);
        var note=w.Note("Обе папки остаются в одном проекте","","Общий план");
        w.SelectCategory("git",false);
        var graph=(GitGraph)w.Dock.ActiveContent;
        bool TreeLabel(string s)=>Descendants<TextBlock>(w.GitTree).Any(t=>t.Text==s);
        await WaitForRepo(()=>w.RepositoryButton.IsVisible&&w.GitToolbar.IsEnabled&&TreeLabel("9.2.0")&&
            graph.Commits.SelectedItem is GitCommit {Subject:"Добавить заказ"},"first repository loaded in tree and graph",cancel);
        w.UpdateLayout();
        var title=graph.Scope.Text;
        var left=graph.SearchBox.TranslatePoint(new Point(),graph).X;
        foreach(var prefix in new[]{"з","за","зака","заказ",""})
        {
            graph.Filter.Text=prefix;
            w.UpdateLayout();
            Check(graph.Commits.Items.Count==1&&title==graph.Scope.Text&&title.Contains("9.2.0")&&
                Math.Abs(left-graph.SearchBox.TranslatePoint(new Point(),graph).X)<.1,
                "nested repository: typing preserves title, search position and matching row");
        }
        var picker=w.CreateRepositoryList();
        await WaitForRepo(()=>picker.Children.OfType<Button>().All(row=>row.ToolTip.ToString()!.Contains("Изменённых файлов: 1")),
            "repository list displays unique change counts",cancel);
        picker.Measure(new Size(355,700));picker.Arrange(new Rect(picker.DesiredSize));picker.UpdateLayout();
        Check(Descendants<TextBlock>(picker).Any(t=>t.Text=="csharp")&&Descendants<TextBlock>(picker).Any(t=>t.Text=="feature/9.2.0"),
            "picker branch names");
        static void Press(Button b)=>b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Button Option(string path)=>picker.Children.OfType<Button>().Single(row=>row.Tag is GitRepository r&&r.Folder==path);
        Press(w.GitButton);
        var panel=(GitPanel)w.Dock.ActiveContent;
        await WaitForRepo(()=>panel.Repository==a&&panel.Comparison?.Patch.Contains("working")==true,"first repository shows working diff",cancel);
        panel.Subject.Text="Черновик A";
        panel.Filter.Text="Order";
        w.Search.Text="заказы";
        Press(Option(b));
        await WaitForRepo(()=>panel.Repository==b&&panel.Selection?.Path=="новый.cs"&&panel.Stage.IsEnabled&&TreeLabel("csharp"),
            "switch updates already open changes, branch and actions",cancel);
        Check(w.Pref.Folder==parent&&w.CurrentPage?.Id=="git"&&w.Lookup(note.Id)==note&&panel.Subject.Text==""&&panel.Filter.Text==""&&
              w.Search.Text=="","project, document and draft isolation");
        panel.Subject.Text="Черновик B";
        Press(panel.Stage);
        await WaitForRepo(()=>panel.Unstage.IsEnabled,"stage in selected repository",cancel);
        Check((await Git(b,"diff","--cached","--name-only")).Contains("новый.cs")&&
            (await Git(a,"diff","--cached","--name-only")).Trim()=="","only selected index modified");
        w.Open(w.Lookup("git-graph")!);
        await WaitForRepo(()=>w.Dock.ActiveContent==graph&&graph.Commits.SelectedItem is GitCommit {Subject:"Обновить клиент"},
            "same graph document switches histories",cancel);
        w.Open(w.Lookup("git")!);
        Press(Option(a));
        await WaitForRepo(()=>panel.Repository==a&&panel.Subject.Text=="Черновик A"&&panel.Filter.Text=="Order"&&w.Search.Text=="заказы",
            "previous repository restores filters and draft",cancel);
        Press(Option(b));Press(Option(a));Press(Option(b));
        await WaitForRepo(()=>panel.Repository==b&&panel.Subject.Text=="Черновик B"&&TreeLabel("csharp")&&panel.Unstage.IsEnabled,
            "latest repository wins during rapid switching",cancel);
        w.Switch(a);w.SelectCategory("git",false);
        await WaitForRepo(()=>w.GitToolbar.IsEnabled&&w.Repositories.Count==1&&!w.RepositoryButton.IsVisible,"one checkout hides picker",cancel);
        w.Switch(parent);
        await WaitForRepo(()=>w.GitScope==b&&w.RepositoryButton.IsVisible&&w.Dock.ActiveContent is GitPanel restored&&
            restored.Subject.Text=="Черновик B"&&restored.Repository==b,"last repository restored per project",cancel);
        var remote=Path.Combine(App.DataDir,"fixture-remote.git");
        await Git(a,"init","--bare","-q",remote);
        await Git(a,"push","-q",remote,"HEAD:refs/heads/fixture");
        await Git(a,"remote","add","origin",remote);
        await Git(b,"remote","add","origin",remote);
        await WaitForRepo(()=>w.GitToolbar.IsEnabled,"nested toolbar ready",cancel);
        Press(w.GitFetch);
        await WaitForRepo(()=>!w.GitRunning&&w.GitToolbar.IsEnabled,"Fetch of nested repository completed",cancel);
        Check((await Git(b,"branch","-r")).Contains("origin/fixture")&&!(await Git(a,"branch","-r")).Contains("origin/fixture"),
            "Fetch only changes refs in selected repository");
        var extra=Directory.CreateDirectory(Path.Combine(parent,"Taskman","java")).FullName;
        await Git(extra,"init","-q","-b","java");
        Press(w.CategoryAction);
        await WaitForRepo(()=>w.Repositories.Count==3&&w.GitScope==b&&w.GitToolbar.IsEnabled,
            "manual rescan discovers new checkout and preserves selection",cancel);
        var open=w.RepositoryButton.ContextMenu.Items.OfType<MenuItem>().Single();
        open.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Check(w.Pref.Folder==b&&w.WindowProjects.Contains(parent),"open repository as separate project");
    }

    static async Task WaitForRepo(Func<bool> ready,string description,CancellationToken cancel)
    {
        for(int i=0;i<400&&!ready();i++)await Task.Delay(25,cancel);
        Check(ready(),description);
    }

    static async Task FilterPreview(MainWindow w,CancellationToken cancel)
    {
        w.Pref.Dark=true;w.ApplyTheme();
        w.Width=1160;
        w.SelectCategory("git",false);
        await WaitForRepo(()=>w.GitToolbar.IsEnabled&&w.Repositories.Count>0,"repository list ready",cancel);
        var name=Environment.GetEnvironmentVariable("VIBECODER_TEST_REPOSITORY");
        if(name!=null)w.SelectRepository(w.Repositories.Single(r=>r.Name==name));
        var graph=(GitGraph)w.Dock.ActiveContent;
        await WaitForRepo(()=>graph.Commits.Items.Count>0&&graph.More.IsEnabled&&graph.Details.Header!=null,"graph ready",cancel);
        w.UpdateLayout();
        var query=Environment.GetEnvironmentVariable("VIBECODER_TEST_FILTER")??throw new InvalidOperationException("VIBECODER_TEST_FILTER");
        var title=graph.Scope.Text;
        double Left()=>graph.SearchBox.TranslatePoint(new Point(),graph).X;
        var left=Left();
        var timer=System.Diagnostics.Stopwatch.StartNew();
        foreach(char c in query)
        {
            graph.Filter.Text+=c;
            w.UpdateLayout();
            Check(title==graph.Scope.Text&&Math.Abs(left-Left())<.1,"stationary search box");
            File.AppendAllText(Path.Combine(Out,"test-output.txt"),$"After {graph.Filter.Text.Length} keys: {graph.Commits.Items.Count} rows, dx={Left()-left}, title stable={title==graph.Scope.Text}\n");
            await Task.Delay(50,cancel);
        }
        await WaitForRepo(()=>!graph.Searching&&graph.Commits.Items.Count>0,"results ready",cancel);
        Check(graph.Commits.Items.Cast<GitCommit>().All(c=>c.Matches(query)),"all displayed rows match the query");
        File.AppendAllText(Path.Combine(Out,"test-output.txt"),$"Results: {graph.Commits.Items.Count}, elapsed {timer.ElapsedMilliseconds} ms\n");
        await Capture(w,"git-live-filter");
    }

    static async Task RepositoryPreview(MainWindow w,CancellationToken cancel)
    {
        w.Sidebar.Width=new GridLength(370);w.Width=1480;
        w.SelectCategory("git",false);
        await WaitForRepo(()=>w.GitToolbar.IsEnabled&&w.Repositories.Count>1,"project with nested repositories",cancel);
        var name=Environment.GetEnvironmentVariable("VIBECODER_TEST_REPOSITORY");
        if(name!=null)w.SelectRepository(w.Repositories.Single(r=>r.Name==name));
        var frame=w.RepositoryFlyout(out _);
        frame.Measure(new Size(450,1000));frame.Arrange(new Rect(frame.DesiredSize));frame.UpdateLayout();
        await WaitForRepo(()=>Descendants<Button>(frame).Count(row=>row.Tag is GitRepository&&row.ToolTip.ToString()!.Contains("Изменённых файлов"))==w.Repositories.Count&&
            w.GitToolbar.IsEnabled&&w.Dock.ActiveContent is GitGraph g&&g.Commits.Items.Count>0,"loaded nested repository data",cancel);
        frame.Measure(new Size(450,1000));frame.Arrange(new Rect(frame.DesiredSize));frame.UpdateLayout();
        CaptureElement(frame,"repository-list");
        await Capture(w,"repository-preview");
        File.AppendAllText(Path.Combine(Out,"test-output.txt"),"Repositories: "+string.Join(", ",w.Repositories.Select(r=>r.Name))+"\n");
    }
}
