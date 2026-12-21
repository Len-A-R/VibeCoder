using VibeCoder.Runtime;
#if WINDOWS
using System.Windows.Automation;
using System.Windows.Input;
#else
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
#endif

namespace VibeCoder;

internal sealed partial class AnswerMapPane
{
    internal BoardAgent[] Providers=[];
    Func<MapEngine>? engineForMap;
    internal Func<MapEngine,MapQuestion,CancellationToken,Task<MapResponse>>? AskAgent;
    CancellationTokenSource? activeQuestion;
    Button? assistantButton;
    internal MapAction[] AssistantActions()
    {
        bool available=autoAnalysis==null&&!updating;
        bool selected=available&&Scene.SelectionCount==1&&!Scene.Mixed&&Scene.EdgeSelection==null&&Scene.SelectedArt==null;
        var list=new List<MapAction>();
        if(BuildService!=null&&Scene.Writable)
        {
            if(Building!=null)
            {
                list.Add(new("Подключить ещё агента…",()=>BuildSetup("Дополнительный агент"),ActiveCount<4));
                foreach(var work in runs.Where(r=>!r.Finished))
                    list.Add(new(work.Caption+" · "+work.TaskSpec.Prompt.Short(34),Children:[
                        new("Следовать",()=>FollowRun(work)),new("Уточнить или добавить в очередь",()=>RunInputs(work)),
                        new(work.Paused?"Продолжить":"Пауза",work.Pause),new("Остановить",work.Cancel)]));
                list.Add(new("Остановить всех",()=>{foreach(var r in runs.Where(r=>!r.Finished).ToArray())r.Cancel();}));
                return list.ToArray();
            }
            foreach(var prior in runs.Where(r=>r.Finished&&!r.PendingReview&&(r.Interrupted||r.Failed||r.Dispatcher?.FailedCommand!=null)).TakeLast(4))
                list.Add(new("Результат задачи · "+prior.Caption+" · "+prior.TaskSpec.Prompt.Short(32),()=>ResultOptions(prior)));
            foreach(var run in runs.Where(r=>r.PendingReview))
                list.Add(new("Предложения · "+run.TaskSpec.Engine.Agent+" · "+run.TaskSpec.Prompt.Short(30),()=>ReviewWork(run)));
            list.Add(new("История действий…",()=>_=ActivityHistory()));
            if(Links!=null)list.Add(new("Дерево задач Jira…",JiraTreeDialog,available));
            list.Add(new("Построить карту по описанию…",()=>BuildSetup(),available));
            list.Add(new("Продолжить построение…",()=>BuildSetup("Продолжить построение",LastBuild),available));
            list.Add(new("Перестроить выделенную ветвь…",()=>BuildSetup("Перестроить ветвь","Перестрой выбранную ветвь. ",true),selected));
            foreach(string task in new[]{"Детализировать","Объяснить","Упростить","Найти зависимости","Найти проблемные места"})
                list.Add(new(task,()=>BuildSetup(task,task+" выбранную тему. ",true),selected));
            list.Add(new("Выполнить свой запрос…",()=>BuildSetup("Свой запрос"),available));
            list.Add(SeparatorAction);
        }
        if(AskAgent!=null)
        {
            list.Add(new("Раскрыть ветку",()=>AskAboutTopic("expand"),selected));
            list.Add(new("Объяснить узел",()=>AskAboutTopic("explain"),selected));
        }
        if(Analyze!=null&&engineForMap!=null)
        {
            if(list.Count>0)list.Add(SeparatorAction);
            list.Add(new("Найти дополнительные связи",()=>Confirm(EngineNow()),available));
            list.Add(new("Автопоиск связей",ToggleAutoLinks,Checked:Automation.AutoLinks!=null));
        }
        if(fetchUpdates!=null)
        {
            if(list.Count>0)list.Add(SeparatorAction);
            list.Add(new("Обновить из диалога…",()=>_=CheckUpdates(false)));
            list.Add(new("Добавлять новые ответы",ToggleAutoUpdates,Checked:Automation.AutoUpdates));
        }
        if(Providers.Length>1)
        {
            list.Add(SeparatorAction);
            string current=Providers.FirstOrDefault(p=>p.Id==Automation.Provider)?.Id??Providers[0].Id;
            list.Add(new("Агент карты",Children:Providers.DistinctBy(p=>p.Engine).Select(p=>
                new MapAction(p.Engine.Caption,()=>{
                    if(Automation.AutoLinks!=null)ToggleAutoLinks();
                    Automation.Provider=p.Id;Automation.Engine=null;
                },Checked:p.Id==current)).ToArray()));
        }
        return list.ToArray();
    }
    internal Func<MapEngine,CancellationToken,Task<ModelInfo[]>>? ListModels;
    // The agent and model that map requests use: the choice made here, or those of the dialog.
    internal MapEngine EngineNow()=>Automation.Engine is {} chosen&&MapEngine.ValidModel(chosen.Model)?chosen:engineForMap!();
    void ChooseEngine(MapEngine? engine)
    {
        Automation.Engine=engine==engineForMap!()?null:engine;
        // Automatic search was confirmed for another model. It has to be switched on again.
        if(Automation.AutoLinks is {} auto&&auto!=EngineNow())ToggleAutoLinks();
    }
    // The caption of the agent doubles as a quick switch of the agent, its connection and its model.
    internal StackPanel EngineChoice(Action<MapEngine> changed)
    {
        var box=new StackPanel();
        var list=new StackPanel();
        int turn=0;
        Button head=null!;
        head=Tool("","Выбрать агента и модель для запросов карты",()=>{
            if(list.Children.Count>0){turn++;list.Children.Clear();}
            else _=Load();
        });
        head.HorizontalAlignment=HorizontalAlignment.Left;head.Foreground=color("Brand");
        void Caption(){head.Content=EngineNow().Caption+"  ▾";}
        Caption();
        box.Children.Add(head);
        box.Children.Add(new ScrollViewer{Content=list,MaxHeight=260,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled});
        void Pick(MapEngine? engine,bool models)
        {
            turn++;ChooseEngine(engine);list.Children.Clear();Caption();changed(EngineNow());
            // After another agent is picked its models are offered at once.
            if(models)_=Load();
        }
        void Row(string title,bool current,Action run)
        {
            var row=Tool((current?"✓  ":"     ")+title,title,run);
            row.HorizontalAlignment=HorizontalAlignment.Stretch;row.HorizontalContentAlignment=HorizontalAlignment.Left;
            list.Children.Add(row);
        }
        async Task Load()
        {
            int mine=++turn;
            list.Children.Clear();
            var dialog=engineForMap!();
            var now=EngineNow();
            list.Children.Add(Label("Загрузка моделей "+now.Agent+"…"));
            ModelInfo[] models=[];
            string problem="";
            try{if(ListModels!=null)models=await ListModels(now,default);}
            catch(Exception ex) when(ex is IOException or InvalidOperationException or OperationCanceledException or
                System.Net.Http.HttpRequestException or System.ComponentModel.Win32Exception){problem=ex.Message.Short(200);}
            if(mine!=turn)return;
            list.Children.Clear();
            Row("Как в диалоге  ·  "+dialog.Caption,now==dialog,()=>Pick(null,false));
            list.Children.Add(Label("Модель  ·  "+now.Agent+" "+(now.Direct?"API":"CLI")));
            var ids=models.Where(m=>MapEngine.ValidModel(m.Id)).DistinctBy(m=>m.Id).Take(60).ToList();
            if(now.Model!=""&&ids.All(m=>m.Id!=now.Model))ids.Insert(0,new(now.Model,now.Model,[],""));
            Row("Авто",now.Model=="",()=>Pick(now with{Model=""},false));
            foreach(var model in ids)
                Row(model.Name==model.Id||model.Name==""?model.Id:model.Name+"  ·  "+model.Id,now.Model==model.Id,()=>Pick(now with{Model=model.Id},false));
            if(problem!="")list.Children.Add(Label("Список моделей недоступен: "+problem,"Error"));
            list.Children.Add(Label("Другая модель: введите идентификатор и нажмите Enter"));
            var custom=Input("Идентификатор другой модели","",100);
            custom.KeyDown+=(_,e)=>{
                if(e.Key!=Key.Enter)return;
                e.Handled=true;
                string id=custom.Text?.Trim()??"";
                if(id!=""&&MapEngine.ValidModel(id))Pick(now with{Model=id},false);
            };
            list.Children.Add(custom);
            list.Children.Add(Label("Агент"));
            foreach(string agent in Protocol.Agents)
                foreach(bool direct in new[]{false,true})
                {
                    bool same=now.Agent==agent&&now.Direct==direct;
                    // The dialog keeps its own model. Another agent starts with its default one.
                    var other=dialog.Agent==agent&&dialog.Direct==direct?dialog:new MapEngine(agent,"",direct);
                    Row(agent+"  ·  "+(direct?"API":"CLI"),same,()=>{if(!same)Pick(other,true);});
                }
            list.Children.Add(Label("Фрагменты карты получит выбранный агент. Для CLI нужен установленный клиент, для API — ключ в настройках."));
        }
        return box;
    }
    void ShowAssistant()
    {
        if(Blocked)return;
        ShowActions(AssistantActions(),assistantButton,"ИИ и диалог");
    }

    void AskAboutTopic(string kind)
    {
        if(Blocked||AskAgent==null||engineForMap==null||Scene.SelectionCount!=1)return;
        var engine=EngineNow();
        var topic=Scene.Current;
        var question=new MapQuestion(kind,topic.Id,Scene.State.Revision);
        bool expand=kind=="expand";
        string title=expand?"Раскрыть ветку":"Объяснить узел";
        var panel=Sheet(title);
        panel.Children.Add(Label(topic.Title.Short(200),"Ink",true));
        panel.Children.Add(EngineChoice(chosen=>engine=chosen));
        panel.Children.Add(Label("Агент получит заголовки предков, выбранного узла и его подветвей. Отдельный запрос расходует токены."));
        var status=Label("","Error");panel.Children.Add(status);
        var actions=new WrapPanel();
        actions.Children.Add(Tool("Отмена","Закрыть без запроса",CloseOverlay));
        actions.Children.Add(Tool("Запросить","Запросить ответ агента",()=>_=Run(),true));
        panel.Children.Add(actions);
        bool Current()=>Scene.State.Revision==question.Revision&&Scene.Selected==topic.Id&&EngineNow()==engine;
        async Task Run()
        {
            if(activeQuestion!=null)return;
            if(!Current()){status.Text="Карта или модель изменилась. Выберите тему заново.";return;}
            var owner=overlay;
            using var cancel=activeQuestion=new();
            actions.Children.Clear();
            actions.Children.Add(Tool("Остановить","Остановить запрос",CloseOverlay));
            panel.Children.Add(new ProgressBar{IsIndeterminate=true,Height=3,Margin=new Thickness(4)});
            try
            {
                var response=await AskAgent(engine,question,cancel.Token);
                if(cancel.IsCancellationRequested||owner!=overlay)return;
                if(!Current())throw new IOException("Карта или модель изменилась. Повторите запрос.");
                var result=Sheet(expand?"Предложенные подтемы":"Объяснение узла",540);
                result.Children.Add(Label(topic.Title.Short(150),"Brand",true));
                var error=Label("","Error");
                async Task Save(MapEdit edit)
                {
                    if(!Current()){error.Text="Карта изменилась. Повторите запрос.";return;}
                    await CommitEdit(edit,error);
                }
                if(expand)
                {
                    if(response.Ideas.Length==0){result.Children.Add(Label("Агент не предложил новых подтем."));return;}
                    var rows=new List<(CheckBox Box,MapIdea Idea)>();
                    foreach(var idea in response.Ideas)
                    {
                        var content=new StackPanel();
                        content.Children.Add(Label(idea.Title,"Ink",true));
                        foreach(string sub in idea.Children)content.Children.Add(Label("   •  "+sub));
                        var pick=new CheckBox{IsChecked=true,Content=content,Margin=new Thickness(3,3,3,6),
                            HorizontalContentAlignment=HorizontalAlignment.Stretch};
                        AutomationProperties.SetName(pick,idea.Title);
                        rows.Add((pick,idea));result.Children.Add(pick);
                    }
                    result.Children.Add(error);
                    result.Children.Add(Tool("Добавить выбранные","Добавить выбранные подтемы",()=>{
                        var ideas=rows.Where(r=>r.Box.IsChecked==true).Select(r=>r.Idea).ToArray();
                        if(ideas.Length==0){error.Text="Отметьте хотя бы одну подтему.";return;}
                        _=Save(MapAnalysis.Expand(topic.Id,ideas));
                    },true));
                }
                else
                {
                    string text=response.Explanation;
                    result.Children.Add(excerpt(new MapNode(0,-1,0,0,0,0,text,text){SourceIndex=-1}));
                    result.Children.Add(error);
                    result.Children.Add(Tool("Добавить к комментарию","Сохранить объяснение в узле",()=>{
                        var style=Scene.State.Styles.GetValueOrDefault(topic.Id)??new();
                        var note=style.Comment.Length==0?text:style.Comment+"\n\n"+text;
                        if(note.Length>4000){error.Text="В комментарии недостаточно места для объяснения.";return;}
                        _=Save(new("style",topic.Id,Style:style with{Comment=note}));
                    },true));
                }
            }
            catch(Exception e)
            {
                if(cancel.IsCancellationRequested||owner!=overlay)return;
                panel.Children.RemoveAt(panel.Children.Count-1);
                status.Text=e.Message.Short(240);actions.Children.Clear();
                actions.Children.Add(Tool("Повторить","Повторить запрос",()=>_=Run()));
            }
            finally{activeQuestion=null;}
        }
    }
}
