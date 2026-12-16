namespace VibeCoder;

public partial class MainWindow
{
    internal void LocalFileMenu(TreeViewItem node,string root,GitChange file)
    {
        GitMenu(node,m=>{
            ExternalToolsMenu(m,root,file);
            m.Line();
            m.Entry("Копировать путь",()=>Clipboard.SetText(file.Path),shortcut:"Ctrl+C");
        });
    }

    void ExternalToolsMenu(TreeMenu menu,string root,GitChange file)
    {
        if(file.Group==GitGroup.Conflict)
            menu.Entry("Разрешить конфликт…",()=>ResolveConflict(root,file.Path));
        menu.Entry(GitConfig.Current.Diff.Path==""?"Настроить внешнее сравнение…":"Сравнить во внешней программе",
            ()=>ExternalComparison(new(root,file.Path,"","",Local:file)));
        if(file.Group==GitGroup.Conflict)
            menu.Entry(GitConfig.Current.Merge.Path==""?"Настроить слияние…":"Разрешить конфликт во внешней программе…",
                ()=>ExternalMerge(root,file.Path));
    }

    internal async void ExternalComparison(DiffSource source)
    {
        if(CurrentRepository==null||!SameFolder(source.Root,CurrentRepository.Root)||stopping)return;
        var tool=GitConfig.Current.Diff;
        if(tool.Path==""){ShowSettings(git:true,tools:true);return;}
        try
        {
            // The editor can outlive a tab or a window. Do not terminate its process on unload.
            await tool.Compare(source,CancellationToken.None);
        }
        catch(Exception ex)
        {
            if(!stopping)MessageBox.Show(this,GitOperations.Error(ex),"Внешнее сравнение",MessageBoxButton.OK,MessageBoxImage.Warning);
        }
    }

    internal void ResolveConflict(string repository,string path)
    {
        RunRepository("Разрешение конфликта",async (root,cancel)=>{
            if(!SameFolder(root,repository))throw new IOException("Репозиторий изменился. Выберите файл повторно.");
            var merge=await GitMerge.Open(root,path,cancel);
            if(stopping||cancel.IsCancellationRequested||CurrentRepository==null||!SameFolder(root,CurrentRepository.Root))return false;
            var dialog=new GitMergeWindow(this,merge);
            return dialog.ShowDialog()==true;
        },fromGraph:true);
    }

    internal void ExternalMerge(string repository,string path)
    {
        var tool=GitConfig.Current.Merge;
        if(tool.Path==""){ShowSettings(git:true,tools:true);return;}
        if(!GitConfirm("Разрешение конфликта",path+"\n\nОткрыть файл в "+Path.GetFileName(tool.Path)+
            "? После успешного завершения программы Git добавит результат в индекс и оставит резервную копию .orig."))return;
        RunRepository("Слияние",async (root,cancel)=>{
            if(!SameFolder(root,repository))throw new IOException("Репозиторий изменился. Выберите файл повторно.");
            await tool.Resolve(root,path,CancellationToken.None);
            return true;
        },fromGraph:true);
    }
}
