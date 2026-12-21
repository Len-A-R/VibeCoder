using System.Collections.Immutable;
#if WINDOWS
using System.Windows.Input;
#else
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using Avalonia.Interactivity;
#endif

namespace VibeCoder;

// A draft belongs to this editor and revision only. Commit all changes in one map edit.
internal sealed class ScenarioDraft(AnswerMapScene scene)
{
    internal int Revision {get;private set;}=scene.State.Revision;
    internal MapScenarios Data {get;private set;}=scene.State.Scenarios;
    internal int Current,Index;
    internal bool Dirty {get;private set;}
    internal MapScenario? Scenario=>Data.Items.IsEmpty?null:Data.Items[Current];
    internal MapCue? Step=>Scenario is {Steps.Length:>0} script?script.Steps[Index]:null;
    internal int Resolve(MapCue cue)=>Data.Resolve(cue) is int id&&scene.Valid(id)?id:-1;
    internal void Create()
    {
        int n=Data.Items.Length+1;
        while(Data.Items.Any(item=>item.Name=="Сценарий "+n))n++;
        Current=Data.Items.Length;Index=0;
        Data=Data with{Items=Data.Items.Add(new(Guid.NewGuid(),"Сценарий "+n,[]))};Dirty=true;
    }
    internal void Remove()
    {
        Data=Data with{Items=Data.Items.RemoveAt(Current)};
        Current=Math.Max(0,Current-1);Index=0;Dirty=true;
    }
    internal void Update(MapScenario script)
    {
        Data=Data with{Items=Data.Items.SetItem(Current,script)};Dirty=true;
    }
    internal void Edit(MapCue cue)=>Update(Scenario! with{Steps=Scenario.Steps.SetItem(Index,cue)});
    Guid Key(int node)
    {
        foreach(var pair in Data.Targets)if(pair.Value==node)return pair.Key;
        var key=Guid.NewGuid();Data=Data with{Targets=Data.Targets.Add(key,node)};return key;
    }
    internal void Retarget(int node)=>Edit(Step! with{Target=Key(node),Camera=null});
    internal void Add(IEnumerable<int> nodes)
    {
        if(Scenario==null)Create();
        int at=Scenario!.Steps.IsEmpty?0:Index+1;
        var steps=nodes.Select(node=>new MapCue(Guid.NewGuid(),Key(node),Mode:(MapDelivery)Math.Clamp(scene.Options.Mode,0,2))).ToArray();
        Update(Scenario with{Steps=Scenario.Steps.InsertRange(at,steps)});Index=at;
    }
    internal void Duplicate()
    {
        var copy=Step! with{Id=Guid.NewGuid()};
        Update(Scenario! with{Steps=Scenario.Steps.Insert(Index+1,copy)});Index++;
    }
    internal void Delete()
    {
        Update(Scenario! with{Steps=Scenario.Steps.RemoveAt(Index)});
        Index=Math.Clamp(Index,0,Math.Max(0,Scenario!.Steps.Length-1));
    }
    internal void Move(int from,int to)
    {
        var steps=Scenario!.Steps;
        if(from==to||(uint)from>=steps.Length||(uint)to>=steps.Length)return;
        Update(Scenario with{Steps=steps.RemoveAt(from).Insert(to,steps[from])});
        Index=to;
    }
    internal async Task<bool> Save()
    {
        if(!scene.Writable||Revision!=scene.State.Revision||scene.Saving)return false;
        if(!Dirty)return true;
        await scene.Edit(new("scenarios",Scenarios:Data.Prune()));
        if(scene.Error!=""||scene.State.Revision==Revision)return false;
        Data=scene.State.Scenarios;Revision=scene.State.Revision;Dirty=false;return true;
    }
}

internal sealed partial class AnswerMapScene
{
    internal MapShot? Framing(int node)
    {
        if(!centers.TryGetValue(node,out var p))return null;
        var view=Destination;
        return new(view.X-(float)p.X,view.Y-(float)p.Y,view.Zoom);
    }
    internal void ShowFraming(int node,MapShot? shot)
    {
        FindNode(node);
        if(shot!=null&&centers.TryGetValue(node,out var p))
            Travel(new((float)p.X+shot.X,(float)p.Y+shot.Y,shot.Zoom),node);
    }
}

internal sealed partial class AnswerMapPane
{
    internal ScenarioDraft? Draft;
    internal void OpenScenarios()
    {
        if(Blocked||!Scene.Writable)return;
        if(Draft==null||!Draft.Dirty&&Draft.Revision!=Scene.State.Revision)Draft=new(Scene);
        if(Draft.Scenario==null&&!Draft.Dirty)Draft.Create();
        OpenInspector(2);
    }
    void ScenarioPanel()
    {
        var draft=Draft!;
        var panel=new Grid();
        panel.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        panel.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});
        panel.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        void Close(){HideView();CanvasView.Focus();}
        panel.Children.Add(Columns((Label("Сценарии презентации","Ink",true),1),
            (IconButton("M5 5L19 19 M19 5L5 19","Скрыть редактор сценариев",Close),0)));
        var form=new StackPanel();
        var scroll=new ScrollViewer{Content=form,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
        SetRow(scroll,1);panel.Children.Add(scroll);
        var bottom=new StackPanel();
        SetRow(bottom,2);panel.Children.Add(bottom);
        inspector!.Child=panel;
        void RefreshDraft()=>ScenarioPanel();
        Button Op(string name,string hint,Action run,bool active=false)
        {
            var b=Tool(name,hint,()=>{if(!Blocked){run();RefreshDraft();}},active);
            b.HorizontalAlignment=HorizontalAlignment.Stretch;return b;
        }
        var status=Label("","Error");
        var save=Tool("Сохранить","Сохранить сценарии",()=>_=Save(),true);
        async Task Save()
        {
            if(Blocked)return;
            panel.IsEnabled=false;
            try
            {
                if(await draft.Save()){if(inspector!=null&&inspectorTab==2)RefreshDraft();}
                else status.Text=Scene.Error!=""?Scene.Error:"Карта изменилась. Сбросьте черновик и проверьте актуальные узлы.";
            }
            finally{panel.IsEnabled=true;}
        }
        Button reset=Tool("Сбросить","Отменить несохранённые изменения",()=>{
            if(Blocked)return;
            Draft=new(Scene);ScenarioPanel();
        });
        if(draft.Revision!=Scene.State.Revision)
        {
            status.Text="Карта изменилась. Сбросьте черновик для загрузки новой версии.";
            form.IsEnabled=save.IsEnabled=false;
        }
        status.Margin=new Thickness(2);
        bottom.Children.Add(status);
        bottom.Children.Add(Columns((save,1),(reset,1)));
        var add=Op("＋","Создать сценарий",draft.Create);
        if(draft.Scenario is not {} script)
        {
            form.Children.Add(Label("Сценариев нет. Создайте новый или сохраните удаление."));
            form.Children.Add(add);return;
        }
        var choose=SelectValue("Сценарий",draft.Data.Items.Select(s=>s.Name).ToArray(),draft.Current,i=>{
            draft.Current=i;draft.Index=0;RefreshDraft();
        });
        form.Children.Add(Columns((choose,1),(add,0),(Op("−","Удалить сценарий из черновика",draft.Remove),0)));
        var name=Input("Название сценария",script.Name,100);
        name.TextChanged+=(_,_)=>draft.Update(draft.Scenario! with{Name=name.Text??""});
        form.Children.Add(name);
        string Caption(MapCue cue)
        {
            int id=draft.Resolve(cue);
            return (cue.Enabled?"":"○  ")+(id<0?"⚠  Узел удалён":cue.Title!=""?cue.Title:Scene.Map.Nodes[id].Title);
        }
        string Line(int i,MapCue cue)=>$"⠿   {i+1:00}    {Caption(cue).Short(32)}";
        var lines=new System.Collections.ObjectModel.ObservableCollection<string>(script.Steps.Select((c,i)=>Line(i,c)));
        var list=new ListBox{Height=150,Margin=new Thickness(2),FontSize=13,Background=Brushes.Transparent,
            BorderThickness=new Thickness(0),Foreground=color("Ink"),ItemsSource=lines,
            SelectedIndex=draft.Step==null?-1:draft.Index};
#if WINDOWS
        var itemStyle=new Style(typeof(ListBoxItem));
        itemStyle.Setters.Add(new Setter(Control.PaddingProperty,new Thickness(6,5,4,5)));
        itemStyle.Setters.Add(new Setter(Control.ForegroundProperty,color("Ink")));
        list.ItemContainerStyle=itemStyle;
#endif
        form.Children.Add(new Border{Child=list,Background=color("Paper"),BorderBrush=color("Edge"),
            BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(8),Padding=new Thickness(2),Margin=new Thickness(2,3,2,6)});
        var fields=new StackPanel();
        var commands=new WrapPanel();
        form.Children.Add(commands);
        commands.Children.Add(Op("＋ Шаг","Добавить выбранный узел",()=>draft.Add([Scene.Selected]),true));
        commands.Children.Add(Op("＋ Ветвь","Добавить все темы выбранной ветви",()=>draft.Add(Scene.Subtree(Scene.Selected))));
        form.Children.Add(fields);
        void Selection()
        {
            fields.Children.Clear();
            if(draft.Step is not {} step)return;
            int id=draft.Resolve(step);
            var ops=new WrapPanel();
            ops.Children.Add(Op("↑","Переместить выше",()=>draft.Move(draft.Index,draft.Index-1)));
            ops.Children.Add(Op("↓","Переместить ниже",()=>draft.Move(draft.Index,draft.Index+1)));
            ops.Children.Add(Op("Копия","Дублировать шаг",draft.Duplicate));
            ops.Children.Add(Op("Удалить","Удалить шаг",draft.Delete));
            fields.Children.Add(ops);
            Switch(fields,"Включить в показ",step.Enabled,x=>{draft.Edit(draft.Step! with{Enabled=x});RefreshDraft();});
            if(id<0)fields.Children.Add(Label("Узел удалён. Выберите другую цель.","Error",true));
            var nodes=Scene.Map.Nodes.Where(n=>!n.Omitted).ToArray();
            Row(fields,"Цель",SelectValue("Цель шага",nodes.Select(n=>n.Id+" · "+n.Title.Short(48)).ToArray(),
                Array.FindIndex(nodes,n=>n.Id==id),i=>{draft.Retarget(nodes[i].Id);RefreshDraft();}));
            fields.Children.Add(Columns((Tool("К узлу","Показать цель на карте",()=>{
                if(id<0)return;
                if(floatingInspector)Close();
                Scene.ShowFraming(id,draft.Step!.Camera);
            }),1),(Op("Из выделения","Использовать выделенный узел",()=>draft.Retarget(Scene.Selected)),1)));
            var title=Input("Заголовок шага",step.Title,240);
            title.TextChanged+=(_,_)=>draft.Edit(draft.Step! with{Title=title.Text??""});
            int editing=draft.Index;
            title.LostFocus+=(_,_)=>{
                if(draft.Scenario?.Id!=script.Id||draft.Scenario.Steps.Length!=lines.Count)return;
                var text=Line(editing,draft.Scenario.Steps[editing]);
                if(lines[editing]!=text)lines[editing]=text;
                if(list.SelectedIndex<0)list.SelectedIndex=draft.Index;
            };
            fields.Children.Add(Label("Заголовок · пустой берётся из узла"));fields.Children.Add(title);
            Row(fields,"Режим",SelectValue("Режим шага",MapPitch.Modes,(int)step.Mode,i=>{
                draft.Edit(draft.Step! with{Mode=(MapDelivery)i});RefreshDraft();
            }));
            Row(fields,"Переход",SelectValue("Переход",["По настройкам","Мгновенный","Плавный"],(int)step.Transition,
                i=>{draft.Edit(draft.Step! with{Transition=(MapTransition)i});RefreshDraft();}));
            if(step.Mode!=MapDelivery.Slide)
            {
                var fit=Tool("Запомнить вид","Сохранить масштаб и центр относительно цели",()=>{
                    if(Scene.Framing(id) is not {} shot){status.Text="Сначала покажите цель на карте.";return;}
                    draft.Edit(draft.Step! with{Camera=shot});RefreshDraft();
                });
                fields.Children.Add(Columns((fit,1),(Op("Авто","Сбросить положение",()=>draft.Edit(draft.Step! with{Camera=null})),0)));
                if(step.Camera is {} shot)fields.Children.Add(Label($"Масштаб {shot.Zoom:P0}  ·  смещение {shot.X:0}, {shot.Y:0}"));
            }
            var time=Input("Длительность шага",step.Seconds.ToString(),4);
            time.TextChanged+=(_,_)=>{
                int n=int.TryParse(time.Text,out int v)?v:-1;
                draft.Edit(draft.Step! with{Seconds=n});
                status.Text=n is >=0 and <=3600?"":"Укажите от 0 до 3600 секунд.";
            };
            Row(fields,"Секунды · 0 = авто",time,.65);
            var notes=Input("Заметки докладчика",step.Notes,4000);
            notes.Height=76;notes.AcceptsReturn=true;notes.TextWrapping=TextWrapping.Wrap;
            notes.TextChanged+=(_,_)=>draft.Edit(draft.Step! with{Notes=notes.Text??""});
            fields.Children.Add(Label("Заметки докладчика"));fields.Children.Add(notes);
        }
        if(draft.Step!=null)
        {
#if WINDOWS
            list.Loaded+=(_,_)=>list.ScrollIntoView(list.SelectedItem);
#else
            list.AttachedToVisualTree+=(_,_)=>list.ScrollIntoView(list.SelectedIndex);
#endif
        }
        list.SelectionChanged+=(_,_)=>{if(list.SelectedIndex>=0){draft.Index=list.SelectedIndex;Selection();}};
        DragSteps(list,(from,to)=>{draft.Move(from,to);RefreshDraft();});
        if(script.Steps.IsEmpty)fields.Children.Add(Label("Выберите узел на карте и добавьте шаг или всю ветвь."));
        else Selection();
        var play=Tool("▶ Показать","Предпросмотр сценария",()=>{
            if(!Blocked&&draft.Revision==Scene.State.Revision)PlayScenario(draft.Scenario!,draft.Data);
        });
        play.IsEnabled=script.Steps.Any(c=>c.Enabled&&draft.Resolve(c)>=0);
        bottom.Children.Insert(0,play);
    }

    static void DragSteps(ListBox list,Action<int,int> move)
    {
        int from=-1;double start=0;
        void Drop(int to,double y)
        {
            int index=from;from=-1;
            if(index>=0&&to>=0&&to!=index&&Math.Abs(start-y)>5)move(index,to);
        }
#if WINDOWS
        int At(Point p)=>list.InputHitTest(p) is DependencyObject child&&ItemsControl.ContainerFromElement(list,child) is ListBoxItem row?
            list.ItemContainerGenerator.IndexFromContainer(row):-1;
        list.PreviewMouseLeftButtonDown+=(_,e)=>{var p=e.GetPosition(list);start=p.Y;from=At(p);};
        list.PreviewMouseLeftButtonUp+=(_,e)=>{var p=e.GetPosition(list);Drop(At(p),p.Y);};
#else
        int At(Point p)=>list.GetVisualAt(p) is {} element&&(element as ListBoxItem??element.FindAncestorOfType<ListBoxItem>()) is {} row?
            list.IndexFromContainer(row):-1;
        list.AddHandler(PointerPressedEvent,(_,e)=>{var p=e.GetPosition(list);start=p.Y;from=At(p);},RoutingStrategies.Tunnel);
        list.AddHandler(PointerReleasedEvent,(_,e)=>{var p=e.GetPosition(list);Drop(At(p),p.Y);},RoutingStrategies.Tunnel);
#endif
    }
}
