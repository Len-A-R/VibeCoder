using System.Windows.Controls.Primitives;
using static VibeCoder.MainWindow;

namespace VibeCoder;

internal static partial class SelfTest
{
    static async Task LocalChangesChecks(MainWindow w,CancellationToken cancel)
    {
        var repo=Directory.CreateDirectory(Path.Combine(App.DataDir,"Shop")).FullName;
        Task<string> Git(params string[] args)=>MainWindow.GitRead(repo,cancel,args);
        await Git("init","-q","-b","feature/discounts");
        await Git("config","--local","user.name","Test");
        await Git("config","--local","user.email","test@example.test");
        await Git("config","--local","commit.gpgSign","false");
        await Git("config","--local","core.hooksPath",Path.Combine(repo,"no-hooks"));
        void Write(string name,string content)
        {
            var path=Path.Combine(repo,name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path,content);
        }
        const string src="Services/DiscountService.cs";
        const string code="""
            using System;
            using System.Collections.Generic;

            namespace Shop.Services;

            public sealed class DiscountService
            {
                private const decimal Rate = 0.05m;
                private const decimal Minimum = 5000m;

                public decimal Apply(decimal price)
                {
                    if (price < Minimum)
                        return price;

                    var discount = price * Rate;
                    return price - discount;
                }

                public string Format(decimal amount)
                {
                    return amount.ToString("F2");
                }
            }
            """;
        Write(src,code);
        Write("Models/Order.cs","public record Order(int Id);");
        Write("Resources/Rules.json","{}");
        await Git("add","-A");
        w.Switch(repo);
        w.Open(w.Lookup("git")!);
        var p=(GitPanel)w.Dock.ActiveContent;
        static void Press(ButtonBase b)=>b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        async Task Expect(Func<bool> ready,string description)
        {
            for(int i=0;i<240&&!ready();i++)await Task.Delay(25,cancel);
            Check(ready(),description+" "+p.Alert.Text);
        }
        await Expect(()=>p.Unstage.IsEnabled&&p.Comparison!=null,"staged changes ready in initial repository");
        Check(!p.Commit.IsEnabled&&!p.Amend.IsEnabled,"no commit with blank subject and no amend on unborn branch");
        p.Subject.Text="Базовые условия";p.Description.Text="Начальная версия";
        Press(p.Commit);
        await Expect(()=>p.Amend.IsEnabled&&!p.Staged.HasItems&&!p.Working.HasItems&&p.Subject.Text=="","create first commit and refresh clean view");
        Check((await Git("log","-1","--format=%B")).Contains("Начальная версия"),"UTF-8 commit description");
        await Capture(w,"git-clean");
        var updated=code.Replace("0.05m","0.10m").Replace("5000m","3000m")
            .Replace("        if (price < Minimum)","        if (price < 0)\n            throw new ArgumentOutOfRangeException();\n\n        if (price < Minimum)")
            .Replace("        return price - discount;","        var total = price - discount;\n        return Math.Round(total, 2);")
            .Replace("F2","N2");
        Write(src,updated+"\n"+string.Concat(Enumerable.Repeat("// Price calculation\n",45)));
        Write("Models/Order.cs","public record Order(int Id, decimal Price);");
        Write("Models/Discount.cs","public record Discount(decimal Rate);");
        Write("Tests/DiscountTests.cs","class DiscountTests { }");
        Write("Tests/OrderTests.cs","class OrderTests { }");
        Write("README.md","## Discount rules");
        await Git("add","--","Models");
        await Git("mv","Resources/Rules.json","Resources/Discounts.json");
        await Expect(()=>p.Stage.IsEnabled&&p.Staged.HasItems&&p.WorkingCount.Text.EndsWith("4")&&
            p.StagedCount.Text.EndsWith("3"),"automatic refresh after external changes and staging");
        p.Select(new(GitGroup.Staged,'R',"Resources/Discounts.json","Resources/Rules.json"));
        await Expect(()=>p.Comparison?.Patch.Contains("rename from")==true,"staged rename keeps both paths");
        Press(p.Unstage);
        await Expect(()=>p.StageAll.IsEnabled&&p.Selection?.Path=="Resources/Discounts.json"&&p.Selection.Group==GitGroup.Untracked,"unstage both sides of rename");
        p.Filter.Text="Resources/";
        Press(p.StageAll);
        await Expect(()=>p.Unstage.IsEnabled&&p.Selection?.Code=='R'&&!p.Working.HasItems,"restage rename with removed source");
        p.Filter.Clear();
        p.Select(new(GitGroup.Working,'M',src));
        await Expect(()=>p.Comparison is {Added:>4,Deleted:>0}&&p.Diff.FileTitle.Text==src,"two-sided diff for selected file");
        var diff=p.Comparison!;
        Check(diff.Left.Count==diff.Right.Count&&diff.Left.Any(l=>l.Kind=="gap")&&diff.Blocks.Count>=3,"aligned replacements, spacers and change blocks");
        Check(diff.Left.Any(l=>l.Tokens?.Count>0)&&diff.Right.Any(l=>l.Tokens?.Count>0),"syntax highlighted on both sides");
        var saved=w.DiffSettings.Lines;
        p.Diff.BeforeLines.Text="1";p.Diff.AfterLines.Text="2";p.Diff.ApplyContext();
        await Expect(()=>p.Comparison is { Left.Count:>5 } view&&view.Left[1].Number==7&&view.Left[5].Number==11,
            "independent context before and after a change");
        Check(new GitDiffSettings(w.Db).Lines==new DiffContext(1,2),"context settings persist");
        p.Diff.BeforeLines.Text="0";p.Diff.AfterLines.Text="0";p.Diff.ApplyContext();
        await Expect(()=>p.Comparison is {} only&&only.Left.Count>0&&only.Left.All(l=>l.Kind!="context"),"zero context shows only changed lines");
        w.DiffSettings.Set(saved);
        await Expect(()=>p.Comparison?.Left.Count==diff.Left.Count,"restore saved context");
        const string example="@@ -10,7 +10,8 @@\n a\n b\n+add\n c\n d\n e\n-old\n+new\n f\n";
        var divided=GitComparison.Parse(example,new(0,2));
        Check(divided.Blocks.Count==2&&divided.Left.Select(l=>l.Number).SequenceEqual(new int?[]{null,null,12,13,null,15,16})&&
            divided.Right[1].Number==12&&divided.Right[5].Number==16,"separate nearby changes without drifting line numbers");
        var merged=GitComparison.Parse(example,new(2,1));
        Check(merged.Blocks.Count==2&&merged.Left.Count(l=>l.Kind=="hunk")==1&&merged.Left.Count(l=>l.Kind=="context")==6,
            "adjacent context ranges coalesce without duplicates");
        p.Subject.Text="Обновить правила расчёта скидок";
        p.Description.Text="Учитывать сумму заказа при выборе скидки.";
        var width=w.Width;
        w.Width=1550;
        w.Pref.Dark=false;w.ApplyTheme();w.SelectCategory("git",false);
        w.Open(w.Lookup("git")!);
        await Expect(()=>p.Comparison!=null&&p.Selection?.Path==src&&p.Stage.IsEnabled,"restore selection after tab switch");
        await Capture(w,"git-local");
        Press(p.Diff.Context);
        await Expect(()=>p.Comparison!=null&&p.Comparison!=diff&&p.Selection?.Path==src,"whole-file view");
        Press(p.Diff.Next);Press(p.Diff.Next);
        await Expect(()=>p.Diff.OldLines.SelectedIndex==diff.Blocks[1]&&p.Diff.NewLines.SelectedIndex==diff.Blocks[1],"navigate between hunks");
        var left=Descendants<ScrollViewer>(p.Diff.OldLines).First();
        var right=Descendants<ScrollViewer>(p.Diff.NewLines).First();
        await w.Dispatcher.InvokeAsync(()=>{},System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        right.ScrollToVerticalOffset(180);
        await Task.Delay(150,cancel);
        var savedOffset=right.VerticalOffset;
        Check(savedOffset>0&&Math.Abs(left.VerticalOffset-savedOffset)<1,$"synchronized diff scrolling {left.VerticalOffset} / {savedOffset}");
        File.AppendAllText(Path.Combine(repo,src),"// externally saved\n");
        await Expect(()=>p.Comparison?.Patch.Contains("+// externally saved")==true,"automatic diff refresh when already modified file changes again");
        await Task.Delay(150,cancel);
        Check(Math.Abs(right.VerticalOffset-savedOffset)<1&&Math.Abs(left.VerticalOffset-savedOffset)<1,
            $"automatic refresh preserves diff offset {left.VerticalOffset} / {right.VerticalOffset}");
        Write("Tests/Temporary.cs","class Temporary { }");
        await Expect(()=>p.WorkingCount.Text.EndsWith("5"),"automatic detection of untracked file");
        Check(p.Subject.Text=="Обновить правила расчёта скидок"&&p.Description.Text.Contains("Учитывать")&&p.Selection?.Path==src,
            "automatic refresh retains selected file and draft");
        File.Delete(Path.Combine(repo,"Tests/Temporary.cs"));
        await Expect(()=>p.WorkingCount.Text.EndsWith("4"),"automatic detection of removed file");
        p.Filter.Text="README.md";
        await Git("add","--","README.md");
        await Expect(()=>p.Selection?.Group==GitGroup.Staged&&p.Selection.Path=="README.md"&&p.Filter.Text=="README.md"&&
            p.Unstage.IsEnabled,"automatic refresh after external git add preserves the filter");
        await Git("restore","--staged","--","README.md");
        await Expect(()=>p.Selection?.Group==GitGroup.Untracked&&p.Stage.IsEnabled,"automatic refresh after external unstage");
        p.Filter.Text="Tests/";
        Press(p.StageAll);
        await Expect(()=>!p.Working.HasItems&&p.UnstageAll.IsEnabled,"stage only files visible through filter");
        Check(!(await Git("diff","--cached","--name-only")).Contains(src),"filtered staging excludes hidden paths");
        Press(p.UnstageAll);
        await Expect(()=>!p.Staged.HasItems&&p.StageAll.IsEnabled,"unstage filtered files");
        p.Filter.Clear();
        var previous=(await Git("rev-parse","HEAD")).Trim();
        await Git("add","--","README.md");
        Press(p.Commit);
        await Expect(()=>p.Alert.Text.Contains("индекс изменились"),"refuse stale index");
        Check((await Git("rev-parse","HEAD")).Trim()==previous,"stale index does not create commit");
        Press(p.RefreshButton);
        await Expect(()=>p.Commit.IsEnabled&&p.Staged.HasItems,"refresh changed index");
        Press(p.Commit);
        await Expect(()=>p.Subject.Text==""&&!p.Staged.HasItems&&p.Amend.IsEnabled,"commit only staged files");
        Check((await Git("diff","--name-only")).Contains(src),"unstaged file preserved after commit");
        p.Subject.Text="Черновик";
        p.Amend.IsChecked=true;Press(p.Amend);
        await Expect(()=>p.Subject.Text=="Обновить правила расчёта скидок"&&p.Commit.IsEnabled,"amend loads last message");
        p.Amend.IsChecked=false;Press(p.Amend);
        Check(p.Subject.Text=="Черновик","cancel amend restores draft");
        p.Amend.IsChecked=true;Press(p.Amend);
        await Expect(()=>p.Commit.IsEnabled,"amend ready");
        p.Subject.Text="Уточнить правила";
        await p.CommitIndex(true);
        await Expect(()=>p.Amend.IsEnabled&&p.Amend.IsChecked==false,"amend refresh");
        Check((await Git("rev-list","--count","HEAD")).Trim()=="2"&&(await Git("log","-1","--format=%s")).Trim()=="Уточнить правила","amend replaces last commit");
        File.WriteAllBytes(Path.Combine(repo,"sample.bin"),[0,1,2,3,4,0]);
        Press(p.RefreshButton);
        await Expect(()=>p.StageAll.IsEnabled&&p.WorkingCount.Text.EndsWith("4"),"new binary appears after refresh");
        p.Select(new(GitGroup.Untracked,'?',"sample.bin"));
        await Expect(()=>p.Comparison?.Notice.Contains("Двоичный")==true,"binary file hint instead of text diff");
        w.Width=width;
    }
}
