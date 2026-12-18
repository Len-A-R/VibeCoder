using System.Windows.Automation;
using static VibeCoder.MainWindow;

namespace VibeCoder;

internal static partial class SelfTest
{
    // The context menu of "Local changes": every command on a real temporary repository.
    static async Task ContextMenuChecks(MainWindow w,GitPanel p,string repo,string src,Func<string[],Task<string>> git,
        Func<Func<bool>,string,Task> expect,CancellationToken cancel)
    {
        Task<string> Git(params string[] args)=>git(args);
        async Task Layout(){await w.Dispatcher.InvokeAsync(()=>{},System.Windows.Threading.DispatcherPriority.ApplicationIdle);w.UpdateLayout();}
        TreeViewItem? Node(string path)=>Descendants<TreeViewItem>(p.Working).Concat(Descendants<TreeViewItem>(p.Staged))
            .FirstOrDefault(n=>n.ToolTip as string==path);
        List<string> Titles(ItemsControl menu)=>menu.Items.OfType<MenuItem>().Select(i=>(string)i.Header).ToList();
        MenuItem Item(string node,params string[] path)
        {
            var menu=(TreeMenu)(Node(node)??throw new Exception("Missing node "+node)).ContextMenu;
            menu.Populate();
            ItemsControl level=menu;MenuItem? item=null;
            foreach(string title in path)
            {
                item=level.Items.OfType<MenuItem>().FirstOrDefault(i=>(string)i.Header==title)
                    ??throw new Exception("Missing menu item "+title+" in "+string.Join(" | ",Titles(level)));
                level=item;
            }
            return item!;
        }
        void Run(string node,params string[] path)
        {
            Check(p.Idle,"panel idle before: "+string.Join(" › ",path));
            var item=Item(node,path);
            Check(item.IsEnabled,"menu item enabled: "+string.Join(" › ",path));
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        }
        var answers=new Dictionary<string,string?>();
        p.Answer=title=>answers.GetValueOrDefault(title);
        try
        {
            File.WriteAllText(Path.Combine(repo,"build.log"),"temporary output");
            Directory.CreateDirectory(Path.Combine(repo,"Tests","Fixtures"));
            File.WriteAllText(Path.Combine(repo,"Tests","Fixtures","data.tmp"),"fixture");
            p.RefreshButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await expect(()=>Node(src)!=null&&Node("build.log")!=null&&Node("sample.bin")!=null&&p.Idle,"changed and new files listed for the menu");
            var menu=(TreeMenu)Node(src)!.ContextMenu;menu.Populate();
            // LFS appears only where git-lfs is installed.
            var titles=Titles(menu).Where(t=>t!="LFS").ToList();
            Check(titles.Take(12).SequenceEqual(["Открыть","Открыть в программе по умолчанию","Показать в Проводнике","Авторство строк (Blame)…",
                "История файла…","Добавить в индекс","Отменить изменения…","Добавить всё в индекс","Отложить файл…","Сохранить как патч…",
                "Копировать путь","Копировать полный путь"])&&titles.Count==13&&titles[12] is "Сравнить во внешней программе" or "Настроить внешнее сравнение…",
                "file menu: open, history, index, discard, stash, patch and paths — "+string.Join(" | ",titles));
            var newFile=(TreeMenu)Node("sample.bin")!.ContextMenu;newFile.Populate();
            Check(Titles(newFile).Contains("Игнорировать")&&!Item("sample.bin","Авторство строк (Blame)…").IsEnabled&&
                !Item("sample.bin","История файла…").IsEnabled,"a new file can be ignored and has no history");
            Check(Item("Services","Добавить папку в индекс").IsEnabled&&Item("Services","Отменить изменения…").IsEnabled,"folders have the same commands");
            menu.PlacementTarget=Node(src);menu.IsOpen=true;await Layout();
            CaptureElement(menu,"git-local-menu");
            menu.IsOpen=false;

            Run(src,"Копировать полный путь");
            Check(Clipboard.GetText()==Path.Combine(repo,src.Replace('/','\\')),"copy the full path");
            Run(src,"Копировать путь");
            Check(Clipboard.GetText()==src,"copy the repository path");

            int commits=(await Git("log","--follow","--format=%H","--",src)).Split('\n',StringSplitOptions.RemoveEmptyEntries).Length;
            Run(src,"История файла…");
            await expect(()=>commits>0&&w.OwnedWindows.OfType<GitFileWindow>().Any(x=>x.Title.StartsWith("История")&&x.Ready&&x.Revisions.Count==commits),
                "file history lists the commits of the file");
            var history=w.OwnedWindows.OfType<GitFileWindow>().First(x=>x.Title.StartsWith("История"));
            await expect(()=>Descendants<GitDiffViewer>(history).Any(d=>d.Comparison!=null),"file history shows the change of the selected commit");
            await Capture(history,"git-file-history");history.Close();
            Run(src,"Авторство строк (Blame)…");
            int lines=(await Git("show","HEAD:"+src)).TrimEnd('\n').Split('\n').Length;
            await expect(()=>w.OwnedWindows.OfType<GitFileWindow>().Any(x=>x.Title.StartsWith("Авторство")&&x.Ready&&x.Rows.Count(r=>r.New!=null)>=lines),
                "blame shows the author of every line");
            var blame=w.OwnedWindows.OfType<GitFileWindow>().First(x=>x.Title.StartsWith("Авторство"));
            var shown=blame.Rows.ToList();
            Check(blame.Revisions.Count==commits+1&&blame.Revisions[0].Pending&&blame.Current==0,"blame starts at the working copy above the file commits");
            Check(shown.Where(r=>r.New!=null).All(r=>r.Owner!=null)&&shown.Any(r=>r.Kind=="new"&&r.Owner!.Pending)&&
                shown.First().Head!=null,"every line has its commit, uncommitted lines are marked and blocks are annotated");
            await Capture(blame,"git-file-blame");
            blame.Choose(1);
            await expect(()=>blame.Ready&&blame.Current==1&&blame.Rows.All(r=>r.Owner is {Pending:false}),"blame of a commit has no uncommitted lines");
            await Capture(blame,"git-file-blame-commit");blame.Close();

            string patch=Path.Combine(App.DataDir,"discount.patch");
            answers["Патч"]=patch;
            Run(src,"Сохранить как патч…");
            await expect(()=>File.Exists(patch)&&p.Idle,"save the change of one file as a patch");
            string text=File.ReadAllText(patch);
            Check(text.Contains("diff --git a/"+src)&&text.Contains("+// Price calculation")&&!text.Contains("sample.bin"),"the patch holds only the chosen file");
            File.Delete(patch);
            Run("Tests/Fixtures","Сохранить как патч…");
            await expect(()=>File.Exists(patch)&&p.Idle,"save a folder of new files as a patch");
            Check(File.ReadAllText(patch).Contains("new file mode")&&File.ReadAllText(patch).Contains("+fixture"),"new files enter the patch");

            Run("build.log","Игнорировать","Все файлы *.log");
            await expect(()=>Node("build.log")==null&&Node(".gitignore")!=null&&p.Idle,"ignore by extension hides the file");
            Check(File.ReadAllText(Path.Combine(repo,".gitignore")).Contains("*.log"),"the rule is written to .gitignore");
            Run("Tests/Fixtures","Игнорировать","Папку Tests/Fixtures/");
            await expect(()=>Node("Tests/Fixtures/data.tmp")==null&&p.Idle,"ignore a folder");

            string untouched=(await Git("diff","--name-only")).Trim();
            answers["Отложить"]="Скидки";
            Run(src,"Отложить файл…");
            await expect(()=>Node(src)==null&&p.Idle,"stash only the chosen file");
            Check((await Git("stash","list")).Contains("Скидки")&&Node("sample.bin")!=null&&Node(".gitignore")!=null,
                "other changes stay in the working copy");
            await Git("stash","pop");
            await expect(()=>Node(src)!=null&&p.Idle,"the stashed file comes back");
            Check((await Git("diff","--name-only")).Trim()==untouched,"stash and pop restore the same changes");

            answers["Отменить изменения"]=null;
            Run(src,"Отменить изменения…");
            await Task.Delay(200,cancel);
            Check(Node(src)!=null,"declined confirmation keeps the change");
            answers["Отменить изменения"]="";
            Run(src,"Отменить изменения…");
            await expect(()=>Node(src)==null&&p.Idle,"discard the changes of a tracked file");
            Check(!(await Git("status","--porcelain")).Contains(src),"the file matches the last commit");

            Run("sample.bin","Добавить в индекс");
            await expect(()=>Node("sample.bin") is {} n&&Descendants<TreeViewItem>(p.Staged).Contains(n)&&p.Idle,"stage from the menu");
            Run("sample.bin","Убрать из индекса");
            await expect(()=>Node("sample.bin") is {} n&&Descendants<TreeViewItem>(p.Working).Contains(n)&&p.Idle,"unstage from the menu");
        }
        finally{p.Answer=null;}
    }
}
