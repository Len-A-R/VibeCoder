using System.Windows.Input;

namespace VibeCoder;

internal static partial class SelfTest
{
    static async Task CommitViewerChecks(MainWindow w,CancellationToken cancel)
    {
        var repo=Directory.CreateDirectory(Path.Combine(App.DataDir,"Checkout")).FullName;
        Task<string> Git(params string[] args)=>MainWindow.GitRead(repo,cancel,
            ["-c","user.name=VibeCoder Test","-c","user.email=test@example.test","-c","commit.gpgSign=false",
             "-c","core.hooksPath="+Path.Combine(repo,"no-hooks"),..args]);
        await Git("init","-q","-b","main");
        var src=Directory.CreateDirectory(Path.Combine(repo,"Services")).FullName;
        var path=Path.Combine(src,"Delivery.cs");
        var rules=Path.Combine(src,"Правила.txt");
        var windows=GitEncoding.All.Single(x=>x.CodePage==1251);
        var obsolete=Path.Combine(repo,"old.txt");
        const string initial="""
            using System;

            namespace Checkout.Services;

            public static class Delivery
            {
                const decimal FreeFrom = 5000m;
                const decimal FlatRate = 350m;

                public static decimal Cost(decimal amount)
                {
                    if (amount >= FreeFrom)
                        return 0m;

                    return FlatRate;
                }
            }
            """;
        File.WriteAllText(path,initial);
        File.WriteAllText(rules,"one\ntwo\nthree\nчетыре\nfive\nsix\nseven\n",windows.Charset);
        File.WriteAllText(obsolete,"old\n");
        var untouched=Path.Combine(repo,"info.txt");
        File.WriteAllText(untouched,"File at HEAD\n");
        await Git("add","-A");
        await Git("commit","-qm","Добавить расчёт доставки");
        File.WriteAllText(path,initial.Replace("5000m","3000m").Replace("350m","250m")
            .Replace("        if (amount >=", "        if (amount < 0)\n            throw new ArgumentOutOfRangeException();\n\n        if (amount >="));
        File.WriteAllText(rules,File.ReadAllText(rules,windows.Charset).Replace("четыре","ЧЕТЫРЕ"),windows.Charset);
        File.Delete(obsolete);
        File.WriteAllBytes(Path.Combine(repo,"sample.bin"),[1,2,0,3]);
        await Git("add","-A");
        await Git("commit","-qm","Изменить тарифы и проверить сумму заказа");
        File.WriteAllText(path,"// not committed");
        File.WriteAllText(untouched,"outside the commit\n");
        static void Press(Button b)=>b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        async Task Expect(Func<bool> ready,string description)
        {
            for(int i=0;i<240&&!ready();i++)await Task.Delay(25,cancel);
            Check(ready(),description);
        }
        var original=w.DiffSettings.Lines;
        w.DiffSettings.Set(3);
        w.Pref.Dark=true;w.ApplyTheme();
        w.Switch(repo);
        w.Open(w.Lookup("git-graph")!);
        var graph=(GitGraph)w.Dock.ActiveContent;
        var view=graph.Details;
        await Expect(()=>view.Files.Count==4&&graph.Commits.Items.Count==2,"commit viewer shows all changes");
        var parent=(GitCommit)graph.Commits.Items[1];
        var head=(GitCommit)graph.Commits.Items[0];
        Check(view.IsVisible&&graph.DetailRow.ActualHeight>0,"split graph is the default view");
        graph.Filter.Text="бессмысленный";
        graph.Filter.Text="РАСЧЁТ ДОСТАВКИ";
        Check(graph.Commits.Items.Count==1,"immediate case-insensitive phrase in subject");
        await Expect(()=>view.Header?.Commit.Hash==parent.Hash,"details match the filtered commit");
        graph.Filter.Text="РАСЧЁТ vibecoder";
        Check(graph.Commits.Items.Count==0,"do not join separate words from different columns");
        graph.Filter.Text="VIBECODER test";
        Check(graph.Commits.Items.Count==2,"author column");
        graph.Commits.SelectedIndex=0;
        Press(graph.ListOnly);
        w.UpdateLayout();
        var clicked=(ListBoxItem)graph.Commits.ItemContainerGenerator.ContainerFromIndex(1);
        clicked.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,0,MouseButton.Right){RoutedEvent=Mouse.PreviewMouseDownEvent});
        Check(graph.Commits.SelectedItem is GitCommit choice&&choice.Hash==parent.Hash,"right-click selects the clicked filtered row");
        var menu=(MainWindow.TreeMenu)graph.Commits.ContextMenu;
        menu.Populate();
        var actions=menu.Items.OfType<MenuItem>().ToArray();
        Check(actions.Length==11&&actions[2].Items.Count==2&&actions[3].Header.ToString()!.Contains("main")&&actions.All(x=>x.IsEnabled),
            "commit context actions use active branch with sidebar closed");
        Check(actions.Select(x=>x.InputGestureText).Where(s=>s!="").SequenceEqual(["Ctrl+Shift+B","Ctrl+Shift+G","Ctrl+C","Ctrl+Shift+C"]),
            "graph menu shortcut labels");
        menu.Measure(new Size(900,900));menu.Arrange(new Rect(menu.DesiredSize));menu.UpdateLayout();
        CaptureElement(menu,"menu-commit");
        actions.Single(x=>x.Header.ToString()!.StartsWith("Сравнить")).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        await Expect(()=>view.LocalTab.IsVisible&&view.FileList.Items.Count==5&&view.Diff.Comparison!=null,"worktree comparison from list-only mode");
        view.FileList.SelectedItem=view.FileList.Items.Cast<CommitChange>().Single(x=>x.File.Path=="Services/Delivery.cs");
        await Expect(()=>view.Diff.Before.Text==parent.ShortHash&&view.Diff.After.Text=="Рабочая папка"&&
            view.Diff.Comparison?.Left.Any(l=>l.Text.Contains("5000m"))==true&&view.Diff.Comparison.Right.Any(l=>l.Text.Contains("not committed")),
            "worktree comparison uses clicked revision and local contents");
        Press(view.ChangesTab);
        await Expect(()=>view.FileList.Items.Count==4&&view.Diff.Comparison?.Deleted==0,"switch back to commit parent comparison");
        Press(view.CommitTab);
        graph.Filter.Text=parent.Date;
        Check(graph.Commits.Items.Contains(graph.Commits.SelectedItem)&&graph.Commits.Items.Cast<GitCommit>().Any(c=>c.Hash==parent.Hash),
            "displayed date and time");
        graph.Filter.Text=parent.Date.Replace("  "," ");
        Check(graph.Commits.Items.Cast<GitCommit>().Any(c=>c.Hash==parent.Hash),"date and time entered with a single space");
        graph.Filter.Text="main";
        Check(graph.Commits.Items.Count==1&&graph.Commits.SelectedItem is GitCommit {IsHead:true},"branch label");
        graph.Filter.Text=head.Hash;
        Check(graph.Commits.Items.Count==1,"paste a full hash");
        graph.Filter.Text="Ничего-нет-123";
        await Expect(()=>graph.Commits.Items.Count==0&&view.Header==null&&graph.Notice.Text.Contains("не найдены"),"empty result hides stale details");
        graph.Filter.Text=head.ShortHash;
        await Expect(()=>graph.Commits.Items.Count==1&&view.Header?.Commit.Hash==head.Hash,"filter by abbreviated hash");
        Press(graph.ClearFilter);
        await Expect(()=>graph.Commits.Items.Count==2&&view.Header?.Commit.Hash==head.Hash,"reset filter restores graph and selection");
        parent=(GitCommit)graph.Commits.Items[1];head=(GitCommit)graph.Commits.Items[0];
        var savedSize=graph.DetailRow.Height;
        Press(graph.ListOnly);
        graph.Commits.SelectedItem=parent;
        await Expect(()=>!view.IsVisible&&view.Header==null&&graph.DetailRow.ActualHeight==0&&graph.DividerRow.ActualHeight==0,
            "list-only uses full height without loading details");
        Press(graph.WithDetails);
        await Expect(()=>view.Header?.Commit==parent&&view.IsVisible&&graph.DetailRow.Height==savedSize,
            "restore split layout and show currently selected commit");
        graph.Commits.SelectedItem=head;
        await Expect(()=>view.Header?.Commit==head,"restore latest commit");
        Press(view.Enlarge);
        await Expect(()=>graph.HistoryRow.ActualHeight==0,"maximize commit details");
        GitDiffViewer? Inline(string name)=>Descendants<GitDiffViewer>(view.Overview)
            .FirstOrDefault(d=>d.IsVisible&&d.Inline&&d.FileTitle.Text.EndsWith(name));
        view.Files[0].Expanded=true;
        await Expect(()=>Inline("Delivery.cs")?.Comparison is {Added:5,Deleted:2},"inline code is read from the commit, ignoring local edits");
        Check(Inline("Delivery.cs")!.Comparison!.Right.Any(x=>x.Tokens?.Count>0),"committed code highlighting");
        await Capture(w,"git-commit-dark");
        Press(view.ToggleAll);
        Check(view.Files.All(f=>f.Expanded),"expand all also expands remaining collapsed files");
        await Expect(()=>Inline("Правила.txt")?.Comparison?.Left.Count==8,"second inline file");
        var other=Inline("Правила.txt")!;
        other.Charset.SelectedItem=windows;
        await Expect(()=>other.Comparison?.Left[4].Text=="четыре"&&other.Comparison.Right[4].Text=="ЧЕТЫРЕ"&&
            other.Comparison.Patch.Contains("Правила.txt"),"Windows-1251 hunk with UTF-8 paths on both sides");
        Check(Inline("Delivery.cs")!.Charset.SelectedIndex==0,"encoding is independent per file");
        w.UpdateLayout();
        Check(Descendants<ScrollViewer>(other.NewLines).First().ScrollableHeight<1,"short inline diff fits all lines");
        Press(other.Less);Press(other.Less);Press(other.More);
        await Expect(()=>Inline("Delivery.cs")?.Comparison?.Left[1].Number==5&&other.Comparison?.Left.Count==6,
            "context is shared by expanded files");
        Press(view.ChangesTab);
        await Expect(()=>view.Diff.Comparison?.Left[1].Number==5,"changes tab follows the expanded code file");
        Press(view.Diff.Less);Press(view.Diff.Less);
        await Expect(()=>view.Diff.Comparison?.Right.Count==7,"changes with no context");
        Press(view.Diff.Context);
        await Expect(()=>view.Diff.Comparison?.Left[1].Number==1&&!view.Diff.More.IsEnabled,"whole committed file");
        Press(view.Diff.Context);
        Press(view.CommitTab);
        await Expect(()=>Inline("Правила.txt")?.Comparison?.Left.Count==2,"hidden comparisons refresh to latest context");
        Press(view.ToggleAll);
        Check(view.Files.All(f=>!f.Expanded),"collapse all");
        Press(view.TreeTab);
        TreeViewItem? Node(ItemsControl control,string path)=>control.Items.OfType<TreeViewItem>()
            .FirstOrDefault(n=>n.Tag is GitEntry entry&&entry.Path==path);
        await Expect(()=>Node(view.FilesTree,"Services")!=null&&Node(view.FilesTree,"info.txt")!=null,"commit tree includes unchanged files");
        Check(Node(view.FilesTree,"old.txt")==null,"snapshot omits deleted file");
        Node(view.FilesTree,"info.txt")!.IsSelected=true;
        await Expect(()=>view.Preview.Content is TextBox t&&t.Text.Trim()=="File at HEAD"&&!view.CompareFile.IsVisible,
            "snapshot reads the stored blob instead of the working copy");
        var directory=Node(view.FilesTree,"Services")!;
        directory.IsExpanded=true;
        await Expect(()=>Node(directory,"Services/Правила.txt")!=null,"load snapshot subdirectory on demand");
        Node(directory,"Services/Правила.txt")!.IsSelected=true;
        await Expect(()=>view.Preview.Content is TextBox t&&t.Text.Contains("ЧЕТЫРЕ")&&view.CompareFile.IsVisible,
            "snapshot reuses the saved encoding");
        await Capture(w,"git-revision-tree");
        Press(view.CompareFile);
        await Expect(()=>windows.Equals(view.Diff.Charset.SelectedItem)&&view.Diff.Comparison?.Right[1].Text=="ЧЕТЫРЕ",
            "selected encoding persists between comparison modes");
        view.FileList.SelectedItem=view.Files.Single(f=>f.File.Code=="D");
        await Expect(()=>view.Diff.Comparison is {Added:0,Deleted:1},"deleted file compared to parent");
        view.FileList.SelectedItem=view.Files.Single(f=>f.File.Path=="sample.bin");
        await Expect(()=>view.Diff.Comparison?.Notice.Contains("Двоичный")==true,"committed binary notice");
        Press(view.Enlarge);
        await Expect(()=>graph.HistoryRow.ActualHeight>0,"restore graph");
        graph.Commits.SelectedItem=parent;
        graph.Commits.SelectedItem=head;
        graph.Commits.SelectedItem=parent;
        await Expect(()=>view.Header?.Commit==parent&&view.Files.Count==4&&view.Diff.Comparison is {Added:>0,Deleted:0}&&!view.FilesTree.HasItems,
            "root commit and rapid selection discard stale previews");
        async Task CreateFromMenu(int index,string name,string expectedDialog)
        {
            var popup=(MainWindow.TreeMenu)graph.Commits.ContextMenu;
            popup.Populate();
            var item=popup.Items.OfType<MenuItem>().ElementAt(index);
            bool confirmed=false;
            var timer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(30)};
            timer.Tick+=(_,_)=>{
                var dialog=w.OwnedWindows.OfType<Window>().FirstOrDefault(d=>d.IsVisible&&d.Title.StartsWith(expectedDialog));
                if(dialog==null)return;
                timer.Stop();
                var input=Descendants<TextBox>(dialog).First();
                input.Text=name;
                foreach(var option in Descendants<CheckBox>(dialog))option.IsChecked=false;
                confirmed=Descendants<TextBlock>(dialog).Any(t=>t.Text.Contains(parent.ShortHash));
                dialog.DialogResult=confirmed;
            };
            timer.Start();
            try
            {
                item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                await Expect(()=>confirmed&&!w.GitRunning&&graph.Details.Header?.Commit.Hash==head.Hash,"graph menu dialog uses selected revision: "+name);
            }
            finally{timer.Stop();}
            Check((await Git("rev-parse",name)).Trim()==parent.Hash&&(await Git("rev-parse","HEAD")).Trim()==head.Hash,
                "command created "+name+" at selected commit without switching");
        }
        await CreateFromMenu(0,"from-graph","Создать ветку");
        graph.Commits.SelectedIndex=1;
        await CreateFromMenu(1,"tag-from-graph","Создать тег");
        w.DiffSettings.Set(original);
    }
}
