using System.Diagnostics;
using System.Windows.Input;
using Microsoft.Win32;
using static VibeCoder.MainWindow;

namespace VibeCoder;

// The context menu of a file in "Commit", "Changes" and "File tree" of the selected commit.
internal partial class GitCommitDetails
{
    CancellationToken lifetime;

    // The file the list menu was opened for. The self-check sets it directly.
    internal CommitChange? MenuTarget {get;set;}
    // The self-check answers confirmations and file choices by dialog title. Nothing else sets it.
    internal Func<string,string?>? Answer;
    bool Confirm(string title,string question)=>Answer!=null?Answer(title)!=null:host.GitConfirm(title,question);

    void InitializeMenus()
    {
        _=GitPanel.lfs.Value;
        ListMenu(FileList,false);
        ListMenu(Overview,true);
    }

    void ListMenu(ListBox list,bool overview)
    {
        var menu=new TreeMenu(host,m=>{if(MenuTarget!=null&&Header!=null)ChangeMenu(m,MenuTarget,overview||!local);},graph:true);
        list.ContextMenu=menu;
        list.ContextMenuOpening+=(_,e)=>{
            MenuTarget=Target(list,e.OriginalSource as DependencyObject)??(e.CursorLeft<0&&!overview?list.SelectedItem as CommitChange:null);
            if(MenuTarget==null||Header==null){e.Handled=true;return;}
            if(!overview)list.SelectedItem=MenuTarget;
            menu.Populate();
            if(menu.Items.Count==0)e.Handled=true;
        };
        list.PreviewKeyDown+=(_,e)=>{
            MenuTarget=overview?Target(list,Keyboard.FocusedElement as DependencyObject):list.SelectedItem as CommitChange;
            if(MenuTarget!=null&&Header!=null)menu.Shortcut(e);
        };
    }

    // The row under the pointer. An expanded inline comparison keeps its own selection and copying.
    static CommitChange? Target(ListBox list,DependencyObject? source)
    {
        for(var node=source;node!=null;node=node is Visual||node is System.Windows.Media.Media3D.Visual3D?VisualTreeHelper.GetParent(node):LogicalTreeHelper.GetParent(node))
        {
            if(node is GitDiffViewer)return null;
            if(node is ListBoxItem item)return item.DataContext as CommitChange;
            if(node==list)return null;
        }
        return null;
    }

    string Full(string path)=>Path.GetFullPath(Path.Combine(repository,path.Replace('/',Path.DirectorySeparatorChar)));

    void ChangeMenu(TreeMenu m,CommitChange row,bool showTree)
    {
        var commit=Header!.Commit;
        string root=repository,path=row.File.Path,full=Full(path);
        bool removed=row.File.Code=="D",added=row.File.Code=="A";
        string parent=commit.Parents.FirstOrDefault()??"";
        OpenEntries(m,full,true);
        if(GitConfig.Current.Diff.Path=="")m.Entry("Настроить внешнее сравнение…",()=>host.ExternalComparison(row.Request.Source));
        else m.Submenu("Внешнее сравнение",()=>{
            m.Entry(row.Request.Source.WorktreeBase!=null?commit.ShortHash+" ↔ рабочая папка":"С предыдущей версией",
                ()=>host.ExternalComparison(row.Request.Source));
            if(row.Request.Source.WorktreeBase==null)
                m.Entry("С рабочей папкой",()=>host.ExternalComparison(new(root,path,commit.ShortHash,"Рабочая папка",WorktreeBase:commit.Hash)));
        });
        m.Entry("Показать в Проводнике",()=>GitPanel.Reveal(full));
        m.Line();
        m.Submenu("Вернуть файл к версии",()=>{
            m.Command("Из коммита "+commit.ShortHash+"…",(r,c)=>ResetFile(r,path,commit.Hash,commit.ShortHash,c),!removed);
            m.Command(parent==""?"До коммита…":"До коммита · "+parent[..8]+"…",(r,c)=>ResetFile(r,path,parent,parent[..8],c),parent!=""&&!added);
        });
        m.Line();
        HistoryEntries(m,path,commit.Hash);
        if(showTree)m.Entry("Показать в дереве файлов",()=>RevealInTree(path),!removed);
        m.Line();
        LfsEntries(m,path);
        m.Command("Сохранить как…",(r,c)=>SaveVersion(r,path,removed?parent:commit.Hash,c),!removed||parent!="",changes:false);
        m.Line();
        CopyEntries(m,path,full);
    }

    // Commands run like the graph's own: Local changes need not be open.
    void NodeMenu(TreeViewItem node,GitEntry entry)
    {
        var menu=new TreeMenu(host,m=>EntryMenu(m,entry),graph:true);
        node.ContextMenu=menu;
        node.ContextMenuOpening+=(_,_)=>menu.Populate();
        node.KeyDown+=(_,e)=>{if(node.IsKeyboardFocused)menu.Shortcut(e);};
    }

    void EntryMenu(TreeMenu m,GitEntry entry)
    {
        if(Header==null)return;
        var commit=Header.Commit;
        string full=Full(entry.Path);
        bool file=entry.Kind=="blob";
        if(file)OpenEntries(m,full,false);
        m.Entry("Показать в Проводнике",()=>GitPanel.Reveal(full));
        if(file)
        {
            m.Line();
            HistoryEntries(m,entry.Path,commit.Hash);
            m.Line();
            m.Command("Сохранить как…",(r,c)=>SaveVersion(r,entry.Path,commit.Hash,c),changes:false);
            LfsEntries(m,entry.Path);
        }
        m.Line();
        CopyEntries(m,entry.Path,full);
    }

    void OpenEntries(TreeMenu m,string full,bool line)
    {
        bool exists=File.Exists(full);
        m.Entry("Открыть",()=>host.OpenFile(full),exists&&Results.InDirectory(full,host.Pref.Folder),"Ctrl+Shift+O");
        if(line)m.Entry("Открыть в программе по умолчанию",()=>Process.Start(new ProcessStartInfo(full){UseShellExecute=true})?.Dispose(),exists);
    }
    void HistoryEntries(TreeMenu m,string path,string start)
    {
        string root=repository;
        m.Entry("Авторство строк (Blame)…",()=>new GitFileWindow(host,root,path,true,lifetime,start).Show());
        m.Entry("История файла…",()=>new GitFileWindow(host,root,path,false,lifetime,start).Show());
    }
    void LfsEntries(TreeMenu m,string path)
    {
        if(GitPanel.lfs.Value is not {IsCompletedSuccessfully:true,Result:true})return;
        m.Submenu("LFS",()=>{
            string extension=Path.GetExtension(path);
            if(extension.Length>1)m.Command("Отслеживать «*"+extension+"» через LFS",(r,c)=>TrackLfs(r,"*"+extension,c));
            m.Command("Отслеживать «"+path+"» через LFS",(r,c)=>TrackLfs(r,path,c));
        });
    }
    static void CopyEntries(TreeMenu m,string path,string full)
    {
        m.Entry("Копировать путь",()=>Clipboard.SetText(path),shortcut:"Ctrl+C");
        m.Entry("Копировать полный путь",()=>Clipboard.SetText(full),shortcut:"Ctrl+Shift+C");
    }

    async Task<bool> ResetFile(string root,string path,string revision,string label,CancellationToken cancel)
    {
        if(!Confirm("Вернуть файл",path+"\n\nЗаменить файл в рабочей папке и индексе версией "+label+
            "?\n\nНезакоммиченные правки этого файла будут потеряны."))return false;
        await GitRun(root,cancel,null,false,"checkout",revision,"--",":(top,literal)"+path);
        return true;
    }
    async Task<bool> TrackLfs(string root,string pattern,CancellationToken cancel)
    {
        if(!Confirm("Git LFS","Отслеживать «"+pattern+"» через Git LFS?\n\nПравило будет записано в .gitattributes. Уже добавленные в историю файлы не переносятся."))return false;
        await GitRun(root,cancel,null,false,"lfs","track","--",pattern);
        return true;
    }

    // Saves the stored file with the checkout filters applied: line endings and LFS content as in a working copy.
    async Task<bool> SaveVersion(string root,string path,string revision,CancellationToken cancel)
    {
        string? target=Answer!=null?Answer("Сохранить как"):null;
        if(Answer==null)
        {
            var save=new SaveFileDialog{Title="Сохранить версию "+revision[..Math.Min(8,revision.Length)],FileName=Path.GetFileName(path),
                OverwritePrompt=true,Filter="Все файлы (*.*)|*.*"};
            if(save.ShowDialog(Window.GetWindow(this))==true)target=save.FileName;
        }
        if(target==null)return false;
        string temporary=target+".vibecoder-part";
        using var process=Process.Start(GitStartInfo(root,"cat-file","--filters",revision+":"+path))
            ??throw new InvalidOperationException("Git не запустился.");
        using var stop=cancel.Register(()=>{try{process.Kill(true);}catch(InvalidOperationException){}});
        var errors=process.StandardError.ReadToEndAsync(CancellationToken.None);
        try
        {
            await using(var output=File.Create(temporary))
                await process.StandardOutput.BaseStream.CopyToAsync(output,cancel);
            await process.WaitForExitAsync(cancel);
            if(process.ExitCode!=0)throw new IOException((await errors).Trim());
            File.Move(temporary,target,true);
        }
        finally{if(File.Exists(temporary))File.Delete(temporary);}
        return true;
    }

    // Opens "File tree" and expands the folders down to the file.
    internal async void RevealInTree(string path)
    {
        if(Header==null)return;
        var commit=Header.Commit;
        SelectTab(TreeTab);
        ItemCollection items=FilesTree.Items;
        TreeViewItem? node=null;
        var parts=path.Split('/');
        for(int i=0;i<parts.Length;i++)
        {
            string prefix=string.Join('/',parts[..(i+1)]);
            node=null;
            for(int wait=0;wait<200&&node==null;wait++)
            {
                if(Header?.Commit!=commit)return;
                node=items.OfType<TreeViewItem>().FirstOrDefault(n=>n.Tag is GitEntry e&&e.Path==prefix);
                bool loading=items.Count==0||items.OfType<string>().Any()||items.OfType<TextBlock>().Any(t=>t.Text=="Чтение…");
                if(node==null&&!loading)return;
                if(node==null)await Task.Delay(25);
            }
            if(node==null)return;
            if(i<parts.Length-1){node.IsExpanded=true;items=node.Items;}
        }
        node!.IsSelected=true;node.BringIntoView();node.Focus();
    }
}
