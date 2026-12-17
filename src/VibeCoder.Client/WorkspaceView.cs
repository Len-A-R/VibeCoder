using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using VibeCoder.Runtime;

namespace VibeCoder.Client;

public sealed partial class WorkspaceView : UserControl,IDisposable
{
    static IBrush Color(string hex)=>Brush.Parse(hex);
    static readonly IBrush BackgroundColor=Color("#14191D"),Panel=Color("#1B2126"),Raised=Color("#252D33"),
        Divider=Color("#303940"),Ink=Color("#EFF3F6"),Muted=Color("#A5B0BB"),Accent=Color("#74DFCB"),
        Tint=Color("#203D3A"),Warn=Color("#F3B87B");
    static readonly string[] Labels=["Диалоги","Заметки","Git","Jira","Связь"];
    static readonly string[] Icons=[
        "M5 4H19Q21 4 21 6V16Q21 18 19 18H10L5 21V18Q3 18 3 16V6Q3 4 5 4 M7 9H17 M7 13H14",
        "M6 3H18Q20 3 20 5V15L14 21H6Q4 21 4 19V5Q4 3 6 3ZM14 21V15H20M8 8H16M8 12H13",
        "M6 3V15M9 18A3 3 0 1 1 3 18A3 3 0 1 1 9 18ZM21 6A3 3 0 1 1 15 6A3 3 0 1 1 21 6ZM18 9Q18 17 9 18",
        "M10 4H6Q3 4 3 7V18Q3 21 6 21H17Q20 21 20 18V12M7 11L11 15L21 4",
        "M9 5H5Q3 5 3 7V18H21V7Q21 5 19 5H15M8 21H16M12 2V12M8 9L12 13L16 9"];
    readonly bool device=OperatingSystem.IsAndroid()||OperatingSystem.IsIOS();
    readonly bool compact;
    readonly string data;
    readonly System.Collections.Concurrent.ConcurrentDictionary<string,string> secrets=new();
    Dictionary<string,string> drafts=[];
    readonly Dictionary<IWorkspace,Dictionary<string,string>> savedDrafts=[];
    readonly Dictionary<IWorkspace,Dictionary<string,(string Title,string Text,string Version)>> savedEdits=[];
    readonly List<(IWorkspace Service,string Label)> connections=[];
    readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromSeconds(1)};
    readonly Grid layout=new();
    readonly Border nav=new(),list=new(),detail=new(),header=new();
    readonly TextBlock notice=Text("",12,Muted);
    readonly TaskCompletionSource ready=new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal Task Ready=>ready.Task;
    int tab,revision;
    string selected="",version="",project="",filter="";
    Snapshot? state;
    IWorkspace? service;
    WorkspaceService? local;
    bool narrow,showDetail,busy,disposed;
    bool offline;
    TextBlock? connectionLabel;
    readonly Preferences settings=new();
    static readonly Dictionary<string,Bitmap> images=[];
    internal static Bitmap Asset(string name)
    {
        if(!images.TryGetValue(name,out var image))
            images[name]=image=new Bitmap(AssetLoader.Open(new Uri($"avares://VibeCoder.Client/Assets/{name}.png")));
        return image;
    }
    static Control Logo(string name,int size)
    {
        var image=new Image{Source=Asset(name),Width=size,Height=size,Stretch=Stretch.Uniform};
        return name=="kimi"?Box(image,Brushes.White,1,6):image;
    }
    static Avalonia.Controls.Shapes.Path Symbol(int index,IBrush brush)=>new(){Data=Geometry.Parse(Icons[index]),Stroke=brush,
        StrokeThickness=1.6,Stretch=Stretch.Uniform,StrokeLineCap=PenLineCap.Round,Width=18,Height=18};
    static TextBlock Text(string text,double size=14,IBrush? color=null,bool bold=false)=>new(){Text=text,FontSize=size,
        Foreground=color??Ink,FontWeight=bold?FontWeight.SemiBold:FontWeight.Normal,TextWrapping=TextWrapping.Wrap,VerticalAlignment=VerticalAlignment.Center};
    static TextBlock Single(string text,double size=14,IBrush? color=null,bool bold=false)
    {
        var t=Text(text,size,color,bold);t.TextWrapping=TextWrapping.NoWrap;t.TextTrimming=TextTrimming.CharacterEllipsis;return t;
    }
    static Border Box(Control child,IBrush? bg=null,double padding=12,double radius=12)=>new(){Child=child,
        Background=bg??Panel,Padding=new Thickness(padding),CornerRadius=new CornerRadius(radius)};
    static Border Frame(Border panel)
    {
        panel.BorderBrush=Divider;
        panel.BorderThickness=new Thickness(1);
        panel.CornerRadius=new CornerRadius(9);
        return panel;
    }
    static StackPanel Stack(params Control[] controls)
    {
        var panel=new StackPanel{Spacing=10};foreach(var control in controls)panel.Children.Add(control);return panel;
    }
    static StackPanel Row(params Control[] controls)
    {
        var row=Stack(controls);row.Orientation=Orientation.Horizontal;row.VerticalAlignment=VerticalAlignment.Center;return row;
    }
    static Grid Columns(string sizes,params Control[] controls)
    {
        var grid=new Grid{ColumnDefinitions=new ColumnDefinitions(sizes),ColumnSpacing=9};
        for(int i=0;i<controls.Length;i++){Grid.SetColumn(controls[i],i);grid.Children.Add(controls[i]);}
        return grid;
    }
    static Grid Rows(string sizes,params Control[] controls)
    {
        var grid=new Grid{RowDefinitions=new RowDefinitions(sizes),RowSpacing=10};
        for(int i=0;i<controls.Length;i++){Grid.SetRow(controls[i],i);grid.Children.Add(controls[i]);}
        return grid;
    }
    static ScrollViewer Scroll(Control child)=>new(){Content=child,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
    static Button Click(object content,Action action,bool primary=false)
    {
        var button=new Button{Content=content,Foreground=primary?BackgroundColor:Ink,Background=primary?Accent:Raised,
            CornerRadius=new CornerRadius(9),FontSize=14,FontWeight=FontWeight.SemiBold,Padding=new Thickness(13,9),MinHeight=38,
            HorizontalContentAlignment=HorizontalAlignment.Center,VerticalContentAlignment=VerticalAlignment.Center};
        button.Click+=(_,_)=>action();return button;
    }
    static TextBox Field(string hint,string value="",bool secret=false)=>new(){Text=value,Watermark=hint,PasswordChar=secret?'●':'\0',
        Background=BackgroundColor,Foreground=Ink,CornerRadius=new CornerRadius(8),BorderBrush=Divider,Padding=new Thickness(11,9),MinHeight=40};
    static TextBox Multiline(string hint,string value="")
    {
        var field=Field(hint,value);field.AcceptsReturn=true;field.TextWrapping=TextWrapping.Wrap;
        field.VerticalContentAlignment=VerticalAlignment.Top;return field;
    }
    static ComboBox Select(IEnumerable<string> options,int index=0)=>new(){ItemsSource=options.ToArray(),SelectedIndex=index,HorizontalAlignment=HorizontalAlignment.Stretch,MinHeight=40};
    static Control Heading(string title,string subtitle)=>Stack(Text(title,21,Ink,true),Text(subtitle,13,Muted));

    public WorkspaceView(bool compact,string initial,string directory):this(compact,initial,directory,null){}
    WorkspaceView(bool compact,string initial,string directory,WorkspaceView? owner)
    {
        this.compact=compact;
        host=owner??this;
        data=directory==""?Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"VibeCoder","Portable"):Path.GetFullPath(directory);
        Platform.DataDirectory=data;Directory.CreateDirectory(data);
        if(owner==null)Platform.ReadSecret=key=>secrets.GetValueOrDefault(key,"");
        Background=BackgroundColor;Foreground=Ink;FontSize=14;
        header.Background=Panel;list.Background=Panel;detail.Background=BackgroundColor;nav.Background=BackgroundColor;
        header.BorderBrush=Divider;header.BorderThickness=new Thickness(0,0,0,1);
        header.Padding=new Thickness(16,12,16,11);
        list.Padding=new Thickness(12,14);detail.Padding=new Thickness(18,16);
        if(compact)
        {
            // Keep the full content width on phones.
            nav.BorderBrush=Divider;nav.BorderThickness=new Thickness(0,1,0,0);
        }
        else
        {
            layout.RowSpacing=layout.ColumnSpacing=6;
            foreach(var region in new[]{nav,list,detail})Frame(region);
        }
        notice.Margin=new Thickness(14,3);notice.TextTrimming=TextTrimming.CharacterEllipsis;notice.TextWrapping=TextWrapping.NoWrap;
        var body=Rows("Auto,*,Auto",header,layout,notice);body.RowSpacing=0;
        Grid.SetRowSpan(gallery,3);body.Children.Add(gallery);
        surface=body;
        if(owner==null)InitTabs();
        else {Content=surface;header.IsVisible=false;}
        surface.SizeChanged+=(_,e)=>{
            var small=compact||e.NewSize.Width<815;
            if(small==narrow)return;
            narrow=small;
            if(small&&(selected!=""||repositoryView!=null||tab==0&&message?.Text?.Length>0))showDetail=true;
            Compose();
        };
        timer.Tick+=async (_,_)=>{if(surface.IsEffectivelyVisible)await Refresh();};
        if(owner!=null)
        {
            service=owner.service;state=owner.state;version=owner.version;project=owner.project;
            local=owner.local;direct=state?.Mobile==true;narrow=true;ready.TrySetResult();timer.Start();return;
        }
        AttachedToVisualTree+=async (_,_)=>{
            if(ready.Task.IsCompleted)return;
            narrow=compact||surface.Bounds.Width<815;
            if(device)
            {
                var app=Path.Combine(data,"Device");Directory.CreateDirectory(app);initial=app;
            }
            if(initial==""&&!compact)
            {
                var path=Path.Combine(data,"last-folder");
                if(File.Exists(path))initial=File.ReadAllText(path);
            }
            if(initial!=""&&Directory.Exists(initial))await Local(initial);
            else {tab=4;Compose();}
            timer.Start();ready.TrySetResult();
        };
    }

    async Task Local(string root)
    {
        try
        {
            root=Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
            if(!folders.TryGetValue(root,out var next))
            {
                next=new WorkspaceService(data,new Preferences{Folder=root,Jira=settings.Jira,User=settings.User,JiraAuth=settings.JiraAuth},!device,device);
                folders.Add(root,next);
                connections.Add((next,device?"На устройстве":Path.GetFileName(root)));
            }
            await Use(next);
        }
        catch(Exception ex){tab=4;Compose();Notice(ex.Message,true);}
    }
    void Notice(string message,bool error=false){notice.Foreground=error?Warn:Muted;notice.Text=message;}
    async Task Use(IWorkspace next,Reply? cached=null)
    {
        int load=++useVersion;
        var initial=cached??await next.Call(new("list"));
        if(load!=useVersion||disposed)return;
        if(initial.Revoked){await RemoveComputer(next,initial.Error);return;}
        if(initial.State==null)
        {
            if(next is RemoteWorkspace remote&&initial.Projects!=null)
            {
                var key=initial.Projects.FirstOrDefault()?.Id??"";
                if(key!=remote.ProjectId){await Use(remote.Select(key));return;}
            }
            Notice(initial.Error,true);return;
        }
        bool change=service!=next;
        bool resumeAlerts=subscription!=null&&service!=null&&Computer(service)==Computer(next)&&change;
        if(change)
        {
            Park();
            if(resumeAlerts){subscription!.Dispose();subscription=null;}else StopAlerts();
            if(!savedDrafts.TryGetValue(next,out var text))savedDrafts[next]=text=[];
            if(!savedEdits.TryGetValue(next,out var notes))savedEdits[next]=notes=[];
            drafts=text;edits=notes;repositoryView=null;gitQuery="";
        }
        if(next is WorkspaceService here)
        {
            local=here;project=settings.Folder=folders.First(kv=>kv.Value==here).Key;
            if(!device)File.WriteAllText(Path.Combine(data,"last-folder"),project);
        }
        displayedProjects=initial.Projects??[];
        service=next;state=initial.State;version=state.Version;tab=0;revision++;offline=false;
        direct=state.Mobile;
        selected=filter="";showDetail=false;
        if(!narrow&&state.Chats.Length>0)selected=state.Chats[0].Id;
        if(change)Restore();else Compose();
        if(resumeAlerts)Subscribe(next);
        Notice(service==local?(device?"Локальное хранилище":project):"Подключено · "+state.Project);
    }
    async Task Run(Func<Task> action)
    {
        try{await action();}
        catch(Exception ex){if(!disposed)Notice(ex.Message,true);}
    }
    async Task<Reply?> Call(Request request)
    {
        var target=service;
        if(target==null)return null;
        var reply=await target.Call(request);
        if(disposed||target!=service)return null;
        if(target is RemoteWorkspace remote&&request.Action=="list"&&!await host.UpdateProjects(remote,reply))return null;
        if(reply.Error!=""){Notice(reply.Error,true);return null;}
        return reply;
    }
    async Task Refresh()
    {
        if(busy||service==null||disposed)return;
        var target=service;
        busy=true;
        try
        {
            var output=await Call(new("list",Version:version));
            if(output==null||service!=target)return;
            if(offline)
            {
                offline=false;
                Notice("Связь восстановлена");
                UpdateConnectionLabel();
            }
            if(tab==2&&gitVersion!=""&&DateTime.UtcNow>=nextGitRefresh&&!offline&&list.IsVisible)
            {
                nextGitRefresh=DateTime.UtcNow.AddSeconds(4);
                int load=listVersion;
                var updated=await Call(new("git",Version:gitVersion));
                if(tab==2&&load==listVersion&&updated?.Repo!=null)DrawRepositoryList();
            }
            if(output.State is not {} snapshot)return;
            var old=state;
            version=snapshot.Version;state=snapshot;
            if(old?.Observer!=snapshot.Observer||old?.AllowChanges!=snapshot.AllowChanges||old?.Mobile!=snapshot.Mobile||old?.Project!=snapshot.Project)
            {
                revision++;repositoryView=null;Compose();return;
            }
            if(tab==2&&old?.GitWrite!=snapshot.GitWrite){repositoryView=null;Compose();return;}
            if(tab==0)
            {
                if(old?.Chats.Select(c=>(c.Id,c.Title,c.Status)).SequenceEqual(snapshot.Chats.Select(c=>(c.Id,c.Title,c.Status)))!=true)DrawList();
                if(selected!="")await UpdateChat();
            }
            if(tab==1)DrawList();
            var prompt=snapshot.Chats.FirstOrDefault(c=>c.Prompt!=null);
            if(prompt!=null)Notice("Нужен ответ · "+prompt.Title,true);
            else if(old?.Chats.Any(c=>c.Busy)==true&&!snapshot.Chats.Any(c=>c.Busy))Notice("Работа завершена");
        }
        catch(Exception)
        {
            if(service!=target||disposed)return;
            offline=true;UpdateConnectionLabel();
            Notice("Связь прервана. Повторяю подключение…",true);version="";
        }
        finally{busy=false;}
    }
    void UpdateConnectionLabel()
    {
        if(connectionLabel==null)return;
        connectionLabel.Text=service==null?"Подключить":service==local?"Локально":offline?"Нет связи":state?.Observer==true?"Просмотр":"Подключено";
        connectionLabel.Foreground=offline?Warn:Accent;
    }
    internal async Task PreviewSection(string name)
    {
        if(name=="device-projects")await CheckProjectSharing();
        else if(name=="devices"){Navigate(4);Show("share");}
        else if(name is "tab-menu" or "tab-note")
        {
            addTab!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            if(!chooser.IsVisible)throw new InvalidOperationException("Не открылось меню вкладок.");
            if(name=="tab-note")
            {
                await Dispatcher.UIThread.InvokeAsync(()=>chooser.UpdateLayout(),DispatcherPriority.Background);
                var button=Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(chooser).OfType<Button>()
                    .Single(b=>b.Tag as string=="Новая заметка");
                button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                if(primary is not WorkspaceView {tab:1,showDetail:true}||chooser.IsVisible)throw new InvalidOperationException("Не открылась заметка.");
            }
        }
        else if(name=="split")
        {
            Navigate(1);Show("");
            var other=NewTab(true);
            other.Navigate(2);
        }
        else if(name=="terminal")
        {
            Show("");
            var terminal=OpenTerminal(true);
            if(terminal!=null)await terminal.Check();
        }
        else if(name is "git" or "diff" or "merge")
        {
            Navigate(2);
            var result=await Call(new("git"));
            if(result?.Repo!=null&&result.Changes?.FirstOrDefault() is {} file)
            {
                if(name=="diff")await ShowPatch(file,result.Repo);
                if(name=="merge"&&file.Group=="Conflict")await Resolve(file,result.Repo);
            }
        }
        else if(name=="git-setup"){Navigate(4);Show("git-setup");}
        else if(name=="markdown")
        {
            Navigate(1);
            edits["note-new"]=("Пример","# План работы\n\n- **Проверить** подсветку\n- Открыть `README.md`\n\n~~~cs\nvar text = \"Привет\";\nConsole.WriteLine(text);\n~~~","");
            Show("");
        }
        else if(name=="notes")Navigate(1);
        else if(name=="connections")Navigate(4);
    }

    void Navigate(int index)
    {
        if(index==4&&host!=this){host.ConnectionsTab();return;}
        tab=index;filter=selected="";showDetail=false;revision++;repositoryView=null;
        Compose();
    }
    void Compose()
    {
        host.DrawTabs();
        layout.Children.Clear();
        var name=state?.Project??"Рабочее пространство";
        var mark=Row(Logo("vibe",29),Text("VibeCoder",17,Ink,true));
        connectionLabel=Single("",12,Accent,true);UpdateConnectionLabel();
        var hostLabel=Click(connectionLabel,()=>Navigate(4));
        hostLabel.Padding=new Thickness(10,6);hostLabel.MinHeight=32;
        header.Child=Columns("Auto,*,Auto",mark,Single(state!=null&&!narrow?" /   "+name:name,13,Muted),hostLabel);
        layout.ColumnDefinitions=new ColumnDefinitions(narrow?"*":"158,296,*");
        layout.RowDefinitions=new RowDefinitions(narrow?"*,Auto":"*");
        var links=new UniformGrid{Rows=narrow?1:0,Columns=narrow?Labels.Length:1,
            VerticalAlignment=VerticalAlignment.Top,Margin=new Thickness(5,9)};
        for(int i=0;i<Labels.Length;i++)
        {
            int target=i;
            var paint=i==tab?Accent:Muted;
            var label=Text(Labels[i],narrow?11:14,paint,true);
            label.HorizontalAlignment=HorizontalAlignment.Center;
            var icon=Symbol(i,paint);icon.HorizontalAlignment=HorizontalAlignment.Center;
            var group=narrow?Stack(icon,label):Row(icon,label);
            if(narrow)group.Spacing=4;
            var button=Click(group,()=>Navigate(target));
            button.HorizontalAlignment=HorizontalAlignment.Stretch;
            button.HorizontalContentAlignment=narrow?HorizontalAlignment.Center:HorizontalAlignment.Left;
            button.Background=i==tab?Tint:Brushes.Transparent;button.Margin=new Thickness(2);
            button.Padding=narrow?new Thickness(2,7):new Thickness(12,11);
            button.IsEnabled=service!=null||i==4;
            links.Children.Add(button);
        }
        nav.Child=links;
        Grid.SetRow(nav,narrow?1:0);Grid.SetColumn(list,narrow?0:1);Grid.SetColumn(detail,narrow?0:2);
        layout.Children.Add(nav);layout.Children.Add(list);layout.Children.Add(detail);
        DrawList();DrawDetail();Visibility();
    }
    void Visibility()
    {
        host.DrawTabs();
        list.IsVisible=!narrow||!showDetail;
        detail.IsVisible=!narrow||showDetail;
    }
    Button Item(string title,string subtitle,Action action,bool active=false,string? agent=null)
    {
        var lines=Stack(Single(title,14,Ink,true),Single(subtitle,12,Muted));lines.Spacing=4;
        var button=Click(agent==null?lines:Columns("Auto,*",Logo(agent.ToLowerInvariant(),21),lines),action);
        button.HorizontalAlignment=HorizontalAlignment.Stretch;button.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        button.Padding=new Thickness(10,11);button.Background=active?Tint:Brushes.Transparent;
        return button;
    }
    void Show(string id)
    {
        selected=id;showDetail=true;revision++;
        DrawList();DrawDetail();Visibility();
    }
    Control DetailHeading(string title,Control? action=null)
    {
        Control back=narrow?Click("‹",()=>{showDetail=false;revision++;Visibility();DrawList();}):new Border();
        return Columns("Auto,*,Auto",back,Single(title,17,Ink,true),action??new Border());
    }
    void DrawList()
    {
        if(tab==4){Connections();return;}
        if(state==null)return;
        if(tab is 2 or 3){DrawRepositoryList();return;}
        var rows=new StackPanel{Spacing=3};
        bool chats=tab==0;
        var add=Click(chats?"+ Чат":"+ Заметка",()=>Show(""),true);
        add.IsEnabled=!state.Observer;
        var heading=Columns("*,Auto",Text(Labels[tab],19,Ink,true),add);
        var search=Field("Поиск по названию",filter);
        void Fill()
        {
            rows.Children.Clear();
            if(chats)
            {
                foreach(var c in state.Chats.Where(c=>c.Title.Contains(filter,StringComparison.OrdinalIgnoreCase)))
                    rows.Children.Add(Item(c.Title,c.Agent+"  ·  "+c.Status,()=>Show(c.Id),selected==c.Id,c.Agent));
            }
            else foreach(var n in state.Notes.Where(n=>(n.Title+" "+n.Body).Contains(filter,StringComparison.OrdinalIgnoreCase)))
                rows.Children.Add(Item(n.Title,n.Body.ReplaceLineEndings(" ").Short(55),()=>Show(n.Id),selected==n.Id));
            if(rows.Children.Count==0)
                rows.Children.Add(Box(Text(filter!=""?"Совпадений нет":chats?"Откройте новый диалог с агентом.":"Запишите идею или план работы.",13,Muted),BackgroundColor));
        }
        search.TextChanged+=(_,_)=>{filter=search.Text??"";Fill();};
        Fill();
        list.Child=Rows("Auto,Auto,*",heading,search,Scroll(rows));
    }
    void DrawDetail()
    {
        ClearThumbnails();chatPanel=null;
        if(tab==4){Setup();return;}
        if(state==null)return;
        if(tab==0)Chat();
        if(tab==1)NoteEditor();
        if(tab is 2 or 3)RepositoryDetail();
    }
    public void Dispose()
    {
        if(disposed)return;
        disposed=true;timer.Stop();ClearThumbnails();attachments.Clear();
        if(host!=this)return;
        ResetTabs();StopAlerts();sharing?.Dispose();
        foreach(var key in parked.Keys.ToArray())Discard(key);
        foreach(var c in connections)_=c.Service.DisposeAsync();
        secrets.Clear();
    }
}
