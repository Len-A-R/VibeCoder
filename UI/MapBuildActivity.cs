using VibeCoder.Runtime;
#if !WINDOWS
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
#endif

namespace VibeCoder;

internal sealed partial class AnswerMapPane
{
    readonly Border activityBox=new(){HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Top,
        Margin=new Thickness(10,9,10,5),CornerRadius=new CornerRadius(11),BorderThickness=new Thickness(1),Padding=new Thickness(7,4,7,4)};
    void InstallActivity(Grid stage)
    {
        activityBox.Background=color("Paper");activityBox.BorderBrush=color("Edge");activityBox.Child=buildBar;
        stage.Children.Insert(stage.Children.Count-1,activityBox);
        Show(activityBox,false);
        CanvasView.SizeChanged+=(_,_)=>activityBox.MaxWidth=Math.Max(180,Math.Min(490,Scene.ViewWidth-34));
        Scene.ManualCamera+=()=>ActiveRun?.Refresh?.Invoke();
    }
    void CloseReport(){buildBar.Children.Clear();Show(activityBox,false);}
    Action<MapEffect> StartActivity(MapTask task,MapRun run)
    {
        run.Paused=false;run.Guidance="";
        Show(activityBox,true);
        bool collapsed=!task.Activity;
        string message="Ожидание первой команды";
        var header=new WrapPanel();
        var caption=Label("","Brand",true);caption.VerticalAlignment=VerticalAlignment.Center;
        var hint=Label("","Ink");var counts=Label("");
        var details=new StackPanel();
        var buttons=new WrapPanel();
        var back=Tool("Вернуться к агенту","Продолжить следование",()=>{
            Scene.FollowAgent(WatchMode.Follow);run.Refresh?.Invoke();
        },true);
        var pause=Tool("Пауза","Приостановить применение команд",run.Pause);
        Button camera=null!;
        string[] labels=["Свободный просмотр","Следовать за агентом","Общий обзор","Текущая ветвь"];
        camera=IconButton("M2 5H16V19H2Z M16 10L22 6V18L16 14Z","Режим наблюдения",()=>{
            ShowActions([..labels.Select((label,i)=>new MapAction(label,()=>{
                Scene.FollowAgent((WatchMode)i);run.Refresh?.Invoke();
            },Checked:(int)Scene.Watch==i&&!Scene.FollowingHeld))],camera,"Режим наблюдения");
        });
        var collapse=Tool("⌃","Свернуть или развернуть активность",()=>{collapsed=!collapsed;run.Refresh?.Invoke();});
        header.Children.Add(collapse);header.Children.Add(caption);header.Children.Add(camera);
        header.Children.Add(Tool("Остановить","Остановить построение",run.Cancel));
        buttons.Children.Add(back);
        buttons.Children.Add(pause);
        buttons.Children.Add(Tool("Дополнить · очередь","Уточнение и очередь",()=>RunInputs(run)));
        details.Children.Add(hint);details.Children.Add(counts);details.Children.Add(buttons);
        run.Panel=new StackPanel();run.Panel.Children.Add(header);run.Panel.Children.Add(details);
        run.Refresh=()=>{
            caption.Text=task.Engine.Agent+(run.Paused?" · Пауза":collapsed?$" · +{run.Nodes}":" · Построение");
            hint.Text=run.Status=run.Reconnecting?"Связь прервана. Переподключение…":run.Paused?"Пауза между командами. Запрос к модели может продолжаться.":message;
            if(run.Question!="")hint.Text=run.Question;
            counts.Text=$"Узлы +{run.Nodes}    Связи +{run.Links}    Привязки +{run.Bindings}"+(run.Guidance!=""?"   ·   Есть уточнение":"");
            if(run.Usage>0)counts.Text+="  ·  "+run.Usage+" ток.";
            if(run.Queue.Items.Length>0)counts.Text+="  ·  Очередь: "+run.Queue.Items.Length;
            pause.Content=run.Paused?"Продолжить":"Пауза";
            collapse.Content=collapsed?"⌄":"⌃";
            Show(details,!collapsed);Show(back,Scene.FollowingHeld||Scene.Watch==WatchMode.Free);
        };
        ShowRuns();run.Refresh();
        return effect=>{
            run.Nodes+=effect.Added;run.Links+=effect.Links;run.Bindings+=effect.Bindings;
            if(effect.Message!="")message=effect.Message;
            else
            {
                string topic=Scene.Valid(effect.Node)?Scene.Map.Nodes[effect.Node].Title.Short(48):"";
                message=effect.Tool switch{
                    "map_add_node" or "map_add_nodes" or "map_add_floating_node"=>"Добавлено · "+topic,
                    "map_add_relation"=>"Добавлена связь · "+topic,
                    "map_move_node" or "map_reorder_node"=>"Перемещено · "+topic,
                    "map_delete_node"=>"Удалена ветвь",
                    "map_set_layout"=>"Изменена структура",
                    _=>topic==""?"Команда выполнена":topic};
            }
            run.Refresh?.Invoke();
        };
    }
}
