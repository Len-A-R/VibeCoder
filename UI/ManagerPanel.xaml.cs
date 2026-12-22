using System.ComponentModel;
using System.Windows.Automation;
using System.Windows.Input;

namespace VibeCoder;

internal partial class ManagerPanel:UserControl
{
    sealed class FolderTab(FileLocation folder)
    {
        public FileLocation Folder=folder;
        public readonly Stack<FileLocation> Back=new(),Forward=new();
        public string Selected="",Filter="";
    }
    readonly List<FolderTab> tabs=[];
    FolderTab current=null!;
    FileManagerView manager=null!;
    List<FileRow> rows=[];
    CancellationTokenSource? loading;
    Button previous=null!,next=null!,up=null!;
    string sort="Name";
    bool desc;
    internal FileLocation Folder=>current.Folder;
    internal bool IsBrief=>BriefFrame.Visibility==Visibility.Visible;
    internal System.Windows.Controls.Primitives.Selector CurrentList=>IsBrief?Brief:Listing;
    internal FileRow? Current=>CurrentList.SelectedItem as FileRow;
    internal bool Loading=>loading!=null;
    internal FileRow[] Selection
    {
        get
        {
            var marks=Listing.Items.Cast<FileRow>().Where(f=>f.Mark.Marked).ToArray();
            return marks.Length>0?marks:(IsBrief?Brief.SelectedItems:Listing.SelectedItems).Cast<FileRow>().Where(f=>!f.Up).ToArray();
        }
    }
    internal void ToggleMark()
    {
        if(Loading||(IsBrief?Brief.SelectedItem:Listing.CurrentItem) is not FileRow file)return;
        if(!file.Up)file.Mark.Set(!file.Mark.Marked);
        int nextIndex=Listing.Items.IndexOf(file)+1;
        if(nextIndex<Listing.Items.Count)
        {
            CurrentList.SelectedIndex=nextIndex;
            if(!IsBrief)Listing.CurrentCell=new DataGridCellInfo(Listing.SelectedItem,Listing.Columns[0]);
            FocusListing();
        }
        TotalsText();
    }
    internal void ClearMarks()
    {
        foreach(var row in rows)row.Mark.Set(false);
        TotalsText();
    }
    void ColorRow(DataGridRow row)
    {
        int tone=row.Item is FileRow {Directory:false} f?manager.Tone(f.Name):-1;
        if(tone<0)row.SetResourceReference(ForegroundProperty,"Ink");
        else row.Foreground=manager.Palette[tone];
    }
    void BriefLabel(object sender,RoutedEventArgs e)
    {
        if(sender is not TextBlock {DataContext:FileRow file} label)return;
        int tone=file.Directory?-1:manager.Tone(file.Name);
        if(tone<0)label.SetResourceReference(ForegroundProperty,"Ink");
        else label.Foreground=manager.Palette[tone];
    }
    internal void ApplyView()
    {
        var selected=Current;
        bool brief=manager.Options.Mode==3;
        Listing.Visibility=brief?Visibility.Collapsed:Visibility.Visible;
        BriefFrame.Visibility=brief?Visibility.Visible:Visibility.Collapsed;
        Brief.ItemsSource=brief?Listing.ItemsSource:null;
        if(selected!=null)CurrentList.SelectedItem=selected;
        if(brief)Brief.Items.Refresh();
        Listing.RowHeight=manager.Options.Mode==1?22:28;
        ApplyColumns();
        void UpdateRows(DependencyObject parent)
        {
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++)
            {
                var child=VisualTreeHelper.GetChild(parent,i);
                if(child is DataGridRow row)ColorRow(row);
                else UpdateRows(child);
            }
        }
        UpdateRows(Listing);
    }
    internal int TabCount=>tabs.Count;
    internal string[] LocalFolders=>tabs.Where(t=>!t.Folder.Network).Select(t=>t.Folder.Path).ToArray();
    internal int LocalIndex=>Math.Max(0,tabs.Where(t=>!t.Folder.Network).ToList().IndexOf(current));

    internal static Button Icon(string glyph,string tip,Action action)
    {
        var b=Btn(glyph,action,"",tip);
        b.Width=29;b.Height=29;b.Padding=new Thickness(1);b.FontSize=14;
        b.FontFamily=new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
        AutomationProperties.SetName(b,tip);
        return b;
    }
    internal ManagerPanel(){InitializeComponent();}
    internal void Setup(FileManagerView parent,string[] folders,int index)
    {
        manager=parent;
        foreach(string value in folders)
            if(Path.IsPathFullyQualified(value)&&!value.StartsWith(@"\\"))
                tabs.Add(new(FileLocation.Local(value)));
        if(tabs.Count==0)tabs.Add(new(manager.Home));
        current=tabs[Math.Clamp(index,0,tabs.Count-1)];
        PreviewMouseDown+=(_,_)=>manager.Activate(this);
        GotKeyboardFocus+=(_,_)=>manager.Activate(this);
        Loaded+=(_,_)=>_=Reload();
        Unloaded+=(_,_)=>loading?.Cancel();
        TabActions.Children.Add(Icon("\uE710","Новая вкладка · Ctrl+T",()=>NewTab(Folder)));
        Button all=null!;
        all=Icon("\uE70D","Все вкладки",()=>Popup(all,tabs.Select(t=>(t.Folder.Address,(Action)(()=>SelectTab(t))))));
        TabActions.Children.Add(all);
        Button disks=null!;
        disks=Icon("\uEDA2","Диски, проект и сеть",()=>Popup(disks,Locations()));
        Nav.Children.Add(disks);
        Nav.Children.Add(previous=Icon("\uE72B","Назад · Alt+←",()=>History(-1)));
        Nav.Children.Add(next=Icon("\uE72A","Вперёд · Alt+→",()=>History(1)));
        Nav.Children.Add(up=Icon("\uE74A","Вверх · Backspace",Up));
        Extras.Children.Add(Icon("\uE70F","Ввести путь · Ctrl+L",EditAddress));
        Extras.Children.Add(Icon("\uE721","Фильтр · Ctrl+F",ToggleFilter));
        Extras.Children.Add(Icon("\uE72C","Обновить · Ctrl+R",()=>_=Reload()));
        Address.KeyDown+=(_,e)=>{
            if(e.Key==Key.Escape){FinishAddress();e.Handled=true;}
            if(e.Key==Key.Enter){e.Handled=true;var value=Address.Text;FinishAddress();manager.Address(this,value);}
        };
        Filter.TextChanged+=(_,_)=>{current.Filter=Filter.Text;DrawRows();};
        Filter.KeyDown+=(_,e)=>{if(e.Key==Key.Escape){ToggleFilter();e.Handled=true;}
            if(e.Key==Key.Enter){CurrentList.Focus();FocusListing();e.Handled=true;}};
        Listing.SelectionChanged+=(_,_)=>TotalsText();
        Brief.SelectionChanged+=(_,_)=>TotalsText();
        void Header()
        {
            foreach(var column in Listing.Columns)
            {
                bool active=column.SortMemberPath==sort;
                column.SortDirection=active?desc?ListSortDirection.Descending:ListSortDirection.Ascending:null;
                if(BriefSort.Children[Listing.Columns.IndexOf(column)] is Button button)
                    button.Content=(active?(desc?"↓  ":"↑  "):"")+column.Header;
            }
        }
        void Sort(DataGridColumn column)
        {
            desc=sort==column.SortMemberPath&&!desc;sort=column.SortMemberPath;
            Header();DrawRows(Current?.Name);FocusListing();
        }
        foreach(var col in Listing.Columns)
        {
            var b=Btn("",()=>Sort(col),"","Сортировка · "+col.Header);
            b.Padding=new Thickness(5,3,5,3);b.FontSize=12;b.HorizontalContentAlignment=HorizontalAlignment.Left;
            BriefSort.Children.Add(b);
        }
        Header();
        Listing.Sorting+=(_,e)=>{e.Handled=true;Sort(e.Column);};
        Brief.MouseDoubleClick+=(_,e)=>{
            if(e.OriginalSource is DependencyObject d&&ItemsControl.ContainerFromElement(Brief,d) is ListBoxItem {Content:FileRow file})
            {e.Handled=true;Open(file);}
        };
        Brief.PreviewMouseRightButtonDown+=(_,e)=>{
            if(e.OriginalSource is DependencyObject d&&ItemsControl.ContainerFromElement(Brief,d) is ListBoxItem row&&!row.IsSelected)
                Brief.SelectedItem=row.Content;
        };
        Brief.ContextMenu=new ContextMenu();
        Brief.ContextMenuOpening+=(_,_)=>manager.Menu(this,Brief.ContextMenu);
        Brief.SizeChanged+=(_,_)=>{
            double width=Math.Max(1,Brief.ActualWidth-2);
            Brief.Tag=Math.Floor(width/Math.Max(1,Math.Floor(width/185)));
        };
        Brief.PreviewMouseWheel+=(_,e)=>{
            if(GitDiffViewer.Scroller(Brief) is not {} scroll)return;
            scroll.ScrollToHorizontalOffset(scroll.HorizontalOffset-Math.Sign(e.Delta)*(Brief.Tag is double step?step:204));e.Handled=true;
        };
        Brief.PreviewKeyDown+=(_,e)=>{
            if(Keyboard.Modifiers!=ModifierKeys.None||Brief.SelectedIndex<0||Brief.Items.Count==0)return;
            int step=Math.Max(1,(int)((GitDiffViewer.Scroller(Brief)?.ViewportHeight??Brief.ActualHeight)/21));
            int delta=e.Key switch{Key.Up=>-1,Key.Down=>1,Key.Left=>-step,Key.Right=>step,_=>0};
            if(delta==0)return;
            e.Handled=true;Brief.SelectedIndex=Math.Clamp(Brief.SelectedIndex+delta,0,Brief.Items.Count-1);FocusListing();
        };
        Listing.MouseDoubleClick+=(_,e)=>{
            if(e.OriginalSource is DependencyObject d&&ItemsControl.ContainerFromElement(Listing,d) is DataGridRow {Item:FileRow file})
            {e.Handled=true;Open(file);}
        };
        Listing.PreviewMouseRightButtonDown+=(_,e)=>{
            if(e.OriginalSource is DependencyObject d&&ItemsControl.ContainerFromElement(Listing,d) is DataGridRow row&&!row.IsSelected)
                Listing.SelectedItem=row.Item;
        };
        Listing.ContextMenu=new ContextMenu();
        Listing.ContextMenuOpening+=(_,_)=>manager.Menu(this,Listing.ContextMenu);
        Trail.SizeChanged+=(_,_)=>DrawTrail();
        Listing.LoadingRow+=(_,e)=>ColorRow(e.Row);
        SizeChanged+=(_,_)=>ApplyColumns();
        ApplyView();
        TabScroll.PreviewMouseWheel+=(_,e)=>{TabScroll.ScrollToHorizontalOffset(TabScroll.HorizontalOffset-e.Delta);e.Handled=true;};
        Trail.PreviewMouseWheel+=(_,e)=>{Trail.ScrollToHorizontalOffset(Trail.HorizontalOffset-e.Delta);e.Handled=true;};
        DrawHeader();
    }

    void ApplyColumns()
    {
        var options=manager.Options;
        // The grid shrinks its columns to their minimum before SizeChanged.
        // Recompute actual widths after hiding the optional columns.
        double available=Math.Max(0,ActualWidth-6-SystemParameters.VerticalScrollBarWidth);
        void Column(int i,double width,bool visible)
        {
            var column=Listing.Columns[i];
            column.Visibility=visible?Visibility.Visible:Visibility.Collapsed;
            if(!visible)return;
            column.MinWidth=width;column.Width=new DataGridLength(width);
            available-=width;
        }
        Column(1,60,options.Mode!=2&&options.Extension&&ActualWidth>450);
        Column(3,134,options.Mode!=2&&options.Modified&&ActualWidth>367);
        Column(2,ActualWidth<368?76:97,options.Mode!=2&&options.Size&&ActualWidth>226);
        Listing.Columns[0].MinWidth=Math.Max(105,available);
        Listing.Columns[0].Width=new DataGridLength(1,DataGridLengthUnitType.Star);
        previous.Visibility=next.Visibility=ActualWidth>350?Visibility.Visible:Visibility.Collapsed;
    }
    IEnumerable<(string,Action)> Locations()
    {
        yield return ("Папка проекта",()=>_=Navigate(manager.Home));
        yield return ("Домашняя папка",()=>_=Navigate(FileLocation.Local(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile))));
        yield return ("-",()=>{});
        foreach(var drive in DriveInfo.GetDrives())
            yield return (drive.Name,()=>_=Navigate(FileLocation.Local(drive.Name)));
        yield return ("-",()=>{});
        yield return ("Сеть · SMB / FTP…",()=>manager.Connect(this));
    }
    internal void SetActive(bool active)=>Frame.SetResourceReference(Border.BorderBrushProperty,active?"Brand":"Edge");
    internal void EditAddress()
    {
        Address.Text=Folder.Address;Trail.Visibility=Visibility.Collapsed;Address.Visibility=Visibility.Visible;
        Address.Focus();Address.SelectAll();
    }
    void FinishAddress(){Address.Visibility=Visibility.Collapsed;Trail.Visibility=Visibility.Visible;FocusListing();}
    internal void ToggleFilter()
    {
        if(Filter.Visibility==Visibility.Visible){Filter.Clear();Filter.Visibility=Visibility.Collapsed;FocusListing();}
        else{Filter.Visibility=Visibility.Visible;Filter.Focus();Filter.SelectAll();}
    }
    internal void NewTab(FileLocation location)
    {
        var tab=new FolderTab(location);tabs.Add(tab);SelectTab(tab);
    }
    internal void CloseTab()=>Close(current);
    void Close(FolderTab tab)
    {
        if(tabs.Count==1){manager.Message("В каждой панели остаётся хотя бы одна вкладка.");return;}
        int index=tabs.IndexOf(tab);tabs.Remove(tab);
        if(tab==current)SelectTab(tabs[Math.Min(index,tabs.Count-1)]);
        else{DrawHeader();manager.Remember();}
    }
    internal void SwitchTab(int index)=>SelectTab(tabs[index]);
    void SelectTab(FolderTab tab)
    {
        if(tab==current)return;
        current.Selected=Current?.Name??"";
        current=tab;rows=[];Filter.Text=tab.Filter;Filter.Visibility=tab.Filter==""?Visibility.Collapsed:Visibility.Visible;
        DrawHeader();DrawRows();manager.Remember();_=Navigate(Folder,focus:tab.Selected);
    }
    void DrawHeader()
    {
        Address.Visibility=Visibility.Collapsed;Trail.Visibility=Visibility.Visible;
        previous.IsEnabled=current.Back.Count>0;next.IsEnabled=current.Forward.Count>0;up.IsEnabled=Folder.Parent!=null;
        Tabs.Children.Clear();
        foreach(var tab in tabs)
        {
            var line=new StackPanel{Orientation=Orientation.Horizontal};
            var button=Btn("",()=>SelectTab(tab),"",tab.Folder.Address);
            var label=Text(tab.Folder.Name,12.5,tab==current?"Brand":"Muted",tab==current);
            label.TextWrapping=TextWrapping.NoWrap;label.TextTrimming=TextTrimming.CharacterEllipsis;label.MaxWidth=160;
            button.Content=label;button.Padding=new Thickness(8,4,5,4);
            AutomationProperties.SetName(button,tab.Folder.Address);
            button.PreviewMouseDown+=(_,e)=>{if(e.ChangedButton==MouseButton.Middle){e.Handled=true;Close(tab);}};
            line.Children.Add(button);
            if(tabs.Count>1)
            {
                var close=Icon("\uE711","Закрыть вкладку · Ctrl+W",()=>Close(tab));
                close.Width=22;close.Height=24;close.FontSize=10;line.Children.Add(close);
            }
            var tile=new Border{Child=line,CornerRadius=new CornerRadius(7),Margin=new Thickness(1,0,2,0)};
            if(tab==current)tile.SetResourceReference(Border.BackgroundProperty,"Tint");
            Tabs.Children.Add(tile);
            if(tab==current)Dispatcher.InvokeAsync(()=>tile.BringIntoView(),System.Windows.Threading.DispatcherPriority.Loaded);
        }
        DrawTrail();
    }
    void DrawTrail()
    {
        if(current==null||Trail.ActualWidth<1)return;
        Crumbs.Children.Clear();
        var chain=new Stack<FileLocation>();
        for(FileLocation? dir=Folder;dir!=null;dir=dir.Parent)chain.Push(dir);
        var all=chain.ToArray();
        var buttons=all.Select(dir=>{
            var b=Btn("",()=>_=Navigate(dir),"",dir.Address);
            var label=Text(dir.Name,12.5,dir==Folder?"Brand":"Ink",dir==Folder);
            label.TextTrimming=TextTrimming.CharacterEllipsis;label.TextWrapping=TextWrapping.NoWrap;
            b.Content=label;b.Padding=new Thickness(5,2,5,2);
            AutomationProperties.SetName(b,dir.Address);
            b.Measure(new Size(double.PositiveInfinity,32));
            return b;
        }).ToArray();
        double width=Trail.ActualWidth-3;
        var start=0;
        if(buttons.Sum(b=>b.DesiredSize.Width+8)>width&&all.Length>1)
        {
            start=all.Length-1;
            var available=width-36-buttons[start].DesiredSize.Width;
            while(start>1&&available>=buttons[start-1].DesiredSize.Width+8)
                available-=buttons[--start].DesiredSize.Width+8;
            var more=MenuButton("…",()=>all.Take(start).Select(dir=>(dir.Address,(Action)(()=>_=Navigate(dir)))),true);
            more.ToolTip=Folder.Address;more.Padding=new Thickness(5,0,5,0);more.Width=27;
            Crumbs.Children.Add(more);
            width-=35;
        }
        foreach(var b in buttons.Skip(start))
        {
            if(Crumbs.Children.Count>0)Crumbs.Children.Add(Text("›",15,"Muted"));
            b.MaxWidth=Math.Max(30,width);width-=b.DesiredSize.Width+8;
            Crumbs.Children.Add(b);
        }
        Trail.ToolTip=Folder.Address;
    }

    internal void History(int direction)
    {
        var stack=direction<0?current.Back:current.Forward;
        if(stack.TryPeek(out var dir))_=Navigate(dir,direction);
    }
    internal void Up(){if(Folder.Parent is {} parent)_=Navigate(parent);}
    internal void Open(FileRow file)
    {
        if(file.Directory)_=Navigate(file.Location);
        else manager.View(file);
    }
    internal Task Reload()=>Navigate(Folder);
    internal async Task Navigate(FileLocation folder,int direction=0,string? focus=null)
    {
        var tab=current;
        loading?.Cancel();
        using var request=loading=new CancellationTokenSource();
        var old=tab.Folder;
        var selected=focus??(old==folder?Current?.Name??tab.Selected:
            old.Parent==folder?old.Name:"");
        Totals.Text="Чтение каталога…";
        try
        {
            var files=await Task.Run(async ()=>{
                await using var io=new FileOperations(request.Token);
                return await io.List(folder);
            },request.Token);
            if(loading!=request||current!=tab)return;
            if(old!=folder)
            {
                if(direction<0){tab.Back.Pop();tab.Forward.Push(old);}
                else{if(direction>0)tab.Forward.Pop();else tab.Forward.Clear();tab.Back.Push(old);}
                tab.Folder=folder;Filter.Clear();Filter.Visibility=Visibility.Collapsed;
            }
            rows=files;DrawHeader();DrawRows(selected);manager.Remember();
            if(manager.Active==this&&!Filter.IsKeyboardFocusWithin&&!Address.IsKeyboardFocusWithin)FocusListing();
        }
        catch(OperationCanceledException){}
        catch(Exception ex)
        {
            if(loading!=request)return;
            TotalsText();manager.Message(ex.Message,true);
            if(rows.Count==0)Empty.Text="Не удалось открыть папку";
        }
        finally{if(loading==request)loading=null;}
    }
    void DrawRows(string? selected=null)
    {
        var filtered=rows.Where(f=>f.Name.Contains(Filter.Text,StringComparison.CurrentCultureIgnoreCase));
        var order=filtered.OrderByDescending(f=>f.Directory);
        Func<FileRow,object> by=sort switch{"Size"=>f=>f.Size,"Modified"=>f=>f.Modified,"Extension"=>f=>f.Extension,_=>f=>f.Name};
        var sorted=desc?order.ThenByDescending(by):order.ThenBy(by);
        var list=sorted.ThenBy(f=>f.Name,StringComparer.CurrentCultureIgnoreCase).ToList();
        if(Folder.Parent is {} parent)list.Insert(0,new(parent,true,0,default,Up:true));
        Listing.CurrentCell=default;
        Listing.SelectedItem=null;
        Listing.ItemsSource=list;
        if(IsBrief)Brief.ItemsSource=list;
        Empty.Text=list.Any(r=>!r.Up)?"":Filter.Text==""?"Папка пуста":"Нет совпадений";
        var first=list.FirstOrDefault(r=>r.Name==selected)??list.FirstOrDefault(r=>!r.Up)??list.FirstOrDefault();
        if(first!=null)
        {
            CurrentList.SelectedItem=first;
            if(IsBrief)Brief.ScrollIntoView(first);
            else
            {
                Listing.CurrentCell=new DataGridCellInfo(first,Listing.Columns[0]);
                Listing.ScrollIntoView(first,Listing.Columns[0]);
            }
        }
        TotalsText();
    }
    internal void FocusListing()
    {
        if(!IsVisible||!Listing.IsEnabled||manager.Active!=this)return;
        if(Current is not {} selected){CurrentList.Focus();return;}
        if(IsBrief)
        {
            Brief.ScrollIntoView(selected);
            Dispatcher.InvokeAsync(()=>{
                if(!IsBrief||!IsVisible||manager.Active!=this||!ReferenceEquals(Current,selected)||
                    Filter.IsKeyboardFocusWithin||Address.IsKeyboardFocusWithin)return;
                Brief.UpdateLayout();
                if(Brief.ItemContainerGenerator.ContainerFromItem(selected) is ListBoxItem item)item.Focus();
            },System.Windows.Threading.DispatcherPriority.Loaded);
            return;
        }
        // Replacing ItemsSource destroys the focused cell. Wait for the selected
        // row to be realised, then focus its name cell, not the DataGrid itself.
        var items=Listing.ItemsSource;
        var column=Listing.Columns[0];
        Listing.ScrollIntoView(selected,column);
        Dispatcher.InvokeAsync(()=>{
            if(IsBrief||!IsVisible||!Listing.IsEnabled||manager.Active!=this||Listing.ItemsSource!=items||
               !ReferenceEquals(Listing.SelectedItem,selected)||Filter.IsKeyboardFocusWithin||Address.IsKeyboardFocusWithin)return;
            Listing.CurrentCell=new DataGridCellInfo(selected,column);
            Listing.UpdateLayout();
            DependencyObject? cell=column.GetCellContent(selected);
            while(cell!=null&&cell is not DataGridCell)cell=VisualTreeHelper.GetParent(cell);
            if(cell is DataGridCell target)target.Focus();else Listing.Focus();
        },System.Windows.Threading.DispatcherPriority.Loaded);
    }

    void TotalsText()
    {
        int count=Listing.Items.Cast<FileRow>().Count(f=>!f.Up);
        var selected=Selection;
        string label=selected.Any(f=>f.Mark.Marked)?"Отмечено":"Выбрано";
        Totals.Text=$"Объектов {count:N0}    ·    {label} {selected.Length:N0}    ·    {selected.Sum(f=>Math.Max(0,f.Size)):N0} Б";
    }
}
