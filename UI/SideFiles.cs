using System.Windows.Input;

namespace VibeCoder;

internal sealed class SideFiles : DockPanel
{
    readonly string folder;
    readonly Action<string> select;
    readonly TextBox search=Box();
    readonly TextBlock hint=Text("",12,"Muted");
    readonly Button back;
    readonly Grid stage=new();
    CancellationTokenSource? loading;
    string current;
    bool preview;
    internal SideFiles(string folder,string relative,Action<string> select)
    {
        this.folder=folder;this.select=select;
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
        current=path;preview=File.Exists(path);
        select(MainWindow.SameFolder(folder,current)?"":Path.GetRelativePath(folder,current));
        if(search.Text!="")search.Clear();else Reload();
    }
    void Cancel(){loading?.Cancel();loading?.Dispose();loading=null;}
    async void Reload()
    {
        Cancel();loading=new();
        var token=loading.Token;var query=search.Text.Trim();var path=current;
        stage.Children.Clear();
        back.IsEnabled=query!=""||!MainWindow.SameFolder(path,folder);
        hint.Text=query!=""?"Поиск в проекте":MainWindow.SameFolder(path,folder)?Path.GetFileName(folder):Path.GetRelativePath(folder,path);
        hint.ToolTip=path;
        try
        {
            if(!Results.InDirectory(path,folder))throw new IOException("Путь недоступен.");
            if(preview&&query=="")
            {
                if(Results.Local(path,folder) is {Picture:true} photo)
                {
                    var bmp=await ChatPicture.Read(photo,false,token);
                    if(!token.IsCancellationRequested)stage.Children.Add(new Image{Source=bmp,Stretch=Stretch.Uniform,Margin=new Thickness(8)});
                }
                else
                {
                    var text=await Task.Run(()=>MainWindow.ReadTextFile(path),token);
                    if(!token.IsCancellationRequested)stage.Children.Add(MainWindow.SourcePreview(path,text));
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
