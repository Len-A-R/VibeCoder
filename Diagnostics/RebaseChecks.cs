using System.Windows.Threading;

namespace VibeCoder;

internal static partial class SelfTest
{
    static async Task RebaseChecks(MainWindow w,string repo,CancellationToken cancel)
    {
        Task<string> Git(params string[] args)=>MainWindow.GitRead(repo,cancel,args);
        await Git("config","--local","user.name","Test");
        await Git("config","--local","user.email","test@example.test");
        await Git("config","--local","commit.gpgSign","false");
        await Git("config","--local","core.hooksPath",Path.Combine(App.DataDir,"no-hooks"));
        var before=await Git("rev-parse","HEAD");
        bool stopped=false;
        try{await MainWindow.RebaseProcess(repo,w.Pref,cancel,"refs/remotes/origin/main");}
        catch(IOException){stopped=Directory.Exists(Path.Combine(repo,".git","rebase-merge"));}
        Check(stopped,"Rebase stops on conflicts");
        await MainWindow.RebaseProcess(repo,w.Pref,cancel,"--abort");
        Check(await Git("rev-parse","HEAD")==before,"Rebase abort restores original history");
        await Git("switch","-qc","base-rebase","HEAD~1");
        File.WriteAllText(Path.Combine(repo,"base.txt"),"base");
        await Git("add","--","base.txt");
        await Git("commit","-qm","Добавить основу");
        await GitOperations.Checkout(repo,"main",cancel);
        await MainWindow.RebaseProcess(repo,w.Pref,cancel,"--no-autostash","--no-rebase-merges","refs/heads/base-rebase");
        Check(await Git("rev-parse","HEAD~1")==await Git("rev-parse","base-rebase")&&File.ReadAllText(Path.Combine(repo,"file.txt"))=="local",
            "Rebase moves local commit onto selected base");
        var plan=Path.Combine(App.DataDir,"git-rebase-todo");
        File.WriteAllText(plan,"pick 17afcde Добавить дерево веток\npick 23ab456 Обновить команды Git\npick a384ef1 Уточнить названия\n\n# ignored\n");
        var editor=new GitRebaseEditor(plan,true){WindowStartupLocation=WindowStartupLocation.Manual,Left=-12000,Top=-12000,ShowInTaskbar=false};
        var task=w.Dispatcher.InvokeAsync(()=>{
            try
            {
                editor.Steps.Move(1,0);editor.UpdateLayout();
                var combos=Descendants<ComboBox>(editor).ToArray();
                Check(combos.Length==3&&combos.All(x=>x.Items.Count==6),"interactive Rebase editor shows six actions");
                combos[2].SelectedValue="fixup";
                editor.UpdateLayout();
                CaptureElement((FrameworkElement)editor.Content,"git-rebase");
                editor.Confirm.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            finally{if(editor.IsVisible)editor.Close();}
        },DispatcherPriority.ApplicationIdle);
        bool? result=editor.ShowDialog();
        await task;
        var lines=File.ReadAllLines(plan);
        Check(result==true&&lines[0].StartsWith("pick 23ab456")&&lines[2].StartsWith("fixup a384ef1"),
            "interactive Rebase saves reordered todo and fixup");
    }
}
