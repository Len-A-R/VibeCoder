#if WINDOWS
using System.Windows.Threading;
using Element=System.Windows.FrameworkElement;
using Dot=System.Windows.Shapes.Ellipse;
#else
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Element=Avalonia.Controls.Control;
using Dot=Avalonia.Controls.Shapes.Ellipse;
#endif

namespace VibeCoder;

internal sealed partial class AnswerMapScene
{
    bool framed;
    internal HashSet<int>? Proof;
    internal Action? AnalysisCamera;
    internal void Present(AnalysisGraph graph,int[] selection,int follow)
    {
        var pin=selection.Length>0&&Visible(Selected)?Position(Selected):(MapPoint?)null;
        StopMotion();ClearSelection(false);localFolds=null;preview=null;searchTarget=null;
        State=graph.State;Map=graph.Map.Edited(State);centers=Layout();fit=false;
        if(selection.Length>0)
        {
            Choose(selection,selection[0]);
            if(pin is {} was&&Visible(Selected))
            {
                var current=Position(Selected);tx+=(float)(was.X-current.X);ty+=(float)(was.Y-current.Y);
            }
        }
        else if(Visible(follow))Select(follow);
        else Notify();
        if(Visible(follow)&&width>0)
        {
            if(!framed&&Map.Nodes.Count>=2){Frame(false,false);framed=true;}
            EnsureVisible(follow);
        }
        Redraw?.Invoke();
    }
}

internal sealed class AnalysisPanel:Grid
{
    internal readonly AnswerMapScene Scene;
    internal readonly AnswerMapCanvas Canvas;
    internal AnalysisGraph Graph {get;private set;}
    internal event Action<Finding>? Open;
    internal event Action<string,Finding[]>? Command;
    readonly StackPanel details=new();
    readonly WrapPanel bar=new();
    internal AnswerMapPane? Editor {get;private set;}
    Button? editButton,layoutButton;
    TextBlock? editorStatus;
    int openedAt;
    readonly TextBlock status=new(){FontSize=12,MaxHeight=54,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(6,2,6,2)};
    readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromMilliseconds(160)};
    readonly Button followButton,play,live;
    internal readonly Slider Timeline=new(){Minimum=1,SmallChange=1,LargeChange=1,TickFrequency=1,IsSnapToTickEnabled=true,
        Margin=new Thickness(9,0,9,0)};
    readonly Grid marks=new(){Margin=new Thickness(15,0,15,0),IsHitTestVisible=false};
    readonly Grid labels=new(){Margin=new Thickness(9,0,9,0)};
    bool movingTimeline;
    internal int StepNumber=>step;
    internal void Seek(int number)
    {
        Stop();step=number<0?-1:Math.Clamp(number,1,frame.Events.Length);
        Follow(true);Draw();
    }
    AnalysisFrame frame;
    AnalysisMode mode;
    int step=-1,ticks;
    bool follow=true,playing,dirty,presenting;
    string[] selection=[];
    internal static Button Tool(string label,string tip,Action action)
    {
#if WINDOWS
        var b=Btn(label,action,"Tile",tip);
#else
        var b=new Button{Content=label,MinWidth=24,CornerRadius=new CornerRadius(7),Background=Brushes.Transparent};
        b.Click+=(_,_)=>action();ToolTip.SetTip(b,tip);
#endif
        b.Margin=new Thickness(2);b.Padding=new Thickness(6,3,6,3);b.MinHeight=26;
        return b;
    }
    internal AnalysisPanel(AnalysisFrame source,Func<bool> dark,Action close)
    {
        frame=source;mode=source.Mode==AnalysisMode.Off?AnalysisMode.Standard:source.Mode;
        Graph=new(source,-1,mode);
        Scene=new(Graph.Map,Graph.State,false,_=>throw new InvalidOperationException());
        Scene.SetRelations(RelationView.All);
        Canvas=new(Scene,dark);
        void Row(Element element,bool fill=false)
        {
            SetRow(element,RowDefinitions.Count);RowDefinitions.Add(new RowDefinition{Height=fill?new GridLength(1,GridUnitType.Star):GridLength.Auto});
            Children.Add(element);
        }
        var controls=new WrapPanel();
        controls.Children.Add(Tool("|◀","Первое событие",()=>Seek(1)));
        controls.Children.Add(Tool("‹","Предыдущее событие",()=>Step(-1)));
        controls.Children.Add(play=Tool("▷","Воспроизвести историю",()=>{
            if(playing){Stop();return;}
            if(step<0||step>=frame.Events.Length)Seek(1);
            Follow(true);playing=true;play!.Content="Ⅱ";
        }));
        controls.Children.Add(Tool("›","Следующее событие",()=>Step(1)));
        controls.Children.Add(Tool("▶|","Последнее событие",()=>Seek(frame.Events.Length)));
        controls.Children.Add(live=Tool("● В реальном времени","К текущему состоянию",()=>Seek(-1)));
        bar.Children.Add(followButton=Tool("◉","Следовать за агентом",()=>{Follow(!follow);if(follow)Draw();}));
        bar.Children.Add(Tool("−","Уменьшить",()=>Scene.Zoom(.83)));
        bar.Children.Add(Tool("+","Увеличить",()=>Scene.Zoom(1.2)));
        bar.Children.Add(Tool("⊡","Вся карта",()=>{Follow(false);Scene.Frame();}));
        bar.Children.Add(Tool("×","Вернуться к чату",close));
        Row(bar);Row(Canvas,true);
        Row(new ScrollViewer{Content=details,MaxHeight=126,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        Row(controls);
#if WINDOWS
        Timeline.TickPlacement=System.Windows.Controls.Primitives.TickPlacement.BottomRight;
        Timeline.IsMoveToPointEnabled=true;
#else
        Timeline.TickPlacement=TickPlacement.BottomRight;
#endif
        Timeline.Maximum=frame.Events.Length;Timeline.Value=frame.Events.Length;
        Timeline.ValueChanged+=(_,_)=>{
            int value=(int)Math.Round(Timeline.Value);
            if(!movingTimeline&&value!=(step<0?frame.Events.Length:step))Seek(value);
        };
        var track=new Grid();
        track.Children.Add(Timeline);track.Children.Add(marks);
        Row(track);Row(labels);Row(status);
        Scene.Changed+=Inspect;
        Scene.AnalysisCamera=()=>{if(!presenting)Follow(false);};
        Scene.MenuRequested+=Menu;
        Scene.Jump+=n=>{if(Graph.Nodes[n.Id].Run!="")Open?.Invoke(Graph.Nodes[n.Id]);};
        timer.Tick+=(_,_)=>{
            if(Scene.Interacting||Editor!=null)return;
            if(playing&&++ticks%5==0)Step(1,true);
            else if(dirty&&step<0)Draw();
        };
#if WINDOWS
        Loaded+=(_,_)=>Start();Unloaded+=(_,_)=>timer.Stop();
#else
        AttachedToVisualTree+=(_,_)=>Start();DetachedFromVisualTree+=(_,_)=>timer.Stop();
#endif
        void Start(){timer.Start();dirty=true;}
    }
    internal void EnableEditing(Func<int,MapEdit,Task<MapState>> save,Func<AnswerMapScene,AnswerMapPane> create)
    {
        editButton=Tool("Редактор","Показать все инструменты карты",()=>{
            if(Editor!=null||step>=0)return;
            Stop();
            openedAt=frame.Events.Length;
            var basis=new AnalysisGraph(frame,-1,AnalysisMode.Detailed);
            var active=Selected().FirstOrDefault();
            int version=openedAt;
            var scene=new AnswerMapScene(basis.Map,basis.State,true,edit=>save(version,edit));
            scene.SetRelations(RelationView.All);
            scene.Jump+=n=>{
                if(n.Id<basis.Map.Nodes.Count&&basis.Nodes[n.Id].Run!="")Open?.Invoke(basis.Nodes[n.Id]);
            };
            var sheet=Editor=create(scene);
            if(active!=null&&basis.Index.TryGetValue(active.Id,out int id))scene.Select(id);
            var layer=new Grid{Background=sheet.Background};
            layer.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            layer.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});
            var nav=new WrapPanel();
            void Back()
            {
                if(scene.Saving)return;
                if(scene.HasTopic&&scene.Selected<basis.Map.Nodes.Count)
                    selection=[basis.Nodes[scene.Selected].Id];
                editorStatus=null;Editor=null;
                Children.Remove(layer);Follow(false);Draw();Scene.Frame();
            }
            nav.Children.Add(Tool("‹ К анализу","Вернуться к текущему состоянию карты",Back));
            nav.Children.Add(editorStatus=new TextBlock{Text="Изменения сохраняются автоматически",FontSize=12,
                VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(5,2,5,2)});
            layer.Children.Add(nav);SetRow(sheet,1);layer.Children.Add(sheet);
            SetRowSpan(layer,RowDefinitions.Count);Children.Add(layer);
            sheet.CanvasView.Focus();
        });
        layoutButton=Tool("Хронология","Переключить между хронологией и деревом",()=>_=ToggleLayout());
        async Task ToggleLayout()
        {
            if(step>=0||layoutButton==null)return;
            layoutButton.IsEnabled=false;
            try
            {
                await save(frame.Events.Length,new("arrange",Label:Graph.State.Arrangement=="timeline"?"auto":"timeline",
                    Expected:Graph.State.Revision));
                Draw();Scene.Frame();
            }
            catch(Exception e){status.Text=e.Message.Short(180);}
            finally{layoutButton.IsEnabled=step<0;}
        }
        bar.Children.Insert(1,layoutButton);bar.Children.Insert(2,editButton);
        Describe();
    }
    internal bool Playing=>playing;
    internal Button PlayButton=>play;
    void Stop(){playing=false;play.Content="▷";}
    void Step(int delta,bool auto=false)
    {
        Follow(true);step=Math.Clamp((step<0?frame.Events.Length:step)+delta,1,frame.Events.Length);
        if(!auto||step==frame.Events.Length)Stop();
        Draw();
    }
    internal void Follow(bool value)
    {
        follow=value;followButton.Content=follow?"◉":"◎";
        if(value)selection=[];
    }
    internal void Update(AnalysisFrame next)
    {
        if(frame.Edits?.State.Revision==next.Edits?.State.Revision&&frame.Events.Length==next.Events.Length&&frame.Mode==next.Mode&&frame.Warning==next.Warning&&frame.Events[^1].At==next.Events[^1].At)return;
        if(next.Mode!=AnalysisMode.Off)mode=next.Mode;
        frame=next;dirty=true;
        if(editorStatus!=null&&frame.Events.Length>openedAt)
            editorStatus.Text=$"Новых событий: {frame.Events.Length-openedAt}. Вернитесь к анализу, чтобы увидеть их.";
        if(step>=0){step=Math.Min(step,frame.Events.Length);Draw();}
    }
    internal void Locate(Finding item)
    {
        if(!item.Visible(mode))mode=AnalysisMode.Detailed;
        Follow(false);selection=[item.Id];step=-1;Draw();
        if(Graph.Index.TryGetValue(item.Id,out int i))Scene.Select(i,true);
    }
    string Summary(Finding item)
    {
        var title=Graph.Index.TryGetValue(item.Id,out int i)?Scene.Map.Nodes[i].Title:item.Title;
        return title.ReplaceLineEndings(" ").Short(100);
    }
    void Describe()
    {
        if(editButton!=null&&layoutButton!=null)
        {
            editButton.IsEnabled=layoutButton.IsEnabled=step<0;
            layoutButton.Content=Graph.State.Arrangement=="auto"?"Дерево":
                AnswerMapPane.Structures.FirstOrDefault(x=>x.Key==Graph.State.Arrangement).Title??"Структура";
        }
        var e=frame.Events[(step<0?frame.Events.Length:step)-1];
        status.Text=(step<0?frame.Mode==AnalysisMode.Off?"Сбор остановлен":AnalysisFrame.Names[(int)mode]:step+" / "+frame.Events.Length)+
            " · "+e.At.ToLocalTime().ToString("HH:mm:ss")+" · "+e.Item.Caption+" · "+Summary(e.Item)+
            (e.Item.Status=="Опровергнуто"?" — "+(e.Item.Note==""?"Основание не указано":e.Item.Note):"")+
            (frame.Warning==""?"":"\n"+frame.Warning);
        live.Content=step<0&&frame.Mode!=AnalysisMode.Off?"● В реальном времени":"К текущему состоянию";
        movingTimeline=true;
        Timeline.Maximum=frame.Events.Length;
        Timeline.TickFrequency=Math.Max(1,frame.Events.Length/50);
        Timeline.IsSnapToTickEnabled=frame.Events.Length<51;
        Timeline.Value=step<0?frame.Events.Length:step;
        movingTimeline=false;
        marks.Children.Clear();marks.ColumnDefinitions.Clear();
        int points=Math.Min(frame.Events.Length,42);
        for(int i=1;i<points;i++)marks.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
        for(int i=0;i<points;i++)
        {
            int mark=i*(frame.Events.Length-1)/Math.Max(1,points-1);
            var active=step<0||mark<step;
            var dot=new Dot{Width=6,Height=6,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(-3,0,-3,3),
                HorizontalAlignment=i==0?HorizontalAlignment.Left:HorizontalAlignment.Right,
                Fill=active?Brushes.Teal:Brushes.Gray};
            SetColumn(dot,Math.Max(i-1,0));marks.Children.Add(dot);
        }
        labels.Children.Clear();
        int count=Math.Min(3,frame.Events.Length);
        for(int i=0;i<count;i++)
        {
            int index=i*(frame.Events.Length-1)/Math.Max(1,count-1);
            labels.Children.Add(new TextBlock{Text=frame.Events[index].At.ToLocalTime().ToString("HH:mm:ss"),FontSize=11,
                HorizontalAlignment=i==0?HorizontalAlignment.Left:i==count-1?HorizontalAlignment.Right:HorizontalAlignment.Center});
        }
    }
    void Draw()
    {
        dirty=false;presenting=true;
        try
        {
            Graph=new(frame,step,step<0?mode:AnalysisMode.Detailed);
            int focus=follow?frame.Events.Take(step<0?frame.Events.Length:step).Reverse()
                .Where(e=>e.Item.Kind!="task"||e.Item.Status=="В работе")
                .Select(e=>Graph.Index.GetValueOrDefault(e.Item.Id,-1)).FirstOrDefault(i=>i>=0):-1;
            var ids=selection.Where(Graph.Index.ContainsKey).Select(id=>Graph.Index[id]).ToArray();
            Scene.Present(Graph,ids,focus);Describe();
        }
        finally{presenting=false;}
    }
    Finding[] Selected()=>Scene.Selection.Select(i=>Graph.Nodes[i]).Where(n=>n.Run!="").ToArray();
    void Inspect()
    {
        var items=Selected();details.Children.Clear();Scene.Proof=null;
        if(!presenting&&!follow)selection=items.Select(i=>i.Id).ToArray();
        if(items.FirstOrDefault() is not {} item)return;
        var reasons=AnalysisFrame.Reasons(Graph.All,item.Id).ToArray();
        if(reasons.Length>0&&!follow&&item.Kind=="conclusion")
            Scene.Proof=[Scene.Selected,..reasons.Where(x=>Graph.Index.ContainsKey(x.Id)).Select(x=>Graph.Index[x.Id])];
        var buttons=new WrapPanel();
        bool waiting=step<0&&item.Survey!=null&&item.Status=="Ожидает ответа";
        buttons.Children.Add(Tool(waiting?"Ответить в чате":"↗ Открыть","Перейти к источнику или сообщению",()=>Open?.Invoke(item)));
        buttons.Children.Add(Tool("⋯","Действия с выбранными узлами",Menu));
        details.Children.Add(buttons);
        details.Children.Add(new TextBlock{Text=item.Caption+" · "+Summary(item)+(item.Note==""?"":"\n"+item.Note),
            FontSize=12,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(6,2,6,3)});
        if(item.Kind=="hypothesis")
            foreach(var change in frame.Events.Take(step<0?frame.Events.Length:step).Where(e=>e.Item.Id==item.Id))
                details.Children.Add(Tool(change.At.ToLocalTime().ToString("HH:mm:ss")+" · "+change.Item.Status,
                    change.Item.Note,()=>Seek(change.Sequence)));
        foreach(var n in Graph.Groups.GetValueOrDefault(item.Id,[]).Concat(reasons))
        {
            var label=n.Kind=="action"?n.Message.ToString("HH:mm:ss")+" · "+n.Caption:n.Title;
            if(n.Source!=null)label+=" · "+n.Source.Caption;
            details.Children.Add(Tool("↳ "+label.Short(55),n.Caption+" · "+n.Title+" "+n.Note,()=>Open?.Invoke(n)));
        }
    }
    void Menu()
    {
        var selected=Selected();
        if(selected.Length==0)return;
        var menu=new ContextMenu();
        foreach(var cmd in AnalysisFrame.Commands)
        {
            var item=new MenuItem{Header=cmd,IsEnabled=cmd!="Сопоставь"||selected.Length==2};
            item.Click+=(_,_)=>Command?.Invoke(cmd,selected);
            menu.Items.Add(item);
        }
#if WINDOWS
        menu.PlacementTarget=Canvas;menu.IsOpen=true;
#else
        menu.Open(Canvas);
#endif
    }
}
