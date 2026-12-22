using System.Text.Json;
using System.Windows.Automation;
using System.Windows.Input;

namespace VibeCoder;

public partial class MainWindow
{
    internal void NewFileManager(object sender,RoutedEventArgs args)
    {
        if(!HasProject)return;
        var titles=ProjectPages.Where(p=>p.Kind==Kind.FileManager&&open.ContainsKey(p.Id)).Select(p=>p.Title).ToHashSet();
        string title="Файлы";
        for(int i=2;titles.Contains(title);i++)title="Файлы "+i;
        Open(Add(new PageState{Kind=Kind.FileManager,Title=title,Folder=Pref.Folder}));
    }
    internal CancellationToken FileManagerLifetime=>lifetime.Token;
    internal FrameworkElement FileManagerPreview(string path)
    {
        var folder=Path.GetDirectoryName(path)!;
        var file=Results.Local(path,folder,picked:true);
        var page=new PageState{Kind=Kind.ProjectFile,Title=Path.GetFileName(path),FilePath=path,Folder=folder};
        if(file is {Picture:true} or {Media:true} or {Format:"pdf"})
            return new ResultPane(this,page,file,false);
        return ProjectFileView(page,true);
    }
}

internal sealed partial class FileManagerView:DockPanel
{
    sealed record Saved(string[] Left,int LeftIndex,string[] Right,int RightIndex);
    readonly MainWindow host;
    readonly PageState page;
    readonly Grid panes=new();
    readonly WrapPanel toolbar=new(){Margin=new Thickness(5,4,5,4)};
    readonly TextBlock message=Text("",12,"Muted");
    readonly Button cancel;
    readonly StackPanel meters=new(){Visibility=Visibility.Collapsed,Margin=new Thickness(0,3,14,4)};
    readonly TextBlock fileStatus=Text("",12,"Muted"),totalStatus=Text("",12,"Ink",true);
    readonly ProgressBar fileBar=new(),totalBar=new();
    static void AddMeter(Panel panel,TextBlock text,ProgressBar bar,string name)
    {
        text.TextWrapping=TextWrapping.NoWrap;text.TextTrimming=TextTrimming.CharacterEllipsis;
        text.Margin=new Thickness(0,2,0,4);
        bar.Maximum=100;bar.Height=6;bar.BorderThickness=new Thickness(0);bar.Margin=new Thickness(0,0,0,3);
        bar.SetResourceReference(Control.ForegroundProperty,"Brand");bar.SetResourceReference(Control.BackgroundProperty,"Edge");
        AutomationProperties.SetName(bar,name);panel.Children.Add(text);panel.Children.Add(bar);
    }
    internal void ShowProgress(FileProgress sample)
    {
        message.Visibility=Visibility.Collapsed;meters.Visibility=Visibility.Visible;
        fileStatus.Visibility=fileBar.Visibility=sample.Multiple?Visibility.Visible:Visibility.Collapsed;
        fileStatus.Text=sample.FileCaption;fileStatus.ToolTip=sample.Name;fileBar.Value=sample.CurrentPercent;
        totalStatus.Text=sample.Multiple?"Всего   ·   "+sample.Caption:sample.Caption+"   ·   "+sample.Name;
        totalBar.Value=sample.Percent;
    }
    internal void HideProgress()
    {
        meters.Visibility=Visibility.Collapsed;message.Visibility=Visibility.Visible;
    }
    CancellationTokenSource? operation;
    internal ManagerPanel Left {get;}=new();
    internal ManagerPanel Right {get;}=new();
    internal ManagerPanel Active {get;private set;}
    internal ManagerPanel Other=>Active==Left?Right:Left;
    internal FileLocation Home {get;}
    internal bool Busy=>operation!=null;
    internal void Stop()=>operation?.Cancel();
    Window Owner=>Window.GetWindow(this)??host;
    FileRow? Current=>Active.Listing.SelectedItem as FileRow;
    internal FileManagerView(MainWindow host,PageState page)
    {
        this.host=host;this.page=page;Home=FileLocation.Local(page.Folder);Active=Left;
        ReadPalette();
        SetResourceReference(BackgroundProperty,"Paper");
        void Add(string glyph,string label,string key,Action action)
        {
            var button=ManagerPanel.Icon(glyph,label+(key==""?"":" · "+key),action);
            button.Width=double.NaN;button.Height=32;button.Padding=new Thickness(7,3,7,3);
            var line=new StackPanel{Orientation=Orientation.Horizontal};
            var icon=Text(glyph,15,label=="Удалить"?"Error":"Ink");
            icon.FontFamily=button.FontFamily;icon.VerticalAlignment=VerticalAlignment.Center;
            line.Children.Add(icon);
            var name=Text(label,12.5);name.FontFamily=host.FontFamily;name.Margin=new Thickness(6,0,0,0);
            name.VerticalAlignment=VerticalAlignment.Center;line.Children.Add(name);
            button.Content=line;toolbar.Children.Add(button);
        }
        void Separator()
        {
            var edge=new Border{Width=1,Margin=new Thickness(5,6,5,6)};
            edge.SetResourceReference(BackgroundProperty,"Edge");toolbar.Children.Add(edge);
        }
        Add("\uE890","Просмотр","F3",()=>View(Current));
        Add("\uE8C8","Копировать","F5",()=>Transfer(false));
        Add("\uE8DE","Перенести","F6",()=>Transfer(true));
        Add("\uE8AC","Переименовать","F2",Rename);
        Separator();
        Add("\uE8F4","Папка","F7",()=>Create(true));
        Add("\uE7C3","Файл","Ctrl+Shift+N",()=>Create(false));
        Add("\uE74D","Удалить","В корзину · Delete / F8",()=>Delete());
        Separator();
        Add("\uE968","Сеть","SMB, FTP, FTPS",()=>Connect(Active));
        Add("\uE8A6","Дублировать путь","Ctrl+→ / Ctrl+←",()=>_=Other.Navigate(Active.Folder));
        Separator();
        Add("\uE7B8","Упаковать","Alt+F5",()=>Archive(false));
        Add("\uE896","Распаковать","Alt+F9",()=>Archive(true));
        Add("\uE8B1","Сравнить","Ctrl+D",()=>_=Compare());
        Add("\uE8FD","Вид","Вид списка и цвета",ChangeView);
        toolbar.SizeChanged+=(_,_)=>{
            foreach(var button in toolbar.Children.OfType<Button>())
                if(button.Content is StackPanel line&&line.Children[1] is TextBlock label)
                {
                    int minWidth=label.Text switch{
                        "Вид" or "Сравнить" or "Упаковать" or "Распаковать"=>690,
                        "Дублировать путь" or "Переименовать" or "Просмотр"=>1190,
                        _=>970};
                    label.Visibility=toolbar.ActualWidth<minWidth?Visibility.Collapsed:Visibility.Visible;
                }
        };
        this.Place(toolbar);
        var status=new DockPanel{Margin=new Thickness(9,1,7,4)};
        cancel=Btn("Отменить",()=>operation?.Cancel(),"","Прервать операцию · Esc");
        cancel.Padding=new Thickness(8,3,8,3);
        cancel.Visibility=Visibility.Collapsed;
        AddMeter(meters,fileStatus,fileBar,"Текущий файл");
        AddMeter(meters,totalStatus,totalBar,"Общий прогресс");
        status.Place(cancel,Dock.Right);
        status.Place(meters);
        message.TextWrapping=TextWrapping.NoWrap;message.TextTrimming=TextTrimming.CharacterEllipsis;
        message.VerticalAlignment=VerticalAlignment.Center;status.Children.Add(message);
        this.Place(status,Dock.Bottom);
        panes.Margin=new Thickness(6,0,6,5);
        panes.ColumnDefinitions.Add(new ColumnDefinition{MinWidth=205});
        panes.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(6)});
        panes.ColumnDefinitions.Add(new ColumnDefinition{MinWidth=205});
        var divider=new GridSplitter{HorizontalAlignment=HorizontalAlignment.Stretch,Background=Brushes.Transparent,
            ResizeDirection=GridResizeDirection.Columns,ResizeBehavior=GridResizeBehavior.PreviousAndNext};
        Grid.SetColumn(divider,1);Grid.SetColumn(Right,2);
        panes.Children.Add(Left);panes.Children.Add(divider);panes.Children.Add(Right);
        Children.Add(panes);
        Saved? saved=null;
        if(page.Body!="")try{saved=JsonSerializer.Deserialize<Saved>(page.Body);}catch(JsonException){}
        Left.Setup(this,saved?.Left??[Home.Path],saved?.LeftIndex??0);
        Right.Setup(this,saved?.Right??[Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)],saved?.RightIndex??0);
        WireTransfer(Left,Right);WireTransfer(Right,Left);
        Activate(Left);
        Message("Пробел  Отметить     Tab  Панели     F3  Просмотр     F5  Копировать     F6  Перенести     F7  Папка     Del  В корзину");
        PreviewKeyDown+=Keys;
    }
    internal void Remember()
    {
        // Network sessions are never replayed from a saved layout.
        page.Body=JsonSerializer.Serialize(new Saved(Left.LocalFolders,Left.LocalIndex,Right.LocalFolders,Right.LocalIndex));
    }
    internal void Activate(ManagerPanel panel)
    {
        Active=panel;Left.SetActive(panel==Left);Right.SetActive(panel==Right);
    }
    internal void Message(string value,bool error=false)
    {
        message.Text=value.ReplaceLineEndings(" ");message.ToolTip=value;
        message.SetResourceReference(TextBlock.ForegroundProperty,error?"Error":"Muted");
    }
    internal void TabCommand(bool add)
    {
        if(Busy)return;
        if(add)Active.NewTab(Active.Folder);else Active.CloseTab();
    }

    void Keys(object sender,KeyEventArgs e)
    {
        if(Busy){if(e.Key==Key.Escape){operation?.Cancel();e.Handled=true;}return;}
        if(e.OriginalSource is TextBox)return;
        var key=e.Key==Key.System?e.SystemKey:e.Key;
        switch(Keyboard.Modifiers,key)
        {
            case (ModifierKeys.None,Key.Space) when Active.Listing.IsKeyboardFocusWithin:if(!e.IsRepeat)Active.ToggleMark();break;
            case (ModifierKeys.None,Key.Escape):Active.ClearMarks();break;
            case (ModifierKeys.Control,Key.A):Active.ClearMarks();return;
            case (ModifierKeys.Control,Key.D):_=Compare();break;
            case (ModifierKeys.Alt,Key.F5):Archive(false);break;
            case (ModifierKeys.Alt,Key.F9):Archive(true);break;
            case (ModifierKeys.None,Key.Tab):Activate(Other);Active.FocusListing();break;
            case (ModifierKeys.None,Key.Enter):if(Current is {} f)Active.Open(f);break;
            case (ModifierKeys.None,Key.Back):Active.Up();break;
            case (ModifierKeys.Alt,Key.Left):Active.History(-1);break;
            case (ModifierKeys.Alt,Key.Right):Active.History(1);break;
            case (ModifierKeys.Control,Key.L):Active.EditAddress();break;
            case (ModifierKeys.Control,Key.R):_=Active.Reload();break;
            case (ModifierKeys.Control,Key.F):Active.ToggleFilter();break;
            case (ModifierKeys.Control,Key.Right):_=Right.Navigate(Left.Folder);break;
            case (ModifierKeys.Control,Key.Left):_=Left.Navigate(Right.Folder);break;
            case (ModifierKeys.Control|ModifierKeys.Shift,Key.N):Create(false);break;
            case (ModifierKeys.None,Key.F2):Rename();break;
            case (ModifierKeys.None,Key.F3):View(Current);break;
            case (ModifierKeys.None,Key.F5):Transfer(false);break;
            case (ModifierKeys.None,Key.F6):Transfer(true);break;
            case (ModifierKeys.None,Key.F7):Create(true);break;
            case (ModifierKeys.None,Key.F8 or Key.Delete):if(!e.IsRepeat)Delete();break;
            case (ModifierKeys.Shift,Key.Delete):if(!e.IsRepeat)Delete(true);break;
            default:return;
        }
        e.Handled=true;
    }

    internal void Menu(ManagerPanel panel,ContextMenu menu)
    {
        Activate(panel);
        menu.Items.Clear();
        void Item(string text,Action action,string key="",bool allow=true)
        {
            var option=new MenuItem{Header=text,HeaderTemplate=MenuLabel,InputGestureText=key,IsEnabled=allow};
            option.Click+=(_,_)=>action();menu.Items.Add(option);
        }
        if(Current is {} f)
        {
            Item(f.Directory?"Открыть папку":"Просмотр",()=>panel.Open(f),f.Directory?"Enter":"F3");
            if(f.Directory)Item("Открыть в новой вкладке",()=>panel.NewTab(f.Location));
            Item("Копировать путь",()=>Clipboard.SetText(f.Address));
            menu.Items.Add(new Separator());
            Item("Копировать в соседнюю панель",()=>Transfer(false),"F5",f.CanChange);
            Item("Перенести в соседнюю панель",()=>Transfer(true),"F6",f.CanChange);
            Item("Упаковать в ZIP…",()=>Archive(false),"Alt+F5",panel.Selection.Length!=0);
            Item("Распаковать ZIP…",()=>Archive(true),"Alt+F9",panel.Selection is [var archive]&&FileOperations.IsZip(archive));
            Item("Сравнить содержимое",()=>_=Compare(),"Ctrl+D",Pair()!=null);
            Item("Переименовать",Rename,"F2",f.CanChange&&panel.Selection.Length==1);
            Item("Переместить в корзину…",()=>Delete(),"Del",f.CanChange);
            Item("Удалить безвозвратно…",()=>Delete(true),"Shift+Del",f.CanChange);
            menu.Items.Add(new Separator());
        }
        Item("Новая папка",()=>Create(true),"F7",!panel.Folder.IsServer);
        Item("Новый файл",()=>Create(false),"Ctrl+Shift+N",!panel.Folder.IsServer);
        Item("Обновить",()=>_=panel.Reload(),"Ctrl+R");
        Item("Вид списка и цвета…",ChangeView);
    }

    internal async Task Execute(string task,Func<FileOperations,Task> work,bool refresh=true)
    {
        if(Busy)return;
        using var cts=operation=CancellationTokenSource.CreateLinkedTokenSource(host.FileManagerLifetime);
        var report=new Progress<string>(text=>{if(operation==cts)Message(text);});
        var updates=new Progress<FileProgress>(sample=>{if(operation==cts)ShowProgress(sample);});
        cancel.Visibility=Visibility.Visible;
        panes.IsEnabled=toolbar.IsEnabled=false;
        Message(task+"…");
        try
        {
            await Task.Run(async ()=>{
                await using var io=new FileOperations(cts.Token,report,updates);
                await work(io);
            },cts.Token);
            Message(task+" · готово");
        }
        catch(OperationCanceledException){Message("Отменено. Завершённые операции сохранены.");}
        catch(Exception ex){Message(ex.Message,true);}
        finally
        {
            if(refresh&&IsLoaded)await Task.WhenAll(Left.Reload(),Right.Reload());
            operation=null;cancel.Visibility=Visibility.Collapsed;HideProgress();
            panes.IsEnabled=toolbar.IsEnabled=true;Active.FocusListing();
        }
    }

    void Create(bool directory)
    {
        if(Active.Loading||Busy)return;
        var action=directory?"Новая папка":"Новый файл";
        var folder=Active.Folder;
        if(Ask(Owner,action,directory?"Новая папка":"Новый файл.txt") is not {Length:>0} name)return;
        _=Execute(action,io=>io.Create(folder.Child(name),directory));
    }
    void Rename()
    {
        if(Active.Loading||Busy)return;
        if(Active.Selection is not [var file]||!file.CanChange){Message("Выберите один файл или папку.");return;}
        if(Ask(Owner,"Переименовать",file.Name) is not {Length:>0} name||name==file.Name)return;
        _=Execute("Переименование",io=>io.Rename(file,file.Location.Parent!.Child(name)));
    }
    void WireTransfer(ManagerPanel source,ManagerPanel target)
    {
        const string format="VibeCoder.Manager.Transfer";
        var token=Guid.NewGuid().ToString("N");
        Point? start=null;
        FileRow[]? dragged=null;
        source.Listing.PreviewMouseLeftButtonDown+=(_,e)=>{
            start=e.OriginalSource is DependencyObject d&&ItemsControl.ContainerFromElement(source.Listing,d) is DataGridRow {Item:FileRow {CanChange:true}}
                ?e.GetPosition(source.Listing):null;
        };
        source.Listing.PreviewMouseLeftButtonUp+=(_,_)=>start=null;
        source.Listing.PreviewMouseMove+=(_,e)=>{
            if(start is not {} p||e.LeftButton!=MouseButtonState.Pressed||Busy||source.Loading)return;
            var delta=e.GetPosition(source.Listing)-p;
            if(Math.Abs(delta.X)<SystemParameters.MinimumHorizontalDragDistance&&
                Math.Abs(delta.Y)<SystemParameters.MinimumVerticalDragDistance)return;
            start=null;dragged=source.Selection;
            if(dragged.Length==0)return;
            try{DragDrop.DoDragDrop(source.Listing,new DataObject(format,token),DragDropEffects.Copy|DragDropEffects.Move);}
            finally{dragged=null;}
        };
        target.Listing.AllowDrop=true;
        void OnDrag(DragEventArgs e,bool drop)
        {
            e.Handled=true;e.Effects=DragDropEffects.None;
            if(dragged==null||Busy||target.Loading||e.Data.GetData(format) as string!=token)return;
            bool move=e.KeyStates.HasFlag(DragDropKeyStates.ShiftKey);
            e.Effects=move?DragDropEffects.Move:DragDropEffects.Copy;
            if(drop)
            {
                var files=dragged;var destination=target.Folder;
                Dispatcher.InvokeAsync(()=>Transfer(files,destination,move));
            }
        }
        target.Listing.PreviewDragOver+=(_,e)=>OnDrag(e,false);
        target.Listing.PreviewDrop+=(_,e)=>OnDrag(e,true);
    }
    void Transfer(bool move)
    {
        if(Active.Loading||Other.Loading||Busy)return;
        Transfer(Active.Selection,Other.Folder,move);
    }
    void Transfer(FileRow[] files,FileLocation dest,bool move)
    {
        if(Busy||!IsLoaded)return;
        if(files.Length==0||files.Any(f=>!f.CanChange)){Message("Выберите файлы или папки без ссылок.");return;}
        string title=move?"Перенести":"Копировать";
        string? name=null;
        if(files.Length==1)
        {
            var dialog=Dialog(Owner,title,550,246);
            var stack=new StackPanel{Margin=new Thickness(20,14,20,14)};
            var path=Text("В папку  "+dest.Address.Short(95),13,"Muted");path.ToolTip=dest.Address;stack.Children.Add(path);
            var field=Box(files[0].Name);
            Field(stack,"Имя в папке назначения",field);
            var ok=Btn(title,()=>dialog.DialogResult=true,"Solid");
            ok.IsDefault=true;ok.Margin=new Thickness(0,14,0,0);ok.HorizontalAlignment=HorizontalAlignment.Right;
            stack.Children.Add(ok);dialog.Content=stack;dialog.Loaded+=(_,_)=>{field.Focus();field.SelectAll();};
            if(dialog.ShowDialog()!=true||string.IsNullOrWhiteSpace(field.Text))return;
            name=field.Text;
        }
        else if(MessageBox.Show(Owner,$"{title} объекты ({files.Length}) в папку\n{dest.Address}?","Файловый менеджер",
            MessageBoxButton.OKCancel,MessageBoxImage.Question)!=MessageBoxResult.OK)return;
        _=Execute(move?"Перемещение":"Копирование",io=>io.TransferMany(files,dest,move,name));
    }
    void Delete(bool permanent=false)
    {
        if(Active.Loading||Busy)return;
        var files=Active.Selection;
        if(files.Length==0||files.Any(f=>!f.CanChange)){Message("Выберите файлы или папки без ссылок.");return;}
        if(!permanent&&files.Any(f=>!RecycleFiles.Supported(f))){Message(RecycleFiles.Unavailable,true);return;}
        var list=string.Join("\n",files.Take(5).Select(f=>f.Address))+(files.Length>5?"\n…":"");
        var question=permanent?"Удалить без возможности восстановления":"Переместить в корзину";
        if(MessageBox.Show(Owner,$"{question} ({files.Length})?\n\n{list}\n\nВключая содержимое папок.",
            permanent?"Безвозвратное удаление":"Корзина",MessageBoxButton.YesNo,
            permanent?MessageBoxImage.Warning:MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        _=Execute(permanent?"Удаление":"В корзину",io=>io.DeleteMany(files,permanent));
    }
}
