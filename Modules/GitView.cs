global using static VibeCoder.GitClient;

namespace VibeCoder;

public partial class MainWindow
{
    readonly PageState git=new(){Id="git",Title="Локальные изменения",Kind=Kind.Git};
    void ShowGit(object s,RoutedEventArgs e)=>OpenGit(null);

    void OpenGit(GitChange? change)
    {
        Open(git);
        ((GitPanel)open[git.Id].Content).Select(change);
    }

    async void OpenUntracked(string path)
    {
        var folder=GitScope;
        try
        {
            // Porcelain paths are repository-relative, even when a subfolder is open as a project.
            var root=await GitRead(folder,lifetime.Token,"rev-parse","--show-toplevel");
            if(!stopping&&folder==GitScope)OpenFile(Path.GetFullPath(path,root.TrimEnd('\r','\n')));
        }
        catch(Exception ex){if(!stopping&&folder==GitScope)Info(ex.Message);}
    }

    FrameworkElement GitView()
    {
        var folder=Pref.Folder;
        var panel=new GitPanel(this,lifetime.Token);
        panel.SelectionChanged+=QueueNav;
        panel.StatusChanged+=(next,refs)=>{
            if(stopping||Pref.Folder!=folder||panel!=LocalChanges)return;
            if(Pref.Category=="git"&&!Pref.RailHidden)
            {
                if(refs||!SameFolder(GitScope,panel.Repository))
                    RefreshGitList(false);
                else {gitStatus=next;QueueNav();}
            }
            if(refs)Graph?.Reload();
        };
        panel.Changed+=()=>{
            if(stopping||Pref.Folder!=folder||panel!=LocalChanges)return;
            if(Pref.Category=="git"&&!Pref.RailHidden)RefreshGitList();
            else Graph?.Reload();
        };
        return panel;
    }
}
