using System.Windows.Input;

namespace VibeCoder;

internal partial class GitGraph
{
    GitCheckout? checkout;
    async Task LoadCheckout(string scope,CancellationToken cancel)
    {
        try
        {
            var state=await GitCheckout.Read(scope,cancel);
            if(!cancel.IsCancellationRequested)checkout=state;
        }
        catch(IOException){/* An unborn branch has no HEAD to reset. */}
    }
    void PrepareMenu()
    {
        checkout=null;
        Commits.ContextMenu=new MainWindow.TreeMenu(host,menu=>{
            if(Commits.SelectedItem is GitCommit commit&&folder==host.GitScope)
                host.CommitMenu(menu,this,commit,checkout);
        },graph:true);
    }

    internal bool SelectForMenu(DependencyObject? source)
    {
        if(source==null||ItemsControl.ContainerFromElement(Commits,source) is not ListBoxItem {DataContext:GitCommit row} item)
            return false;
        Commits.SelectedItem=row;
        item.Focus();
        return true;
    }

    void InitializeMenu()
    {
        Commits.PreviewMouseRightButtonDown+=(_,e)=>SelectForMenu(e.OriginalSource as DependencyObject);
        Commits.ContextMenuOpening+=(_,e)=>{
            if(Commits.ContextMenu is not MainWindow.TreeMenu menu||
                e.CursorLeft>=0&&!SelectForMenu(e.OriginalSource as DependencyObject)||
                Commits.SelectedItem is not GitCommit)
            {e.Handled=true;return;}
            menu.Populate();
            if(menu.Items.Count==0)e.Handled=true;
        };
        Commits.PreviewKeyDown+=(_,e)=>{
            if(Commits.ContextMenu is MainWindow.TreeMenu menu&&Commits.SelectedItem is GitCommit)
                menu.Shortcut(e);
        };
    }
}
