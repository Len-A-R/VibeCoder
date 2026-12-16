using static VibeCoder.MainWindow;

namespace VibeCoder;

internal partial class GitPanel
{
    internal GitComparison? Comparison=>Diff.Comparison;

    void Message(string text,bool clean=false)
    {
        previewPath=null;
        Diff.Message(text,clean);
    }

    void Display(GitChange file,bool preserve=false)
    {
        Selection=file;SelectionChanged?.Invoke();
        previewPath=Path.GetFullPath(file.Path,root);
        var before=file.Group switch
        {
            GitGroup.Staged=>status?.Head==""?"До первого коммита":"HEAD",
            GitGroup.Untracked=>"Новый файл",GitGroup.Conflict=>"Наша версия",_=>"Индекс"
        };
        var after=file.Group==GitGroup.Staged?"Индекс":"Рабочая папка";
        Diff.Display(new(root,file.Path,before,after,Local:file),preserve);
        Diff.FileTitle.ToolTip=file.From==null?file.Path:file.From+" → "+file.Path;
    }
}
