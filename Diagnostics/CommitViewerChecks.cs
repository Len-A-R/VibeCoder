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
        var rules=Path.Combine(src,"Rules.txt");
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
        File.WriteAllText(rules,"one\ntwo\nthree\nfour\nfive\nsix\nseven\n");
        File.WriteAllText(obsolete,"old\n");
        await Git("add","-A");
        await Git("commit","-qm","Добавить расчёт доставки");
        File.WriteAllText(path,initial.Replace("5000m","3000m").Replace("350m","250m")
            .Replace("        if (amount >=", "        if (amount < 0)\n            throw new ArgumentOutOfRangeException();\n\n        if (amount >="));
        File.WriteAllText(rules,File.ReadAllText(rules).Replace("four","FOUR"));
        File.Delete(obsolete);
        File.WriteAllBytes(Path.Combine(repo,"sample.bin"),[1,2,0,3]);
        await Git("add","-A");
        await Git("commit","-qm","Изменить тарифы и проверить сумму заказа");
        File.WriteAllText(path,"// not committed");
        static void Press(Button b)=>b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        async Task Expect(Func<bool> ready,string description)
        {
            for(int i=0;i<240&&!ready();i++)await Task.Delay(25,cancel);
            Check(ready(),description);
        }
        var original=w.DiffSettings.Lines;
        w.DiffSettings.Set(new(3,3));
        w.Pref.Dark=true;w.ApplyTheme();
        w.Switch(repo);
        w.Open(w.Lookup("git-graph")!);
        var graph=(GitGraph)w.Dock.ActiveContent;
        var view=graph.Details;
        await Expect(()=>view.Files.Count==4&&graph.Commits.Items.Count==2,"commit viewer shows all changes");
        var parent=(GitCommit)graph.Commits.Items[1];
        var head=(GitCommit)graph.Commits.Items[0];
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
        await Expect(()=>Inline("Rules.txt")?.Comparison?.Left.Count==8,"second inline file");
        var other=Inline("Rules.txt")!;
        w.UpdateLayout();
        Check(Descendants<ScrollViewer>(other.NewLines).First().ScrollableHeight<1,"short inline diff fits all lines");
        other.BeforeLines.Text="1";other.AfterLines.Text="3";other.ApplyContext();
        await Expect(()=>Inline("Delivery.cs")?.Comparison?.Left[1].Number==6&&other.Comparison?.Left.Count==6,
            "context is shared by expanded files");
        Press(view.ChangesTab);
        await Expect(()=>view.Diff.Comparison?.Left[1].Number==6,"changes tab follows the expanded code file");
        view.Diff.BeforeLines.Text="0";view.Diff.AfterLines.Text="0";view.Diff.ApplyContext();
        await Expect(()=>view.Diff.Comparison?.Right.Count==7,"changes with no context");
        Press(view.Diff.Context);
        await Expect(()=>view.Diff.Comparison?.Left[1].Number==1&&!view.Diff.BeforeLines.IsEnabled,"whole committed file");
        Press(view.Diff.Context);
        Press(view.CommitTab);
        await Expect(()=>Inline("Rules.txt")?.Comparison?.Left.Count==2,"hidden comparisons refresh to latest context");
        Press(view.ToggleAll);
        Check(view.Files.All(f=>!f.Expanded),"collapse all");
        Press(view.ChangesTab);
        view.FileList.SelectedItem=view.Files.Single(f=>f.File.Code=="D");
        await Expect(()=>view.Diff.Comparison is {Added:0,Deleted:1},"deleted file compared to parent");
        view.FileList.SelectedItem=view.Files.Single(f=>f.File.Path=="sample.bin");
        await Expect(()=>view.Diff.Comparison?.Notice.Contains("Двоичный")==true,"committed binary notice");
        Press(view.Enlarge);
        await Expect(()=>graph.HistoryRow.ActualHeight>0,"restore graph");
        graph.Commits.SelectedItem=parent;
        graph.Commits.SelectedItem=head;
        graph.Commits.SelectedItem=parent;
        await Expect(()=>view.Header?.Commit==parent&&view.Files.Count==3&&view.Diff.Comparison is {Added:>0,Deleted:0},
            "root commit and rapid selection discard stale previews");
        w.DiffSettings.Set(original);
    }
}
