using System.Windows.Input;

namespace VibeCoder;

internal sealed class SideFiles : DockPanel
{
    readonly string folder;
    readonly MainWindow host;
    readonly PageState owner;
    readonly SideTab tab;
    readonly Action<string> select;
    readonly TextBox search=Box();
    readonly TextBlock hint=Text("",12,"Muted");
    readonly Button back;
    readonly FileEncodingPicker encoding;
    readonly Grid stage=new();
    CancellationTokenSource? loading;
    string current;
    bool preview;
    internal SideFiles(MainWindow host,PageState owner,SideTab tab,Action<string> select)
    {
        this.host=host;this.owner=owner;this.tab=tab;
        folder=owner.Folder;this.select=select;
        var relative=tab.RelativeFile;
        current=folder;
        if(relative!=""&&Directory.Exists(folder))
        {
            var candidate=Path.GetFullPath(relative,folder);
            if(Results.InDirectory(candidate,folder))current=candidate;
        }
        preview=File.Exists(current);
        Background=Paint("Paper");
        var bar=new DockPanel{Margin=new Thickness(7)};
        bar.LastChildFill=true;
        back=Btn("\uE72B",Back,"","Вверх");
        back.FontFamily=new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
        bar.Place(back,Dock.Left);
        bar.Place(Btn("↻",Reload,"","Обновить"),Dock.Right);
        encoding=new FileEncodingPicker(host.Db);
        encoding.EncodingChanged+=Reload;
        bar.Place(encoding,Dock.Right);
        search.ToolTip="Найти файл в проекте";search.FontSize=13;
        search.TextChanged+=(_,_)=>{if(IsLoaded)Reload();};
        bar.Children.Add(search);
        this.Place(bar);
        hint.Margin=new Thickness(12,1,8,7);hint.TextTrimming=TextTrimming.CharacterEllipsis;hint.TextWrapping=TextWrapping.NoWrap;
        this.Place(hint);Children.Add(stage);
        Loaded+=(_,_)=>Reload();Unloaded+=(_,_)=>Cancel();
    }
    void Back()
    {
        if(search.Text.Length>0){search.Clear();return;}
        if(!MainWindow.SameFolder(folder,current))Choose(Path.GetDirectoryName(current)!);
    }
    void Choose(string path)
    {
        if(!Results.InDirectory(path,folder))return;
        tab.FirstLine=tab.LastLine=0;
        current=path;preview=File.Exists(path);
        select(MainWindow.SameFolder(folder,current)?"":Path.GetRelativePath(folder,current));
        if(search.Text!="")search.Clear();else Reload();
    }
    internal void Jump()
    {
        if(search.Text!="")search.Clear();else if(IsLoaded)Reload();
    }
    void ShowRange(SourceLink location,string text)
    {
        hint.Text=location.Location+"   ·   "+tab.RelativeFile;
        var lines=new SourceLines(text,location);
        stage.Children.Add(lines);
        var source=lines.Editor;
        if(location.Selection(source.Text) is not {} selection){hint.Text="Строка не найдена · "+location.Location;return;}
        source.Select(selection.Start,selection.Length);
        source.Dispatcher.InvokeAsync(()=>{
            if(source.IsLoaded)source.ScrollToLine(Math.Max(0,location.First-5));
        },System.Windows.Threading.DispatcherPriority.Loaded);
    }
    void ShowMap(MapDocument document)
    {
        var panel=new DockPanel();
        var tools=new WrapPanel();
        var view=new Border();
        var sheets=document.Sheets??[new MapSheetData("",document.Title,document.State)];
        var choose=new ComboBox{ItemsSource=sheets.Select(s=>s.Title).ToArray(),MaxWidth=190};
        AnswerMapScene? scene=null;
        if(sheets.Length>1)tools.Children.Add(choose);
        tools.Children.Add(Btn("−",()=>scene?.Zoom(1/1.2),"","Уменьшить"));
        tools.Children.Add(Btn("+",()=>scene?.Zoom(1.2),"","Увеличить"));
        tools.Children.Add(Btn("Вписать",()=>scene?.FitMap()));
        tools.Children.Add(Btn("Открыть копию в редакторе",async ()=>{
            try{await host.ImportBoardDocument(folder,document);}
            catch(Exception ex){host.Info(ex.Message.Short());}
        }));
        choose.SelectionChanged+=(_,_)=>{
            if(choose.SelectedIndex<0)return;
            var sheet=sheets[choose.SelectedIndex];
            scene=new AnswerMapScene(AnswerMap.Project(sheet.Title,[],[]),sheet.State,false,_=>throw new NotSupportedException());
            scene.OpenProjectLink=link=>{if(ParentWorkspace() is {} workspace)workspace.OpenSource?.Invoke(link);};
            var canvas=new AnswerMapCanvas(scene,()=>host.Pref.Dark);
            canvas.Loaded+=(_,_)=>scene.FitMap();
            view.Child=canvas;
        };
        panel.Place(tools);panel.Children.Add(view);stage.Children.Add(panel);
        choose.SelectedIndex=0;
    }
    SideWorkspace? ParentWorkspace()
    {
        for(DependencyObject? p=this;p!=null;p=VisualTreeHelper.GetParent(p))
            if(p is SideWorkspace workspace)return workspace;
        return null;
    }
    void Cancel(){loading?.Cancel();loading?.Dispose();loading=null;}
    async void Reload()
    {
        Cancel();loading=new();
        var token=loading.Token;var query=search.Text.Trim();var path=current;
        stage.Children.Clear();
        encoding.Visibility=Visibility.Collapsed;
        back.IsEnabled=query!=""||!MainWindow.SameFolder(path,folder);
        hint.Text=query!=""?"Поиск в проекте":MainWindow.SameFolder(path,folder)?Path.GetFileName(folder):Path.GetRelativePath(folder,path);
        hint.ToolTip=path;
        try
        {
            if(!Results.InDirectory(path,folder))throw new IOException("Путь недоступен.");
            if(preview&&query=="")
            {
                if(new SourceLink(path).IsMap&&tab.FirstLine==0)
                {
                    await using var stream=File.OpenRead(path);
                    var document=await AnswerMapPane.ReadDocument(stream,path);
                    if(!token.IsCancellationRequested)ShowMap(document);
                    return;
                }
                var media=Results.Local(path,folder);
                if(media is {Picture:true} photo)
                {
                    var bmp=await ChatPicture.Read(photo,false,token);
                    if(!token.IsCancellationRequested)stage.Children.Add(new Image{Source=bmp,Stretch=Stretch.Uniform,Margin=new Thickness(8)});
                }
                else if(media is {Media:true} or {Format:"pdf"})stage.Children.Add(new ResultPane(host,owner,media,true));
                else
                {
                    encoding.Visibility=Visibility.Visible;
                    int codePage=encoding.ForFile(path);
                    var (text,actual)=await Task.Run(()=>Platform.ReadTextFile(path,codePage),token);
                    if(token.IsCancellationRequested)return;
                    encoding.Decoded(actual);
                    if(tab.FirstLine>0)ShowRange(new(tab.RelativeFile,tab.FirstLine,tab.LastLine),text);
                    else if(Path.GetExtension(path).Equals(".md",StringComparison.OrdinalIgnoreCase))
                        stage.Children.Add(new MarkdownView(text,openSource:ParentWorkspace()?.OpenSource){Margin=new Thickness(15)});
                    else stage.Children.Add(MainWindow.SourcePreview(path,text));
                }
                return;
            }
            if(query!="")await Task.Delay(150,token);
            var files=await Task.Run(()=>query==""?MainWindow.ChildrenOf(path).Where(f=>f.Name!=".git"&&!f.Attributes.HasFlag(FileAttributes.ReparsePoint)).ToList():
                MainWindow.FindProjectFiles(folder,query,token).Where(f=>!f.Attributes.HasFlag(FileAttributes.ReparsePoint)).Take(200).ToList(),token);
            if(token.IsCancellationRequested)return;
            var rows=new StackPanel();
            if(files.Count==0)rows.Children.Add(Text(query==""?"Папка пуста":"Нет совпадений",13,"Muted"));
            foreach(var file in files)
            {
                var row=new DockPanel();
                var icon=Text(file is DirectoryInfo?"\uE8B7":"\uE8A5",14,file is DirectoryInfo?"Brand":"Muted");
                icon.FontFamily=new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
                icon.Margin=new Thickness(0,0,9,0);row.Place(icon,Dock.Left);
                var label=Text(query==""?file.Name:Path.GetRelativePath(folder,file.FullName),13);
                label.TextTrimming=TextTrimming.CharacterEllipsis;label.TextWrapping=TextWrapping.NoWrap;
                row.Children.Add(label);
                var b=Btn("",()=>Choose(file.FullName),"",file.FullName);
                b.Content=row;b.HorizontalContentAlignment=HorizontalAlignment.Stretch;b.Padding=new Thickness(9,5,9,5);
                rows.Children.Add(b);
            }
            stage.Children.Add(new ScrollViewer{Content=rows,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Margin=new Thickness(4)});
        }
        catch(Exception ex){if(!token.IsCancellationRequested)hint.Text=ex.Message.Short();}
    }
}
