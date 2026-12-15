namespace VibeCoder;

internal static partial class SelfTest
{
    static async Task GitChecks(MainWindow w,CancellationToken cancel)
    {
        var root=Path.Combine(App.DataDir,"git-check");
        var project=Directory.CreateDirectory(Path.Combine(root,"Проект")).FullName;
        await MainWindow.GitRead(root,cancel,"init","--quiet","-b","test-sidebar");
        w.Switch(project);
        void Press(Button button)=>button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Button[] Rows()=>w.Navigation.Children.OfType<Button>().ToArray();
        bool Label(string value)=>Descendants<TextBlock>(w.Navigation).Any(t=>t.Text==value);
        string Diff()=>Descendants<TextBox>(w.Dock).FirstOrDefault(t=>t.IsVisible&&t.IsReadOnly&&t.DataContext==w.Lookup("git"))?.Text??"";
        async Task Expect(Func<bool> ready,string description)
        {
            for(int i=0;i<200&&!ready();i++)await Task.Delay(25,cancel);
            Check(ready(),description);
        }
        var git=w.Categories.Children.OfType<Button>().Single(b=>b.Tag as string=="git");
        w.SelectCategory("files",false);
        Press(git);
        await Expect(()=>w.ListTitle.Text=="Контроль версий"&&!w.ExplorerTree.IsVisible&&
            Label("test-sidebar")&&Label("Нет изменений."),"Git sidebar opens with branch and clean status");

        var tracked=Path.Combine(project,"тест [1].txt");
        File.WriteAllText(tracked,"staged\n");
        await MainWindow.GitRead(project,cancel,"add","--",".");
        File.AppendAllText(tracked,"working\n");
        var other=Path.Combine(project,"новый файл.txt");
        File.WriteAllText(other,"new\n");
        File.WriteAllText(Path.Combine(root,"outside.txt"),"outside\n");
        Press(w.CategoryAction);
        await Expect(()=>Rows().Length==3&&Label("тест [1].txt")&&Label("новый файл.txt"),
            "Git refresh separates staged, working and untracked changes within the project");
        Press(Rows()[0]);
        await Expect(()=>Diff().Contains("+staged")&&!Diff().Contains("working"),"Git staged diff with literal UTF-8 path");
        Press(Rows()[1]);
        await Expect(()=>Diff().Contains("+working")&&!Diff().Contains("+staged"),"Git working diff replaces staged diff");
        await Expect(()=>Rows()[1].Background==Paint("Paper")&&Rows()[0].Background!=Paint("Paper"),
            "Git selection distinguishes the same path in two groups");
        await Capture(w,"git-sidebar");
        w.Search.Text="НОВЫЙ";
        await Expect(()=>Rows().Length==1&&Label("новый файл.txt"),"Git path filter");
        Press(Rows().Single());
        await Expect(()=>w.CurrentPage?.FilePath==other,"Git untracked file opens from repository subfolder");
        Press(w.GitButton);
        await Expect(()=>Diff().Contains("+staged")&&Diff().Contains("+working"),"Git full overview");
        Press(git);
        Check(w.Pref.RailHidden,"Git sidebar collapses");
        w.Pref.Dark=true;w.ApplyTheme();
        Press(git);
        w.Sidebar.Width=new GridLength(w.Sidebar.MinWidth);
        await Expect(()=>Rows().Length==3&&w.Search.Text=="","Git sidebar reopens in dark theme without stale filter");
        await Capture(w,"git-sidebar-dark");
        Press(w.CategoryAction);
        w.Switch(App.DataDir);
        await Expect(()=>Rows().Length==0&&Label("В выбранной папке нет репозитория Git."),
            "Git project switch discards previous results and shows non-repository message");
        w.SelectCategory("folders",false);
        Check(w.GitButton.IsVisible,"Git overview remains available under projects");
    }
}
