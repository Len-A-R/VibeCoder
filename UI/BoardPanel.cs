using VibeCoder.Runtime;
#if WINDOWS
using System.Windows.Automation;
using Element=System.Windows.FrameworkElement;
#else
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Element=Avalonia.Controls.Control;
using Brush=Avalonia.Media.IBrush;
using FontWeights=Avalonia.Media.FontWeight;
#endif

namespace VibeCoder;

// What one application window offers to the maps opened in it: viewers to navigate to,
// the open map tabs and the Back/Forward history shared by them.
internal sealed class BoardLinks
{
    internal Action<string,int,int>? OpenCode {get;init;}
    // Returns false when the window cannot show this issue. The map then shows the issue card itself.
    internal Func<string,string,Task<bool>>? OpenIssue {get;init;}
    internal Func<MapBinding,bool>? OpenGit {get;init;}
    // Opens the window's commit graph of a repository for choosing a commit. The callback binds the chosen one.
    internal Func<string,string,Func<string,string,Task<string>>,bool>? PickCommit {get;init;}
    // Opens or activates the tab of a map and returns its panel.
    internal Func<string,Task<BoardPanel?>>? OpenBoard {get;init;}
    internal MapTrail Trail {get;}=new();
    readonly List<WeakReference<BoardPanel>> panels=[];
    IEnumerable<BoardPanel> Live()
    {
        panels.RemoveAll(p=>!p.TryGetTarget(out _));
        foreach(var item in panels.ToArray())if(item.TryGetTarget(out var panel))yield return panel;
    }
    internal void Touch(BoardPanel panel)
    {
        panels.RemoveAll(p=>!p.TryGetTarget(out var known)||known==panel);
        panels.Insert(0,new(panel));
    }
    internal void Forget(BoardPanel panel)=>panels.RemoveAll(p=>!p.TryGetTarget(out var known)||known==panel);
    internal BoardPanel? Find(string board)=>Live().FirstOrDefault(p=>p.Info?.Id==board);
    // The map the user worked with last. A code viewer adds its selection to the node selected there.
    internal BoardPanel? Active=>Live().FirstOrDefault(p=>p.Pane!=null);
}

// Shared desktop and phone workspace. All reads and writes go through the active project.
internal sealed partial class BoardPanel:Grid
{
    readonly BoardLinks links;
    readonly string presentationFolder;
    readonly IWorkspace service;
    readonly Func<bool> dark;
    readonly Func<string,Brush> color;
    readonly bool writable,files;
    readonly Action<BoardPart,MapNode> jump;
    readonly Action<BoardInfo?> changed;
    readonly Action createBoard;
    readonly Action<BoardInfo> openBoard;
    readonly Func<string,Element> excerpt;
    readonly Border content=new();
    TextBlock? notice;
    readonly string group,initialTitle,start;
    readonly BoardRef[] initial;
    BoardView? doc;
    string id;
    bool working,choosing;
    int generation;
    AnswerMapPane? editor;
    internal AnswerMapPane? Pane=>ActiveSheet.editor;
    internal BoardInfo? SheetInfo=>ActiveSheet.doc?.Info;
    internal BoardInfo? Info=>Root.doc?.Info;
    internal BoardPanel(IWorkspace service,string id,string group,string title,BoardRef[] initial,bool writable,bool files,
        Func<bool> dark,Func<string,Brush> color,Func<string,Element> excerpt,Action<BoardPart,MapNode> jump,Action<BoardInfo?> changed,
        Action createBoard,Action<BoardInfo> openBoard,BoardLinks? links=null,string start=StartBlank,string presentationFolder="",BoardPanel? parent=null)
    {
        this.parent=parent;this.presentationFolder=presentationFolder;this.links=links??new();
        this.createBoard=createBoard;this.openBoard=openBoard;
        this.service=service;this.id=id;this.group=group;initialTitle=title;this.initial=initial;this.start=start;
        this.writable=writable;this.files=files;this.dark=dark;this.color=color;this.excerpt=excerpt;
        this.jump=jump;this.changed=changed;Background=color("Paper");
        RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});
        if(parent==null)RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        Children.Add(content);
        content.Child=Label(id==""?"Создание карты…":"Загрузка материалов…");
        if(parent==null){if(id=="")_=Run(Create);else Reload();}
    }

    // How a new map begins: empty with its title in edit, or followed by the choice of answers or other materials.
    internal const string StartBlank="blank",StartAnswers="chat",StartMaterials="note";
    // A new map is created at once, like a new document. Its name is typed in the central topic.
    async Task Create()
    {
        if(!writable)throw new IOException("Создавать карты можно только с правом записи.");
        var title=initialTitle.Trim();
        if(title=="")
        {
            var names=((await Fetch(new("board-list"))).Boards??[]).Select(b=>b.Title).ToHashSet(StringComparer.OrdinalIgnoreCase);
            title="Новая карта";
            for(int n=2;names.Contains(title);n++)title="Новая карта "+n;
        }
        await Change("board-create",title,initial);
        // A group map is meant for the group's dialogs. Offer them right away.
        var next=start==StartBlank&&group!=""&&initial.Length==0?StartAnswers:start;
        if(next!=StartBlank)await ChooseSources(next);
        else if(initial.Length==0)editor?.NameMap();
    }

    TextBlock Label(string text,string tone="Muted",bool strong=false)=>new(){Text=text,Foreground=color(tone),
        FontSize=strong?14:12.5,FontWeight=strong?FontWeights.SemiBold:FontWeights.Normal,
        TextWrapping=TextWrapping.Wrap,Margin=new Thickness(5,4,5,4),VerticalAlignment=VerticalAlignment.Center};
    Button ActionButton(string caption,Action action,bool on=false,string? hint=null)
    {
        var b=new Button{Content=caption,Foreground=color(on?"Brand":"Ink"),Background=on?color("Tint"):Brushes.Transparent,
            Padding=new Thickness(9,5,9,5),Margin=new Thickness(1,2,1,2),MinHeight=32,FontSize=13};
        AutomationProperties.SetName(b,hint??caption);
#if WINDOWS
        b.ToolTip=hint??caption;
#else
        b.CornerRadius=new CornerRadius(7);ToolTip.SetTip(b,hint??caption);
        if(OperatingSystem.IsAndroid()||OperatingSystem.IsIOS())b.MinHeight=40;
#endif
        b.Click+=(_,_)=>action();return b;
    }
    static TextBox Field(string hint,string value="")
    {
        var field=new TextBox{Text=value,Margin=new Thickness(3,3,3,5),MinHeight=32,MaxLength=100};
        AutomationProperties.SetName(field,hint);
#if WINDOWS
        field.ToolTip=hint;
#else
        field.Watermark=hint;
#endif
        return field;
    }
    Grid Frame(Element head,Element body,Element? bottom=null)
    {
        var grid=new Grid();
        grid.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        grid.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});
        grid.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        grid.Children.Add(new Border{Child=head,Padding=new Thickness(7,5,7,5),BorderBrush=color("Edge"),BorderThickness=new Thickness(0,0,0,1)});
        SetRow(body,1);grid.Children.Add(body);
        if(bottom!=null)
        {
            var footer=new Border{Child=bottom,Padding=new Thickness(7,5,7,5),BorderBrush=color("Edge"),BorderThickness=new Thickness(0,1,0,0)};
            SetRow(footer,2);grid.Children.Add(footer);
        }
        return grid;
    }
    async Task Run(Func<Task> action)
    {
        if(working)return;
        working=true;ClearNotice();
        try{await action();}
        catch(Exception ex)
        {
            ShowNotice(ex.Message.Short(240));
            if(content.Child is TextBlock)content.Child=ActionButton("Повторить",()=>_=Run(action));
        }
        finally{working=false;}
    }
    async Task<Reply> Fetch(Request request)
    {
        var result=await service.Call(request);
        if(result.Error!="")throw new IOException(result.Error);
        return result;
    }
    internal void Reload()=>_=Run(async ()=>Display(await Fetch(new("board-open",BoardId:id))));
    internal void Sync(BoardInfo? latest)
    {
        if(parent!=null&&latest!=null){Root.SyncChild(latest);return;}
        if(latest!=null&&latest.Id==id&&doc!=null&&latest.Book!=null&&latest.Book.Update!=doc.Info.Book?.Update)
        {
            AcceptHome(latest);
            var active=ActiveSheet;
            var tab=latest.Book.Tabs.FirstOrDefault(t=>t.Id==active.id&&!t.Deleted);
            if(tab==null){_=GoSheet(latest.Book.Tabs.First(t=>!t.Deleted).Id);return;}
            if(active!=this&&active.doc?.Info.Version!=tab.Version)active.Reload();
            else if(active.editor!=null)_=active.editor.RefreshLinks(false);
            if(active!=this)return;
        }
        if(id==""||working||editor?.Scene.Saving==true)return;
        if(latest==null)
        {
            links.Trail.Forget(id);links.Forget(Root);
            generation++;activeChild=null;openSheets.Clear();doc=null;editor=null;content.Child=Label("Карта удалена или доступ к ней закрыт.");return;
        }
        if(!choosing&&doc?.Info.Version!=latest.Version)
            _=Run(async ()=>{
                var updated=await Fetch(new("board-open",BoardId:id));
                if(editor!=null&&updated.Board!=null&&doc?.Stamp==updated.Board.Stamp&&updated.Map!=null&&
                    updated.Board.Info.Title==doc.Info.Title&&!editor.Scene.Saving)
                {
                    if(updated.Map.Revision>=editor.Scene.State.Revision){doc=updated.Board;editor.Scene.UpdateState(updated.Map);}
                    return;
                }
                Display(updated);
            });
    }

    async Task Change(string action,string title="",BoardRef[]? sources=null,bool accept=false)
    {
        var reply=await Fetch(new(action,BoardId:id,Title:title,ChatGroup:group,Sources:sources,
            Version:doc?.Info.Version??"",Accept:accept,
            MapKeys:action=="board-create"&&initial.Length>0?initial.Select(x=>x.Key).ToArray():null));
        if(action=="board-delete"){changed(null);return;}
        Display(reply);
        Notify();
    }

    void Display(Reply reply)
    {
        var current=reply.Board??throw new IOException("Обновите VibeCoder на компьютере для работы с картами.");
        var map=current.Build();
        int version=++generation;
        doc=current;id=doc.Info.Id;choosing=false;
        var scene=new AnswerMapScene(map,reply.Map!,writable,async edit=>{
            if(version!=generation)throw new IOException("Обновите карту.");
            var saved=await Fetch(new("board-edit",BoardId:id,Map:edit,Text:current.Stamp,Version:doc!.Info.Version));
            if(version!=generation||saved.Board==null||saved.Map==null)throw new IOException("Обновите карту.");
            // Renaming the central topic renames the map, so the tab and the File menu follow it.
            if(editor!=null)editor.BoardTitle=(saved.Board.Document??saved.Board.Info).Title;
            doc=doc with{Info=saved.Board.Info,Document=saved.Board.Document};Notify();
            return saved.Map;
        });
        void Jump(MapNode node)
        {
            var source=current.Parts[node.SourceIndex];
            if(source.Available)jump(source,node);else ShowNotice("Источник недоступен.");
        }
        var session=editor?.Automation??new AnswerMapPane.AssistantSession();
        var pane=editor=new AnswerMapPane(scene,dark,color,n=>excerpt(map.Excerpt(n)),Jump,null,project:true);
        pane.OpenTarget=links.OpenBoard;pane.BuildService=service;pane.BuildKey=id;pane.Sources=current.Parts;
        pane.PresentationFolder=presentationFolder;pane.PresentationFiles=current.Info.Files;
        editor.IsAnswerSource=i=>(uint)i<current.Parts.Length&&current.Parts[i].Ref.Kind=="answer";
        if(writable&&current.Parts.Any(p=>p.Ref.Kind=="answer"))
            pane.Follow(async ()=>{
                if(choosing||working||editor!=pane)return [];
                return (await Fetch(new("board-new-answers",BoardId:id))).Options??[];
            },async refs=>{
                if(choosing||working||editor!=pane)throw new IOException("Карта изменилась. Обновите список.");
                working=true;pane.IsEnabled=false;
                try{await Change("board-append",sources:refs);}
                finally{working=false;pane.IsEnabled=true;}
            });
        if(writable)
        {
            var providers=current.Agents??(current.Engine==null?[]:[new BoardAgent(current.AgentChat,current.Engine)]);
            pane.Providers=providers;
            BoardAgent Provider()=>providers.FirstOrDefault(a=>a.Id==session.Provider)??providers.First();
            pane.ListModels=(engine,cancel)=>MapJobs.RequestModels(service,engine,cancel);
            pane.Configure(null,null,()=>providers.Length==0?new("Codex","",false):Provider().Engine,providers.Length==0?null:(engine,cancel)=>
                MapJobs.RequestSuggestions(service,Provider().Id,map,engine,cancel,current,scene.State.Revision),
                providers.Length==0?null:(engine,question,cancel)=>
                    MapJobs.RequestTopic(service,Provider().Id,map,engine,question,cancel,current),session);
        }
        editor.ProjectTools(current.Parts.Length,Info!.Pinned,ShowParts,()=>_=Run(()=>ChooseSources()),
            ()=>_=Run(()=>HomeCommand("board-pin",accept:!Info!.Pinned)),Reload);
        editor.FileCommands(createBoard,async ()=>(await Fetch(new("board-list"))).Boards??[],openBoard,()=>_=SaveBoard(),
            Info!.Title,title=>HomeCommand("board-rename",title),()=>HomeCommand("board-delete",accept:true));
        pane.LoadOperations=async ()=>(await Fetch(new("board-versions",BoardId:id,Accept:true))).Operations??[];
        editor.DocumentCommands(ImportBoard,async ()=>(await Fetch(new("board-versions",BoardId:id))).Versions??[],RestoreBoard);
        string board=id;
        pane.ProjectLinks(new MapLinkHost{
            Call=request=>service.Call(request),Board=board,Files=files,Trail=links.Trail,
            OpenCode=links.OpenCode,OpenGit=links.OpenGit,PickCommit=links.PickCommit,
            OpenIssue=links.OpenIssue==null?null:key=>links.OpenIssue(key,scene.State.Bindings()
                .FirstOrDefault(x=>x.Binding.Kind=="jira"&&x.Binding.Target==key).Binding?.Label??""),
            OpenMap=Go,
            Branch=!writable?null:async (title,piece)=>(await Fetch(new("board-branch",Title:title,ChatGroup:current.Info.Group,
                Map:new("paste",Fragment:piece)))).Board?.Info??throw new IOException("Обновите VibeCoder на компьютере для создания карты из ветви."),
            Touched=info=>links.Find(info.Id)?.Sync(info)});
        links.Touch(Root);
        scene.Changed+=()=>{if(editor==pane&&Root.ActiveSheet==this)links.Touch(Root);};
        content.Child=editor;
        pane.InstallSheets(this);
        if(writable&&current.Parts.Any(p=>p.Ref.Kind=="answer"))_=AttachPictures();
        async Task AttachPictures()
        {
            var state=scene.State;
            var pictures=current.Parts.Select(p=>p.Ref.Kind=="answer"&&p.Available?new MapMedia.Source(p.Ref.Id,p.Pictures):null).ToArray();
            MapState? illustrated;
            try{illustrated=await MapMedia.Prepare(map,state,pictures,presentationFolder,service,files);}
            catch(Exception ex) when(ex is IOException or OperationCanceledException or InvalidOperationException){return;}
            if(illustrated!=null&&version==generation&&editor==pane&&scene.State.Revision==state.Revision)
                await scene.Edit(new("restore",Snapshot:illustrated));
        }
        if(parent==null&&current.Info.Book is {} opened)
        {
            if(opened.Tabs.Any(t=>t.Id==id&&t.Deleted))_=GoSheet(opened.Tabs.First(t=>!t.Deleted).Id);
            else if(activeChild!=null)content.Child=activeChild;
        }
        if(pendingStop is {} stop&&stop.Board==id){pendingStop=null;Show(stop);}
    }

    MapTrail.Stop? pendingStop;
    void Show(MapTrail.Stop stop)
    {
        if(editor==null)return;
        if(editor.Scene.ViewWidth<=0)
        {
            void Ready(object? sender,SizeChangedEventArgs e)
            {
                if(editor==null||editor.Scene.ViewWidth<=0)return;
                editor.CanvasView.SizeChanged-=Ready;Show(stop);
            }
            editor.CanvasView.SizeChanged+=Ready;return;
        }
        if(stop.View!=null&&editor.Scene.RestoreSpot(stop.View))return;
        if(!editor.RevealAddress(stop.Anchor,stop.Binding))
        {
            ShowNotice("Узел, на который вела ссылка, удалён. Открыта карта целиком.");
        }
    }
    // Follows a link to a node of this or another map. The tab is opened or activated by the window.
    async Task Go(MapTrail.Stop stop)
    {
        if(Root.Tabs.Any(t=>t.Id==stop.Board&&!t.Deleted))
        {
            await Root.GoSheet(stop.Board,stop);return;
        }
        if(links.OpenBoard==null)throw new IOException("Переход между картами недоступен в этом окне.");
        var result=await Fetch(new("board-open",BoardId:stop.Board));
        var parentId=result.Board?.Document?.Id??stop.Board;
        var panel=await links.OpenBoard(parentId)??throw new IOException("Карта удалена или недоступна.");
        if(parentId!=stop.Board)await panel.GoSheet(stop.Board,stop);else panel.Reveal(stop);
    }
    internal void Reveal(MapTrail.Stop stop)
    {
        if(activeChild!=null||stop.Board!=id&&doc!=null){_=GoSheet(stop.Board,stop);return;}
        if(editor!=null&&!working&&doc?.Info.Id==stop.Board)Show(stop);else pendingStop=stop;
    }

    // The node a code viewer would bind its selection to, or null when there is none.
    internal string? CodeTarget=>activeChild!=null?activeChild.CodeTarget:writable&&editor is {} pane&&doc!=null&&!choosing&&pane.Scene.SelectionCount==1&&pane.Scene.HasTopic?
        pane.Scene.Current.Title.ReplaceLineEndings(" ").Short(40)+" · "+doc.Info.Title.Short(30):null;
    internal Task<string> AttachCode(string path,string text,int first,int last)
    {
        try{return Attach(CodeAnchor.Capture(path,text,first,last));}
        catch(IOException ex){return Task.FromResult(ex.Message);}
    }
    // Adds a binding made outside the map, in a viewer of the same window, to the selected node.
    internal async Task<string> Attach(MapBinding binding)
    {
        if(activeChild!=null)return await activeChild.Attach(binding);
        if(CodeTarget==null||editor is not {} pane)return "Выберите один узел на карте.";
        try
        {
            var scene=pane.Scene;int node=scene.Selected;
            if((scene.State.Styles.GetValueOrDefault(node)?.Details?.Bindings??[]).Any(b=>b.Same(binding)))return "Такая привязка уже есть на этом узле.";
            await scene.Edit(new("bind",node,Binding:binding));
            return scene.Error;
        }
        catch(IOException ex){return ex.Message;}
    }

    internal async Task ImportBoard(MapDocument document)
    {
        if(!writable)return;
        var reply=await Fetch(new(document.Sheets==null?"board-import":"board-book-import",Title:document.Title,Map:document.Sheets==null?new("import",Snapshot:document.State):null,Sheets:document.Sheets));
        if(reply.Board==null)throw new IOException("Обновите приложение на компьютере для импорта файлов.");
        if(doc==null){Display(reply);changed(reply.Board.Info);}
        else openBoard(reply.Board.Info);
    }

    async Task RestoreBoard(string key)
    {
        if(!writable||doc==null||working)throw new IOException("Дождитесь завершения операции.");
        working=true;
        try
        {
            var reply=await Fetch(new("board-restore",BoardId:id,Version:doc.Info.Version,MapVersion:key,Accept:true));
            Display(reply);Notify();
        }
        finally{working=false;}
    }

    async Task SaveBoard()
    {
        if(working||editor==null||doc==null||editor.Scene.Saving)return;
        await Run(async ()=>{
            await UpdateBoard("board-save");
            ShowNotice("Карта сохранена",temporary:true);
        });
    }

    // A blank TextBlock still measures one line. Only the document hosts a notice,
    // and only while it has text, including when a nested sheet is active.
    void ClearNotice()
    {
        if(Root.notice is not {} current)return;
        Root.Children.Remove(current);
        Root.notice=null;
    }

    void ShowNotice(string text,bool temporary=false)
    {
        ClearNotice();
        if(string.IsNullOrWhiteSpace(text))return;
        var message=Root.notice=Label(text,temporary?"Brand":"Error");
        message.Margin=new Thickness(10,0,10,0);
        SetRow(message,1);
        Root.Children.Add(message);
        if(temporary)_=DismissLater(message);
    }

    async Task DismissLater(TextBlock message)
    {
        await Task.Delay(1800);
        if(Root.notice==message)ClearNotice();
    }

    async Task UpdateBoard(string action,string title="")
    {
        if(doc==null||editor==null||editor.Scene.Saving)throw new IOException("Дождитесь сохранения карты.");
        var pane=editor;
        pane.IsEnabled=false;
        try
        {
            var reply=await Fetch(new(action,BoardId:id,Version:doc.Info.Version,Text:doc.Stamp,Title:title));
            if(editor!=pane||reply.Board==null)throw new IOException("Обновите карту.");
            doc=reply.Board;
            if(action=="board-rename")
            {
                pane.Scene.RenameProject(doc.Build());
                // The central topic carries the new name as well.
                if(reply.Map is {} renamed)pane.Scene.UpdateState(renamed);
            }
            Notify();
        }
        finally{pane.IsEnabled=true;}
    }

    void Confirm(string text,Func<Task> run)
    {
        choosing=true;
        var panel=new StackPanel{Margin=new Thickness(16),MaxWidth=580};
        panel.Children.Add(Label(text,"Ink",true));
        var row=new WrapPanel();
        row.Children.Add(ActionButton("Подтвердить",()=>_=Run(run),true));row.Children.Add(ActionButton("Отмена",Reload));
        panel.Children.Add(row);content.Child=panel;
    }
    static ScrollViewer Scroll(StackPanel panel)=>new(){Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};

    void ShowParts()
    {
        choosing=true;
        var list=new StackPanel{Margin=new Thickness(10)};
        foreach(var part in doc!.Parts)
        {
            var line=new WrapPanel();
            line.Children.Add(ActionButton(part.Title.Short(42),()=>{
                if(!part.Available){ShowNotice("Источник недоступен.");return;}
                var scene=editor!.Scene;
                jump(part,scene.Map.Original.Nodes[scene.Map.Original.Nodes[0].Children[Array.IndexOf(doc.Parts,part)]]);
            },true,part.Title));
            if(writable)line.Children.Add(ActionButton("Исключить…",()=>
                Confirm("Исключить «"+part.Title+"» и связи этой ветки из карты? Исходный материал сохранится.",
                    ()=>Change("board-remove",sources:[part.Ref],accept:true))));
            list.Children.Add(line);
        }
        if(doc.Parts.Length==0)list.Children.Add(Label("В этой карте пока нет внешних источников."));
        content.Child=Frame(Label("Источники карты","Ink",true),Scroll(list),ActionButton("К карте",Reload));
    }

    // Adds materials to the open map. A new map is created first, so this is never the way to create one.
    async Task ChooseSources(string first=StartAnswers)
    {
        if(doc==null)return;
        choosing=true;
        var options=(await Fetch(new("board-options"))).Options??[];
        var picked=new List<BoardRef>();
        var included=doc.Parts.Select(x=>x.Ref).ToHashSet();
        var head=new StackPanel();
        var footer=new WrapPanel();
        var list=new StackPanel{Margin=new Thickness(10,6,10,8)};
        head.Children.Add(Label("Добавить в «"+doc.Info.Title+"»","Ink",true));
        var tabs=new WrapPanel();head.Children.Add(tabs);
        var search=Field("Поиск по названию");
#if WINDOWS
        var searchGrid=new Grid();
        searchGrid.Children.Add(search);
        var hint=Label("Поиск по названию");
        hint.Margin=new Thickness(14,3,14,5);hint.IsHitTestVisible=false;searchGrid.Children.Add(hint);
        search.TextChanged+=(_,_)=>hint.Visibility=search.Text==""?Visibility.Visible:Visibility.Collapsed;
        head.Children.Add(searchGrid);
#else
        head.Children.Add(search);
#endif
        var path=new WrapPanel();head.Children.Add(path);
        string category=first is StartAnswers or StartMaterials?first:StartAnswers,selectedChat="",directory="";
        bool groupOnly=group!=""&&options.Any(o=>o.Groups.Contains(group));
        var submit=ActionButton("Добавить",()=>_=Run(()=>Change("board-append",sources:picked.ToArray())),true);
        var scroll=Scroll(list);
        int request=0;
        BoardOption[] rows=[];
        var count=Label("","Brand",true);
        footer.Children.Add(submit);footer.Children.Add(count);
        footer.Children.Add(ActionButton("Отмена",Reload));
        void Count()
        {
            count.Text="Выбрано · "+picked.Count;
            submit.IsEnabled=picked.Count is >0 and <=100;
        }
        Count();
        void Draw()
        {
            list.Children.Clear();
            var query=search.Text?.Trim()??"";
            foreach(var option in rows.Where(o=>query==""||(o.Title+" "+o.Detail).Contains(query,StringComparison.OrdinalIgnoreCase)))
            {
                var text=new StackPanel();
                text.Children.Add(Label(option.Title,"Ink",true));
                if(option.Detail!="")text.Children.Add(Label(option.Detail));
                if(option.Ref.Kind is "chat" or "folder")
                {
                    var go=ActionButton("",()=>{
                        if(option.Ref.Kind=="chat")selectedChat=option.Ref.Id;else directory=option.Ref.Id;
                        search.Text="";_=Load();
                    },false,option.Title);
                    go.Content=text;go.HorizontalContentAlignment=HorizontalAlignment.Stretch;go.HorizontalAlignment=HorizontalAlignment.Stretch;
                    list.Children.Add(go);
                }
                else
                {
                    bool exists=included.Contains(option.Ref);
                    var check=new CheckBox{IsChecked=exists||picked.Contains(option.Ref),IsEnabled=!exists,
                        Content=text,HorizontalContentAlignment=HorizontalAlignment.Stretch,Margin=new Thickness(3,3,3,3),MinHeight=38};
                    AutomationProperties.SetName(check,option.Title);
                    check.Click+=(_,_)=>{
                        if(check.IsChecked==true){if(!picked.Contains(option.Ref))picked.Add(option.Ref);}
                        else picked.Remove(option.Ref);
                        Count();
                    };
                    list.Children.Add(check);
                }
            }
            if(list.Children.Count==0)list.Children.Add(Label(query!=""?"Совпадений нет":category=="jira"?
                "Нет загруженных задач. Обновите список в Jira.":groupOnly&&category!="file"?"В этой группе нет материалов. Переключитесь на весь проект.":"Нет доступных материалов."));
        }
        async Task Load()
        {
            int seq=++request;
            try
            {
                tabs.Children.Clear();path.Children.Clear();list.Children.Clear();rows=[];ClearNotice();
                void Tab(string key,string title)
                {
                    tabs.Children.Add(ActionButton(title,()=>{
                        category=key;selectedChat=directory="";search.Text="";_=Load();
                    },category==key));
                }
                Tab("chat","Диалоги");Tab("note","Заметки");Tab("jira","Jira");if(files)Tab("file","Файлы");
                if(category=="file")
                {
                    if(directory!="")path.Children.Add(ActionButton("↑ Вверх",()=>{
                        int cut=directory.LastIndexOf('/');directory=cut<0?"":directory[..cut];search.Text="";_=Load();
                    }));
                    path.Children.Add(Label(directory==""?"Корень проекта":directory));
                    var result=await Fetch(new("folder",Text:directory));
                    if(seq!=request)return;
                    rows=(result.Entries??[]).Select(f=>new BoardOption(new(f.Directory?"folder":"file",f.Path),
                        (f.Directory?"▸  ":"")+Path.GetFileName(f.Path),"",[])).ToArray();
                }
                else if(selectedChat!="")
                {
                    path.Children.Add(ActionButton("‹ Диалоги",()=>{selectedChat="";search.Text="";_=Load();},true));
                    path.Children.Add(Label(options.First(o=>o.Ref.Id==selectedChat).Title.Short(48)));
                    var result=await Fetch(new("board-answers",Id:selectedChat));
                    if(seq!=request)return;
                    rows=result.Options??[];
                }
                else
                {
                    if(group!="")path.Children.Add(ActionButton(groupOnly?"Группа · показать весь проект":"Проект · показать группу",()=>{
                        groupOnly=!groupOnly;_=Load();
                    },groupOnly));
                    path.Children.Add(Label(category=="chat"?"Выберите диалог, затем отметьте ответы.":"Отметьте материалы для карты."));
                    rows=options.Where(o=>o.Ref.Kind==category&&(!groupOnly||o.Groups.Contains(group))).ToArray();
                }
                Draw();
#if WINDOWS
                scroll.ScrollToHome();
#else
                scroll.Offset=default;
#endif
            }
            catch(Exception ex){if(seq==request)ShowNotice(ex.Message.Short());}
        }
        search.TextChanged+=(_,_)=>Draw();
        content.Child=Frame(head,scroll,footer);
        await Load();
    }
}
