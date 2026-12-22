using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Windows.Automation;
using System.Windows.Input;

namespace VibeCoder;

public partial class MainWindow
{
    string? treeRoot,treeSearch;
    CancellationTokenSource? treeTask;
    FileSystemWatcher? watcher;
    readonly HashSet<string> expandedFolders=new(StringComparer.OrdinalIgnoreCase);
    readonly System.Windows.Threading.DispatcherTimer treeDelay=new(){Interval=TimeSpan.FromMilliseconds(500)};

    void StopExplorer()
    {
        if(treeRoot==null)return;
        treeTask?.Cancel();treeTask?.Dispose();treeTask=null;
        watcher?.Dispose();watcher=null;
        treeDelay.Stop();treeDelay.Tick-=TreeTick;
        treeRoot=null;treeSearch=null;
    }
    void TreeTick(object? s,EventArgs e)
    {
        treeDelay.Stop();
        if(Pref.Category=="files"&&!stopping)RefreshExplorer();
    }
    void WatchFolder(string root)
    {
        try
        {
            treeDelay.Tick+=TreeTick;
            watcher=new FileSystemWatcher(root){NotifyFilter=NotifyFilters.FileName|NotifyFilters.DirectoryName,IncludeSubdirectories=true};
            void Changed(object? s,FileSystemEventArgs e)
            {
                if(stopping||treeRoot!=root)return;
                var parent=Path.GetDirectoryName(e.FullPath);
                Dispatcher.InvokeAsync(()=>{
                    if(treeRoot!=root||stopping)return;
                    if(parent!=root&&!expandedFolders.Contains(parent??"")&&treeSearch==""&&e is not RenamedEventArgs)return;
                    if(!treeDelay.IsEnabled)treeDelay.Start();
                });
            }
            watcher.Created+=Changed;watcher.Deleted+=Changed;watcher.Renamed+=Changed;watcher.EnableRaisingEvents=true;
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or ArgumentException)
        {Info("Автообновление папки недоступно. Используйте кнопку обновления.");}
    }
    string TreeKey=>"tree/"+Pref.Folder.ToUpperInvariant();
    internal void RefreshExplorer(){treeSearch=null;ShowExplorer(Search.Text.Trim());}
    void CollapseExplorer(object s,RoutedEventArgs e)
    {
        expandedFolders.Clear();Db.Set(TreeKey,"[]");Search.Clear();RefreshExplorer();
    }
    internal static IEnumerable<FileSystemInfo> ChildrenOf(string path)
    {
        var list=new DirectoryInfo(path).EnumerateFileSystemInfos("*",new EnumerationOptions
            {IgnoreInaccessible=true,AttributesToSkip=FileAttributes.System,RecurseSubdirectories=false});
        return list.OrderByDescending(x=>x is DirectoryInfo).ThenBy(x=>x.Name,VersionOrder);
    }
    static bool IsLink(FileSystemInfo file)=>file.Attributes.HasFlag(FileAttributes.ReparsePoint);
    internal static List<FileSystemInfo> FindProjectFiles(string root,string term,CancellationToken cancel)
    {
        var dirs=new Queue<string>();dirs.Enqueue(root);
        var results=new List<FileSystemInfo>();
        while(dirs.TryDequeue(out var path))
        {
            cancel.ThrowIfCancellationRequested();
            try
            {
                foreach(var f in ChildrenOf(path))
                {
                    cancel.ThrowIfCancellationRequested();
                    if(f.Name.Contains(term,StringComparison.OrdinalIgnoreCase))results.Add(f);
                    if(results.Count>=201)return results;
                    if(f is DirectoryInfo&&!IsLink(f)&&f.Name!=".git")dirs.Enqueue(f.FullName);
                }
            }
            catch(Exception e) when(e is IOException or UnauthorizedAccessException){}
        }
        return results;
    }

    async void ShowExplorer(string term)
    {
        var folder=Pref.Folder;
        if(treeRoot==folder&&term==treeSearch)return;
        var changed=treeRoot!=folder;
        if(changed)
        {
            StopExplorer();treeRoot=folder;expandedFolders.Clear();
            ExplorerFolderIcon.Source=TabIcon("directory");
            ExplorerFolder.Text=FolderLabel(folder);
            ExplorerLocation.ToolTip=folder;
            if(Db.Get(TreeKey) is {} saved)
                foreach(var path in JsonSerializer.Deserialize<string[]>(saved)??[])expandedFolders.Add(path);
            WatchFolder(folder);
        }
        treeSearch=term;
        treeTask?.Cancel();treeTask?.Dispose();
        treeTask=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        var token=treeTask.Token;
        ExplorerTree.Items.Clear();
        if(term.Length==0)
        {
            FillNodes(ExplorerTree.Items,folder);return;
        }
        ExplorerTree.Items.Add(Text("Поиск…",13,"Muted"));
        try
        {
            await Task.Delay(220,token);
            var results=await Task.Run(()=>FindProjectFiles(folder,term,token),token);
            if(token.IsCancellationRequested)return;
            ExplorerTree.Items.Clear();
            foreach(var file in results.Take(200))ExplorerTree.Items.Add(FileNode(file,true));
            if(results.Count==0)ExplorerTree.Items.Add(Text("Ничего не найдено",13,"Muted"));
            if(results.Count>200)ExplorerTree.Items.Add(Text("Первые 200 совпадений",12,"Muted"));
        }
        catch(OperationCanceledException){}
        catch(Exception ex){if(!token.IsCancellationRequested)Info(ex.Message);}
    }
    void FillNodes(ItemCollection items,string folder)
    {
        items.Clear();
        try
        {
            foreach(var file in ChildrenOf(folder))items.Add(FileNode(file,false));
            if(items.Count==0)items.Add(Text("Пустая папка",12,"Muted"));
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException)
        {items.Add(Text("Нет доступа к папке",12,"Muted"));}
    }

    TreeViewItem FileNode(FileSystemInfo file,bool match)
    {
        var path=file.FullName;
        bool folder=file is DirectoryInfo;
        bool link=IsLink(file);
        var node=new TreeViewItem{Style=(Style)FindResource("FileNode"),Tag=path,ToolTip=path};
        var row=new DockPanel{Background=Brushes.Transparent,MinHeight=22,Cursor=Cursors.Hand};
        var icon=new Image{Width=17,Height=17,Margin=new Thickness(1,0,6,0)};
        var kind=Results.Format(path);
        string symbol=folder?"folder":kind is "png" or "jpg" or "bmp" or "tiff" or "webp" or "gif" or "svg"?"image":
            kind=="pdf"?"pdf":kind is "mp4" or "webm" or "mov"?"video":kind is "mp3" or "wav" or "ogg"?"audio":
            Syntax(path)!=""?"code":"document";
        icon.Source=TabIcon(symbol);
        row.Place(icon,System.Windows.Controls.Dock.Left);
        var labels=new StackPanel();
        var name=Text(file.Name,13,link?"Muted":"Ink");name.TextWrapping=TextWrapping.NoWrap;labels.Children.Add(name);
        if(match)labels.Children.Add(Text(Path.GetRelativePath(Pref.Folder,Path.GetDirectoryName(path)??Pref.Folder),11,"Muted"));
        row.Children.Add(labels);node.Header=row;
        AutomationProperties.SetName(node,file.Name);
        if(folder&&!link)
        {
            node.Items.Add("…");
            node.Expanded+=(_,e)=>{
                if(e.OriginalSource!=node)return;
                icon.Source=TabIcon("directory");FillNodes(node.Items,path);
                if(!match&&expandedFolders.Add(path))Db.Set(TreeKey,JsonSerializer.Serialize(expandedFolders));
            };
            node.Collapsed+=(_,e)=>{
                if(e.OriginalSource!=node)return;
                icon.Source=TabIcon("folder");
                if(!match&&expandedFolders.Remove(path))Db.Set(TreeKey,JsonSerializer.Serialize(expandedFolders));
            };
            if(!match&&expandedFolders.Contains(path))node.IsExpanded=true;
        }
        void ActivateNode()
        {
            if(link){Info("Ссылка на другой каталог или файл. Используйте «Показать в Проводнике Windows».");return;}
            if(folder)node.IsExpanded=!node.IsExpanded;else OpenFile(path);
        }
        row.MouseLeftButtonDown+=(_,e)=>{
            e.Handled=true;node.IsSelected=true;node.Focus();
            if(e.ClickCount==1)ActivateNode();
        };
        node.KeyDown+=(_,e)=>{if(e.Key==Key.Enter&&node.IsSelected){e.Handled=true;ActivateNode();}};
        var menu=new ContextMenu();
        void Item(string title,Action action)
        {
            var cmd=new MenuItem{Header=title};
            cmd.Click+=(_,_)=>{try{action();}catch(Exception ex){Info(ex.Message);}};
            menu.Items.Add(cmd);
        }
        if(!link)
        {
            if(folder)Item("Открыть как проект",()=>Switch(path));
            else Item("Открыть во вкладке",()=>OpenFile(path));
        }
        Item("Скопировать путь",()=>Clipboard.SetText(path));
        Item("Скопировать относительный путь",()=>Clipboard.SetText(Path.GetRelativePath(Pref.Folder,path)));
        Item("Показать в Проводнике Windows",()=>Process.Start(new ProcessStartInfo(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"),"/select,\""+path+"\""){UseShellExecute=false}));
        node.ContextMenu=menu;
        return node;
    }

    // A binding opens a file at its lines. The same tab is reused and told where to go.
    readonly Dictionary<string,(int First,int Last)> fileRanges=new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,Action> fileViews=new(StringComparer.OrdinalIgnoreCase);
    internal void OpenFile(string path,int first=0,int last=0)
    {
        if(!Results.InDirectory(path,Pref.Folder)||!File.Exists(path)){Info("Файл недоступен: "+path);return;}
        if(first>0)fileRanges[path]=(first,Math.Max(first,last));else fileRanges.Remove(path);
        var file=Results.Local(path,Pref.Folder);
        if(file!=null&&(file.Picture||file.Media||file.Format=="pdf")){ResultTab(file);return;}
        var doc=ProjectPages.FirstOrDefault(x=>x.Kind==Kind.ProjectFile&&x.FilePath.Equals(path,StringComparison.OrdinalIgnoreCase));
        doc??=Add(new PageState{Kind=Kind.ProjectFile,Title=Path.GetFileName(path),FilePath=path});
        Open(doc);
        if(fileViews.TryGetValue(path,out var show))show();
    }

    // The reverse scenario: lines selected in the viewer become a binding of the node selected on a map.
    void MapMenu(TextBox box,string folder,string file)
    {
        var menu=new ContextMenu();
        menu.Items.Add(new MenuItem{Header="Копировать",Command=System.Windows.Input.ApplicationCommands.Copy,CommandTarget=box});
        menu.Items.Add(new MenuItem{Header="Выделить всё",Command=System.Windows.Input.ApplicationCommands.SelectAll,CommandTarget=box});
        menu.Items.Add(new Separator());
        var bind=new MenuItem();
        menu.Items.Add(bind);
        menu.Opened+=(_,_)=>{
            var target=MapLinks.Active?.CodeTarget;
            bind.IsEnabled=target!=null;
            bind.Header=target==null?"Добавить к узлу карты (выберите узел на карте)":
                (box.SelectionLength>0?"Добавить строки к узлу «":"Добавить файл к узлу «")+target+"»";
        };
        bind.Click+=async (_,_)=>{
            if(MapLinks.Active is not {} panel)return;
            int first=0,last=0;
            if(box.SelectionLength>0)
            {
                int end=box.SelectionStart+box.SelectionLength;
                first=box.GetLineIndexFromCharacterIndex(box.SelectionStart)+1;
                last=box.GetLineIndexFromCharacterIndex(Math.Max(box.SelectionStart,end-1))+1;
            }
            try
            {
                // Fingerprints use the same reading of the file as the service that later checks them.
                string text=await Task.Run(()=>Platform.ReadTextFile(file));
                string error=await panel.AttachCode(Path.GetRelativePath(folder,file).Replace('\\','/'),text,first,last);
                Info(error==""?"Привязка добавлена к узлу карты.":error);
            }
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){Info(ex.Message.Short());}
        };
        box.ContextMenu=menu;
    }

    internal static string Syntax(string path)=>Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".cs"=>"csharp",".pas" or ".dpr" or ".dpk" or ".inc"=>"pascal",".sql"=>"sql",".json"=>"json",
        ".xml" or ".csproj" or ".xaml" or ".dproj" or ".slnx" or ".svg"=>"xml",".js" or ".mjs"=>"javascript",
        ".ts"=>"typescript",".py"=>"python",".ps1"=>"powershell",".yaml" or ".yml"=>"yaml",".html" or ".htm"=>"html",
        ".css"=>"css",".cpp" or ".h"=>"cpp",".java"=>"java",".rs"=>"rust",".go"=>"go",".sh"=>"bash",_=>""
    };

    internal static string ReadTextFile(string path)=>Platform.ReadTextFile(path);

    internal static FrameworkElement SourcePreview(string file,string text)
    {
        var language=Syntax(file);
        if(language=="sql")return new SourceLines(text,new SourceLink(file));
        if(language!=""&&text.Length is >0 and <100000)
        {
            var fence="~~~";while(text.Contains(fence))fence+="~";
            return new MarkdownView(fence+language+"\n"+text+"\n"+fence){Margin=new Thickness(10)};
        }
        var src=Box(text,true);src.IsReadOnly=true;src.FontFamily=new FontFamily("Consolas");
        src.TextWrapping=TextWrapping.NoWrap;src.HorizontalScrollBarVisibility=ScrollBarVisibility.Auto;src.BorderThickness=new Thickness(0);
        return src;
    }

    FrameworkElement ProjectFileView(PageState page,bool managerPreview=false)
    {
        var panel=new DockPanel{Background=Paint("Paper")};
        var bar=new WrapPanel{Margin=new Thickness(10,8,10,6)};
        var view=new Grid();var file=page.FilePath;
        var title=Text(Path.GetRelativePath(page.Folder,file)+"   ·   Только чтение",12,"Muted");
        title.Margin=new Thickness(15,0,15,8);
        int sequence=0;
        bool numbered=false,hex=false;
        var encoding=new FileEncodingPicker(Db);
        Button binary=null!;
        encoding.EncodingChanged+=Refresh;
        binary=Btn("HEX",()=>{hex=!hex;Refresh();},"","Переключить текст и двоичный вид");
        void ShowBytes()
        {
            hex=true;binary.Content="Текст";encoding.Visibility=Visibility.Collapsed;
            title.Text=Path.GetRelativePath(page.Folder,file)+"   ·   Двоичный файл";
            view.Children.Clear();view.Children.Add(new HexPreview(file));
        }
        async void Refresh()
        {
            int id=++sequence;
            try
            {
                if(!managerPreview&&!Results.InDirectory(file,page.Folder))throw new IOException("Файл отсутствует в проекте.");
                if(hex){ShowBytes();return;}
                int codePage=encoding.ForFile(file);
                string text;int actual;
                try{(text,actual)=await Task.Run(()=>Platform.ReadTextFile(file,codePage),lifetime.Token);}
                catch(IOException) when(id==sequence&&panel.IsLoaded&&File.Exists(file)){ShowBytes();return;}
                if(id!=sequence||!panel.IsLoaded)return;
                binary.Content="HEX";encoding.Visibility=Visibility.Visible;
                title.Text=Path.GetRelativePath(page.Folder,file)+"   ·   Только чтение";
                encoding.Decoded(actual);
                view.Children.Clear();
                var range=fileRanges.GetValueOrDefault(file);
                if(range.First>0||numbered)
                {
                    var location=new SourceLink(file,range.First,range.Last);
                    var lines=new SourceLines(text,location);
                    view.Children.Add(lines);if(!managerPreview)MapMenu(lines.Editor,page.Folder,file);
                    title.Text=Path.GetRelativePath(page.Folder,file)+(range.First>0?"   ·   "+location.Location:"")+"   ·   Только чтение";
                    if(location.Selection(lines.Editor.Text) is {} selection)
                    {
                        lines.Editor.Select(selection.Start,selection.Length);
                        _=lines.Editor.Dispatcher.InvokeAsync(()=>{
                            if(lines.Editor.IsLoaded)lines.Editor.ScrollToLine(Math.Max(0,Math.Min(range.First-5,lines.Editor.LineCount-1)));
                        },System.Windows.Threading.DispatcherPriority.Loaded);
                    }
                    else if(range.First>0)title.Text=Path.GetRelativePath(page.Folder,file)+"   ·   строки "+range.First+"–"+range.Last+" не найдены";
                }
                else if(Path.GetExtension(file).Equals(".md",StringComparison.OrdinalIgnoreCase))
                    view.Children.Add(new MarkdownView(text){Margin=new Thickness(16)});
                else
                {
                    var preview=SourcePreview(file,text);
                    view.Children.Add(preview);
                    if(!managerPreview&&preview is SourceLines source)MapMenu(source.Editor,page.Folder,file);
                    else if(!managerPreview&&preview is TextBox plain)MapMenu(plain,page.Folder,file);
                }
            }
            catch(Exception ex){if(id==sequence){view.Children.Clear();view.Children.Add(Text(ex.Message.Short(),13,"Muted"));}}
        }
        bar.Children.Add(Btn("Обновить",Refresh,"Tile"));
        bar.Children.Add(Btn("Копировать путь",()=>Clipboard.SetText(file)));
        bar.Children.Add(Btn("Строки",()=>{hex=false;numbered=!numbered;if(!numbered)fileRanges.Remove(file);Refresh();},"",
            "Показать номера строк. В этом виде выделенные строки можно привязать к узлу карты из контекстного меню."));
        bar.Children.Add(binary);bar.Children.Add(encoding);
        if(!managerPreview&&Results.Format(file) is "html" or "svg" or "javascript" or "css" or "mermaid" or "chart")
            bar.Children.Add(Btn("Просмотр",()=>{if(Results.Local(file,page.Folder) is {} result)ResultTab(result,page);},"Tile"));
        panel.Place(bar);panel.Place(title);panel.Children.Add(view);
        panel.Loaded+=(_,_)=>{if(!managerPreview)fileViews[file]=Refresh;Refresh();};
        panel.Unloaded+=(_,_)=>{sequence++;if(fileViews.GetValueOrDefault(file)==(Action)Refresh)fileViews.Remove(file);};
        return panel;
    }
}
