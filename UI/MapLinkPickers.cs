using VibeCoder.Runtime;
#if WINDOWS
using System.Windows.Input;
using Element=System.Windows.FrameworkElement;
#else
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Controls.Primitives;
using Element=Avalonia.Controls.Control;
#endif

namespace VibeCoder;

// Pickers for source code, Git objects and other maps. Every list comes from the computer that owns the project.
internal sealed partial class AnswerMapPane
{
    static void Show(Element item,bool visible)
    {
#if WINDOWS
        item.Visibility=visible?Visibility.Visible:Visibility.Collapsed;
#else
        item.IsVisible=visible;
#endif
    }
    Button ListRow(string title,string detail,Action run,double indent=0)
    {
        var text=new StackPanel{Margin=new Thickness(indent,0,0,0)};
        var head=Label(title,"Ink");head.Margin=new Thickness(3,1,3,1);head.TextWrapping=TextWrapping.NoWrap;
        head.TextTrimming=TextTrimming.CharacterEllipsis;text.Children.Add(head);
        if(detail!="")
        {
            var tail=Label(detail);tail.Margin=new Thickness(3,0,3,1);tail.FontSize=11.5;tail.TextWrapping=TextWrapping.NoWrap;
            tail.TextTrimming=TextTrimming.CharacterEllipsis;text.Children.Add(tail);
        }
        var row=Tool("",detail==""?title:title+"\n"+detail,run);
        row.Content=text;row.HorizontalAlignment=HorizontalAlignment.Stretch;row.HorizontalContentAlignment=HorizontalAlignment.Left;
        row.Padding=new Thickness(4,2,4,2);row.MinHeight=detail==""?27:38;
        return row;
    }
    static ScrollViewer Scroller(Element content,double height)=>new(){Content=content,Height=height,
        VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
    // Typing must not send a request per key. Only the latest pause triggers the search.
    static Action Debounce(Func<Task> run,int delay=320)
    {
        int turn=0;
        return async ()=>{
            int mine=++turn;
            await Task.Delay(delay);
            if(mine==turn)await run();
        };
    }
    static bool Expected(Exception ex)=>ex is IOException or InvalidOperationException or TaskCanceledException or
        System.Net.Http.HttpRequestException or ArgumentException;

    // ---- Source code ----

    internal void CodePicker(int node,MapBinding? replace=null)
    {
        if(Blocked||Links==null||!Scene.Writable)return;
        if(!Links.Files)
        {
            Sheet("Исходный код",400).Children.Add(Label("На этом устройстве нет права чтения файлов проекта. Его выдаёт владелец компьютера в настройках подключения.","Error"));
            return;
        }
        bool narrow=Scene.ViewWidth<660;
        var form=Sheet(replace==null?"Привязать исходный код":"Указать фрагмент заново",narrow?520:900);
        var dialog=overlay;
        form.Children.Add(Label("Узел: "+Scene.Map.Nodes[node].Title.Short(70)));
        var search=Input("Поиск файла по имени","",120);
#if !WINDOWS
        search.Watermark="Поиск файла по имени";
#endif
        var tree=new StackPanel();
        var files=new StackPanel();files.Children.Add(search);
        double height=Math.Clamp(Scene.ViewHeight-250,200,430);
        files.Children.Add(Scroller(tree,height-36));
        var preview=new StackPanel();
        var title=Label("Выберите файл в дереве проекта.","Ink",true);
        var view=new TextBox{IsReadOnly=true,AcceptsReturn=true,TextWrapping=TextWrapping.NoWrap,Height=height-74,FontSize=12,
            FontFamily=new FontFamily(OperatingSystem.IsWindows()?"Consolas":"Cascadia Mono,Menlo,DejaVu Sans Mono,monospace"),
            Margin=new Thickness(3),VerticalContentAlignment=VerticalAlignment.Top};
#if WINDOWS
        view.HorizontalScrollBarVisibility=ScrollBarVisibility.Auto;view.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;
        view.IsReadOnlyCaretVisible=true;
        System.Windows.Automation.AutomationProperties.SetName(view,"Содержимое файла");
#else
        ScrollViewer.SetHorizontalScrollBarVisibility(view,ScrollBarVisibility.Auto);
        ScrollViewer.SetVerticalScrollBarVisibility(view,ScrollBarVisibility.Auto);
        Avalonia.Automation.AutomationProperties.SetName(view,"Содержимое файла");
#endif
        string path="",text="";
        int[] starts=[];
        var loaded=new Dictionary<string,ProjectEntry[]>();
        var open=new HashSet<string>{""};
        ProjectEntry[]? hits=null;
        int request=0;
        var from=Input("Первая строка","",8);var to=Input("Последняя строка","",8);
        from.Width=to.Width=74;
        var stay=new CheckBox{Content="Добавить ещё фрагмент",Margin=new Thickness(6,2,3,2),VerticalAlignment=VerticalAlignment.Center};
        var error=Label("","Error");
        var back=Tool("‹ Файлы","Вернуться к дереву файлов",()=>{Show(files,true);Show(preview,false);});
        var range=new WrapPanel();
        range.Children.Add(Label("Строки"));range.Children.Add(from);range.Children.Add(Label("–"));range.Children.Add(to);
        var whole=Tool("Весь файл","Привязать файл целиком",()=>_=Save(false));
        var lines=Tool("Привязать строки","Привязать выбранный диапазон строк",()=>_=Save(true),true);
        range.Children.Add(lines);range.Children.Add(whole);
        if(replace==null)range.Children.Add(stay);
        if(narrow)preview.Children.Add(back);
        preview.Children.Add(title);preview.Children.Add(view);preview.Children.Add(range);preview.Children.Add(error);
        if(narrow){form.Children.Add(files);form.Children.Add(preview);Show(preview,false);}
        else
        {
            files.Width=290;
            form.Children.Add(Columns((files,0),(preview,1)));
        }

        void Draw()
        {
            tree.Children.Clear();
            if(hits!=null)
            {
                foreach(var hit in hits.Where(h=>!h.Directory))
                {
                    int cut=hit.Path.LastIndexOf('/');
                    tree.Children.Add(ListRow(hit.Path[(cut+1)..],cut<0?"":hit.Path[..cut],()=>_=Select(hit.Path)));
                }
                if(tree.Children.Count==0)tree.Children.Add(Label("Файлы не найдены."));
                return;
            }
            void Add(string directory,int depth)
            {
                if(!loaded.TryGetValue(directory,out var entries))return;
                foreach(var entry in entries)
                {
                    string name=entry.Path[(entry.Path.LastIndexOf('/')+1)..];
                    if(entry.Directory)
                    {
                        bool expanded=open.Contains(entry.Path);
                        tree.Children.Add(ListRow((expanded?"▾  ":"▸  ")+name,"",()=>_=Toggle(entry.Path),depth*14));
                        if(expanded)Add(entry.Path,depth+1);
                    }
                    else
                    {
                        var row=ListRow(name,"",()=>_=Select(entry.Path),depth*14+17);
                        if(entry.Path==path)row.Background=color("Tint");
                        tree.Children.Add(row);
                    }
                }
                if(entries.Length==0)tree.Children.Add(Label("Пусто"));
            }
            Add("",0);
        }
        async Task Fetch(string directory)
        {
            if(loaded.ContainsKey(directory))return;
            loaded[directory]=(await LinkCall(new("folder",Text:directory))).Entries??[];
        }
        async Task Toggle(string directory)
        {
            try
            {
                if(!open.Remove(directory)){await Fetch(directory);open.Add(directory);}
                if(dialog==overlay)Draw();
            }
            catch(Exception ex) when(Expected(ex)){error.Text=ex.Message.Short(200);}
        }
        async Task Find()
        {
            int turn=++request;
            string query=search.Text?.Trim()??"";
            try
            {
                hits=query==""?null:(await LinkCall(new("folder",Text:"",Title:query))).Entries??[];
                if(turn==request&&dialog==overlay)Draw();
            }
            catch(Exception ex) when(Expected(ex)){if(turn==request)error.Text=ex.Message.Short(200);}
        }
        int Line(int position)
        {
            int index=Array.BinarySearch(starts,position);
            return (index<0?~index-1:index)+1;
        }
        void Reveal(int first,int last)
        {
            if(starts.Length==0||first<1)return;
            first=Math.Min(first,starts.Length);last=Math.Clamp(last,first,starts.Length);
            int begin=starts[first-1],end=last<starts.Length?starts[last]-1:view.Text?.Length??0;
            view.Focus();
#if WINDOWS
            view.Select(begin,Math.Max(0,end-begin));
            // Selecting scrolls to the end of the range once layout settles. The beginning matters more.
            int top=Math.Max(0,first-4);
            view.ScrollToLine(top);
            view.Dispatcher.BeginInvoke(()=>{if(view.IsLoaded&&top<view.LineCount)view.ScrollToLine(top);},System.Windows.Threading.DispatcherPriority.ContextIdle);
#else
            view.SelectionStart=begin;view.SelectionEnd=end;view.CaretIndex=begin;
#endif
        }
        void Picked()
        {
            if(starts.Length==0)return;
#if WINDOWS
            int a=view.SelectionStart,b=a+view.SelectionLength;
#else
            int a=Math.Min(view.SelectionStart,view.SelectionEnd),b=Math.Max(view.SelectionStart,view.SelectionEnd);
#endif
            if(a==b)return;
            // A selection ending right after a line break still belongs to the previous line.
            from.Text=Line(a).ToString();to.Text=Line(Math.Max(a,b-1)).ToString();
        }
        async Task Select(string file,int first=0,int last=0)
        {
            int turn=++request;
            error.Text="";title.Text="Загрузка "+file+"…";
            if(narrow){Show(files,false);Show(preview,true);}
            try
            {
                var reply=await LinkCall(new("read-file",Text:file));
                if(turn!=request||dialog!=overlay)return;
                path=file;text=reply.Data!=null?"":reply.Live;
                title.Text=file;
                if(reply.Data!=null||text.Contains('\0'))
                {
                    text="";starts=[];view.Text="Двоичный файл. Его можно привязать только целиком.";
                    lines.IsEnabled=false;from.Text=to.Text="";
                }
                else
                {
                    var rows=CodeAnchor.Split(text);
                    int digits=rows.Length.ToString().Length;
                    var builder=new System.Text.StringBuilder(text.Length+rows.Length*(digits+3));
                    starts=new int[rows.Length];
                    for(int i=0;i<rows.Length;i++)
                    {
                        starts[i]=builder.Length;
                        builder.Append((i+1).ToString().PadLeft(digits)).Append("  ").Append(rows[i]);
                        if(i<rows.Length-1)builder.Append('\n');
                    }
                    view.Text=builder.ToString();lines.IsEnabled=true;
                    from.Text=first>0?first.ToString():"";to.Text=last>0?last.ToString():"";
                    if(first>0)Reveal(first,last);
                }
                if(!narrow)Draw();
            }
            catch(Exception ex) when(Expected(ex)){if(turn==request){title.Text=file;error.Text=ex.Message.Short(200);}}
        }
        async Task Save(bool ranged)
        {
            error.Text="";
            if(path==""){error.Text="Сначала выберите файл.";return;}
            int first=0,last=0;
            if(ranged)
            {
                if(!int.TryParse(from.Text?.Trim(),out first)||first<1||first>starts.Length){error.Text="Укажите первую строку от 1 до "+starts.Length+".";return;}
                if(string.IsNullOrWhiteSpace(to.Text))last=first;
                else if(!int.TryParse(to.Text.Trim(),out last)||last<first||last>starts.Length){error.Text="Последняя строка — от "+first+" до "+starts.Length+".";return;}
            }
            MapBinding binding;
            try{binding=CodeAnchor.Capture(path,text,first,last);}
            catch(IOException ex){error.Text=ex.Message;return;}
            if(replace==null&&stay.IsChecked==true)
            {
                if(editorBusy||Scene.Saving)return;
                if(BindingsOf(node).Any(b=>b.Same(binding))){error.Text="Такая привязка уже есть на этом узле.";return;}
                editorBusy=true;
                try{await Scene.Edit(new("bind",node,Binding:binding));}
                finally{editorBusy=false;}
                error.Foreground=color(Scene.Error==""?"Brand":"Error");
                error.Text=Scene.Error==""?"Добавлено: "+binding.Caption+". Выберите следующий фрагмент.":Scene.Error;
                return;
            }
            error.Foreground=color("Error");
            await Bind(node,binding,replace,error);
        }
        var find=Debounce(Find);
        search.TextChanged+=(_,_)=>find();
#if WINDOWS
        view.SelectionChanged+=(_,_)=>Picked();
#else
        view.PropertyChanged+=(_,e)=>{if(e.Property==TextBox.SelectionStartProperty||e.Property==TextBox.SelectionEndProperty)Picked();};
#endif
        from.TextChanged+=(_,_)=>{if(from.IsFocused&&int.TryParse(from.Text,out int a)&&a>=1&&a<=starts.Length)Reveal(a,int.TryParse(to.Text,out int b)?b:a);};
        _=Start();
        async Task Start()
        {
            try
            {
                await Fetch("");
                if(dialog!=overlay)return;
                if(replace!=null)
                {
                    // Open the folders down to the bound file, so that its neighbours are at hand.
                    var parts=replace.Target.Split('/');
                    for(int i=1;i<parts.Length;i++)
                    {
                        string directory=string.Join('/',parts.Take(i));
                        try{await Fetch(directory);open.Add(directory);}catch(IOException){break;}
                    }
                    var state=Scene.LinkOf(replace.Id);
                    await Select(replace.Target,state is {First:>0}?state.First:replace.First,state is {First:>0}?state.Last:replace.Last);
                }
                if(dialog==overlay)Draw();
            }
            catch(Exception ex) when(Expected(ex)){tree.Children.Add(Label(ex.Message.Short(200),"Error"));}
        }
    }

    async Task Reanchor(int node,MapBinding binding,int first,int last)
    {
        if(Blocked||Links==null)return;
        try
        {
            var reply=await LinkCall(new("read-file",Text:binding.Target));
            var moved=CodeAnchor.Capture(binding.Target,reply.Live,first,last,binding.Id);
            await Scene.Edit(new("rebind",node,Binding:moved));
            if(Scene.Error!="")throw new IOException(Scene.Error);
        }
        catch(Exception ex) when(Expected(ex)){Sheet("Исходный код",400).Children.Add(Label(ex.Message.Short(240),"Error"));}
    }

    // A fingerprint decides where the fragment is now. When it cannot, the user decides, never the program.
    async Task FollowCode(int node,MapBinding binding)
    {
        if(!Links!.Files)throw new IOException("На этом устройстве нет права чтения файлов проекта.");
        if(Links.OpenCode==null)throw new IOException("Просмотр файлов недоступен в этом окне.");
        Action? fix=Scene.Writable?()=>CodePicker(node,binding):null;
        var reply=await Links.Call(new("read-file",Text:binding.Target));
        if(reply.Error!="")
        {
            if(reply.Error.Contains("1 МБ")){Links.OpenCode(binding.Target,binding.First,binding.Last);return;}
            Broken(node,binding,binding.Target+"\nФайл удалён, переименован или недоступен.",fix);return;
        }
        if(binding.First==0||reply.Data!=null){Links.OpenCode(binding.Target,0,0);return;}
        var place=CodeAnchor.Locate(binding,reply.Live);
        if(place.State is "exact" or "moved"){Links.OpenCode(binding.Target,place.First,place.Last);return;}
        bool unsure=place.State=="ambiguous";
        var form=Sheet(unsure?"Фрагмент найден в нескольких местах":"Фрагмент изменён",500);
        form.Children.Add(Label(binding.Target+" · строки "+binding.Lines,"Ink",true));
        form.Children.Add(Label(unsure?"Одинаковый текст встречается в файле несколько раз (найдено: "+place.Found+"). Выберите нужное место."+
                (place.Found>place.Candidates.Length?" В списке "+place.Candidates.Length+" из них: сначала с совпадающим окружением и ближе к прежнему месту.":""):
            place.Candidates.Length>0?"Текст фрагмента изменился. Ниже — место между прежними соседними строками.":
            "Текст фрагмента изменился, и найти его по окружению не удалось."));
        var rows=new StackPanel();
        foreach(var candidate in place.Candidates)
            rows.Children.Add(ListRow("Строки "+candidate.First+"–"+candidate.Last,candidate.Preview,()=>{
                CloseOverlay();
                Links.OpenCode(binding.Target,candidate.First,candidate.Last);
                if(Scene.Writable)_=Reanchor(node,binding,candidate.First,candidate.Last);
            }));
        if(rows.Children.Count>0)form.Children.Add(new ScrollViewer{Content=rows,MaxHeight=260,
            VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled});
        if(rows.Children.Count>0&&Scene.Writable)form.Children.Add(Label("Выбранное место будет запомнено в привязке."));
        var actions=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right};
        actions.Children.Add(Tool("Открыть файл","Открыть файл без перехода к строкам",()=>{CloseOverlay();Links.OpenCode(binding.Target,0,0);}));
        if(fix!=null)actions.Children.Add(Tool("Указать фрагмент заново…","Выбрать строки в файле",fix,true));
        actions.Children.Add(Tool("Закрыть","Закрыть",CloseOverlay));
        form.Children.Add(actions);
    }

    // ---- Git ----

    internal void GitPicker(int node,string kind,MapBinding? replace=null)
    {
        if(Blocked||Links==null||!Scene.Writable)return;
        string heading=kind switch{"branch"=>"Привязать ветку Git","commit"=>"Привязать коммит Git","tag"=>"Привязать тег Git",_=>"Привязать репозиторий Git"};
        var form=Sheet(heading,540);
        var dialog=overlay;
        form.Children.Add(Label("Узел: "+Scene.Map.Nodes[node].Title.Short(70)));
        var status=Label("Поиск репозиториев…");
        var repoBox=new StackPanel();form.Children.Add(repoBox);
        var search=Input(kind=="commit"?"Хеш, текст сообщения или автор":"Поиск по названию","",200);
#if !WINDOWS
        search.Watermark=kind=="commit"?"Хеш, текст сообщения или автор":"Поиск по названию";
#endif
        var rows=new StackPanel();
        var error=Label("","Error");
        if(kind!="repo")form.Children.Add(search);
        form.Children.Add(status);
        form.Children.Add(Scroller(rows,Math.Clamp(Scene.ViewHeight-300,160,360)));
        form.Children.Add(error);
        RepoLink[] repos=[];
        RepoLink? repo=null;
        RefLink[] refs=[];
        int request=0;
        void Pick(MapBinding binding)=>_=Bind(node,binding,replace,error);
        var graphRow=new WrapPanel();
        if(kind=="commit")form.Children.Insert(form.Children.IndexOf(status),graphRow);
        // The full graph of the window: branches, merges, details and the filter of the Git section.
        void OpenGraph()
        {
            if(repo==null||Links?.PickCommit==null)return;
            string title=Scene.Map.Nodes[node].Title;
            string caption=title.ReplaceLineEndings(" ").Short(40);
            var chosenRepo=repo.Id;
            if(!Links.PickCommit(chosenRepo,caption,async (hash,subject)=>{
                if((uint)node>=Scene.Map.Nodes.Count||Scene.Map.Nodes[node].Title!=title)return "Карта изменилась. Откройте выбор коммита заново.";
                var sink=Label("","Error");
                return await Bind(node,new(MapBinding.NewId(),"commit",hash,subject.ReplaceLineEndings(" ").Short(72),chosenRepo),replace,sink)?"":
                    sink.Text is {Length:>0} text?text:"Не удалось привязать коммит.";
            }))return;
            CloseOverlay();
        }
        void DrawRefs()
        {
            rows.Children.Clear();
            string query=search.Text?.Trim()??"";
            var shown=refs.Where(r=>(kind=="tag"?r.Kind=="tag":r.Kind!="tag")&&r.Name.Contains(query,StringComparison.OrdinalIgnoreCase)).Take(300).ToArray();
            foreach(var group in shown.GroupBy(r=>r.Kind))
            {
                if(kind=="branch")rows.Children.Add(Label(group.Key=="branch"?"Локальные ветки":"Удалённые ветки","Ink",true));
                foreach(var item in group)
                {
                    var probe=new MapBinding(MapBinding.NewId(),item.Kind,item.Name,Repo:repo!.Id);
                    rows.Children.Add(ListRow((repo.Branch!=""&&item.Name=="refs/heads/"+repo.Branch?"● ":"")+probe.ShortTarget,
                        item.Hash[..Math.Min(7,item.Hash.Length)]+"  "+item.Subject+"  ·  "+item.At.ToLocalTime().ToString("dd.MM.yyyy"),()=>Pick(probe)));
                }
            }
            status.Text=shown.Length==0?(kind=="tag"?"Теги не найдены.":"Ветки не найдены."):
                kind=="tag"?"Теги репозитория":"Ветки репозитория. Привязка не переключает рабочую копию.";
        }
        async Task Load()
        {
            int turn=++request;
            if(repo==null)return;
            rows.Children.Clear();error.Text="";
            try
            {
                if(kind=="repo")
                {
                    foreach(var item in repos)
                        rows.Children.Add(ListRow(item.Name,item.Branch==""?"":"Текущая ветка: "+item.Branch,
                            ()=>Pick(new(MapBinding.NewId(),"repo","",item.Id==""?item.Name:"",item.Id))));
                    status.Text="Репозитории проекта";return;
                }
                status.Text="Загрузка…";
                if(kind=="commit")
                {
                    if(Links?.PickCommit!=null&&graphRow.Children.Count==0)
                        graphRow.Children.Add(Tool("Выбрать в графе коммитов…","Открыть граф коммитов этого репозитория и выбрать коммит в нём",()=>OpenGraph(),true));
                    var found=(await LinkCall(new("link-commits",Link:new(Repo:repo.Id,Text:search.Text?.Trim()??"")))).Revisions??[];
                    if(turn!=request||dialog!=overlay)return;
                    foreach(var c in found)
                        rows.Children.Add(ListRow(c.Hash+"  "+c.Subject,c.Author+"  ·  "+c.At.ToLocalTime().ToString("dd.MM.yyyy HH:mm")+(c.Labels==""?"":"  ·  "+c.Labels.Short(60)),
                            ()=>Pick(new(MapBinding.NewId(),"commit",c.Full,c.Subject.ReplaceLineEndings(" ").Short(72),repo.Id))));
                    status.Text=found.Length==0?"Коммиты не найдены.":search.Text?.Trim()==""?"Последние коммиты всех веток":"Найденные коммиты";
                    return;
                }
                refs=(await LinkCall(new("link-refs",Link:new(Repo:repo.Id)))).Link?.Refs??[];
                if(turn==request&&dialog==overlay)DrawRefs();
            }
            catch(Exception ex) when(Expected(ex)){if(turn==request){status.Text="";error.Text=ex.Message.Short(240);}}
        }
        var find=Debounce(Load);
        search.TextChanged+=(_,_)=>{if(kind=="commit")find();else if(repo!=null)DrawRefs();};
        _=Start();
        async Task Start()
        {
            try
            {
                repos=(await LinkCall(new("link-repos"))).Link?.Repos??[];
                if(dialog!=overlay)return;
                if(repos.Length==0){status.Text="В проекте не найдено репозиториев Git.";return;}
                repo=repos.FirstOrDefault(r=>r.Id==replace?.Repo)??repos[0];
                if(repos.Length>1&&kind!="repo")
                {
                    var choice=SelectValue("Репозиторий",repos.Select(r=>r.Name+(r.Branch==""?"":"  ·  "+r.Branch)).ToArray(),Array.IndexOf(repos,repo),_=>{});
                    choice.SelectionChanged+=(_,_)=>{
                        if(choice.SelectedIndex<0||repos[choice.SelectedIndex]==repo)return;
                        repo=repos[choice.SelectedIndex];_=Load();
                    };
                    repoBox.Children.Add(Label("Репозиторий"));repoBox.Children.Add(choice);
                }
                await Load();
                if(kind!="repo")search.Focus();
            }
            catch(Exception ex) when(Expected(ex)){status.Text="";error.Text=ex.Message.Short(240);}
        }
    }

    // ---- Other maps of the project ----

    internal void MapPicker(int node,MapBinding? replace=null)
    {
        if(Blocked||Links==null||!Scene.Writable)return;
        var form=Sheet(replace==null?"Привязать другую карту":"Исправить ссылку на карту",540);
        var dialog=overlay;
        form.Children.Add(Label("Узел: "+Scene.Map.Nodes[node].Title.Short(70)));
        var head=new WrapPanel();form.Children.Add(head);
        var search=Input("Поиск","",100);form.Children.Add(search);
#if !WINDOWS
        search.Watermark="Поиск по названию";
#endif
        var status=Label("Загрузка карт проекта…");form.Children.Add(status);
        var rows=new StackPanel();
        form.Children.Add(Scroller(rows,Math.Clamp(Scene.ViewHeight-300,160,360)));
        var error=Label("","Error");form.Children.Add(error);
        BoardInfo[] boards=[];
        Reply? opened=null;
        MapNode[] nodes=[];
        void Boards()
        {
            opened=null;head.Children.Clear();rows.Children.Clear();
            string query=search.Text?.Trim()??"";
            foreach(var board in boards.Where(b=>b.Title.Contains(query,StringComparison.OrdinalIgnoreCase)))
                rows.Children.Add(ListRow(board.Title,(board.Pinned?"Закреплена · ":"")+board.Updated.ToLocalTime().ToString("dd.MM.yyyy HH:mm"),()=>_=Open(board)));
            status.Text=boards.Length==0?"В проекте нет других карт.":rows.Children.Count==0?"Совпадений нет.":"Выберите карту";
        }
        void Nodes()
        {
            rows.Children.Clear();
            string query=search.Text?.Trim()??"";
            foreach(var n in nodes.Where(n=>n.Id!=0&&n.Title.Contains(query,StringComparison.OrdinalIgnoreCase)).Take(400))
                rows.Children.Add(ListRow(n.Title.ReplaceLineEndings(" ").Short(90),"",()=>_=PickNode(n),query==""?Math.Min(n.Depth-1,8)*14:0));
            status.Text=rows.Children.Count==0?"Узлы не найдены.":"Или выберите узел этой карты";
        }
        async Task Open(BoardInfo board)
        {
            try
            {
                error.Text="";status.Text="Загрузка карты…";
                var reply=await LinkCall(new("board-open",BoardId:board.Id));
                if(dialog!=overlay||reply.Board==null||reply.Map==null)return;
                opened=reply;
                var map=reply.Board.Build().Edited(reply.Map);
                var order=new List<MapNode>();
                void Visit(int id)
                {
                    if(map.Nodes[id].Omitted)return;
                    order.Add(map.Nodes[id]);
                    foreach(int child in map.Nodes[id].Children)Visit(child);
                }
                Visit(0);nodes=order.ToArray();
                head.Children.Clear();
                head.Children.Add(Tool("‹ Карты","Вернуться к списку карт",()=>{search.Text="";Boards();}));
                head.Children.Add(Tool("Вся карта «"+board.Title.Short(30)+"»","Привязать карту целиком",
                    ()=>_=Bind(node,new(MapBinding.NewId(),"map",board.Id,board.Title),replace,error),true));
                search.Text="";Nodes();
            }
            catch(Exception ex) when(Expected(ex)){error.Text=ex.Message.Short(240);Boards();}
        }
        async Task PickNode(MapNode target)
        {
            if(opened?.Board is not {} view||opened.Map is not {} state||editorBusy)return;
            try
            {
                error.Text="";
                string anchor=state.Styles.GetValueOrDefault(target.Id)?.Details?.Anchor??"";
                if(anchor=="")
                {
                    // The target node gets a permanent address. Its number would change with the structure.
                    anchor=MapBinding.NewId();
                    var saved=await LinkCall(new("board-edit",BoardId:view.Info.Id,Map:new("anchor",target.Id,Label:anchor,Expected:state.Revision),
                        Text:view.Stamp,Version:view.Info.Version));
                    if(saved.Board!=null)Links!.Touched?.Invoke(saved.Board.Info);
                    opened=null;
                }
                if(dialog!=overlay)return;
                await Bind(node,new(MapBinding.NewId(),"map",view.Info.Id,target.Title.ReplaceLineEndings(" ").Short(80),Node:anchor),replace,error);
            }
            catch(Exception ex) when(Expected(ex)){error.Text=ex.Message.Short(240);}
        }
        search.TextChanged+=(_,_)=>{if(opened==null)Boards();else Nodes();};
        _=Start();
        async Task Start()
        {
            try
            {
                boards=((await LinkCall(new("board-list"))).Boards??[]).Where(b=>b.Id!=Links!.Board).ToArray();
                if(dialog==overlay){Boards();search.Focus();}
            }
            catch(Exception ex) when(Expected(ex)){status.Text="";error.Text=ex.Message.Short(240);}
        }
    }

    void BranchSheet(int node)
    {
        if(Blocked||Links?.Branch==null||!Scene.Writable||node==0)return;
        var form=Sheet("Создать карту из ветви",420);
        var source=Scene.Map.Nodes[node];
        form.Children.Add(Label("Ветвь «"+source.Title.Short(60)+"» будет скопирована в новую карту проекта вместе с привязками. Узел получит ссылку на неё."));
        var title=Input("Название новой карты",source.Title.ReplaceLineEndings(" ").Short(100).Trim(),100);
        form.Children.Add(title);
        var error=Label("","Error");form.Children.Add(error);
        async Task Create()
        {
            if(editorBusy)return;
            string name=title.Text?.Trim()??"";
            if(name==""||name.Any(char.IsControl)){error.Text="Введите название карты.";return;}
            var children=source.Children.Where(c=>!Scene.Map.Nodes[c].Omitted).ToArray();
            BoardInfo info;
            editorBusy=true;
            try
            {
                var piece=Scene.Map.CopyBranches(Scene.State,children.Length>0?children:[node]);
                info=await Links.Branch(name,piece);
            }
            catch(Exception ex) when(Expected(ex)){error.Text=ex.Message.Short(240);return;}
            finally{editorBusy=false;}
            var binding=new MapBinding(MapBinding.NewId(),"map",info.Id,info.Title);
            if(await Bind(node,binding,null,error))_=Follow(node,binding);
            else error.Text="Карта «"+info.Title+"» создана, но ссылку добавить не удалось: "+error.Text;
        }
        var row=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right};
        row.Children.Add(Tool("Отмена","Не создавать карту",CloseOverlay));
        row.Children.Add(Tool("Создать","Создать карту из ветви",()=>_=Create(),true));
        form.Children.Add(row);
        title.KeyDown+=(_,e)=>{if(e.Key==Key.Enter){e.Handled=true;_=Create();}};
        title.Focus();title.SelectAll();
    }
}
