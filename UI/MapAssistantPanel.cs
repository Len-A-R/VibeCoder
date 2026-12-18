using VibeCoder.Runtime;
#if WINDOWS
using System.Windows.Automation;
#else
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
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
        if(AskAgent!=null)
        {
            list.Add(new("Раскрыть ветку",()=>AskAboutTopic("expand"),selected));
            list.Add(new("Объяснить узел",()=>AskAboutTopic("explain"),selected));
        }
        if(Analyze!=null&&engineForMap!=null)
        {
            if(list.Count>0)list.Add(SeparatorAction);
            list.Add(new("Найти дополнительные связи",()=>Confirm(engineForMap()),available));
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
                    Automation.Provider=p.Id;
                },Checked:p.Id==current)).ToArray()));
        }
        return list.ToArray();
    }
    void ShowAssistant()
    {
        if(Blocked)return;
        ShowActions(AssistantActions(),assistantButton,"ИИ и диалог");
    }

    void AskAboutTopic(string kind)
    {
        if(Blocked||AskAgent==null||engineForMap==null||Scene.SelectionCount!=1)return;
        var engine=engineForMap();
        var topic=Scene.Current;
        var question=new MapQuestion(kind,topic.Id,Scene.State.Revision);
        bool expand=kind=="expand";
        string title=expand?"Раскрыть ветку":"Объяснить узел";
        var panel=Sheet(title);
        panel.Children.Add(Label(topic.Title.Short(200),"Ink",true));
        panel.Children.Add(Label(engine.Caption,"Brand"));
        panel.Children.Add(Label("Агент получит заголовки предков, выбранного узла и его подветвей. Отдельный запрос расходует токены."));
        var status=Label("","Error");panel.Children.Add(status);
        var actions=new WrapPanel();
        actions.Children.Add(Tool("Отмена","Закрыть без запроса",CloseOverlay));
        actions.Children.Add(Tool("Запросить","Запросить ответ агента",()=>_=Run(),true));
        panel.Children.Add(actions);
        bool Current()=>Scene.State.Revision==question.Revision&&Scene.Selected==topic.Id&&engineForMap()==engine;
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
