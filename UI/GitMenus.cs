using System.Windows.Input;

namespace VibeCoder;

public partial class MainWindow
{
    // Build on demand: repositories can have thousands of remote branch nodes.
    internal sealed class TreeMenu : ContextMenu
    {
        readonly MainWindow host;
        readonly string folder;
        readonly Action<TreeMenu> fill;
        internal TreeMenu(MainWindow host,Action<TreeMenu> fill)
        {
            this.host=host;this.fill=fill;folder=host.Pref.Folder;
            Template=(ControlTemplate)host.FindResource("GitMenuSurface");
            MaxHeight=SystemParameters.WorkArea.Height*.94;
        }
        internal void Populate()
        {
            Items.Clear();
            if(folder==host.Pref.Folder&&!host.stopping)fill(this);
        }
        internal void Entry(string label,Action click,bool enabled=true,string shortcut="",bool check=false)
        {
            var item=new MenuItem{Header=label,Style=(Style)host.FindResource("GitMenuItem"),InputGestureText=shortcut,
                IsChecked=check,IsEnabled=enabled&&!host.GitRunning};
            item.Click+=(_,_)=>{
                if(folder!=host.Pref.Folder||host.stopping||host.GitRunning)return;
                try{click();}
                catch(Exception ex){host.Info(GitOperations.Error(ex));}
            };
            Items.Add(item);
        }
        internal void Command(string label,Func<string,CancellationToken,Task<bool>> execute,bool enabled=true,string shortcut="",bool changes=true)
            =>Entry(label,()=>host.RunRepository(label.TrimEnd('…'),execute,changes:changes),enabled,shortcut);
        internal void Line()=>Items.Add(new Separator{Background=Paint("Edge"),Margin=new Thickness(6,3,6,3)});
        internal void Shortcut(KeyEventArgs e)
        {
            if(e.Handled||e.IsRepeat||e.Key is not (Key.F2 or Key.Delete or Key.C or Key.B or Key.L or Key.T or Key.F))return;
            Populate();
            foreach(var item in Items.OfType<MenuItem>().Where(i=>i.IsEnabled&&i.InputGestureText.Length>0))
            {
                if(new KeyGestureConverter().ConvertFromInvariantString(item.InputGestureText) is KeyGesture gesture&&gesture.Matches(this,e))
                {
                    e.Handled=true;
                    item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                    return;
                }
            }
        }
    }

    void GitMenu(TreeViewItem node,Action<TreeMenu> fill)
    {
        var menu=new TreeMenu(this,fill);
        node.ContextMenu=menu;
        node.ContextMenuOpening+=(_,_)=>menu.Populate();
        node.KeyDown+=(_,e)=>{if(node.IsKeyboardFocused)menu.Shortcut(e);};
    }
    void FolderMenu(TreeMenu menu,TreeViewItem node,string key)
    {
        menu.Entry(node.IsExpanded?"Свернуть":"Развернуть",()=>node.IsExpanded=!node.IsExpanded);
        if(key.StartsWith("heads/"))NewBranchCommand(menu,null,key["heads/".Length..]+"/");
        if(key.StartsWith("tags/"))TagCommand(menu,null,key["tags/".Length..]+"/");
        var offset=key.StartsWith("heads/")||key.StartsWith("tags/")?1:2;
        var path=string.Join('/',key.Split('/').Skip(offset));
        if(path!="")menu.Entry("Копировать путь",()=>Clipboard.SetText(path),shortcut:"Ctrl+C");
        if(key.StartsWith("changes/"))menu.Entry("Локальные изменения",()=>OpenGit(null));
    }
    bool GitConfirm(string title,string question)=>MessageBox.Show(this,question,title,
        MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes;
    string? GitInput(string action,string label,string initial="",string? note=null)
    {
        var dialog=GitDialog(action,note==null?222:277,out var body);
        if(note!=null)body.Children.Add(Text(note,13,"Muted"));
        var box=Box(initial);
        Field(body,label,box);
        dialog.Loaded+=(_,_)=>{box.Focus();box.SelectAll();};
        return dialog.ShowDialog()==true?box.Text.Trim():null;
    }
}
