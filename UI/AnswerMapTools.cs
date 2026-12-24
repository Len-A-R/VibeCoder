using VibeCoder.Runtime;
#if WINDOWS
using System.Windows.Automation;
#else
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
#endif

namespace VibeCoder;

internal sealed partial class AnswerMapPane
{
    bool reviewing,accepting;
    CancellationTokenSource? activeAnalysis;
    internal Func<MapEngine,CancellationToken,Task<MapSuggestion[]>>? Analyze {get;set;}
    internal void Configure(Func<MapSource[]>? sources,Action<MapSource[]>? open,Func<MapEngine> engine,
        Func<MapEngine,CancellationToken,Task<MapSuggestion[]>>? analyze,
        Func<MapEngine,MapQuestion,CancellationToken,Task<MapResponse>>? ask=null,AssistantSession? session=null)
    {
        if(session!=null)Automation=session;
        Analyze=analyze;AskAgent=ask;engineForMap=engine;
        if(sources!=null&&open!=null)
        {
            var choose=IconButton("M3 3H21V15H10L5 20V15H3Z M7 7H17M7 11H14","Выбрать ответы для общей карты",()=>{
                if(!Blocked)PickAnswers(sources(),open);
            });
            bar.Children.Add(choose);
        }
        if(Scene.Writable&&(Analyze!=null||fetchUpdates!=null||BuildService!=null))
            bar.Children.Add(assistantButton=IconButton("M10 3Q10 10 2 12Q10 13 10 21Q11 13 19 12Q11 10 10 3Z M19 2V8M16 5H22","ИИ и обновление карты",ShowAssistant,true));
        Scene.Changed+=RevisionForSearch;
#if WINDOWS
        Loaded+=(_,_)=>StartWatch();
        Unloaded+=(_,_)=>StopWatch();
#else
        AttachedToVisualTree+=(_,_)=>StartWatch();
        DetachedFromVisualTree+=(_,_)=>StopWatch();
#endif
    }

    void PickAnswers(MapSource[] options,Action<MapSource[]> open)
    {
        if(Scene.Linking)Scene.ToggleLink();
        var selected=Scene.Map.Sources.Select(s=>s.Key).ToHashSet();
        var sheet=new Grid{Background=color("Paper"),Margin=new Thickness(9,8,9,8)};
        sheet.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        sheet.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});
        sheet.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        var list=new StackPanel();
        var scroll=new ScrollViewer{Content=list,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
        var heading=Label("Ответы этого диалога","Ink",true);
        sheet.Children.Add(heading);SetRow(scroll,1);sheet.Children.Add(scroll);
        var actions=new WrapPanel{Margin=new Thickness(0,6,0,0)};
        void Close(){Children.Remove(sheet);bar.IsEnabled=true;CanvasView.IsEnabled=true;}
        var show=Tool("Открыть карту","Открыть карту выбранных ответов",()=>{
            var result=options.Where(s=>selected.Contains(s.Key)).ToArray();
            if(result.Length is <1 or >AnswerMap.SourceLimit)return;
            Close();open(result);
        },true);
        void Count()
        {
            heading.Text=$"Ответы диалога   ·   {selected.Count} из {AnswerMap.SourceLimit}";
            show.IsEnabled=selected.Count is >0 and <=AnswerMap.SourceLimit;
        }
        foreach(var answer in options.Reverse())
        {
            var check=new CheckBox{IsChecked=selected.Contains(answer.Key),Content=Label(answer.Caption,"Ink"),
                HorizontalContentAlignment=HorizontalAlignment.Stretch,Margin=new Thickness(3,5,4,5),MinHeight=36};
            AutomationProperties.SetName(check,answer.Caption);
            check.Click+=(_,_)=>{if(check.IsChecked==true)selected.Add(answer.Key);else selected.Remove(answer.Key);Count();};
            list.Children.Add(check);
        }
        if(options.Length<2)list.Children.Add(Label("Когда агент ответит ещё раз, здесь можно будет объединить ответы."));
        Count();
        actions.Children.Add(show);
        actions.Children.Add(Tool("Отмена","Закрыть выбор ответов",Close));
        SetRow(actions,2);sheet.Children.Add(actions);
        bar.IsEnabled=false;CanvasView.IsEnabled=false;
        SetRow(sheet,1);Children.Add(sheet);
    }

    void Done()
    {
        if(accepting)return;
        activeAnalysis?.Cancel();
        reviewing=false;detailState=null;
        if(previewing){previewing=false;Scene.Preview(null);}
        Refresh();
    }

    void Confirm(MapEngine engine)
    {
        if(Scene.Linking)Scene.ToggleLink();
        reviewing=true;
        contextItems.Children.Clear();
        contextItems.Children.Add(Label("Поиск связей","Ink",true));
        contextItems.Children.Add(EngineChoice(chosen=>engine=chosen));
        contextItems.Children.Add(Label($"Агент получит фрагменты {Scene.Map.Nodes.Count-1} узлов и номера существующих связей. "+
            "Отдельный запрос расходует токены. Вы сами выбираете, какие связи сохранить."));
        var actions=new WrapPanel();
        actions.Children.Add(Tool("Начать анализ","Начать анализ",()=>_=RunAnalysis(engine),true));
        actions.Children.Add(Tool("Отмена","Отменить анализ",Done));
        contextItems.Children.Add(actions);
    }

    bool previewing;
    async Task RunAnalysis(MapEngine engine)
    {
        if(Analyze==null||activeAnalysis!=null)return;
        int revision=Scene.State.Revision;
        using var cancel=activeAnalysis=new();
        contextItems.Children.Clear();
        contextItems.Children.Add(Label(engine.Agent+" ищет связи…","Brand",true));
        contextItems.Children.Add(new ProgressBar{IsIndeterminate=true,Height=3,Margin=new Thickness(4,5,4,7)});
        contextItems.Children.Add(Tool("Остановить","Остановить анализ",Done));
        try
        {
            var results=await Analyze(engine,cancel.Token);
            if(!cancel.IsCancellationRequested)
            {
                if(Scene.State.Revision!=revision||engineForMap==null||EngineNow()!=engine)Message("Карта или модель изменилась. Повторите анализ.",true);
                else if(results.Length==0)Message("Новых связей не найдено.");
                else Review(results,0);
            }
        }
        catch(Exception ex)
        {
            if(!cancel.IsCancellationRequested)Message(ex.Message.Short(250),true);
        }
        finally
        {
            activeAnalysis=null;
            if(cancel.IsCancellationRequested&&reviewing)Done();
        }
    }

    void Message(string text,bool error=false)
    {
        contextItems.Children.Clear();
        contextItems.Children.Add(Label(text,error?"Error":"Ink"));
        contextItems.Children.Add(Tool("Закрыть","Закрыть результат анализа",Done));
    }

    internal void Review(MapSuggestion[] results,int index,int? expected=null)
    {
        int revision=Scene.State.Revision;
        if(expected!=null&&expected!=revision){Done();return;}
        if(index==results.Length){Done();return;}
        var item=results[index];
        reviewing=true;previewing=true;
        Scene.Preview(new(item.From,item.To,item.Label));
        contextItems.Children.Clear();
        string Name(int id)
        {
            var node=Scene.Map.Nodes[id];
            return (node.SourceIndex>=0&&Scene.Map.Sources.Length>1?"№"+(node.SourceIndex+1)+" · ":"")+node.Title.Short(52);
        }
        contextItems.Children.Add(Label($"Предложение ИИ   {index+1} / {results.Length}   ·   "+item.Label,"Brand",true));
        contextItems.Children.Add(Label(Name(item.From)+"  →  "+Name(item.To),"Ink",true));
        contextItems.Children.Add(Label(item.Reason));
        var actions=new WrapPanel();
        async Task Accept(bool all)
        {
            if(accepting||Scene.Saving||!Scene.Writable)return;
            if(Scene.State.Revision!=revision){Message("Карта изменилась. Запустите поиск повторно.",true);return;}
            accepting=true;actions.IsEnabled=false;
            try
            {
                if(all)
                {
                    var links=results.Skip(index).Select(r=>new MapLink(r.From,r.To,r.Label)).ToArray();
                    await Scene.Edit(new("accept-all",ProposedLinks:links));
                }
                else await Scene.Edit(new("accept",item.From,item.To,item.Label));
            }
            finally{accepting=false;actions.IsEnabled=true;}
            if(Scene.Error!=""){contextItems.Children.Add(Label(Scene.Error,"Error"));return;}
            if(all)Done();else Review(results,index+1);
        }
        actions.Children.Add(Tool("Принять","Принять предложенную связь",()=>_=Accept(false),true));
        actions.Children.Add(Tool("Принять всё","Принять текущую и все оставшиеся связи",()=>_=Accept(true),true));
        actions.Children.Add(Tool("Пропустить","Отклонить предложенную связь",()=>Review(results,index+1,revision)));
        actions.Children.Add(Tool("Завершить","Завершить просмотр предложений",Done));
        contextItems.Children.Add(actions);
    }
}
