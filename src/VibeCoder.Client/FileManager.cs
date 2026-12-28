using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.Styling;
using Avalonia.Controls.Primitives;

namespace VibeCoder.Client;

public sealed partial class WorkspaceView
{
    void OpenManager()
    {
        if(phone||local==null||service!=local||!Path.IsPathFullyQualified(project))return;
        var manager=new Manager(this,FileLocation.Local(project));
        pages.Add(manager);Activate(manager);
    }

    sealed partial class Manager:UserControl,IDisposable
    {
        readonly WorkspaceView owner;
        readonly FileLocation home;
        readonly TextBlock status=Single("Tab  Панели     F3  Просмотр     F5  Копировать     F6  Перенести     F7  Папка     Del  В корзину",12,Muted);
        readonly CancellationTokenSource life=new();
        readonly ProgressBar currentBar=new(){Maximum=100,Height=6},overallBar=new(){Maximum=100,Height=6};
        readonly TextBlock currentText=Single("",12,Muted),overallText=Single("",12,Ink);
        readonly StackPanel meters;
        readonly Side left,right;
        Side active;
        CancellationTokenSource? op;
        bool closed;
        public Manager(WorkspaceView owner,FileLocation home)
        {
            this.owner=owner;this.home=home;
            tone=options.Matcher();
            active=left=new(this,home);
            right=new(this,FileLocation.Local(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)));
            void Add(WrapPanel bar,string text,Action action)=>bar.Children.Add(ToolButton(text,text,action));
            var bar=new WrapPanel();
            Add(bar,"Просмотр",View);Add(bar,"Копировать",()=>Transfer(false));Add(bar,"Перенести",()=>Transfer(true));
            Add(bar,"Переименовать",()=>New("rename"));Add(bar,"Папка",()=>New("folder"));Add(bar,"Файл",()=>New("file"));
            Add(bar,"В корзину",()=>Delete());Add(bar,"Сеть",Connect);
            Add(bar,"Упаковать",()=>Archive(false));Add(bar,"Распаковать",()=>Archive(true));
            Add(bar,"Сравнить",()=>_=Compare());Add(bar,"Вид",ListSettings);
            var pair=Columns("*,5,*",left.Frame,new GridSplitter{ResizeDirection=GridResizeDirection.Columns,Background=Divider},right.Frame);
            pair.ColumnSpacing=3;
            meters=Stack(currentText,currentBar,overallText,overallBar);meters.Spacing=3;meters.IsVisible=false;
            var footer=Columns("*,Auto",Stack(status,meters),ToolButton("×","Отменить операцию",()=>op?.Cancel()));
            Content=Box(Rows("Auto,*,Auto",bar,pair,footer),Paper,7,0);
            SetActive(left);
            AttachedToVisualTree+=(_,_)=>{_=left.Navigate(left.Folder);_=right.Navigate(right.Folder);};
            KeyDown+=(_,e)=>{
                if(e.Source is TextBox)return;
                switch(e.Key)
                {
                    case Key.D when e.KeyModifiers.HasFlag(KeyModifiers.Control):_=Compare();break;
                    case Key.F5 when e.KeyModifiers.HasFlag(KeyModifiers.Alt):Archive(false);break;
                    case Key.F9 when e.KeyModifiers.HasFlag(KeyModifiers.Alt):Archive(true);break;
                    case Key.Tab:SetActive(active==left?right:left);active.FocusListing();break;
                    case Key.F2:New("rename");break;
                    case Key.F3:View();break;
                    case Key.F5:Transfer(false);break;
                    case Key.F6:Transfer(true);break;
                    case Key.F7:New("folder");break;
                    case Key.F8:case Key.Delete:Delete(e.Key==Key.Delete&&e.KeyModifiers.HasFlag(KeyModifiers.Shift));break;
                    case Key.Escape:op?.Cancel();break;
                    default:return;
                }
                e.Handled=true;
            };
        }
        internal async Task CheckFolderFocus()
        {
            async Task Expect(string name)
            {
                for(int i=0;i<100;i++)
                {
                    if(left.Files.SelectedItem is FileRow row&&row.Name==name&&
                       left.Files.ContainerFromIndex(left.Files.SelectedIndex)?.IsKeyboardFocusWithin==true)return;
                    await Task.Delay(25);
                }
                throw new InvalidOperationException($"Не восстановлен фокус строки {name}, выбрана строка {(left.Files.SelectedItem as FileRow)?.Name}.");
            }
            await left.Navigate(home.Child("Source"));
            await Expect("..");
            left.Files.RaiseEvent(new KeyEventArgs{RoutedEvent=InputElement.KeyDownEvent,Key=Key.Back});
            await Expect("Source");
            await right.Navigate(home);
            await Expect("Source");
            left.Files.RaiseEvent(new KeyEventArgs{RoutedEvent=InputElement.KeyDownEvent,Key=Key.Space});
            if(left.Selection is not [{Name:"Source",Mark.Marked:true}])throw new IOException("Нет отметки папки по пробелу.");
            left.Files.RaiseEvent(new KeyEventArgs{RoutedEvent=InputElement.KeyDownEvent,Key=Key.Escape});
            if(left.Files.Items.OfType<FileRow>().Any(f=>f.Mark.Marked))throw new IOException("Отметки не сняты.");
            left.Files.SelectedItem=left.Files.Items.OfType<FileRow>().Single(r=>r.Name=="Source");left.FocusListing();
            await Expect("Source");
            left.Files.RaiseEvent(new KeyEventArgs{RoutedEvent=InputElement.KeyDownEvent,Key=Key.Enter});
            await Expect("..");
        }
        public void Dispose(){closed=true;life.Cancel();op?.Cancel();life.Dispose();}
        void SetActive(Side panel)
        {
            active=panel;
            left.Frame.BorderBrush=active==left?Accent:Divider;
            right.Frame.BorderBrush=active==right?Accent:Divider;
        }
        void Error(string text){status.Text=text;status.Foreground=Warn;ToolTip.SetTip(status,text);}
        async Task Run(string label,Func<FileOperations,Task> action,bool reload=true)
        {
            if(op!=null||closed)return;
            using var source=op=CancellationTokenSource.CreateLinkedTokenSource(life.Token);
            status.Text=label+"…";status.Foreground=Ink;
            var updates=new Progress<FileProgress>(sample=>{
                if(closed||op!=source)return;
                status.IsVisible=false;meters.IsVisible=true;
                currentText.IsVisible=currentBar.IsVisible=sample.Multiple;
                currentText.Text=sample.FileCaption;currentBar.Value=sample.CurrentPercent;
                overallText.Text=sample.Multiple?"Всего · "+sample.Caption:sample.Caption+" · "+sample.Name;
                overallBar.Value=sample.Percent;
            });
            try
            {
                await Task.Run(async ()=>{
                    await using var io=new FileOperations(source.Token,measured:updates);
                    await action(io);
                },source.Token);
                status.Text=label+" · готово";
            }
            catch(OperationCanceledException){Error("Операция отменена.");}
            catch(Exception e){Error(e.Message);}
            finally
            {
                if(reload&&!closed)await Task.WhenAll(left.Navigate(left.Folder),right.Navigate(right.Folder));
                op=null;meters.IsVisible=false;status.IsVisible=true;
            }
        }
        void Prompt(string title,string description,string? value,string submit,Func<FileOperations,string,Task> work)
        {
            if(op!=null||closed)return;
            var name=Field("Название",value??"");
            var form=Stack(Text(description,13,Muted));
            if(value!=null)form.Children.Add(name);
            form.Children.Add(Click(submit,()=>{
                if(value!=null&&string.IsNullOrWhiteSpace(name.Text))return;
                var text=name.Text??"";owner.CloseChooser();
                _=Run(title,io=>work(io,text));
            },true));
            owner.Choose(title,form);
            if(value!=null){name.Focus();name.SelectAll();}
        }
        void New(string kind)
        {
            var dir=active.Folder;
            if(kind=="rename")
            {
                if(active.Selection is not [var file]||!file.CanChange){Error("Выберите один объект.");return;}
                Prompt("Переименовать",dir.Address,file.Name,"Сохранить",(io,name)=>io.Rename(file,dir.Child(name)));
            }
            else
            {
                string label=kind=="folder"?"Новая папка":"Новый файл";
                Prompt(label,dir.Address,label,"Создать",(io,name)=>io.Create(dir.Child(name),kind=="folder"));
            }
        }
        void Transfer(bool move)
        {
            var items=active.Selection;
            if(items.Length==0||items.Any(i=>!i.CanChange)){Error("Выберите файлы или папки.");return;}
            var to=(active==left?right:left).Folder;
            string action=move?"Перенести":"Копировать";
            Prompt(action,$"Объектов {items.Length} · в {to.Address}",items.Length==1?items[0].Name:null,action,
                (io,name)=>io.TransferMany(items,to,move,items.Length==1?name:null));
        }
        void Delete(bool permanent=false)
        {
            var items=active.Selection;
            if(items.Length==0||items.Any(i=>!i.CanChange)){Error("Выберите файлы или папки.");return;}
            if(!permanent&&items.Any(f=>!RecycleFiles.Supported(f))){Error(RecycleFiles.Unavailable);return;}
            Prompt(permanent?"Удалить без восстановления?":"Переместить в корзину?",string.Join("\n",items.Take(6).Select(i=>i.Address))+$"\nОбъектов {items.Length}, включая содержимое папок.",
                null,permanent?"Удалить":"В корзину",(io,_)=>io.DeleteMany(items,permanent));
        }
        void PathInput(Side side)
        {
            var field=Field("Путь к папке",side.Folder.Site==null?side.Folder.Address:home.Path);
            var error=Text("",12,Warn);
            void Go()
            {
                try
                {
                    var path=field.Text??"";
                    var next=FileLocation.Local(path);
                    owner.CloseChooser();_=side.Navigate(next);
                }
                catch(Exception e){error.Text=e.Message;}
            }
            field.KeyDown+=(_,e)=>{if(e.Key==Key.Enter){e.Handled=true;Go();}};
            owner.Choose("Открыть папку",Stack(field,error,Click("Открыть",Go,true),
                Click("Папка проекта",()=>{owner.CloseChooser();_=side.Navigate(home);}),
                Click("Сетевое подключение…",Connect)));
            field.Focus();field.SelectAll();
        }
        void Connect()
        {
            var panel=active;
            TextBox address=Field("ftps://сервер:21/папка"),user=Field("Логин"),password=Field("Пароль","",true);
            var error=Text("",12,Warn);
            owner.Choose("Сетевое подключение",Stack(Click("Выбрать подключённую папку SMB",async ()=>{
                try
                {
                    if(TopLevel.GetTopLevel(this) is not {} top)return;
                    var folders=await top.StorageProvider.OpenFolderPickerAsync(new(){Title="Сетевая папка SMB"});
                    if(folders.FirstOrDefault()?.TryGetLocalPath() is not {} path)return;
                    owner.CloseChooser();await panel.Navigate(FileLocation.Local(path));
                }
                catch(Exception e){error.Text=e.Message;}
            }),Text("FTP / FTPS",14,Ink,true),address,user,password,Text("Для шифрования используйте ftps://. Обычный FTP передаёт пароль открыто.",12,Muted),
                error,Click("Подключить",()=>{
                    try
                    {
                        var location=FileLocation.Connect(address.Text??"",user.Text??"",password.Text??"");
                        owner.CloseChooser();_=panel.Navigate(location);
                    }
                    catch(Exception e){error.Text=e.Message;}
                },true)));
        }
        async void View()
        {
            if(active.Files.SelectedItem is not FileRow file||op!=null)return;
            if(file.Directory){await active.Navigate(file.Location);return;}
            var path=file.Location.Path;
            string? folder=null;
            try
            {
                if(file.Location.Site!=null)
                {
                    folder=Directory.CreateTempSubdirectory("vc-view-").FullName;
                    var copy=FileLocation.Local(folder).Child(file.Name);
                    await Run("Просмотр",io=>io.Transfer(file,copy,false),false);
                    path=copy.Path;
                    if(!File.Exists(path)||closed)return;
                }
                Control preview;
                var ext=Path.GetExtension(path).TrimStart('.').ToLowerInvariant();
                if(ext is "jpg" or "jpeg" or "png" or "webp" or "bmp")
                {
                    var bmp=await Task.Run(()=>{using var stream=File.OpenRead(path);return new Bitmap(stream);});
                    preview=new Image{Source=bmp,Stretch=Stretch.Uniform};
                }
                else
                {
                    try
                    {
                        var text=await Task.Run(()=>Platform.ReadTextFile(path));
                        preview=Scroll(ext=="md"?owner.Formatted(text):owner.Snippet(text,ext));
                    }
                    catch(IOException){preview=Binary(path);}
                }
                if(!closed&&TopLevel.GetTopLevel(this) is Window window)
                    await new Window{Title=file.Name,Content=Box(preview,Paper,12,0),Width=850,Height=620,
                        WindowStartupLocation=WindowStartupLocation.CenterOwner}.ShowDialog(window);
            }
            catch(Exception e){Error(e.Message);}
            finally
            {
                if(folder!=null)try{if(Path.GetDirectoryName(path)==folder)File.Delete(path);Directory.Delete(folder,false);}
                    catch(Exception e) when(e is IOException or UnauthorizedAccessException){Error("Не удалось удалить временный файл.");}
            }
        }
        sealed class Side
        {
            readonly Manager manager;
            sealed class FolderTab(FileLocation folder)
            {
                internal FileLocation Folder=folder;
                internal string? Selected;
            }
            readonly List<FolderTab> tabs=[];
            int index,request;
            public FileLocation Folder=>tabs[index].Folder;
            public FileRow[] Selection
            {
                get
                {
                    var marked=Files.Items.OfType<FileRow>().Where(f=>f.Mark.Marked).ToArray();
                    return marked.Length>0?marked:Files.SelectedItems?.OfType<FileRow>().Where(f=>!f.Up).ToArray()??[];
                }
            }
            public readonly ListBox Files=new(){SelectionMode=SelectionMode.Multiple,Background=Paper,Padding=new Thickness(0)};
            public readonly Border Frame;
            readonly StackPanel headers=Row(),path=Row();
            Control? activeHeader;
            readonly TextBlock count=Single("",12,Muted);
            public Side(Manager manager,FileLocation initial)
            {
                this.manager=manager;
                tabs.Add(new(initial));
                Files.SelectionChanged+=(_,_)=>{
                    if(Files.SelectedItem is FileRow row)tabs[index].Selected=row.Name;
                };
                Appearance();
                Files.AddHandler(InputElement.KeyDownEvent,(_,e)=>{
                    if(e.Key==Key.Space)
                    {
                        e.Handled=true;
                        if(Files.SelectedItem is not FileRow file)return;
                        if(!file.Up)file.Mark.Set(!file.Mark.Marked);
                        if(Files.SelectedIndex+1<Files.ItemCount)Files.SelectedIndex++;
                        FocusListing();Totals();
                    }
                    if(e.Key==Key.Escape&&manager.op==null)
                    {
                        foreach(var file in Files.Items.OfType<FileRow>())file.Mark.Set(false);
                        Totals();e.Handled=true;
                    }
                },Avalonia.Interactivity.RoutingStrategies.Tunnel);
                Files.DoubleTapped+=(_,_)=>manager.View();
                Files.KeyDown+=(_,e)=>{
                    if(e.Key==Key.Enter){e.Handled=true;manager.View();}
                    if(e.Key==Key.Back&&Folder.Parent is {} up){e.Handled=true;_=Navigate(up);}
                };
                var bar=Columns("*,Auto",TabStrip(headers,()=>activeHeader),ToolButton("+","Новая вкладка",()=>{tabs.Add(new(Folder));Switch(tabs.Count-1);}));
                var nav=Columns("Auto,*,Auto,Auto",ToolButton("↑","Вверх",()=>{if(Folder.Parent is {} up)_=Navigate(up);}),
                    Strip(path),ToolButton("…","Ввести путь",()=>manager.PathInput(this)),ToolButton("↻","Обновить",()=>_=Navigate(Folder)));
                Frame=WorkspaceView.Frame(Box(Rows("Auto,Auto,*,Auto",bar,nav,Files,count),Paper,6));
                Frame.AddHandler(InputElement.PointerPressedEvent,(_,_)=>manager.SetActive(this),Avalonia.Interactivity.RoutingStrategies.Tunnel);
                Frame.GotFocus+=(_,_)=>manager.SetActive(this);
                Draw();
            }
            void Totals()
            {
                int marked=Files.Items.OfType<FileRow>().Count(f=>f.Mark.Marked);
                count.Text="Объектов "+Files.Items.OfType<FileRow>().Count(f=>!f.Up)+(marked>0?"   ·   Отмечено "+marked:"");
            }
            public void Appearance()
            {
                var options=manager.options;
                bool brief=options.Mode==3;
                ScrollViewer.SetVerticalScrollBarVisibility(Files,brief?ScrollBarVisibility.Disabled:ScrollBarVisibility.Auto);
                ScrollViewer.SetHorizontalScrollBarVisibility(Files,brief?ScrollBarVisibility.Auto:ScrollBarVisibility.Disabled);
                Files.ItemsPanel=brief?new FuncTemplate<Avalonia.Controls.Panel?>(()=>new WrapPanel{
                    Orientation=Orientation.Vertical,ItemWidth=204,ItemHeight=23
                }):new FuncTemplate<Avalonia.Controls.Panel?>(()=>new VirtualizingStackPanel());
                Files.Styles.Clear();
                if(brief)
                {
                    Files.Styles.Add(new Style(s=>s.OfType<ListBoxItem>()){
                        Setters={new Setter(TemplatedControl.PaddingProperty,new Thickness(1,0)),
                            new Setter(Layoutable.MinHeightProperty,0d),new Setter(ContentControl.HorizontalContentAlignmentProperty,HorizontalAlignment.Stretch)}
                    });
                }
                Files.ItemTemplate=new FuncDataTemplate<FileRow>((row,_)=>{
                    if(row==null)return null;
                    int color=row.Directory?-1:manager.tone(row.Name);
                    var label=Single(brief?row.BriefName:row.Name,brief||options.Mode==1?12:13,color<0?Ink:Color((dark?FileListOptions.Dark:FileListOptions.Light)[color]));
                    ToolTip.SetTip(label,row.Address);
                    var mark=Single("",14,Warn,true);
                    mark.Bind(TextBlock.TextProperty,new Avalonia.Data.Binding("Mark.Symbol"));
                    var detail=Row();detail.Spacing=8;
                    if(brief)detail.Children.Add(Single(row.Extension,11,Muted));
                    else if(options.Mode!=2&&!row.Up)
                    {
                        if(options.Extension&&Files.Bounds.Width>400)detail.Children.Add(Single(row.Extension,11,Muted));
                        if(options.Size)detail.Children.Add(Single(row.Length,12,Muted));
                        if(options.Modified&&Files.Bounds.Width>450)detail.Children.Add(Single(row.Date,11,Muted));
                    }
                    var line=Columns("Auto,*,Auto",Row(row.Up?Single("↑"):Glyph(row.Directory?19:1,row.Directory?Warn:Muted,15),mark),label,detail);
                    line.Margin=new Thickness(4,brief||options.Mode==1?1:3);
                    var marked=new Border{Background=FileMarkFill,CornerRadius=new CornerRadius(3),IsHitTestVisible=false};
                    marked.Bind(IsVisibleProperty,new Avalonia.Data.Binding("Mark.Marked"));
                    var cursor=new Border{BorderBrush=Accent,BorderThickness=new Thickness(1),
                        CornerRadius=new CornerRadius(3),IsHitTestVisible=false};
                    cursor.Bind(IsVisibleProperty,new Avalonia.Data.Binding("IsKeyboardFocusWithin"){
                        RelativeSource=new Avalonia.Data.RelativeSource(Avalonia.Data.RelativeSourceMode.FindAncestor){
                            AncestorType=typeof(ListBoxItem),Tree=Avalonia.Data.TreeType.Visual}});
                    return new Grid{Children={marked,line,cursor}};
                });
            }
            void Switch(int i){index=i;Files.ItemsSource=null;Draw();_=Navigate(Folder);}
            void Draw()
            {
                headers.Children.Clear();headers.Spacing=2;
                for(int i=0;i<tabs.Count;i++)
                {
                    int item=i;
                    var label=Single(tabs[i].Folder.Name,13,Ink);label.MaxWidth=160;
                    var tab=Row(ToolButton(label,tabs[i].Folder.Address,()=>Switch(item),item==index));
                    tab.Spacing=0;
                    headers.Children.Add(tab);
                    if(item==index){activeHeader=tab;tab.Loaded+=(_,_)=>tab.BringIntoView();}
                    if(tabs.Count>1)tab.Children.Add(ToolButton("×","Закрыть",()=>{
                        tabs.RemoveAt(item);Switch(Math.Clamp(index-(item<index?1:0),0,tabs.Count-1));
                    }));
                }
                path.Children.Clear();path.Spacing=0;
                var chain=new Stack<FileLocation>();
                for(FileLocation? p=Folder;p!=null;p=p.Parent)chain.Push(p);
                foreach(var part in chain)
                {
                    var b=ToolButton(Single(part.Name,12,part==Folder?Accent:Muted),part.Address,()=>_=Navigate(part));
                    if(part==Folder)b.Loaded+=(_,_)=>b.BringIntoView();
                    path.Children.Add(b);
                    if(part!=Folder)path.Children.Add(Single("›",13,Muted));
                }
            }
            internal void FocusListing()
            {
                if(manager.active!=this||manager.closed||!Files.IsEffectivelyVisible)return;
                var snapshot=Files.ItemsSource;
                var selected=Files.SelectedIndex;
                if(selected<0){Files.Focus();return;}
                Files.ScrollIntoView(selected);
                Dispatcher.UIThread.Post(()=>{
                    if(manager.active!=this||manager.closed||!Files.IsEffectivelyVisible||
                       Files.ItemsSource!=snapshot||Files.SelectedIndex!=selected)return;
                    Files.UpdateLayout();
                    Files.ContainerFromIndex(selected)?.Focus();
                },DispatcherPriority.Loaded);
            }
            internal async Task Navigate(FileLocation target)
            {
                if(manager.closed)return;
                var tab=tabs[index];
                var selected=target==Folder?tab.Selected:target==Folder.Parent?Folder.Name:null;
                int id=++request;
                count.Text="Чтение…";
                try
                {
                    var token=manager.life.Token;
                    var rows=await Task.Run(async ()=>{
                        await using var io=new FileOperations(token);
                        return (await io.List(target)).OrderByDescending(i=>i.Directory).ThenBy(i=>i.Name,StringComparer.CurrentCultureIgnoreCase).ToList();
                    },token);
                    if(id!=request||manager.closed)return;
                    tab.Folder=target;Draw();count.Text="Объектов "+rows.Count;
                    if(target.Parent is {} parent)rows.Insert(0,new(parent,true,0,default,Up:true));
                    Files.SelectedIndex=-1;
                    Files.ItemsSource=rows;
                    Files.SelectedItem=rows.FirstOrDefault(r=>r.Name==selected)??rows.FirstOrDefault(r=>!r.Up)??rows.FirstOrDefault();
                    FocusListing();
                }
                catch(Exception e){if(id==request&&!manager.closed){count.Text="Ошибка";manager.Error(e.Message);}}
            }
        }
    }
}
