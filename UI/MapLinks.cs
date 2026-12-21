using VibeCoder.Runtime;
#if WINDOWS
using System.Windows.Input;
#else
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Controls.Primitives;
#endif

namespace VibeCoder;

// Back and Forward across maps of one project. An entry addresses a node by its anchor
// or by the binding that was followed from it, never by a node number.
internal sealed class MapTrail
{
    internal sealed record Stop(string Board,string Anchor="",string Binding="",MapSpot? View=null);
    readonly List<Stop> stops=[];
    int index=-1;
    internal event Action? Changed;
    internal Stop[] Stops=>[..stops];
    internal int Index=>index;
    internal void Load(Stop[] items,int active)
    {
        if(index>=0||items.Length>60||(uint)active>=items.Length||items.Any(s=>s==null||string.IsNullOrEmpty(s.Board)))return;
        stops.AddRange(items);index=active;Changed?.Invoke();
    }
    internal void Remember(Stop current)
    {
        if(index>=0&&stops[index].Board==current.Board)stops[index]=current;
    }
    internal bool CanBack=>index>0;
    internal bool CanForward=>index>=0&&index<stops.Count-1;
    internal void Visit(Stop from,Stop to)
    {
        if(index>=0&&stops[index].Board==from.Board)stops[index]=from;
        else
        {
            stops.RemoveRange(index+1,stops.Count-index-1);
            stops.Add(from);index=stops.Count-1;
        }
        stops.RemoveRange(index+1,stops.Count-index-1);
        stops.Add(to);index=stops.Count-1;
        while(stops.Count>60){stops.RemoveAt(0);index--;}
        Changed?.Invoke();
    }
    internal Stop? Step(int delta)
    {
        if(delta<0&&!CanBack||delta>0&&!CanForward)return null;
        index+=delta;Changed?.Invoke();
        return stops[index];
    }
    internal void Forget(string board)
    {
        for(int i=stops.Count-1;i>=0;i--)
            if(stops[i].Board==board){stops.RemoveAt(i);if(i<=index)index--;}
        if(index<0&&stops.Count>0)index=0;
        Changed?.Invoke();
    }
}

// What the application around a map can open. The map itself only knows binding addresses.
internal sealed class MapLinkHost
{
    internal required Func<Request,Task<Reply>> Call {get;init;}
    internal required string Board {get;init;}
    internal bool Files {get;init;}
    internal Action<string,int,int>? OpenCode {get;init;}
    internal Func<string,Task<bool>>? OpenIssue {get;init;}
    // Returns false when the window has no Git view for this repository. The map then shows the history itself.
    internal Func<MapBinding,bool>? OpenGit {get;init;}
    // Repository id, node caption and a binder of (full hash, subject). Returns false when the window has no graph.
    internal Func<string,string,Func<string,string,Task<string>>,bool>? PickCommit {get;init;}
    internal Func<MapTrail.Stop,Task>? OpenMap {get;init;}
    internal Func<string,MapFragment,Task<BoardInfo>>? Branch {get;init;}
    internal MapTrail? Trail {get;init;}
    // Another map of the project was changed from here. Its open tab has to learn the new version.
    internal Action<BoardInfo>? Touched {get;init;}
}

internal sealed partial class AnswerMapPane
{
    internal MapLinkHost? Links {get;private set;}
    string linkSignature="";
    int linkRun;
    bool linksLoading;
    Border? chipTip;
    Button? backButton,forwardButton,linkNotice;
    DateTime linksChecked;

    internal void ProjectLinks(MapLinkHost host)
    {
        Links=host;
        Scene.ActivateBinding+=(node,binding)=>{
            if(Blocked&&overlay!=null)return;
            if(binding==null)BindingList(node);else _=Follow(node,binding);
        };
        Scene.ChipHover+=ShowChipTip;
        Scene.Changed+=()=>{
            string now=Signature();
            if(now!=linkSignature&&!linksLoading)_=RefreshLinks(false);
        };
        Scene.ConnectJournal(host.Board,host.Trail);
        _=RefreshLinks(true);
        // The timer lives only while the map is on screen. A closed or hidden tab keeps no loop and no reference to itself.
#if WINDOWS
        Loaded+=(_,_)=>StartAutoRefresh();
        Unloaded+=(_,_)=>StopAutoRefresh();
        if(IsLoaded)StartAutoRefresh();
#else
        AttachedToVisualTree+=(_,_)=>StartAutoRefresh();
        DetachedFromVisualTree+=(_,_)=>StopAutoRefresh();
        if(TopLevel.GetTopLevel(this)!=null)StartAutoRefresh();
#endif
    }
    string Signature()=>string.Join(',',Scene.State.Bindings().Select(x=>x.Binding.Id));
    bool HasBindings=>Scene.State.Styles.Values.Any(s=>s.Details?.Bindings!=null);
    MapBinding[] BindingsOf(int node)=>MapCard.Ordered(Data(node).Bindings);
    async Task<Reply> LinkCall(Request request)
    {
        var reply=await Links!.Call(request);
        if(reply.Error!="")throw new IOException(reply.Error);
        return reply;
    }

    // Jira is asked on opening, on request and on the chosen period. A map edit only re-reads the local state.
    internal async Task RefreshLinks(bool remote,bool report=false)
    {
        if(Links==null)return;
        string signature=Signature();
        if(signature==""){linkSignature="";Scene.SetLinks([],true);ShowLinkNotice("");return;}
        int run=++linkRun;linksLoading=true;
        try
        {
            var reply=await LinkCall(new("link-state",BoardId:Links.Board,Link:new(Refresh:remote)));
            if(run!=linkRun)return;
            linkSignature=signature;
            if(remote)linksChecked=DateTime.UtcNow;
            Scene.SetLinks(reply.Link?.States??[],true);
            ShowLinkNotice(reply.Link?.Notice??"");
            if(report&&reply.Link?.Notice is {Length:>0} notice)Sheet("Сведения о привязках",400).Children.Add(Label(notice,"Ink"));
        }
        catch(Exception ex) when(ex is IOException or InvalidOperationException or TaskCanceledException or System.Net.Http.HttpRequestException)
        {
            if(run!=linkRun)return;
            linkSignature=signature;
            ShowLinkNotice(ex.Message.Short(200));
            if(report)Sheet("Сведения о привязках",400).Children.Add(Label(ex.Message.Short(300),"Error"));
        }
        finally{if(run==linkRun)linksLoading=false;}
    }
    void ShowLinkNotice(string text)
    {
        if(text=="")
        {
            if(linkNotice!=null){utilities.Children.Remove(linkNotice);linkNotice=null;}
            return;
        }
        if(linkNotice==null)
        {
            linkNotice=IconButton("M12 3L22 20H2Z M12 10V14 M12 17V17.3","",()=>{
                if(!Blocked)Sheet("Сведения о привязках",400).Children.Add(Label(linkNotice?.Tag as string??"","Ink"));
            });
            utilities.Children.Insert(0,linkNotice);
        }
        linkNotice.Tag=text;
#if WINDOWS
        linkNotice.ToolTip=text;
#else
        ToolTip.SetTip(linkNotice,text);
#endif
    }

    CancellationTokenSource? autoStop;
    internal bool AutoRefreshing=>autoStop!=null;
    void StartAutoRefresh()
    {
        if(Links==null||autoStop!=null)return;
        autoStop=new CancellationTokenSource();
        _=AutoRefresh(autoStop.Token);
    }
    void StopAutoRefresh()
    {
        autoStop?.Cancel();autoStop?.Dispose();autoStop=null;
    }
    async Task AutoRefresh(CancellationToken stop)
    {
        try
        {
            while(!stop.IsCancellationRequested&&Links!=null)
            {
                await Task.Delay(TimeSpan.FromSeconds(20),stop);
                int minutes=MapLinkSettings.Period;
#if WINDOWS
                bool shown=IsVisible&&IsLoaded;
#else
                bool shown=IsVisible&&IsEffectivelyVisible;
#endif
                if(minutes<=0||!shown||Blocked||!HasBindings||DateTime.UtcNow-linksChecked<TimeSpan.FromMinutes(minutes))continue;
                await RefreshLinks(true);
            }
        }
        catch(OperationCanceledException){}
    }

    // ---- Menus ----

    MapAction[] LinkActions(int id,bool one)
    {
        if(Links==null||!one)return [];
        bool write=Scene.Writable;
        var all=BindingsOf(id);
        var issues=all.Where(b=>b.Kind=="jira").ToArray();
        var list=new List<MapAction>();
        if(write)list.Add(new("Привязать",Children:[
            new("Исходный код…",()=>CodePicker(id)),
            new("Задачу Jira…",()=>IssuePicker(id)),
            new("Ветку Git…",()=>GitPicker(id,"branch")),
            new("Коммит Git…",()=>GitPicker(id,"commit")),
            new("Тег Git…",()=>GitPicker(id,"tag")),
            new("Репозиторий Git…",()=>GitPicker(id,"repo")),
            new("Лист или задачу…",()=>MapPicker(id,sheets:true),sheetEditor?.Tabs.Any(t=>!t.Deleted&&t.Id!=Scene.Board)==true),
            new("Другую карту…",()=>MapPicker(id)),
            new("Вставить ссылку на лист или узел",()=>_=PasteAddress(id),sheetEditor!=null),
            SeparatorAction,
            new("Создать карту из ветви…",()=>BranchSheet(id),Links.Branch!=null&&id!=0)]));
        if(sheetEditor!=null&&write)list.Add(new("Копировать ссылку на узел",()=>_=CopyAddress(Scene.Board,id)));
        if(sheetEditor!=null&&write&&id!=0)
        {
            list.Add(new("Вынести ветвь на новый лист",()=>_=sheetEditor.SheetCommand("move",Scene.Board,node:id)));
            list.Add(new("Копировать ветвь на новый лист",()=>_=sheetEditor.SheetCommand("copy",Scene.Board,node:id)));
        }
        void Issue(string title,Action<MapBinding> run)=>Choose(id,issues,title,run);
        list.Add(new("Jira",Children:[
            new("Создать задачу…",()=>CreateIssue(id),write),
            new("Привязать существующую задачу…",()=>IssuePicker(id),write),
            new("Открыть задачу",()=>Issue("Открыть задачу",b=>_=Follow(id,b)),issues.Length>0),
            new("Изменить статус…",()=>Issue("Изменить статус",b=>MoveIssue(b)),issues.Length>0&&write),
            new("Обновить сведения",()=>_=RefreshLinks(true,true),issues.Length>0),
            new("Отвязать",()=>Issue("Отвязать задачу",b=>Unbind(id,b)),issues.Length>0&&write),
            SeparatorAction,
            new("Автообновление…",RefreshPeriod)]));
        if(all.Length>0)list.Add(new("Привязки узла…",()=>BindingList(id)));
        list.Add(new("Обратные ссылки…",()=>_=BackLinks()));
        return list.ToArray();
    }

    MapAction[] ChipActions(int node,MapBinding binding)
    {
        bool write=Scene.Writable;
        var state=Scene.LinkOf(binding.Id);
        var list=new List<MapAction>{new("Открыть",()=>_=Follow(node,binding))};
        if(binding.Kind=="jira")
        {
            list.Add(new("Изменить статус…",()=>MoveIssue(binding),write&&state?.Broken!=true));
            list.Add(new("Обновить сведения",()=>_=RefreshLinks(true,true)));
        }
        if(binding.Kind=="code"&&write)
        {
            if(state is {Note:"moved",First:>0})
                list.Add(new("Закрепить новое положение строк",()=>_=Reanchor(node,binding,state.First,state.Last)));
            list.Add(new("Указать фрагмент заново…",()=>CodePicker(node,binding)));
        }
        if(binding.Kind=="map"&&write&&state?.Broken==true)list.Add(new("Исправить ссылку…",()=>MapPicker(node,binding)));
        if(binding.Git&&write&&state?.Broken==true)list.Add(new("Указать заново…",()=>GitPicker(node,binding.Kind=="remote"?"branch":binding.Kind,binding)));
        list.Add(new("Сведения",()=>Sheet(binding.KindName,420).Children.Add(Label(state?.Tip is {Length:>0} tip?tip:Describe(binding),"Ink"))));
        if(write)
        {
            list.Add(SeparatorAction);
            list.Add(new("Отвязать",()=>Unbind(node,binding)));
        }
        return list.ToArray();
    }
    static string Describe(MapBinding b)=>b.Kind switch
    {
        "code"=>b.Target+(b.First==0?"":"\nСтроки "+b.Lines),
        "jira"=>b.Target+(b.Label==""?"":" · "+b.Label),
        "map"=>"Карта «"+b.Label+"»",
        _=>(b.Repo==""?"":b.Repo+" · ")+b.KindName+" "+b.ShortTarget+(b.Label==""?"":"\n"+b.Label)
    };

    void Choose(int node,MapBinding[] options,string title,Action<MapBinding> run)
    {
        if(options.Length==0)return;
        if(options.Length==1){run(options[0]);return;}
        var form=Sheet(title,420);
        foreach(var option in options)
        {
            var row=Tool(Scene.ChipCaption(option)+(Scene.LinkOf(option.Id) is {Status:{Length:>0} s}?"  ·  "+s:""),Describe(option),()=>{CloseOverlay();run(option);});
            row.HorizontalAlignment=HorizontalAlignment.Stretch;row.HorizontalContentAlignment=HorizontalAlignment.Left;
            form.Children.Add(row);
        }
    }

    // A node can hold more bindings than the card shows. This is the full list.
    internal void BindingList(int node)
    {
        if(Blocked||Links==null)return;
        var all=BindingsOf(node);
        var form=Sheet("Привязки узла",460);
        form.Children.Add(Label(Scene.Map.Nodes[node].Title.Short(70),"Ink",true));
        if(all.Length==0)form.Children.Add(Label("У этого узла нет привязок."));
        var rows=new StackPanel();
        foreach(var binding in all)
        {
            var state=Scene.LinkOf(binding.Id);
            var text=new StackPanel();
            text.Children.Add(Label(Scene.ChipCaption(binding)+(state is {Status:{Length:>0} s}?"  ·  "+s:""),state?.Broken==true?"Error":"Ink",true));
            text.Children.Add(Label(binding.KindName+(state?.Broken==true?" · недоступно":state is {Note:{Length:>0}}?" · требует внимания":"")));
            var open=Tool("",Describe(binding),()=>{CloseOverlay();_=Follow(node,binding);});
            open.Content=text;open.HorizontalAlignment=HorizontalAlignment.Stretch;open.HorizontalContentAlignment=HorizontalAlignment.Left;
            if(!Scene.Writable){rows.Children.Add(open);continue;}
            var remove=Tool("×","Отвязать "+binding.Caption,()=>Unbind(node,binding));
            rows.Children.Add(Columns((open,1),(remove,0)));
        }
        form.Children.Add(new ScrollViewer{Content=rows,MaxHeight=340,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled});
    }

    // Removing a binding never touches the issue, file, branch or map it pointed to.
    void Unbind(int node,MapBinding binding)
    {
        if(!Scene.Writable)return;
        var form=Sheet("Отвязать?",380);
        form.Children.Add(Label(binding.KindName+" · "+Scene.ChipCaption(binding),"Ink",true));
        form.Children.Add(Label(binding.Kind=="jira"?"Привязка исчезнет с карты. Задача в Jira останется без изменений.":
            "Привязка исчезнет с карты. Сам объект останется без изменений."));
        var error=Label("","Error");form.Children.Add(error);
        var row=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right};
        row.Children.Add(Tool("Отмена","Оставить привязку",CloseOverlay));
        row.Children.Add(Tool("Отвязать","Снять привязку с узла",()=>_=CommitEdit(new("unbind",node,Label:binding.Id),error),true));
        form.Children.Add(row);
    }

    async Task<bool> Bind(int node,MapBinding binding,MapBinding? replace,TextBlock error)
    {
        if(editorBusy||Scene.Saving)return false;
        if((uint)node>=Scene.Map.Nodes.Count||replace!=null&&!BindingsOf(node).Any(b=>b.Id==replace.Id))
        {error.Text="Карта изменилась. Откройте форму заново.";return false;}
        if(BindingsOf(node).Any(b=>b.Id!=replace?.Id&&b.Same(binding))){error.Text="Такая привязка уже есть на этом узле.";return false;}
        editorBusy=true;
        try{await Scene.Edit(replace==null?new("bind",node,Binding:binding):new("rebind",node,Binding:binding with{Id=replace.Id}));}
        finally{editorBusy=false;}
        if(Scene.Error!=""){error.Text=Scene.Error;return false;}
        CloseOverlay();
        return true;
    }

    // ---- Navigation ----

    internal async Task Follow(int node,MapBinding binding)
    {
        if(Links==null)return;
        var state=Scene.LinkOf(binding.Id);
        try
        {
            switch(binding.Kind)
            {
                case "code":await FollowCode(node,binding);return;
                case "jira":
                    if(state?.Broken==true){Broken(node,binding,state.Tip,null);return;}
                    if(Links.OpenIssue==null||!await Links.OpenIssue(binding.Target))await IssueSheet(node,binding);
                    return;
                case "map":
                    if(state?.Broken==true){Broken(node,binding,state.Tip,Scene.Writable?()=>MapPicker(node,binding):null);return;}
                    if(Links.OpenMap==null)throw new IOException("Переход между картами недоступен в этом окне.");
                    var target=new MapTrail.Stop(binding.Target,binding.Node);
                    Links.Trail?.Visit(new(Links.Board,Data(node).Anchor,binding.Id,Scene.Spot()),target);
                    await Links.OpenMap(target);return;
                default:
                    if(state?.Broken==true)
                    {
                        Broken(node,binding,state.Tip,Scene.Writable?()=>GitPicker(node,binding.Kind=="remote"?"branch":binding.Kind,binding):null);return;
                    }
                    // Opening shows history. It never switches a branch or touches the working copy.
                    if(Links.OpenGit?.Invoke(binding)!=true)_=GitSheet(binding);
                    return;
            }
        }
        catch(Exception ex) when(ex is IOException or InvalidOperationException or TaskCanceledException or System.Net.Http.HttpRequestException)
        {Sheet(binding.KindName,420).Children.Add(Label(ex.Message.Short(300),"Error"));}
    }

    // A read-only history for windows without their own Git graph of that repository.
    // Every row opens the commit: its message, files and their changes. Nothing is checked out.
    internal async Task GitSheet(MapBinding binding,bool open=true)
    {
        var form=Sheet(binding.KindName+" · "+binding.ShortTarget.Short(40),560);
        var dialog=overlay;
        if(binding.Repo!="")form.Children.Add(Label("Репозиторий "+binding.Repo));
        var status=Label("Чтение истории…");form.Children.Add(status);
        try
        {
            var found=(await LinkCall(new("link-commits",Link:new(Repo:binding.Repo,Key:binding.Target)))).Revisions??[];
            if(dialog!=overlay)return;
            status.Text=found.Length==0?"Коммитов нет.":binding.Kind=="commit"?"Коммит и его предшественники. Рабочая копия не изменяется.":
                binding.Kind=="repo"?"Последние коммиты всех веток":"История. Рабочая копия не изменяется.";
            var rows=new StackPanel();
            foreach(var c in found)
                rows.Children.Add(ListRow(c.Hash+"  "+c.Subject,c.Author+"  ·  "+c.At.ToLocalTime().ToString("dd.MM.yyyy HH:mm")+(c.Labels==""?"":"  ·  "+c.Labels.Short(60)),
                    ()=>_=CommitSheet(binding,c)));
            form.Children.Add(Scroller(rows,Math.Clamp(Scene.ViewHeight-260,160,400)));
            // A bound commit opens directly: it is what the user asked for.
            if(open&&binding.Kind=="commit"&&found.FirstOrDefault(c=>c.Full==binding.Target) is {} own)await CommitSheet(binding,own);
        }
        catch(Exception ex) when(Expected(ex)){if(dialog==overlay)status.Text=ex.Message.Short(240);}
    }
    async Task CommitSheet(MapBinding binding,Revision commit)
    {
        var form=Sheet("Коммит "+commit.Hash,600);
        var dialog=overlay;
        var back=Tool("‹ История","Вернуться к истории",()=>_=GitSheet(binding,false));back.HorizontalAlignment=HorizontalAlignment.Left;
        form.Children.Add(back);
        form.Children.Add(Label(commit.Subject,"Ink",true));
        form.Children.Add(Label(commit.Author+"  ·  "+commit.At.ToLocalTime().ToString("dd.MM.yyyy HH:mm")+(commit.Labels==""?"":"  ·  "+commit.Labels.Short(80))));
        form.Children.Add(Label(commit.Full));
        var status=Label("Чтение коммита…");form.Children.Add(status);
        try
        {
            var reply=await LinkCall(new("link-commit",Link:new(Repo:binding.Repo,Key:commit.Full)));
            if(dialog!=overlay)return;
            status.Text="";
            string message=reply.Live.Trim();
            if(message!=""&&message!=commit.Subject.Trim())form.Children.Add(Label(message,"Ink"));
            var files=reply.Changes??[];
            form.Children.Add(Label(files.Length==0?"Файлы не изменены.":"Изменённые файлы · "+files.Length,"Ink",true));
            var rows=new StackPanel();
            foreach(var file in files)
                rows.Children.Add(ListRow(file.Path,file.Group switch{"A"=>"Добавлен","D"=>"Удалён","R"=>"Переименован",_=>"Изменён"},
                    ()=>_=DiffSheet(binding,commit,file.Path),0,FileIcon(file.Path)));
            form.Children.Add(Scroller(rows,Math.Clamp(Scene.ViewHeight-340,120,340)));
        }
        catch(Exception ex) when(Expected(ex)){if(dialog==overlay)status.Text=ex.Message.Short(240);}
    }
    async Task DiffSheet(MapBinding binding,Revision commit,string path)
    {
        var form=Sheet(path[(path.LastIndexOf('/')+1)..].Short(50)+" · "+commit.Hash,760);
        var dialog=overlay;
        var back=Tool("‹ Коммит","Вернуться к файлам коммита",()=>_=CommitSheet(binding,commit));back.HorizontalAlignment=HorizontalAlignment.Left;
        form.Children.Add(back);
        form.Children.Add(Label(path));
        var status=Label("Чтение изменений…");form.Children.Add(status);
        try
        {
            var diff=(await LinkCall(new("link-commit-diff",Link:new(Repo:binding.Repo,Key:commit.Full,Text:path)))).Diff;
            if(dialog!=overlay)return;
            status.Text=diff==""?"Текстовых изменений нет.":"";
            var view=new TextBox{Text=diff.Short(400_000),IsReadOnly=true,AcceptsReturn=true,TextWrapping=TextWrapping.NoWrap,FontSize=12,
                Height=Math.Clamp(Scene.ViewHeight-220,180,520),Margin=new Thickness(3),VerticalContentAlignment=VerticalAlignment.Top,
                FontFamily=new FontFamily(OperatingSystem.IsWindows()?"Consolas":"Cascadia Mono,Menlo,DejaVu Sans Mono,monospace")};
#if WINDOWS
            view.HorizontalScrollBarVisibility=ScrollBarVisibility.Auto;view.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;
            System.Windows.Automation.AutomationProperties.SetName(view,"Изменения файла");
#else
            ScrollViewer.SetHorizontalScrollBarVisibility(view,ScrollBarVisibility.Auto);
            ScrollViewer.SetVerticalScrollBarVisibility(view,ScrollBarVisibility.Auto);
            Avalonia.Automation.AutomationProperties.SetName(view,"Изменения файла");
#endif
            form.Children.Add(view);
        }
        catch(Exception ex) when(Expected(ex)){if(dialog==overlay)status.Text=ex.Message.Short(240);}
    }

    // The card of a bound issue for windows that have no issue view of their own. Changes need a button pressed.
    async Task IssueSheet(int node,MapBinding binding)
    {
        var form=Sheet("Задача "+binding.Target,460);
        var dialog=overlay;
        var status=Label("Запрос сведений из Jira…");form.Children.Add(status);
        try
        {
            if(!Jira.IssueKey(binding.Target))throw new IOException("Проверьте ключ Jira.");
            var reply=(await LinkCall(new("link-jira-issue",Link:new(Key:binding.Target)))).Link;
            var issue=reply?.Issue??throw new IOException("Компьютер не вернул сведения о задаче.");
            if(dialog!=overlay)return;
            if(issue.Missing){Broken(node,binding,"Задача не найдена в Jira или недоступна."+(issue.Title==""?"":"\nПоследнее известное название: "+issue.Title),null);return;}
            status.Text="";
            form.Children.Add(Label(issue.Key+" · "+issue.Title,"Ink",true));
            // The first line of the description repeats the key and the title shown above.
            form.Children.Add(Label(string.Join("\n",reply!.Notice.Split('\n').Skip(1)),"Ink"));
            var row=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right};
            if(Scene.Writable)row.Children.Add(Tool("Изменить статус…","Выбрать переход из процесса задачи в Jira",()=>MoveIssue(binding)));
            row.Children.Add(Tool("Обновить","Запросить сведения заново",()=>_=IssueSheet(node,binding)));
            row.Children.Add(Tool("Закрыть","Закрыть карточку",CloseOverlay,true));
            form.Children.Add(row);
            _=RefreshLinks(false);
        }
        catch(Exception ex) when(Expected(ex)){if(dialog==overlay){status.Text="";form.Children.Add(Label(ex.Message.Short(300),"Error"));}}
    }

    void Broken(int node,MapBinding binding,string details,Action? fix)
    {
        var form=Sheet("Привязка недоступна",420);
        form.Children.Add(Label(binding.KindName+" · "+binding.Caption,"Ink",true));
        form.Children.Add(Label(details==""?"Объект больше не найден.":details,"Error"));
        var row=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right};
        if(fix!=null)row.Children.Add(Tool("Указать заново…","Выбрать новый объект для привязки",fix,true));
        if(Scene.Writable)row.Children.Add(Tool("Отвязать","Снять привязку с узла",()=>Unbind(node,binding)));
        row.Children.Add(Tool("Закрыть","Закрыть",CloseOverlay));
        form.Children.Add(row);
    }

    async Task StepTrail(int delta)
    {
        if(Blocked)return;
        var trail=Scene.Trail;
        trail.Remember(Scene.StopHere());
        if(trail.Step(delta) is not {} stop)return;
        try
        {
            if(stop.Board==Scene.Board&&stop.View!=null)
            {
                if(!Scene.RestoreSpot(stop.View))throw new IOException("Узел перехода удалён.");
            }
            else if(Links?.OpenMap!=null)await Links.OpenMap(stop);
        }
        catch(Exception ex) when(ex is IOException or InvalidOperationException){Sheet("Переход",380).Children.Add(Label(ex.Message.Short(240),"Error"));}
    }

    // Finds the node a link or a history entry points to, unfolds its parents for this view and marks it.
    internal bool RevealAddress(string anchor,string binding="")
    {
        int node=anchor!=""?Scene.State.FindAnchor(anchor):-1;
        if(node<0&&binding!="")node=Scene.State.Bindings().Where(x=>x.Binding.Id==binding).Select(x=>x.Node).DefaultIfEmpty(-1).First();
        if(anchor==""&&binding=="")node=0;
        if(node<0||(uint)node>=Scene.Map.Nodes.Count||Scene.Map.Nodes[node].Omitted)return false;
        if(overlay!=null)CloseOverlay();
        if(findBar!=null)ToggleSearchOff();
        Scene.FindNode(node,false);
        return true;
    }

    async Task BackLinks()
    {
        if(Blocked||Links==null)return;
        var form=Sheet("Обратные ссылки",460);
        var dialog=overlay;
        var status=Label("Поиск ссылок на эту карту…");form.Children.Add(status);
        try
        {
            var items=(await LinkCall(new("link-back",BoardId:Links.Board))).Link?.Back??[];
            if(dialog!=overlay)return;
            status.Text=items.Length==0?"Другие карты проекта не ссылаются на эту карту.":"Узлы, которые ссылаются на эту карту";
            var rows=new StackPanel();
            foreach(var item in items)
            {
                int target=item.Target==""?0:Scene.State.FindAnchor(item.Target);
                var text=new StackPanel();
                text.Children.Add(Label(item.Title.Short(50)+(item.NodeTitle==""?"":"  ›  "+item.NodeTitle.Short(50)),"Ink",true));
                text.Children.Add(Label(item.Target==""?"Ссылка на всю карту":target<0?"Ссылка на удалённый узел":
                    "Ссылка на узел «"+Scene.Map.Nodes[target].Title.Short(50)+"»"));
                var row=Tool("",item.Title,()=>{
                    CloseOverlay();
                    var stop=new MapTrail.Stop(item.Board,"",item.Node);
                    Links.Trail?.Visit(new(Links.Board,target>0?item.Target:"",View:Scene.Spot()),stop);
                    _=StepTo(stop);
                });
                row.Content=text;row.HorizontalAlignment=HorizontalAlignment.Stretch;row.HorizontalContentAlignment=HorizontalAlignment.Left;
                rows.Children.Add(row);
                if(target>0)
                {
                    var show=Tool("◎","Показать узел, на который ведёт ссылка",()=>RevealAddress(item.Target));
                    rows.Children.Remove(row);rows.Children.Add(Columns((row,1),(show,0)));
                }
            }
            form.Children.Add(new ScrollViewer{Content=rows,MaxHeight=340,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled});
        }
        catch(Exception ex) when(ex is IOException or InvalidOperationException or TaskCanceledException){if(dialog==overlay)status.Text=ex.Message.Short(200);}
    }
    async Task StepTo(MapTrail.Stop stop)
    {
        try{await Links!.OpenMap!(stop);}
        catch(Exception ex) when(ex is IOException or InvalidOperationException){Sheet("Переход",380).Children.Add(Label(ex.Message.Short(240),"Error"));}
    }

    // ---- Tooltip of a chip ----

    void ShowChipTip()
    {
        if(chipTip!=null){inlineLayer.Children.Remove(chipTip);chipTip=null;}
        if(Scene.HotChip is not {} hot||overlay!=null)return;
        string text=hot.Chip.Binding is {} binding?(Scene.LinkOf(binding.Id)?.Tip is {Length:>0} tip?tip:Describe(binding)):
            string.Join("\n",BindingsOf(hot.Node).Skip(MapBinding.Visible-1).Select(b=>b.KindName+" · "+Scene.ChipCaption(b)));
        var label=Label(text,"Ink");label.MaxWidth=330;label.Margin=new Thickness(0);
        chipTip=new Border{Child=label,Background=color("Paper"),BorderBrush=color("Edge"),BorderThickness=new Thickness(1),
            CornerRadius=new CornerRadius(8),Padding=new Thickness(9,6,9,6),IsHitTestVisible=false};
        var box=Scene.ChipBox(hot.Node,hot.Chip);
        var below=Scene.Screen(new(box.Left,box.Bottom));
        double lines=text.Count(c=>c=='\n')+1+text.Length/46.0;
        double height=lines*17+16;
        double y=below.Y+6;
        if(y+height>Scene.ViewHeight-4)y=Scene.Screen(new(box.Left,box.Top)).Y-height-6;
        Canvas.SetLeft(chipTip,Math.Clamp(below.X,4,Math.Max(4,Scene.ViewWidth-350)));
        Canvas.SetTop(chipTip,Math.Max(4,y));
        inlineLayer.Children.Add(chipTip);
    }
}

// The refresh period belongs to the device, like other view preferences. Zero turns automatic refresh off.
internal static class MapLinkSettings
{
    static int? period;
    static string File=>System.IO.Path.Combine(Platform.DataDirectory,"map-links.txt");
    internal static readonly int[] Choices=[0,1,5,15,60];
    internal static int Period
    {
        get
        {
            if(period is int known)return known;
            try{period=int.TryParse(System.IO.File.ReadAllText(File).Trim(),out int value)&&value is >=0 and <=1440?value:5;}
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){period=5;}
            return period.Value;
        }
        set
        {
            period=Math.Clamp(value,0,1440);
            try
            {
                Directory.CreateDirectory(Platform.DataDirectory);
                System.IO.File.WriteAllText(File,period.Value.ToString());
            }
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){}
        }
    }
    internal static string Name(int minutes)=>minutes switch{0=>"Не обновлять автоматически",1=>"Каждую минуту",60=>"Каждый час",_=>"Каждые "+minutes+" мин"};
}
