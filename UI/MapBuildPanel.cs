using VibeCoder.Runtime;
using System.Text.Json;
#if WINDOWS
using System.Windows.Input;
#else
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Controls.Primitives;
#endif

namespace VibeCoder;

internal sealed record MapTask(MapEngine Engine,string Prompt,string Effort="",MapGrant Grants=MapGrant.Editor,
    int Scope=0,string Context="",string Instructions="",bool Native=true,bool Follow=true,bool Activity=true,bool IncludeMap=true,bool DirectTree=true,bool Propose=false,MapMaterial[]? Materials=null,int Budget=0,string[]? ProjectFolders=null,bool MaterialsOnly=false,bool BindCode=true);

internal sealed partial class AnswerMapPane
{
    internal IWorkspace? BuildService;
    internal string BuildKey="";
    internal BoardPart[] Sources=[];
    internal string LastBuild="";
    internal string BuildResult="";
    readonly StackPanel buildBar=new();

    sealed record Reading(int Mode,string Paths,bool BindCode);
    string ReadingFile=>Path.Combine(Platform.DataDirectory,"MapInstructions",
        AnswerMap.KeyFor(DateTime.UnixEpoch,sheetEditor?.Info?.Id??BuildKey)+".sources.json");
    Reading AccessForMap()
    {
        if(Links?.Files!=true)return new(2,"",false);
        try
        {
            if(!File.Exists(ReadingFile))return new(0,"",true);
            if(JsonSerializer.Deserialize<Reading>(File.ReadAllText(ReadingFile)) is {Mode:>=0 and <=2,Paths:{Length:<=3600}} value)return value;
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or JsonException){}
        return new(2,"",false);
    }
    static string[] PathsOf(string value)=>value.ReplaceLineEndings("\n").Split('\n',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);
    internal Task<string> BuildFromChat(MapTask task,AnalysisMode analysis=AnalysisMode.Off)
    {
        var access=AccessForMap();
        var dirs=access.Mode==1?PathsOf(access.Paths):[];
        if(access.Mode==1&&dirs.Length is 0 or >32)throw new IOException("Проверьте выбранные каталоги в настройках построения карты.");
        task=task with{ProjectFolders=dirs,MaterialsOnly=access.Mode==2,BindCode=access.BindCode};
        if(analysis==AnalysisMode.Off)return RunBuild(task);
        return AnalyzeOnSheet(task with{Instructions=task.Instructions+"\nРежим анализа: "+AnalysisFrame.Names[(int)analysis]});
    }

    internal void BuildSetup(string title="Построить карту по описанию",string seed="",bool branch=false)
    {
        if(Blocked||ActiveCount>=4||BuildService==null||!Scene.Writable)return;
        var actions=new WrapPanel{Margin=new Thickness(12,5,12,10),HorizontalAlignment=HorizontalAlignment.Right};
        var form=Sheet(title,540,actions);
        var engine=EngineNow();
        var efforts=new ComboBox{ItemsSource=new[]{"Авто"},SelectedIndex=0,Margin=new Thickness(3),HorizontalAlignment=HorizontalAlignment.Stretch,MinHeight=30};
        async Task Efforts(MapEngine chosen)
        {
            engine=chosen;
            string[] values=[];
            try
            {
                if(ListModels!=null&&chosen.Model!="")
                    values=(await ListModels(chosen,default)).FirstOrDefault(m=>m.Id==chosen.Model)?.Efforts??[];
            }
            catch(Exception){/* Custom models may not advertise reasoning controls. */}
            if(chosen!=engine)return;
            efforts.ItemsSource=new[]{"Авто"}.Concat(values).ToArray();efforts.SelectedIndex=0;
        }
        form.Children.Add(EngineChoice(chosen=>_=Efforts(chosen)));_=Efforts(engine);
        Row(form,"Рассуждение",efforts);
        ComboBox Pick(string name,string[] choices,int index=0)
        {
            var picker=new ComboBox{ItemsSource=choices,SelectedIndex=index,HorizontalAlignment=HorizontalAlignment.Stretch,
                Margin=new Thickness(3),MinHeight=30,FontSize=13};
            Row(form,name,picker);return picker;
        }
        string[] areas=["Дополнить карту","Выбранная ветвь","Отдельная карта","Перестроить карту"];
        var target=Pick("Область",sheetEditor==null?areas:[..areas,"Анализ на отдельном листе"],branch?1:0);
        var transport=Pick("Подключение",["MCP / API","JSON Lines"]);
        form.Children.Add(Label("MCP и API возвращают агенту результат каждого вызова. В JSON Lines команды поступают с текстом, без обратного канала."));
        var rights=Pick("Права",["Редактор","Только добавление","Наблюдатель","Предложения"]);
        int[] limits=[0,8000,16000,32000,64000,128000];
        var budget=Pick("Лимит токенов",["Без лимита",..limits.Skip(1).Select(n=>n.ToString())]);
        form.Children.Add(Label("Остановка по данным провайдера после отчёта о расходе. Сумма может превысить лимит."));
        var layout=Pick("Структура",["По задаче",..Structures.Select(s=>s.Title)]);
        var detail=Pick("Детализация",["Краткая","Средняя","Подробная"],1);
        CheckBox Flag(string caption,bool initial=false)
        {
            var c=new CheckBox{Content=caption,IsChecked=initial,Margin=new Thickness(3),Foreground=color("Ink")};
            form.Children.Add(c);return c;
        }
        var content=Flag("Передать содержимое текущей карты",true);
        var sources=Sources.Where(s=>s.Available).Select(s=>(part:s,flag:Flag(s.Ref.Kind+" · "+s.Title.Short(48)))).ToArray();
        var savedAccess=AccessForMap();
        var access=Links?.Files==true?Pick("Исходники",["Чтение проекта","Выбранные каталоги","Только материалы"],savedAccess.Mode):null;
        var directories=Input("Каталоги проекта",savedAccess.Paths,3600);
        directories.AcceptsReturn=true;directories.Height=66;directories.TextWrapping=TextWrapping.Wrap;
        var accessHint=Label("");
        var codeLinks=new CheckBox{Content="Привязывать файлы и строки к узлам",IsChecked=savedAccess.BindCode,Margin=new Thickness(3),Foreground=color("Ink")};
        if(access!=null)
        {
            form.Children.Add(accessHint);form.Children.Add(directories);form.Children.Add(codeLinks);
            void ShowAccess()
            {
                bool native=transport.SelectedIndex==0;
                access.IsEnabled=native;
                int mode=native?access.SelectedIndex:2;
                Show(directories,mode==1);Show(codeLinks,mode!=2);
                accessHint.Text=!native?"В JSON Lines нет обратного канала. Добавьте материалы вручную.":
                    mode==0?"Агент сможет читать исходники и историю Git по запросу. Выбранные фрагменты получит модель. Запись в проект запрещена.":
                    mode==1?"По одному каталогу на строку, например Source/Supply. Для этой области используется отдельный диалог агента.":
                    "Только добавленные материалы. История агента отделена от чтения проекта.";
            }
            access.SelectionChanged+=(_,_)=>ShowAccess();transport.SelectionChanged+=(_,_)=>ShowAccess();ShowAccess();
        }
        var picked=SourcePicker(form);
        form.Children.Add(Label("Задача","Ink",true));
        var input=Input("Описание задачи",seed,16000);
        input.Height=105;input.AcceptsReturn=true;input.TextWrapping=TextWrapping.Wrap;
        form.Children.Add(input);
        var directTree=Flag("Дерево Jira с привязками · без запроса к ИИ",true);
        bool TreeRequest()=>Links!=null&&rights.SelectedIndex==0&&JiraTree.Requested(input.Text??"")!=null;
        void SuggestTree()=>Show(directTree,TreeRequest());
        input.TextChanged+=(_,_)=>SuggestTree();rights.SelectionChanged+=(_,_)=>SuggestTree();SuggestTree();
        var follow=Flag("Следовать за агентом",true);
        var activity=Flag("Показывать процесс построения",true);
        var editContent=Flag("Изменять содержимое существующих узлов",true);
        var move=Flag("Менять структуру и расположение",true);
        var paint=Flag("Изменять оформление",true);
        var delete=Flag("Разрешить удаление узлов и объектов");
        var bind=Links==null?null:Flag("Разрешить привязки Jira, Git и других карт");
        var instructions=Input("Инструкции проекта",LoadBuildInstructions(),6000);
        form.Children.Add(Label("Дополнительные инструкции проекта"));form.Children.Add(instructions);
        form.Children.Add(Label("Запрос к ИИ расходует токены. Правки сохраняются по мере поступления команд. Прямой импорт Jira не расходует токены."));
        var error=Label("","Error");form.Children.Add(error);
        bool confirm=false;
        actions.Children.Add(Tool("Отмена","Закрыть без запроса",CloseOverlay));
        actions.Children.Add(Tool("Начать","Построить с помощью ИИ",()=>_=Begin(),true));
        async Task Begin()
        {
            if(ActiveCount>=4||editorBusy||Scene.Saving)return;
            string prompt=input.Text?.Trim()??"";
            if(prompt==""){error.Text="Опишите задачу.";return;}
            if(!(TreeRequest()&&directTree.IsChecked==true)&&engine.Direct&&engine.Model==""){error.Text="Выберите модель API.";return;}
            int mode=target.SelectedIndex;
            if(mode==1&&Scene.SelectionCount!=1){error.Text="Выберите одну тему.";return;}
            if(mode==2&&OpenTarget==null){error.Text="Создайте карту через меню «Файл».";return;}
            if(mode==4&&(transport.SelectedIndex!=0||rights.SelectedIndex!=0))
            {error.Text="Для листа анализа выберите MCP / API и права редактора.";return;}
            if(mode==3&&!confirm)
            {
                confirm=true;error.Text="Повторно нажмите «Начать», чтобы заменить карту. Предыдущая версия останется в истории.";return;
            }
            var grants=rights.SelectedIndex switch{1=>MapGrant.Add,2=>MapGrant.Read,_=>MapGrant.Editor};
            if(grants==MapGrant.Editor)
            {
                if(editContent.IsChecked!=true)grants&=~MapGrant.Edit;
                if(move.IsChecked!=true)grants&=~MapGrant.Move;
                if(paint.IsChecked!=true)grants&=~MapGrant.Style;
                if(delete.IsChecked==true)grants|=MapGrant.Delete;
            }
            if(grants.HasFlag(MapGrant.Edit)&&bind?.IsChecked==true)grants|=MapGrant.Bind;
            if(mode==3&&!grants.HasFlag(MapGrant.Editor)){error.Text="Для перестроения выберите редактора.";return;}
            string materials=string.Join("\n",sources.Where(s=>s.flag.IsChecked==true).Select(s=>s.part.Title+"\n"+s.part.Text.Short(8000))).Short(32000);
            string structure=layout.SelectedIndex>0?"\nИспользуй map_set_layout: "+Structures[layout.SelectedIndex-1].Key:"";
            int reading=transport.SelectedIndex==0?access?.SelectedIndex??2:2;
            var folders=reading==1?PathsOf(directories.Text??""):[];
            if(reading==1&&folders.Length is 0 or >32){error.Text="Укажите от 1 до 32 каталогов проекта.";return;}
            var task=new MapTask(engine,prompt+"\nДетализация: "+detail.SelectedItem+structure,
                efforts.SelectedIndex>0?efforts.SelectedItem?.ToString()??"":"",grants,mode==1?Scene.Selected:0,materials,
                instructions.Text??"",Native:transport.SelectedIndex==0,Follow:follow.IsChecked==true,Activity:activity.IsChecked==true,IncludeMap:content.IsChecked==true,DirectTree:TreeRequest()&&directTree.IsChecked==true,Propose:rights.SelectedIndex==3,Materials:[..picked],Budget:limits[budget.SelectedIndex],
                ProjectFolders:folders,MaterialsOnly:reading==2,BindCode:codeLinks.IsChecked==true);
            if(access!=null&&transport.SelectedIndex==0&&mode!=2)
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(ReadingFile)!);
                    File.WriteAllText(ReadingFile,JsonSerializer.Serialize(new Reading(reading,directories.Text??"",task.BindCode)));
                }
                catch(Exception e) when(e is IOException or UnauthorizedAccessException)
                {error.Text="Не удалось сохранить доступ к исходникам для карты.";return;}
            }
            SaveBuildInstructions(task.Instructions);
            LastBuild=prompt;CloseOverlay();
            if(mode==4)
            {
                try{await AnalyzeOnSheet(task);}
                catch(Exception ex){ShowBuildResult(ex.Message,true);}
                return;
            }
            if(mode==2){try{await Separate(task);}catch(Exception ex){ShowBuildResult(ex.Message,true);}return;}
            await RunBuild(task,mode==3);
        }
        input.Focus();
    }
    string InstructionsFile=>Path.Combine(Platform.DataDirectory,"MapInstructions",AnswerMap.KeyFor(DateTime.UnixEpoch,
        PresentationFolder!=""?PresentationFolder:BuildKey)+".txt");
    string LoadBuildInstructions()
    {
        try{return File.Exists(InstructionsFile)?File.ReadAllText(InstructionsFile).Short(6000):"";}
        catch(Exception e) when(e is IOException or UnauthorizedAccessException){return "";}
    }
    void SaveBuildInstructions(string value)
    {
        try{Directory.CreateDirectory(Path.GetDirectoryName(InstructionsFile)!);File.WriteAllText(InstructionsFile,value);}
        catch(Exception e) when(e is IOException or UnauthorizedAccessException){/* Keep this turn usable. */}
    }
    void ShowBuildResult(string text,bool error=false)
    {
        BuildResult=text;Show(activityBox,true);
        buildBar.Children.Clear();
        var row=new WrapPanel();row.Children.Add(Label(text.Short(125),error?"Error":"Brand"));
        if(text.Length>125)row.Children.Add(Tool("Подробнее","Открыть отчёт",()=>{
            if(Blocked)return;
            var form=Sheet("Результат построения");
            form.Children.Add(Label(text,"Ink"));
        }));
        row.Children.Add(Tool("×","Скрыть отчёт",CloseReport));buildBar.Children.Add(row);
    }
    async Task<string> RunOne(MapRun run,MapTask task,bool replace)
    {
        var cancel=run.Stop.Token;
        var service=BuildService!;
        string? reference=Links==null?null:JiraTree.Requested(task.Prompt);
        bool direct=reference!=null&&task.DirectTree&&task.Grants.HasFlag(MapGrant.Edit|MapGrant.Add);
        if(direct)task=task with{Grants=task.Grants|MapGrant.Bind,Native=false,Engine=new("Jira","",false)};
        if(!direct&&task.Grants.HasFlag(MapGrant.Bind)&&Links!=null)
            reference??=JiraTree.Reference(task.Prompt)??BoundIssue(task.Scope);
        JiraTree? snapshot=null;
        async Task<JiraTree> Load(CancellationToken token)
        {
            if(snapshot!=null)return snapshot;
            var reply=await service.Call(new("link-jira-tree",BoardId:BuildKey,Link:new(Key:reference!)),token);
            token.ThrowIfCancellationRequested();
            return snapshot=reply.Link?.Tree??throw new IOException(reply.Error!=""?reply.Error:"Обновите VibeCoder на компьютере для загрузки дерева Jira.");
        }
        if(ActiveCount==1||task.Follow)WatchRun(run,task.Follow);
        int count=0;
        var activity=StartActivity(task,run);
        void Report(string text,bool error=false)
        {
            run.Report=text;
            if(ActiveCount==1)ShowBuildResult(text,error);
        }
        try
        {
            MapState? provisional=task.Propose?Scene.State:null;
            if(replace)
            {
                var old=Scene.State;
                if(old.Protection.Count!=0)throw new IOException("Сначала снимите защиту или создайте отдельную карту.");
                var reset=new MapState{Design=old.Design,Arrangement=old.Arrangement};
                foreach(var child in Scene.Map.Original.Nodes[0].Children)reset.Excluded.Add(child);
                // Keep the original until the first valid mutation, including on auth errors and cancellation.
                reset.Revision=old.Revision;provisional=reset;
            }
            var author=new MapAuthor(run.TaskId.ToString("N"),"",task.Engine.Agent,task.Engine.Model,MapMaterial.Clean(task.Prompt).ReplaceLineEndings(" ").Short(160),"");
            async Task<MapState> Commit(MapEdit edit,CancellationToken token)
            {
                await commitGate.WaitAsync(token);
                try
                {
                    token.ThrowIfCancellationRequested();
                    var basis=task.Propose?provisional!:Scene.State;
                    if(Scene.Saving||basis.Revision!=edit.Expected||inlineName!=null||Scene.Linking||reviewing)
                        throw new IOException("Карта редактируется. Обновите структуру.");
                    if(task.Native&&!task.MaterialsOnly&&Links?.Files==true&&edit.Snapshot is {} updated)
                    {
                        var illustrated=await MapMedia.PrepareTask(Scene.Map.Original,basis,updated,PresentationFolder,task.ProjectFolders??[],service);
                        token.ThrowIfCancellationRequested();
                        if(!task.Propose&&Scene.State.Revision!=basis.Revision)throw new IOException("Карта изменилась во время загрузки изображений.");
                        edit=edit with{Snapshot=illustrated};
                    }
                    if(task.Propose)
                    {
                        provisional=Scene.Map.Original.Apply(basis,edit);
                        run.Plan.Add(MapAudit.Capture(Scene.Map,edit,replace&&run.Plan.Steps.Count==0?run.Before!:basis,provisional));run.PendingReview=true;
                        return provisional;
                    }
                    Scene.RememberPositions();await Scene.Edit(edit);
                    if(Scene.Error!="")throw new IOException(Scene.Error);
                    var operation=MapAudit.Capture(Scene.Map,edit,basis,Scene.State);
                    run.Plan.Add(operation);feed.Add(Scene.State.Revision,operation.Patch);
                    provisional=null;run.LastRevision=Scene.State.Revision;
                    return Scene.State;
                }
                finally{commitGate.Release();}
            }
            MapProjectReader? projectReader=null;
            System.Text.Json.Nodes.JsonNode? projectInfo=null;
            if(task.Native&&!direct&&!task.MaterialsOnly&&Links?.Files==true)
            {
                projectReader=new MapProjectReader(service,task.ProjectFolders??[]);
                projectInfo=await projectReader.Describe(cancel);
                if(task.BindCode&&task.Grants.HasFlag(MapGrant.Edit))task=task with{Grants=task.Grants|MapGrant.Code};
            }
            var dispatcher=run.Dispatcher=new MapCommandSession(BuildKey,Scene.Map,()=>provisional??Scene.State,Commit,task.Grants,task.Scope,Scene.Selection)
            {Project=projectReader,AllowCodeBinding=projectReader!=null&&task.BindCode,Preview=task.Propose,Ask=task.Native?run.Ask:null,Materials=task.Materials??[],Author=author,JiraSource=reference==null?null:Load,IncludeContent=task.IncludeMap,Usage=n=>{run.Usage=n;run.Refresh?.Invoke();},Paused=()=>run.Paused||Scene.Interacting||Scene.Saving,Connection=lost=>{run.Reconnecting=lost;run.Refresh?.Invoke();},
                PendingCorrection=()=>run.Guidance,
                ConfirmedCorrection=note=>{
                    if(run.Guidance.StartsWith(note,StringComparison.Ordinal))run.Guidance=run.Guidance[note.Length..].TrimStart();
                    run.Refresh?.Invoke();
                },
                Guidance=()=>{string value=run.Guidance;run.Guidance="";run.Refresh?.Invoke();return value;},
                Verify=Links==null?null:VerifyBuildBinding,Status=b=>Scene.LinkOf(b.Id)?.Tip??b.Caption};
            dispatcher.Applied+=effect=>{
                if(run.Finished)return;
                if(!task.Propose&&effect.Tool!="map_progress")
                {
                    run.Node=effect.Node;Scene.Pointer(run.Id,run.Node,task.Engine.Agent,run.Slot);
                    if(run==ActiveRun)Scene.Observe(effect);
                }
                if(effect.Tool!="map_progress")count++;
                run.Operations=count;activity(effect);
            };
            if(direct)
            {
                var result=await dispatcher.Execute(new(dispatcher.SessionId,"jira-tree",1,"map_import_jira_tree",new()),cancel);
                if(!result.Success)throw new IOException(result.Error?.Message??"Не удалось построить дерево Jira.");
                if(!Scene.FollowingHeld)Scene.FitMap();
                var rows=snapshot!.Items;var root=rows[0];int subtasks=rows.Length-1-root.Children;
                Report($"{root.Key} · задач {root.Children}, подзадач {subtasks}, внутренних связей {snapshot.Links.Length}. "+
                    $"Закрыто {root.Closed} из {root.Children}. Внешних связей вне дерева: {snapshot.External}. "+
                    "≈ — оценка по статусу. Для родителя без данных Jira показано среднее по его дочерним задачам.");
                return run.Report;
            }
            var map=Scene.Map;
            var topics=Scene.Subtree(task.Scope).Select(i=>new{id=i==task.Scope?"root":Scene.State.AgentKeys.GetValueOrDefault(i)??"n"+i,
                parent=i==task.Scope?null:map.Nodes[i].Parent==task.Scope?"root":Scene.State.AgentKeys.GetValueOrDefault(map.Nodes[i].Parent)??"n"+map.Nodes[i].Parent,
                protection=Scene.State.Guard(map.Nodes,i).ToString(),title=MapMaterial.Clean(map.Nodes[i].Title).Short(180)}).Take(120);
            string context=JsonSerializer.Serialize(new{project=projectInfo,mapId=BuildKey,document=sheetEditor?.Info?.Id,sheet=sheetEditor?.Tabs.FirstOrDefault(t=>t.Id==BuildKey)?.Title,revision=Scene.State.Revision,
                structure=task.IncludeMap&&!replace?topics:null,materials=MapMaterial.Clean(task.Context),jiraTree=reference,
                sources=dispatcher.Materials.Select((s,i)=>new{index=i,s.Kind,s.Title,s.First,length=s.Text.Length,
                    text=s.Text.Short(task.Native?160:Math.Max(128,30000/dispatcher.Materials.Length))})},MapTools.Json);
            if(context.Length>120000)throw new IOException("Сократите объём источников.");
            var spec=new MapBuildSpec(dispatcher.SessionId,BuildKey,task.Prompt,context,dispatcher.Tools.Select(t=>t.Name).ToArray(),task.Instructions,task.Native,task.Budget,BuildChat,
                projectReader==null?"materials":projectReader.Full?"":projectInfo!["folders"]!.ToJsonString(MapTools.Json));
            var report=await MapJobs.StreamBuild(service,new("build-start",Agent:task.Engine.Agent,Model:task.Engine.Model,Effort:task.Effort,
                Direct:task.Engine.Direct,Build:spec,Accept:true,Analysis:sheetEditor?.Tabs.Any(t=>t.Id==BuildKey&&t.Analysis)==true?AnalysisMode.Standard:null),dispatcher,cancel);
            Report((count==0?"Изменений нет. ":$"Готово · операций: {count}. ")+report);
        }
        catch(OperationCanceledException){run.Interrupted=true;Report($"Остановлено · выполнено операций: {count}. Результат сохранён.");}
        catch(Exception ex){run.Failed=true;Report(ex.Message.Short(220),true);}
        return run.Report;
    }
    string? BoundIssue(int node)=>Scene.State.Styles.GetValueOrDefault(node)?.Details?.Bindings?.FirstOrDefault(b=>b.Kind=="jira")?.Target;
    void JiraTreeDialog()
    {
        if(Blocked||Building!=null||!Scene.Writable||Links==null)return;
        var form=Sheet("Дерево задач Jira",450);
        form.Children.Add(Label("Ключ эпика, задачи или ссылка на Jira"));
        var field=Input("Эпик или задача Jira",BoundIssue(Scene.Selected)??BoundIssue(0)??"",1024);
        form.Children.Add(field);
        form.Children.Add(Label("Загрузятся задачи, подзадачи и связи внутри дерева. Существующие узлы с привязками будут обновлены. Остальные темы сохранятся."));
        form.Children.Add(Label("Если в Jira нет процента, ≈ означает оценку по статусу. Ожидание 0%, разработка 50%, ожидание QA 80%, завершено 100%. У родителя — среднее по его задачам."));
        var error=Label("","Error");form.Children.Add(error);
        void Start()
        {
            string? reference=JiraTree.Reference(field.Text??"");
            if(reference==null){error.Text="Укажите ключ или ссылку на задачу.";return;}
            CloseOverlay();_=RunBuild(new(new("Jira","",false),"Построй дерево Jira "+reference));
        }
        form.Children.Add(Tool("Загрузить дерево","Построить или обновить дерево Jira",Start,true));
        field.KeyDown+=(_,e)=>{if(e.Key==Key.Enter){e.Handled=true;Start();}};
        field.Focus();field.SelectAll();
    }
    internal async Task<MapBinding> VerifyBuildBinding(MapBinding b,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if(b.Kind=="code"&&Links!.Files)
        {
            var file=await LinkCall(new("read-file",Text:b.Target));
            return CodeAnchor.Capture(b.Target,file.Live,b.First,b.Last,b.Id);
        }
        if(b.Kind=="map"&&fileList!=null&&(await fileList()).FirstOrDefault(m=>m.Id==b.Target&&m.Id!=BuildKey) is {} map)
            return b with{Label=map.Title};
        if(b.Kind=="jira"&&(await LinkCall(new("link-issues",Link:new(Text:b.Target)))).Link?.Issues?.Any(i=>i.Key==b.Target&&!i.Missing)==true)return b;
        if(b.Git)
        {
            if(b.Kind=="repo"&&(await LinkCall(new("link-repos"))).Link?.Repos?.Any(r=>r.Id==b.Repo)==true)return b;
            if(b.Kind=="commit")
            {
                var commit=await LinkCall(new("link-commit",Link:new(Key:b.Target,Repo:b.Repo)));
                if(commit.Changes!=null)return b with{Label=commit.Live.ReplaceLineEndings(" ").Short(72)};
            }
            if((await LinkCall(new("link-refs",Link:new(Repo:b.Repo)))).Link?.Refs?.Any(r=>r.Name==b.Target&&r.Kind==b.Kind)==true)return b;
        }
        throw new IOException("Объект проекта не подтверждён.");
    }
}
