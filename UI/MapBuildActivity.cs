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
    Action? refreshWatch;
    bool buildPaused;
    string guidance="";
    internal void PauseBuild()
    {
        buildPaused=!buildPaused;
        refreshWatch?.Invoke();
    }
    void InstallActivity(Grid stage)
    {
        activityBox.Background=color("Paper");activityBox.BorderBrush=color("Edge");activityBox.Child=buildBar;
        stage.Children.Insert(stage.Children.Count-1,activityBox);
        Show(activityBox,false);
        CanvasView.SizeChanged+=(_,_)=>activityBox.MaxWidth=Math.Max(180,Math.Min(490,Scene.ViewWidth-34));
        Scene.ManualCamera+=()=>refreshWatch?.Invoke();
    }
    void CloseReport(){buildBar.Children.Clear();Show(activityBox,false);}
    Action<MapEffect> StartActivity(MapTask task)
    {
        buildPaused=false;guidance="";
        Show(activityBox,true);buildBar.Children.Clear();
        int nodes=0,relations=0,bindings=0;
        bool collapsed=!task.Activity;
        string message="Ожидание первой команды";
        var header=new WrapPanel();
        var caption=Label("","Brand",true);caption.VerticalAlignment=VerticalAlignment.Center;
        var hint=Label("","Ink");var counts=Label("");
        var details=new StackPanel();
        var buttons=new WrapPanel();
        var back=Tool("Вернуться к агенту","Продолжить следование",()=>{
            Scene.FollowAgent(WatchMode.Follow);refreshWatch?.Invoke();
        },true);
        var pause=Tool("Пауза","Приостановить применение команд",PauseBuild);
        Button camera=null!;
        string[] labels=["Свободный просмотр","Следовать за агентом","Общий обзор","Текущая ветвь"];
        camera=IconButton("M2 5H16V19H2Z M16 10L22 6V18L16 14Z","Режим наблюдения",()=>{
            ShowActions([..labels.Select((label,i)=>new MapAction(label,()=>{
                Scene.FollowAgent((WatchMode)i);refreshWatch?.Invoke();
            },Checked:(int)Scene.Watch==i&&!Scene.FollowingHeld))],camera,"Режим наблюдения");
        });
        var collapse=Tool("⌃","Свернуть или развернуть активность",()=>{collapsed=!collapsed;refreshWatch?.Invoke();});
        header.Children.Add(collapse);header.Children.Add(caption);header.Children.Add(camera);
        header.Children.Add(Tool("Остановить","Остановить построение",StopBuild));
        buttons.Children.Add(back);
        buttons.Children.Add(pause);
        if(task.Native)buttons.Children.Add(Tool("Дополнить","Передать уточнение при следующем вызове",()=>{
            if(Blocked)return;
            var form=Sheet("Уточнить задачу",420);
            form.Children.Add(Label("Уточнение поступит агенту с результатом следующего вызова инструмента."));
            var input=Input("Уточнение",guidance,1600);input.AcceptsReturn=true;input.Height=84;
            form.Children.Add(input);
            form.Children.Add(Tool("Добавить","Отправить со следующим результатом",()=>{
                guidance=input.Text?.Trim()??"";CloseOverlay();refreshWatch?.Invoke();
            },true));input.Focus();
        }));
        details.Children.Add(hint);details.Children.Add(counts);details.Children.Add(buttons);
        buildBar.Children.Add(header);buildBar.Children.Add(details);
        refreshWatch=()=>{
            caption.Text=task.Engine.Agent+(buildPaused?" · Пауза":collapsed?$" · +{nodes}":" · Построение");
            hint.Text=buildPaused?"Пауза между командами. Запрос к модели может продолжаться.":message;
            counts.Text=$"Узлы +{nodes}    Связи +{relations}    Привязки +{bindings}"+(guidance!=""?"   ·   Есть уточнение":"");
            pause.Content=buildPaused?"Продолжить":"Пауза";
            collapse.Content=collapsed?"⌄":"⌃";
            Show(details,!collapsed);Show(back,Scene.FollowingHeld||Scene.Watch==WatchMode.Free);
        };
        refreshWatch();
        return effect=>{
            nodes+=effect.Added;relations+=effect.Links;bindings+=effect.Bindings;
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
            refreshWatch?.Invoke();
        };
    }
}
