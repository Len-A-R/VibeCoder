using System.Windows.Automation;
using System.Windows.Input;

namespace VibeCoder;

internal partial class GitCommitDetails
{
    string repository="";
    CancellationToken commitToken;
    CancellationTokenSource? previewLoad;
    GitEntry? selected;
    bool treeStarted;

    void ResetTree()
    {
        treeStarted=false;
        FilesTree.Items.Clear();
        SelectEntry(null);
    }
    void OpenTree()
    {
        if(!treeStarted)
        {
            treeStarted=true;
            TreePath.Text="Выберите файл для просмотра версии из коммита";
            Fill(FilesTree.Items,Header!.Commit.Hash,"",commitToken);
        }
        else if(selected!=null)SelectEntry(selected);
    }

    async void Fill(ItemCollection items,string id,string prefix,CancellationToken cancel)
    {
        items.Clear();items.Add(Text("Чтение…",12,"Muted"));
        try
        {
            var entries=await GitHistory.Entries(repository,id,prefix,cancel);
            if(cancel.IsCancellationRequested)return;
            items.Clear();
            foreach(var entry in entries)
            {
                bool directory=entry.Kind=="tree";
                var node=new TreeViewItem{Style=(Style)host.FindResource("FileNode"),ToolTip=entry.Path,Tag=entry};
                AutomationProperties.SetName(node,entry.Name);
                var row=new DockPanel{Background=Brushes.Transparent,MinHeight=22,Cursor=Cursors.Hand};
                var icon=new Image{Width=16,Height=16,Margin=new Thickness(0,0,6,0),
                    Source=host.TabIcon(directory?"folder":MainWindow.Syntax(entry.Name)==""?"document":"code")};
                row.Place(icon,Dock.Left);
                var name=Text(entry.Name,13);
                name.TextWrapping=TextWrapping.NoWrap;name.TextTrimming=TextTrimming.CharacterEllipsis;
                row.Children.Add(name);node.Header=row;
                NodeMenu(node,entry);
                if(directory)
                {
                    bool started=false;
                    node.Items.Add("…");
                    node.Expanded+=(_,e)=>{
                        if(e.OriginalSource!=node)return;
                        icon.Source=host.TabIcon("directory");
                        if(started)return;
                        started=true;
                        Fill(node.Items,entry.Hash,entry.Path+"/",cancel);
                    };
                    node.Collapsed+=(_,e)=>{if(e.OriginalSource==node)icon.Source=host.TabIcon("folder");};
                    row.MouseLeftButtonDown+=(_,e)=>{
                        e.Handled=true;node.Focus();node.IsSelected=true;
                        if(e.ClickCount==1)node.IsExpanded=!node.IsExpanded;
                    };
                }
                items.Add(node);
            }
            if(entries.Count==0)items.Add(Text("Пустая папка",12,"Muted"));
        }
        catch(Exception ex)
        {
            if(cancel.IsCancellationRequested)return;
            items.Clear();items.Add(Text(ex.Message.Trim(),12,"Muted"));
        }
    }

    void TreeSelected(object sender,RoutedPropertyChangedEventArgs<object> e)
    {
        if(e.NewValue is TreeViewItem {Tag:GitEntry entry}&&entry.Kind!="tree")SelectEntry(entry);
    }
    void TreeEncodingSelected(object sender,SelectionChangedEventArgs e)
    {
        if(selected==null||TreeEncoding.SelectedItem is not GitEncoding encoding)return;
        host.DiffSettings.SetEncoding(GitEncoding.Key(repository,selected.Path),encoding);
        SelectEntry(selected);
    }
    async void SelectEntry(GitEntry? entry)
    {
        previewLoad?.Cancel();previewLoad?.Dispose();previewLoad=null;
        selected=null;
        CompareFile.Tag=null;
        Preview.Content=null;
        TreePath.Text=entry?.Path??"";
        CompareFile.Visibility=TreeEncoding.Visibility=Visibility.Collapsed;
        if(entry==null||commitToken.IsCancellationRequested)return;
        var change=files.FirstOrDefault(x=>x.File.Path==entry.Path);
        CompareFile.Tag=change;
        if(change!=null)CompareFile.Visibility=Visibility.Visible;
        var encoding=host.DiffSettings.EncodingFor(GitEncoding.Key(repository,entry.Path));
        TreeEncoding.SelectedItem=encoding;
        if(entry.Kind=="blob")TreeEncoding.Visibility=Visibility.Visible;
        selected=entry;
        previewLoad=CancellationTokenSource.CreateLinkedTokenSource(commitToken);
        var token=previewLoad.Token;
        try
        {
            var text=await GitHistory.Snapshot(repository,entry,encoding,token);
            if(!token.IsCancellationRequested)Preview.Content=MainWindow.SourcePreview(entry.Name,text);
        }
        catch(Exception ex){if(!token.IsCancellationRequested)Preview.Content=Text(ex.Message.Trim(),13,"Muted");}
    }
    void CompareFileClick(object sender,RoutedEventArgs e)
    {
        if(CompareFile.Tag is not CommitChange file)return;
        FileList.SelectedItem=file;SelectTab(ChangesTab);FileList.ScrollIntoView(file);
    }
}
