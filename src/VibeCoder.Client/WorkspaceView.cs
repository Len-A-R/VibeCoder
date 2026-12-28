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
        RenderOptions.SetBitmapInterpolationMode(image,BitmapInterpolationMode.HighQuality);
        if(name!="kimi")return image;
        var mark=Box(image,Brushes.White,1,5);mark.Width=mark.Height=size+2;
        return mark;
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
        var button=new Button{Content=content,Foreground=primary?Brushes.White:Ink,Background=primary?Solid:Raised,
            CornerRadius=new CornerRadius(8),FontSize=13,FontWeight=FontWeight.Medium,Padding=new Thickness(12,7),MinHeight=34,
            HorizontalContentAlignment=HorizontalAlignment.Center,VerticalContentAlignment=VerticalAlignment.Center};
        button.Click+=(_,_)=>action();return button;
    }
    static TextBox Field(string hint,string value="",bool secret=false)=>new(){Text=value,Watermark=hint,PasswordChar=secret?'●':'\0',
        Background=Paper,Foreground=Ink,CornerRadius=new CornerRadius(8),BorderBrush=Divider,Padding=new Thickness(10,7),MinHeight=35};
    static TextBox Multiline(string hint,string value="")
    {
        var field=Field(hint,value);field.AcceptsReturn=true;field.TextWrapping=TextWrapping.Wrap;
        field.VerticalContentAlignment=VerticalAlignment.Top;return field;
    }
    static ComboBox Select(IEnumerable<string> options,int index=0)=>new(){ItemsSource=options.ToArray(),SelectedIndex=index,HorizontalAlignment=HorizontalAlignment.Stretch,MinHeight=35,Background=Raised,Foreground=Ink,BorderBrush=Divider,CornerRadius=new CornerRadius(8)};
    static Control Heading(string title,string subtitle)=>Stack(Text(title,21,Ink,true),Text(subtitle,13,Muted));

    public WorkspaceView(bool compact,string initial,string directory):this(compact,initial,directory,null){}
    WorkspaceView(bool compact,string initial,string directory,WorkspaceView? owner)
    {
        this.compact=compact;
        host=owner??this;
        data=directory==""?Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"VibeCoder","Portable"):Path.GetFullPath(directory);
        Platform.DataDirectory=data;Directory.CreateDirectory(data);
        if(owner==null)
        {
            Platform.ReadSecret=key=>secrets.GetValueOrDefault(key,"");
            ReadAppearance();
        }
        Background=BackgroundColor;Foreground=Ink;FontSize=14;
        list.Background=Brushes.Transparent;detail.Background=Brushes.Transparent;nav.Background=BackgroundColor;
        list.Padding=new Thickness(11,12);detail.Padding=new Thickness(compact?12:18,13);
        notice.Margin=new Thickness(10,2);notice.TextTrimming=TextTrimming.CharacterEllipsis;notice.TextWrapping=TextWrapping.NoWrap;
        surface=new Grid{Background=Brushes.Transparent};surface.Children.Add(detail);surface.Children.Add(gallery);
        if(owner==null)InitTabs();
        else {Background=Brushes.Transparent;Content=surface;}
        narrow=compact;
        surface.SizeChanged+=(_,e)=>{
            if(compact)
            {
                bool limited=e.NewSize.Height<300;
                detail.Padding=limited?new Thickness(10,4):new Thickness(12,13);
                arrangeComposer?.Invoke(limited);
                if(approval?.Child is Border {Child:ScrollViewer questions})
                    questions.MaxHeight=Math.Max(70,e.NewSize.Height-110);
            }
            var small=compact||e.NewSize.Width<605;
            if(small==narrow)return;
            narrow=small;
            if(ready.Task.IsCompleted&&tab is 1 or HomePage)DrawDetail();
        };
        timer.Tick+=async (_,_)=>{if(host==this||surface.IsEffectivelyVisible)await Refresh();};
        if(owner!=null)
        {
            service=owner.service;state=owner.state;version=owner.version;project=owner.project;
            local=owner.local;direct=state?.Mobile==true;ready.TrySetResult();timer.Start();return;
        }
        AttachedToVisualTree+=async (_,_)=>{
            if(ready.Task.IsCompleted)return;
            narrow=compact||surface.Bounds.Width<605;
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
            else {tab=HomePage;section=4;Compose();}
            RestoreDevices();timer.Start();ready.TrySetResult();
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
    void Notice(string message,bool error=false){host.notice.Foreground=error?Warn:Muted;host.notice.Text=message;host.notice.TextTrimming=TextTrimming.CharacterEllipsis;ToolTip.SetTip(host.notice,message);}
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
        if(host==this)
        {
            reconnect=null;
            try{computers?.Select(next as RemoteWorkspace,initial.State.Project);}
            catch(Exception){Notice("Не удалось сохранить подключение. Проверьте доступ к данным приложения.",true);return;}
        }
        bool change=service!=next;
        bool resumeAlerts=subscription!=null&&service!=null&&Computer(service)==Computer(next)&&change;
        if(change)
        {
            Park();
            if(resumeAlerts){subscription!.Dispose();subscription=null;}else StopAlerts();
            if(!savedDrafts.TryGetValue(next,out var text))savedDrafts[next]=text=[];
            if(!savedEdits.TryGetValue(next,out var notes))savedEdits[next]=notes=[];
            drafts=text;edits=notes;repositoryView=overview=null;gitQuery="";
        }
        if(next is WorkspaceService here)
        {
            local=here;project=settings.Folder=folders.First(kv=>kv.Value==here).Key;
            if(!device)File.WriteAllText(Path.Combine(data,"last-folder"),project);
        }
        displayedProjects=initial.Projects??[];
        service=next;state=initial.State;version=state.Version;tab=HomePage;section=0;revision++;offline=false;
        direct=state.Mobile;
        selected=filter="";showDetail=false;
        drawerOpen=false;
        if(change)Restore();else Compose();
        if(resumeAlerts)Subscribe(next);
        Notice(service==local?(device?"Локальное хранилище":project):state.Project);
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
        if(disposed||busy)return;
        if(host==this)RetryDevices();
        if(service==null)return;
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
            if(tab==2&&gitVersion!=""&&DateTime.UtcNow>=nextGitRefresh&&!offline&&surface.IsEffectivelyVisible)
            {
                nextGitRefresh=DateTime.UtcNow.AddSeconds(4);
                int load=listVersion;
                var updated=await Call(new("git",Version:gitVersion));
                if(tab==2&&load==listVersion&&updated?.Repo!=null)DrawRepositoryList();
            }
            if(output.State is not {} snapshot)return;
            var old=state;
            version=snapshot.Version;state=snapshot;
            bool catalogChanged=host==this&&ReconcileChats(old);
            if(tab==Maps&&detail.Child is BoardPanel panel)
            {
                var latest=snapshot.Boards?.FirstOrDefault(b=>b.Id==selected);
                if(latest!=null&&boardName!=latest.Title){boardName=latest.Title;host.DrawTabs();}
                panel.Sync(latest);
            }
            if(host==this&&section==Maps&&!(old?.Boards??[]).SequenceEqual(snapshot.Boards??[]))DrawList();
            if(old?.Observer!=snapshot.Observer||old?.AllowChanges!=snapshot.AllowChanges||old?.Mobile!=snapshot.Mobile||old?.Project!=snapshot.Project)
            {
                revision++;repositoryView=null;Compose();return;
            }
            if(old?.Browse!=snapshot.Browse)
            {
                if(host==this){fileOwner=null;DrawList();}
                if(tab is Files or Maps){revision++;DrawDetail();}
            }
            if(tab==2&&old?.GitWrite!=snapshot.GitWrite){repositoryView=null;Compose();return;}
            if(tab==0)
            {
                if(selected!="")await UpdateChat();
            }
            if(host==this&&old!=null&&(catalogChanged||!old.Chats.Select(c=>(c.Id,c.Title,c.Status)).SequenceEqual(snapshot.Chats.Select(c=>(c.Id,c.Title,c.Status)))||!old.Notes.SequenceEqual(snapshot.Notes)))DrawList();
            if(host==this)
            {
                if(tab==HomePage&&old!=null&&(catalogChanged||!old.Notes.SequenceEqual(snapshot.Notes)||!old.Chats.Select(x=>(x.Id,x.Title,x.Status)).SequenceEqual(snapshot.Chats.Select(x=>(x.Id,x.Title,x.Status)))))DrawDetail();
                if(catalogChanged)DrawTabs();
                if(old?.Chats.Count(c=>c.Busy)!=snapshot.Chats.Count(c=>c.Busy))DrawToolbar();
            }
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
        if(name.EndsWith("-dark")){ApplyPalette(true);name=name[..^5];}
        if(name=="link-menus")
        {
            tab=HomePage;showDetail=true;
            var content=Formatted("[Файл](docs/test.md) · [Папка](docs/) · [Строки](test.cs#L2-L4)\n\n"+
                "[Сайт](https://example.org) · [Почта](mailto:qa@example.org) · [Карта](test.vmap)",ShowReference);
            detail.Child=content;
            await Dispatcher.UIThread.InvokeAsync(()=>{},DispatcherPriority.Background);
            var menus=Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(content).OfType<Button>()
                .Select(b=>b.ContextMenu).OfType<ContextMenu>().ToArray();
            if(menus.Length!=6||menus.Any(m=>m.Items.OfType<MenuItem>().Count(i=>i.Header as string=="Копировать"&&i.Items.Count>0)!=1))throw new IOException("Не назначены меню ссылок: "+menus.Length);
            return;
        }
        if(name=="map-touch"){AnswerMapCanvas.CheckMapTouches();name="answer-map";}
        if(name is "manager" or "manager-focus")
        {
            OpenManager();
            if(name=="manager-focus")await ((Manager)primary!).CheckFolderFocus();
            return;
        }
        if(name=="presentation-remote")
        {
            var status=new PitchStatus(Guid.NewGuid(),1,4,false,["Архитектура","Клиентские приложения","Обмен данными","Обзор"]);
            var controls=RemoteControls(status,(_,_)=>{},out var update);
            update(status with{Step=2,Paused=true});
            if(!controls.Children.OfType<TextBlock>().Any(label=>label.Text=="Обмен данными"))throw new IOException("Шаг пульта не обновился.");
            Choose("Пульт презентации",Stack(Text("VibeCoder",13,Muted),controls));
        }
        else if(name=="more")
        {
            var buttons=(UniformGrid)phoneBar.Child!;
            if(buttons.Children.Count!=6)throw new InvalidOperationException("Неверное число категорий.");
            var more=buttons.Children.OfType<Button>().Single(x=>x.Tag as string=="more");
            more.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        }
        else if(name=="project-map")
        {
            if(state?.Boards?.FirstOrDefault() is not {} first)throw new IOException("Откройте проект с сохранённой картой.");
            OpenSidebar(Maps);OpenDocument(Maps,first.Id);
            for(int i=0;i<60&&primary is not WorkspaceView {detail.Child:BoardPanel {Pane:not null}};i++)await Task.Delay(50);
            if(primary is not WorkspaceView {detail.Child:BoardPanel {Pane:not null}})throw new IOException("Не удалось загрузить карту.");
        }
        else if(name=="explorer"){OpenSidebar(Files);await Task.Delay(200);}
        else if(name=="file"){OpenDocument(Files,"Readme.md");}
        else if(name=="jira")
        {
            Navigate(3);
            var side=Stack();list.Child=Scroll(side);
            RenderJira(side,[
                new("DEMO-17","Проверить фильтры задач","В работе","Карточка задачи",new("DEMO","Задача","Высокий","Анна","indeterminate","",["0.9.4"],["0.9.5"])),
                new("DEMO-22","Настроить уведомления","Открыто","События",new("DEMO","Задача","Средний","Игорь","new","",[],["0.9.5"]))
            ]);
        }
        else if(name=="drawer"){section=0;drawerOpen=true;DrawList();DrawShell();}
        else if(name is "analysis" or "analysis-chat" or "reading" or "reading-source" or "answer-map" or "map-review" or "map-focus" or "map-scenario" or "map-build")
        {
            if(state==null)throw new IOException("Откройте проект для проверки.");
            var sample=new Runtime.Conversation("preview","Codex","Авто","Анализ проекта","Ответ готов","",false,false,false,DateTime.Now,null);
            state=state with {Chats=[sample]};
            tab=0;showDetail=true;selected=sample.Id;Compose();
            await Dispatcher.UIThread.InvokeAsync(()=>{},DispatcherPriority.Background);
            chatPanel!.Children.Clear();
            RenderChatEntries(chatPanel,[
                new("Вы","Проверь структуру проекта.",DateTime.Now),
                new("Codex","Проверка завершена.\n\n[Readme.md, строки 2–3](Readme.md#L2)\n\n## Результат\n\nОбновите описание запуска.",DateTime.Now,
                    Progress:"Изучаю структуру проекта.")],sample.Id,revision,[]);
            SetTokenUsage("184235 / 828400 токенов");
            Notice("Локальный проект");
            if(name is "analysis" or "analysis-chat")
            {
                var at=DateTime.UtcNow;
                var start=new Finding("job","job","task","Проверить структуру проекта",at,Status:"В работе");
                var file=new Finding("read","job","source","Readme.md",at);
                var fact=new Finding("rule","job","fact","Инструкция запуска устарела",at,Links:[new("read","основано на")]);
                research=new(AnalysisMode.Standard,[new(1,at,start),new(2,at.AddSeconds(12),file),new(3,at.AddSeconds(20),fact)]);
                researchMode=research.Mode;StyleResearch();
                if(name=="analysis")ShowResearch();
            }
            if(name=="reading-source")ShowReference(new("Readme.md",2,3));
            if(name is "answer-map" or "map-review" or "map-focus" or "map-scenario" or "map-build")
            {
                chatPanel.Children.Clear();
                var answer=new Runtime.Message("Codex","# Импорт заказов\n\n## Риски\n\n- Дубли заказов\n- Неполный заказ\n\n"+
                    "## Решения\n\n- Уникальный индекс\n- Транзакция\n\n## Проверки\n\n- Повторный импорт\n- Сбой при записи",DateTime.Now);
                mapBodies.Clear();
                RenderChatEntries(chatPanel,[answer],sample.Id,revision,[]);
                var map=new AnswerMap(answer.Text,answer.At,answer.Role);
                var layout=map.Apply(map.Initial(),new("link",5,2,"устраняет"));
                layout=map.Apply(layout,new("link",8,5,"проверяет"));
                var scene=new AnswerMapScene(map,layout,true,edit=>Task.FromResult(layout=map.Apply(layout,edit)));
                scene.Select(5);
                DisplayMap(sample.Id,service!,scene);
                if(name=="map-build"&&filePane?.Child is AnswerMapPane setup)
                {
                    if(!setup.AssistantActions().Any(item=>item.Title=="Построить карту по описанию…"))
                        throw new IOException("Нет команды построения.");
                    setup.BuildSetup(seed:"Построй карту причин повторного импорта заказов.");
                }
                if(name=="map-scenario"&&filePane?.Child is AnswerMapPane editor)
                {
                    await Task.Delay(150);
                    editor.OpenScenarios();
                    var draft=editor.Draft!;
                    draft.Update(draft.Scenario! with{Name="Импорт заказов"});
                    draft.Add([1,4,7]);draft.Index=1;
                    draft.Edit(draft.Step! with{Title="Обработка дублей",Mode=MapDelivery.Branch,Seconds=12});
                    if(!await draft.Save())throw new IOException("Сценарий не сохранён.");
                    editor.OpenScenarios();
                }
                if(name=="map-focus")
                {
                    await Task.Delay(150);
                    scene.FocusBranch(4);
                    await Task.Delay(700);
                    if(!scene.Visible(5)||scene.Visible(2)||scene.State.Revision!=layout.Revision)
                        throw new InvalidOperationException("Ошибка фокусировки карты.");
                }
                if(name=="map-review"&&filePane?.Child is AnswerMapPane pane)
                {
                    await Task.Delay(150);
                    pane.Review([new(6,3,"предотвращает","При сбое транзакция откатит запись целиком, и неполный заказ не сохранится.")],0);
                }
            }
        }
        else if(name=="device-projects")await CheckProjectSharing();
        else if(name=="devices"){Navigate(4);Show("share");}
        else if(name=="chat-actions")
        {
            var items=Stack();
            detail.Child=Scroll(items);
            var stamp=DateTime.Now;
            RenderChatEntries(items,[
                new(agent,"Проверяю изменения.",stamp,Commentary:true),
                new("Команда","git status --short\nКод завершения 0\n\n M Project.cs",stamp.AddSeconds(1)),
                new("Команда","Просмотр снимков",stamp.AddSeconds(1),[new("sample","preview.png","png")]),
                new(agent,"Собираю проект.",stamp.AddSeconds(2),Commentary:true),
                new("Команда","dotnet build -c Release",stamp.AddSeconds(3)),
                new(agent,"Сборка прошла успешно.",stamp.AddSeconds(4))],"preview",revision,[]);
            await Dispatcher.UIThread.InvokeAsync(()=>items.UpdateLayout(),DispatcherPriority.Background);
            if(items.Children.Count!=6||items.Children[1] is not Expander first||items.Children[3] is Expander||
               items.Children[2] is not Expander {Header:TextBlock {Text:{} header}}||!header.Contains("Просмотр изображений")||
               items.Children[4] is not Expander)throw new IOException("Wrong order of messages and actions");
            first.IsExpanded=true;
            var action=((StackPanel)first.Content!).Children.OfType<Expander>().Single();
            if(action.ContextMenu?.Items.OfType<MenuItem>().First().Header as string!="Объяснить")
                throw new IOException("Missing action explanation");
            if(items.Children[5].ContextMenu?.Items.OfType<MenuItem>().Count()!=4)throw new IOException("Missing message menu");
        }
        else if(name=="tab-scroll")
        {
            RepeatButton[] Arrows()=>Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(tabBar)
                .OfType<RepeatButton>().Where(b=>b.IsVisible&&b.IsLoaded&&
                    Avalonia.Automation.AutomationProperties.GetName(b)?.StartsWith("Прокрутить вкладки")==true).ToArray();
            async Task Layout(){await Task.Delay(150);await Dispatcher.UIThread.InvokeAsync(()=>tabBar.UpdateLayout(),DispatcherPriority.Background);}
            await Layout();
            if(Arrows().Length!=0)throw new IOException("Unexpected arrows for a single tab");
            for(int i=0;i<12;i++)NewTab(false,1,true);
            await Layout();
            var arrows=Arrows();
            if(arrows.Length!=2||!arrows[0].IsEnabled||arrows[1].IsEnabled)throw new IOException("Last tab was not revealed");
            var active=primary;
            arrows[0].RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            await Layout();
            if(!arrows[1].IsEnabled||primary!=active)throw new IOException("Failed to scroll without changing tabs");
            foreach(var page in pages.Skip(1).ToArray())CloseTab(page);
            await Layout();
            if(Arrows().Length!=0)throw new IOException("Arrows remained after closing tabs");
            for(int i=0;i<12;i++)NewTab(false,1,true);
            await Layout();
        }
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
            NewTab(true,2);
        }
        else if(name=="terminal")
        {
            Navigate(0);Show("");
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
        tab=index;filter=selected="";showDetail=false;revision++;repositoryView=overview=null;
        if(host==this)section=index==HomePage?0:index;
        Compose();
    }
    void Compose()
    {
        DrawDetail();
        if(tab is 2 or 3)DrawRepositoryList();
        if(host==this){DrawToolbar();DrawList();DrawShell();}else if(host.primary==this)host.DrawShell();
        host.DrawTabs();
    }
    void Visibility()
    {
        if(showDetail)host.drawerOpen=false;
        host.DrawShell();host.DrawTabs();
    }
    Button Item(string title,string subtitle,Action action,bool active=false,string? agent=null)
    {
        var lines=Stack(Single(title,13.5,Ink,true),Single(subtitle,12,Muted));lines.Spacing=4;
        var button=Click(agent==null?lines:Columns("Auto,*",Logo(agent.ToLowerInvariant(),21),lines),action);
        button.HorizontalAlignment=HorizontalAlignment.Stretch;button.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        button.Padding=new Thickness(10,11);button.Background=active?Tint:Brushes.Transparent;
        return button;
    }
    void Show(string id)
    {
        selected=id;showDetail=true;revision++;
        DrawDetail();host.DrawList();Visibility();
    }
    Control DetailHeading(string title,Control? action=null)
    {
        return Columns("*,Auto",Single(title,17,Ink,true),action??new Border());
    }
    void DrawList()
    {
        if(host!=this){host.DrawList();return;}
        if(section==Files){Explorer();return;}
        if(section==Maps){list.Tag=null;BoardList();return;}
        list.Tag=null;
        if(section==4){Connections();return;}
        if(section is 2 or 3)return;
        DrawLibrary();
    }
    void DrawDetail()
    {
        ClearThumbnails();chatPanel=null;arrangeComposer=null;
        if(tab==HomePage){Welcome();return;}
        if(tab==4){Setup();return;}
        if(state==null)return;
        if(tab==Files)_=Run(ShowFile);
        if(tab==Maps)BoardDocument();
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
