using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Threading;

namespace VibeCoder;

internal sealed partial class SideWorkspace : DockPanel
{
    readonly MainWindow host;
    readonly PageState owner;
    readonly Grid content=new();
    readonly StackPanel headers=new(){Orientation=Orientation.Horizontal};
    readonly TabScrollViewer strip=new();
    readonly Button expand,allTabs;
    readonly Action<bool> maximize;
    readonly Dictionary<SideTab,FrameworkElement> views=[];
    internal readonly Button AddButton,HideButton;
    internal SideTab? Current {get;private set;}
    internal FrameworkElement? ActiveView=>Current==null?null:views.GetValueOrDefault(Current);
    internal bool Expanded {get;private set;}
    internal Action<SourceLink>? OpenSource {get;init;}
    SideTab NewDestination()
    {
        if(Current?.Kind==SideKind.Start&&ActiveView is SideStart start&&start.Query.Text=="")
        {
            var blank=Current;
            DropView(blank);
            return blank;
        }
        var tab=new SideTab();
        owner.SideTabs.Add(tab);
        return tab;
    }

    internal void ShowPage(Uri uri)
    {
        var address=uri.AbsoluteUri;
        var tab=owner.SideTabs.FirstOrDefault(t=>!t.Closed&&t.Kind==SideKind.Browser&&t.Address==address);
        if(tab==null)
        {
            tab=NewDestination();
            tab.Kind=SideKind.Browser;tab.Address=address;tab.Caption=uri.Host;
        }
        Select(tab,false);
        host.Changed(owner);
    }

    internal void ShowSource(SourceLink source)
    {
        var tab=owner.SideTabs.FirstOrDefault(t=>!t.Closed&&t.Kind==SideKind.Files&&
            string.Equals(t.RelativeFile,source.Path,StringComparison.OrdinalIgnoreCase));
        if(tab==null)
        {
            tab=NewDestination();
            tab.Kind=SideKind.Files;tab.RelativeFile=source.Path;
        }
        tab.FirstLine=source.First;tab.LastLine=source.Last;
        bool existing=views.ContainsKey(tab);
        Select(tab,false);
        if(existing&&ActiveView is SideFiles files)files.Jump();
        host.Changed(owner);
    }
    internal SideWorkspace(MainWindow host,PageState owner,Action<bool> maximize)
    {
        this.host=host;this.owner=owner;this.maximize=maximize;
        Background=Paint("Rail");ClipToBounds=true;
        var bar=new DockPanel{Margin=new Thickness(7,6,6,6)};
        Button Tool(string icon,string tip,Action click)
        {
            var b=Btn(icon,click,"",tip);
            b.Width=b.Height=30;b.Padding=new Thickness(4);b.FontSize=13;
            b.FontFamily=new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
            AutomationProperties.SetName(b,tip);return b;
        }
        HideButton=Tool("\uE89F","Скрыть панель  ·  Ctrl+Alt+S",()=>owner.SideOpen=false);
        expand=Tool("\uE740","Развернуть панель",ToggleMaximize);
        AddButton=Tool("\uE710","Новая вкладка  ·  Ctrl+T",NewTab);
        allTabs=Tool("\uE70D","Все вкладки панели",ShowTabs);
        allTabs.Visibility=Visibility.Collapsed;
        bar.Place(HideButton,Dock.Right);bar.Place(expand,Dock.Right);
        bar.Place(allTabs,Dock.Right);
        var tabs=new Grid();
        tabs.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
        tabs.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        tabs.HorizontalAlignment=HorizontalAlignment.Left;
        strip.Content=headers;strip.VerticalContentAlignment=VerticalAlignment.Center;
        tabs.Children.Add(strip);Grid.SetColumn(AddButton,1);tabs.Children.Add(AddButton);
        bar.Children.Add(tabs);
        this.Place(new Border{Child=bar,BorderBrush=Paint("Edge"),BorderThickness=new Thickness(0,0,0,1)});
        Children.Add(content);
        Loaded+=(_,_)=>RestoreSelection();
        SizeChanged+=(_,e)=>{if(e.WidthChanged)UpdateOverflow();};
        Unloaded+=(_,_)=>{
            // A live browser or terminal may outlive this layout. Do not retain the old project window.
            foreach(var pair in views.Where(p=>p.Value is IDisposable).ToArray())
            {
                if(pair.Value is SideBrowser browser)browser.TitleChanged-=RefreshHeaders;
                content.Children.Remove(pair.Value);views.Remove(pair.Key);
            }
        };
        PreviewKeyDown+=(_,e)=>{
            if(Keyboard.Modifiers!=ModifierKeys.Control)return;
            if(e.Key==Key.T){NewTab();e.Handled=true;}
            if(e.Key==Key.Tab){Cycle();e.Handled=true;}
        };
    }

    internal void ToggleMaximize()
    {
        Expanded=!Expanded;
        expand.Content=Expanded?"\uE73F":"\uE740";
        expand.ToolTip=Expanded?"Вернуть обе панели":"Развернуть панель";
        maximize(Expanded);
    }
    void ShowTabs()
    {
        var tabs=owner.SideTabs.Where(t=>!t.Closed).ToArray();
        Popup(allTabs,tabs.Select((tab,i)=>(label:(i+1)+"   "+Title(tab),act:(Action)(()=>Select(tab)))));
    }
    void UpdateOverflow()
    {
        int count=headers.Children.Count;
        allTabs.Visibility=count*(count==1?206:159)>ActualWidth-110?Visibility.Visible:Visibility.Collapsed;
    }
    internal void Cycle()
    {
        var open=owner.SideTabs.Where(t=>!t.Closed).ToList();
        if(open.Count>1)Select(open[(open.IndexOf(Current!)+1)%open.Count]);
    }
    internal void NewTab()
    {
        var tab=new SideTab();
        owner.SideTabs.Add(tab);Select(tab);
    }
    internal void RestoreSelection()
    {
        var selected=owner.SideTabs.FirstOrDefault(t=>!t.Closed&&t.Id==owner.ActiveSide)??owner.SideTabs.FirstOrDefault(t=>!t.Closed);
        if(selected==null){NewTab();return;}
        if(Current!=selected||ActiveView==null)Select(selected,false);
    }
    internal void Select(SideTab tab,bool focus=true)
    {
        if(!owner.SideTabs.Contains(tab))return;
        tab.Closed=false;
        Current=tab;
        if(!views.TryGetValue(tab,out var view))
        {
            view=Build(tab);
            views.Add(tab,view);
            content.Children.Add(view);
        }
        foreach(var item in views.Values)item.Visibility=item==view?Visibility.Visible:Visibility.Collapsed;
        owner.ActiveSide=tab.Id;
        RefreshHeaders();
        if(focus)FocusCurrent();
    }
    internal void FocusCurrent()=>Dispatcher.InvokeAsync(()=>{
        if(!IsVisible||!IsLoaded)return;
        switch(ActiveView)
        {
            case ChatPane pane:pane.FocusInput();break;
            case SideStart home:home.Query.Focus();break;
            case TerminalPane terminal:terminal.FocusTerminal();break;
            case SideBrowser browser:browser.Address.Focus();break;
        }
    },DispatcherPriority.ContextIdle);

    FrameworkElement Build(SideTab tab)
    {
        switch(tab.Kind)
        {
            case SideKind.Chat:
                var chat=host.CreateSideChat(owner,tab);
                return new ChatPane(host,chat){DataContext=chat,ParentFile=OpenSource,ParentPage=ShowPage,ParentWorkspace=this};
            case SideKind.Analysis:
                var source=owner.Id==tab.MapChat?owner:owner.SideChats.FirstOrDefault(c=>c.Id==tab.MapChat);
                if(source?.Research!=null&&MainPane!=null)return MainPane.AnalysisView(source);
                return Text("История анализа недоступна.");
            case SideKind.AnswerMap:return BuildMap(tab);
            case SideKind.Browser when tab.Address!="":
                var browser=(SideBrowser)host.LiveSide(tab,()=>new SideBrowser(tab));
                browser.TitleChanged+=RefreshHeaders;
                return browser;
            case SideKind.Terminal:
                return host.LiveSide(tab,()=>new TerminalPane(owner.Folder,host.Pref.Dark));
            case SideKind.Files:
                return new SideFiles(host,owner,tab,path=>{
                    tab.RelativeFile=path;RefreshHeaders();host.Changed(owner);
                });
            default:
                return new SideStart(owner,(kind,value)=>Open(tab,kind,value),old=>{
                    DropView(tab);owner.SideTabs.Remove(tab);Select(old);host.Changed(owner);
                });
        }
    }
    internal void Open(SideTab tab,SideKind kind,string value="")
    {
        if(!owner.SideTabs.Contains(tab)||tab.Kind!=SideKind.Start||tab.Closed)return;
        if(kind==SideKind.Browser&&SideBrowser.Parse(value)==null)return;
        if(kind is SideKind.Terminal or SideKind.Chat&&owner.ReadOnlyHistory)return;
        DropView(tab);
        tab.Kind=kind;
        if(kind==SideKind.Browser){tab.Address=value;tab.Caption=new Uri(value).Host;}
        if(kind==SideKind.Files)tab.RelativeFile=value;
        Select(tab);host.Changed(owner);
    }
    void DropView(SideTab tab)
    {
        if(views.Remove(tab,out var view))content.Children.Remove(view);
        host.EndSide(tab);
    }

    internal void Close(SideTab tab)
    {
        if(!owner.SideTabs.Contains(tab)||tab.Closed)return;
        if(tab.Kind==SideKind.Terminal&&host.TerminalRunning(tab)&&
            MessageBox.Show(Window.GetWindow(this),"Завершить сеанс PowerShell и его работающие команды?",
                "Закрыть терминал",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        var open=owner.SideTabs.Where(t=>!t.Closed).ToList();
        int position=open.IndexOf(tab);
        DropView(tab);
        if(tab.Chat is {} chat&&(chat.Busy||chat.History.Count!=0||chat.Draft!=""||chat.Attachment!=null||
            chat.ChatSources?.Count>0||host.Pages.Any(p=>p.Kind==Kind.Result&&p.ParentChat==chat.Id)))
            tab.Closed=true;
        else owner.SideTabs.Remove(tab);
        open.Remove(tab);
        if(open.Count==0)NewTab();
        else if(tab==Current)Select(open[Math.Min(position,open.Count-1)]);
        else RefreshHeaders();
        foreach(var blank in views.Keys.Where(t=>tab.Closed&&t.Kind==SideKind.Start).ToList())
        {
            if(views[blank] is not SideStart start||start.Query.Text!="")continue;
            DropView(blank);
            if(Current==blank)Select(blank);
        }
        host.Changed(owner);
    }

    static string Title(SideTab tab)=>tab.Kind switch
    {
        SideKind.Chat=>tab.Chat?.History.FirstOrDefault(e=>e.Role=="Вы")?.Text.ReplaceLineEndings(" ").Short(45) is {Length:>0} question?
            question:"Боковой чат",
        SideKind.Terminal=>"PowerShell",
        SideKind.Files=>tab.RelativeFile==""?"Файлы":Path.GetFileName(tab.RelativeFile),
        SideKind.Analysis=>"Карта анализа",
        SideKind.AnswerMap=>tab.Caption==""?"Карта ответа":tab.Caption,
        SideKind.Browser=>tab.Caption,
        _=>"Новая вкладка"
    };
    internal void RefreshHeaders()
    {
        headers.Children.Clear();
        int count=owner.SideTabs.Count(x=>!x.Closed);
        foreach(var tab in owner.SideTabs.Where(t=>!t.Closed))
        {
            var row=new DockPanel();
            var icon=Text(tab.Chat?.Busy==true?"●":tab.Kind switch{
                SideKind.Start=>"\uE710",SideKind.Chat=>"\uE8BD",SideKind.Files=>"\uE8B7",SideKind.Browser=>"\uE774",SideKind.AnswerMap=>"\uE8FD",_=>"\uE756"
            },12,tab.Chat?.Busy==true?"Brand":"Muted");
            if(tab.Chat?.Busy!=true)icon.FontFamily=new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
            FrameworkElement symbol=tab.Chat is {} page?ChatActivityRing.Wrap(Logo(page.Agent,15),page,16):icon;
            symbol.Margin=new Thickness(0,0,7,0);row.Place(symbol,Dock.Left);
            var label=Text(Title(tab),12.5,tab==Current?"Ink":"Muted",tab==Current);
            label.TextWrapping=TextWrapping.NoWrap;label.TextTrimming=TextTrimming.CharacterEllipsis;
            row.Children.Add(label);
            var button=Btn("",()=>Select(tab),"",Title(tab));
            button.Content=row;button.Padding=new Thickness(9,6,26,6);
            button.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            button.Background=tab==Current?Paint("Paper"):Brushes.Transparent;
            AutomationProperties.SetName(button,Title(tab));
            var close=Btn("\uE711",()=>Close(tab),"","Закрыть вкладку");
            close.FontFamily=new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");close.FontSize=9;
            close.Width=close.Height=23;close.Padding=new Thickness(0);
            close.HorizontalAlignment=HorizontalAlignment.Right;close.VerticalAlignment=VerticalAlignment.Center;close.Margin=new Thickness(0,0,3,0);
            var header=new Grid{Width=count==1?202:155,Height=32,Margin=new Thickness(0,0,4,0)};
            header.Children.Add(button);header.Children.Add(close);
            header.MouseDown+=(_,e)=>{if(e.ChangedButton==MouseButton.Middle){e.Handled=true;Close(tab);}};
            headers.Children.Add(header);
            if(tab==Current)Dispatcher.InvokeAsync(()=>{if(header.IsVisible)header.BringIntoView();},DispatcherPriority.Loaded);
        }
        UpdateOverflow();
    }
}
