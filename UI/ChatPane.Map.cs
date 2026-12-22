using System.Windows.Automation;
using System.Windows.Threading;
using VibeCoder.Runtime;

namespace VibeCoder;

internal sealed partial class ChatPane
{
    readonly Dictionary<int,MarkdownView> answerViews=[];
    internal SideWorkspace? ParentWorkspace {get;init;}
    Button MapButton(int index,Entry entry,string display)
    {
        var button=Btn("",()=>{
            if(d.MainChat==null)d.SideOpen=true;
            (ParentWorkspace??Workspace)?.ShowMap(d,index,AnswerMap.KeyFor(entry.At,display));
        },"","Карта ответа");
        var line=new StackPanel{Orientation=Orientation.Horizontal};
        line.Children.Add(new System.Windows.Shapes.Path{
            Data=Geometry.Parse("M7 1H13V6H7Z M10 6V10 M3 14V10H17V14 M10 10V14 M1 14H5V18H1Z M8 14H12V18H8Z M15 14H19V18H15Z"),
            Stroke=Paint("Brand"),StrokeThickness=1.35,Stretch=Stretch.Uniform,Width=15,Height=15,Margin=new Thickness(0,0,5,0)});
        line.Children.Add(Text("Карта",12,"Brand",true));
        button.Content=line;AutomationProperties.SetName(button,"Карта ответа");
        return button;
    }

    internal void RevealAnswer(int index,MapNode node)
    {
        selected=-1;
        if(!answerViews.TryGetValue(index,out var view)||view.Visibility!=Visibility.Visible)
        {
            selected=-1;ShowRange(index);
            if(!answerViews.TryGetValue(index,out view)){host.Info("Исходный ответ недоступен.");return;}
        }
        Dispatcher.InvokeAsync(()=>{
            if(!view.IsLoaded)return;
            scroll.UpdateLayout();view.RevealNode(node,scroll);
        },DispatcherPriority.ContextIdle);
    }

    internal void AskAbout(MapNode node)
    {
        if(d.ReadOnlyHistory||browsing){host.Info("Чтобы задать вопрос, продолжите диалог.");return;}
        if(d.Draft.Length!=0)Insert("\n\n");
        Insert("> "+node.Text.Short(4000).ReplaceLineEndings("\n> ")+"\n\n");
        FocusInput();
    }
}

internal sealed partial class SideWorkspace
{
    internal ChatPane? MainPane {get;init;}
    internal void UpdateMap(string chat,string key,MapState state)
    {
        foreach(var (tab,content) in views)
            if(tab.MapChat==chat&&tab.MapKey==key&&content is Border {Child:AnswerMapPane pane})
                pane.Scene.UpdateState(state);
    }

    internal void ShowMap(PageState source,int index,string key,string[]? keys=null)
    {
        var tab=owner.SideTabs.FirstOrDefault(t=>t.Kind==SideKind.AnswerMap&&t.MapChat==source.Id&&t.MapKey==key);
        if(tab==null)
        {
            tab=NewDestination();
            tab.Kind=SideKind.AnswerMap;tab.MapChat=source.Id;tab.MapIndex=index;tab.MapKey=key;tab.MapKeys=keys;
        }
        Select(tab,false);host.Changed(owner);
    }

    ChatPane? ReturnTo(PageState source)
    {
        if(source==owner)
        {
            if(Expanded)ToggleMaximize();
            if(MainPane is {ActualWidth:<680})owner.SideOpen=false;
            return MainPane;
        }
        var side=owner.SideTabs.FirstOrDefault(t=>t.Chat==source);
        if(side!=null)Select(side,false);
        return ActiveView as ChatPane;
    }

    FrameworkElement BuildMap(SideTab tab)
    {
        var panel=new Border{Child=Text("Строю карту…",13,"Muted"),Padding=new Thickness(8)};
        var chat=owner.SideChats.Prepend(owner).FirstOrDefault(d=>d.Id==tab.MapChat);
        if(chat==null||tab.MapIndex<0||tab.MapIndex>=chat.History.Count||
            chat.History[tab.MapIndex] is not {} entry||entry.Role!=chat.Agent||entry.Commentary)
            return Text("Исходный ответ недоступен.",13,"Muted");
        tab.Caption=tab.MapKeys is {} group?$"Общая карта · {group.Length}":"Карта · "+entry.At.ToString("HH:mm");
        MapSource Source(Entry item,int index)=>new(ChatPicture.Parts(item,chat.Agent,chat.Folder).Text,item.At,index);
        MapSource[] Options()=>chat.History.Select((item,index)=>(item,index))
            .Where(x=>x.item.Role==chat.Agent&&!x.item.Commentary&&!string.IsNullOrWhiteSpace(x.item.Text)&&
                !(x.index==chat.History.Count-1&&chat.PendingSurvey!=null&&chat.ActiveSurvey==null))
            .Select(x=>Source(x.item,x.index)).Where(x=>!string.IsNullOrWhiteSpace(x.Text))
            .DistinctBy(x=>x.Key).ToArray();
        var automation=new AnswerMapPane.AssistantSession();
        async Task BuildAsync()
        {
            try
            {
                if(chat==owner&&MainPane!=null)await MainPane.AnswerRecovery;
                MapSource[] sources=tab.MapKeys is {} keys?Options().Where(s=>keys.Contains(s.Key)).ToArray():[Source(entry,tab.MapIndex)];
                var map=await Task.Run(()=>AnswerMap.Create(sources,chat.Agent));
                if(!views.ContainsKey(tab))return;
                if(!IsLoaded){panel.Loaded+=OnLoaded;return;}
                if(map.Key!=tab.MapKey)throw new IOException("Ответ изменился. Откройте карту из сообщения заново.");
                var initial=AnswerMaps.Load(host.Db,chat.Id,map);
                var pictures=sources.Select(s=>new MapMedia.Source(chat.Id,
                    Materials.Messages([chat.History[s.Index]],chat.Folder).Single().Files)).ToArray();
                var illustrated=await MapMedia.Prepare(map,initial,pictures,chat.Folder,host.BoardService(chat.Folder),true);
                if(!views.ContainsKey(tab))return;
                if(!IsLoaded){panel.Loaded+=OnLoaded;return;}
                if(illustrated!=null)
                {
                    if(chat.ReadOnlyHistory)initial=illustrated;
                    else
                    {
                        try{initial=AnswerMaps.Save(host.Db,chat.Id,map,new("restore",Snapshot:illustrated,Expected:initial.Revision));}
                        catch(IOException){initial=AnswerMaps.Load(host.Db,chat.Id,map);}
                    }
                }
                var scene=new AnswerMapScene(map,initial,true,edit=>{
                    var state=AnswerMaps.Save(host.Db,chat.Id,map,edit);
                    host.MapUpdated();
                    return Task.FromResult(state);
                });
                scene.OpenProjectLink=OpenSource;
                panel.Padding=new Thickness(0);
                var view=new AnswerMapPane(scene,()=>host.Pref.Dark,Paint,
                    n=>new MarkdownView(map.Excerpt(n),true,OpenSource),
                    n=>ReturnTo(chat)?.RevealAnswer(map.Sources[n.SourceIndex].Index,n),chat.ReadOnlyHistory?null:n=>ReturnTo(chat)?.AskAbout(n));
                view.OpenTarget=host.MapLinks.OpenBoard;view.BuildService=host.BoardService(chat.Folder);view.BuildKey=map.Key;view.BuildChat=chat.Id;
                view.PresentationFolder=chat.Folder;
                view.Follow(()=>Task.FromResult(AnswerMaps.NewAnswers(map,Options()).Select(s=>
                    new BoardOption(new("answer",chat.Id,s.Key),s.Caption,chat.Agent,[])).ToArray()),async refs=>{
                    if(!views.ContainsKey(tab)||panel.Child!=view)throw new IOException("Откройте карту заново.");
                    var additions=AnswerMaps.NewAnswers(map,Options()).Where(s=>refs.Any(r=>r.Key==s.Key)).ToArray();
                    if(additions.Length!=refs.Length)throw new IOException("Ответ изменился. Обновите список.");
                    string[] keys=[..map.Sources.Select(s=>s.Key),..additions.Select(s=>s.Key)];
                    string key=AnswerMap.KeyForSet(keys);
                    if(owner.SideTabs.Any(t=>t!=tab&&t.MapChat==chat.Id&&t.MapKey==key))
                        throw new IOException("Общая карта с этими ответами уже открыта.");
                    AnswerMaps.Extend(host.Db,chat,map,scene.State.Revision,additions);
                    tab.MapKeys=keys;tab.MapKey=key;tab.Caption="Общая карта · "+keys.Length;
                    host.Changed(owner);host.MapUpdated();RefreshHeaders();
                    await BuildAsync();
                });
                view.Configure(Options,selection=>{
                    var ids=selection.Select(s=>s.Key).ToArray();
                    ShowMap(chat,selection[0].Index,AnswerMap.KeyForSet(ids),ids.Length==1?null:ids);
                },()=>MapEngine.For(chat),(engine,cancel)=>{
                    if(!engine.Fits(MapEngine.For(chat)))throw new IOException("Проверьте агента и модель и запустите анализ заново.");
                    return MapAnalysis.Analyze(map,scene.State,engine,host.Pref.ForFolder(chat.Folder),cancel,address:MapConversation.Address(map.Key,chat.Id));
                },(engine,question,cancel)=>{
                    if(!engine.Fits(MapEngine.For(chat)))throw new IOException("Проверьте агента и модель и запустите запрос заново.");
                    return MapAnalysis.Ask(map,scene.State,engine,question,host.Pref.ForFolder(chat.Folder),cancel,address:MapConversation.Address(map.Key,chat.Id));
                },automation);
                view.ListModels=async (engine,cancel)=>{
                    var listed=await WorkspaceService.Models(new("models",Agent:engine.Agent,Direct:engine.Direct),host.Pref.ForFolder(chat.Folder),cancel);
                    return listed.Error==""?listed.Models??[]:throw new IOException(listed.Error);
                };
                view.FileCommands(()=>host.NewBoard(),()=>Task.FromResult(ProjectMaps.List(host.Db,chat.Folder,true)),
                    board=>host.Open(host.BoardPage(board)),()=>host.NewBoard(sources:map.Sources.Select(p=>new BoardRef("answer",chat.Id,p.Key)).ToArray(),
                    title:chat.Title.Short(90)));
                view.LoadOperations=()=>Task.FromResult(AnswerMaps.Operations(host.Db,chat.Id,map));
                view.DocumentCommands(document=>host.ImportBoardDocument(chat.Folder,document),
                    ()=>Task.FromResult(AnswerMaps.Versions(host.Db,chat.Id,map)));
                panel.Child=view;
            }
            catch(Exception ex){panel.Child=Text("Карта недоступна. "+ex.Message.Short(),13,"Error");}
        }
        panel.Loaded+=OnLoaded;
        void OnLoaded(object sender,RoutedEventArgs e){panel.Loaded-=OnLoaded;_=BuildAsync();}
        return panel;
    }
}

public partial class MainWindow
{
    internal void MapUpdated()=>session.DeviceRevision++;
}
