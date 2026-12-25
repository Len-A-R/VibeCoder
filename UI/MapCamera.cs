using System.Diagnostics;
using System.Text.Json;
using SkiaSharp;
#if WINDOWS
using System.Windows.Input;
using System.Windows.Threading;
#else
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Layout;
using FontWeights=Avalonia.Media.FontWeight;
using Avalonia.Threading;
#endif

namespace VibeCoder;

// Store the world point at the centre, independent of resolution or toolbars.
internal readonly record struct MapViewport(float X,float Y,float Zoom)
{
    internal MapViewport Towards(MapViewport target,float t,bool far)
    {
        static float Ease(float x)=>x*x*(3-2*x);
        float u=Ease(t);
        float slide=far?Ease(Math.Clamp((t-.12f)/.76f,0,1)):u;
        float z=Zoom+(target.Zoom-Zoom)*u;
        if(far)
        {
            float low=Math.Min(Zoom,target.Zoom)*.68f;
            z=t<.5f?Zoom+(low-Zoom)*Ease(t*2):low+(target.Zoom-low)*Ease(t*2-1);
        }
        return new(X+(target.X-X)*slide,Y+(target.Y-Y)*slide,z);
    }
}

internal sealed partial class MapNavigationOptions
{
    internal static MapNavigationOptions Current {get;private set;}=Read();
    internal MapNavigationOptions Copy()=>(MapNavigationOptions)MemberwiseClone();
    internal void Apply(){Current=this;Save();}
    static string FileName=>Path.Combine(Platform.DataDirectory,"MapNavigation.json");
    public bool Motion {get;set;}=true;
    public bool Smooth {get;set;}=true;
    public bool FoldMotion {get;set;}=true;
    public bool ZoomMotion {get;set;}=true;
    public bool Highlight {get;set;}=true;
    public bool Center {get;set;}=true;
    public int Speed {get;set;}=100;
    public int Pulse {get;set;}=1600;
    internal bool Animate=>Motion&&SystemMotion;
    static bool SystemMotion=>
#if WINDOWS
        SystemParameters.ClientAreaAnimation;
#else
        Client.PortableApp.MapAnimations?.Invoke()??true;
#endif
    static MapNavigationOptions Read()
    {
        try{return JsonSerializer.Deserialize<MapNavigationOptions>(File.ReadAllText(FileName))??new();}
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or JsonException){return new();}
    }
    internal void Save()
    {
        try{Directory.CreateDirectory(Platform.DataDirectory);File.WriteAllText(FileName,JsonSerializer.Serialize(this));}
        catch(Exception e) when(e is IOException or UnauthorizedAccessException){Debug.WriteLine(e);}
    }
}

internal sealed partial class AnswerMapScene
{
    internal MapNavigationOptions Options=>MapNavigationOptions.Current;
    internal MapViewport Viewport=>new((width/2-tx)/Scale,(height/2-ty)/Scale,Scale);
    internal MapViewport Destination=>flight?.To??Viewport;
    sealed record Flight(MapViewport From,MapViewport To,long Start,double Duration,bool Far,int Target);
    Flight? flight;
    internal bool Animating=>flight!=null||Folding;
    internal event Action? RequestFrame;
    internal void StopMotion(){flight=null;foldTransition=null;flashNode=previewTopic=-1;ClearRelationHover();ClearComment();}
    void Place(MapViewport v)
    {
        Scale=v.Zoom;tx=width/2-v.X*Scale;ty=height/2-v.Y*Scale;
    }
    internal void Travel(MapViewport to,int target=-1,bool animate=true,bool zoomOnly=false,int duration=0)
    {
        if(!float.IsFinite(to.X)||!float.IsFinite(to.Y)||!float.IsFinite(to.Zoom)||to.Zoom<=0)return;
        StopMotion();fit=false;
        var from=Viewport;
        double span=Math.Max(Math.Abs(to.X-from.X)/Math.Max(1,width),Math.Abs(to.Y-from.Y)/Math.Max(1,height))*from.Zoom;
        bool far=!Transient&&!zoomOnly&&span>1.3&&Options.ZoomMotion;
        if(!Options.ZoomMotion&&!zoomOnly)from=new(from.X,from.Y,to.Zoom);
        if(!animate||RequestFrame==null||!Options.Animate||!(zoomOnly?Options.ZoomMotion:Options.Smooth)||from==to||width<1)
        {
            Place(to);
            if(target>=0)Flash(target);
        }
        else
        {
            double ms=duration>0?duration:zoomOnly?190:far?620:span>.66?420:span>.2?300:200;
            flight=new(from,to,Stopwatch.GetTimestamp(),ms*100/Math.Clamp(Options.Speed,40,250),far,target);
            RequestFrame();
        }
        Notify();
    }
    internal bool AdvanceCamera(long? timestamp=null)
    {
        var now=timestamp??Stopwatch.GetTimestamp();
        if(flight is {} f)
        {
            float t=(float)(Stopwatch.GetElapsedTime(f.Start,now).TotalMilliseconds/f.Duration);
            if(t>=1)
            {
                flight=null;Place(f.To);
                if(f.Target>=0)Flash(f.Target);
                Notify();
            }
            else Place(f.From.Towards(f.To,t,f.Far));
        }
        if(foldTransition is {} motion)
        {
            var elapsed=Stopwatch.GetElapsedTime(motion.Start,now).TotalMilliseconds;
            if(!Options.Animate||!Options.FoldMotion||elapsed>=motion.Duration)
            {
                foldTransition=null;
                Notify();
            }
            else motion.Progress=(float)Math.Max(0,elapsed/motion.Duration);
        }
        if(DateTime.UtcNow>=flashEnd)flashNode=-1;
        bool relationFrame=AdvanceRelationHover(Environment.TickCount64);
        Redraw?.Invoke();
        return Animating||flashNode>=0||AgentAnimating||relationFrame;
    }
    internal void FitMap()
    {
        if(FocusRoot!=0||Restricted){ExitFocus();if(FocusRoot!=0||Restricted)return;}
        var before=Viewport;
        Frame(true,false);
        var after=Viewport;Place(before);Travel(after);
        fit=true;
    }
    internal MapViewport Fitted(IEnumerable<int> ids,float maxZoom=1.35f)
    {
        SKRect bounds=default;
        // SKRect.Union includes (0,0) for default rectangles. Seed from the first
        // visible card so fitting is independent of the topic's distance to the root.
        foreach(int id in ids)
            if(centers.ContainsKey(id))bounds=bounds.IsEmpty?Box(id):SKRect.Union(bounds,Box(id));
        if(bounds.IsEmpty)return Viewport;
        float left=width>Reserve*5?Reserve:0;
        float scale=Math.Clamp(Math.Min((width-left-48)/bounds.Width,(AvailableHeight-48)/bounds.Height),.0001f,maxZoom);
        return new(bounds.MidX-left/2/scale,bounds.MidY+(height-AvailableHeight)/2/scale,scale);
    }
    internal void FitSelection()=>Travel(Fitted(Selection),HasTopic?Selected:-1);
    internal IEnumerable<int> Subtree(int root)
    {
        if((uint)root>=Map.Nodes.Count||Map.Nodes[root].Omitted)yield break;
        yield return root;
        foreach(int child in Map.Nodes[root].Children)
            foreach(int id in Subtree(child))yield return id;
    }
    internal void FitBranch()=>Travel(Fitted(Branch(Selected)),Selected);
    internal void SetZoom(double zoom){Manual();Travel(Destination with{Zoom=(float)Math.Clamp(zoom,.01,4)},zoomOnly:true);}
}

internal sealed partial class AnswerMapCanvas
{
    readonly DispatcherTimer clock=new(){Interval=TimeSpan.FromMilliseconds(16)};
    void StartFrames(){if(!clock.IsEnabled)clock.Start();}
    void AttachCamera()
    {
        scene.RequestFrame-=StartFrames;scene.RequestFrame+=StartFrames;
    }
    void DetachCamera()
    {
        clock.Stop();scene.RequestFrame-=StartFrames;scene.StopMotion();
    }
}

internal sealed partial class AnswerMapPane
{
    void ScaleMenu(Button button)
    {
        if(Blocked)return;
        ShowActions([..new[]{25,50,75,100,125,150,200}.Select(percent=>new MapAction(percent+" %",()=>Scene.SetZoom(percent/100d),
            Checked:Math.Abs(Scene.Scale*100-percent)<.5)),SeparatorAction,
            new("Закладки карты",Bookmarks),
            new("Назад",()=>Scene.Browse(-1),Scene.Trail.CanBack),new("Вперёд",()=>Scene.Browse(1),Scene.Trail.CanForward),
            ViewActions(Scene.Selected),DepthMenu(0,"Уровни всей карты"),
            new("Показать всю карту  ·  Ctrl+0",Scene.FitMap),
            new("Показать выделение  ·  Ctrl+2",Scene.FitSelection,Scene.HasTopic),
            new("Показать текущую ветвь",Scene.FitBranch,Scene.HasTopic),
            new("Вернуться к корню  ·  Home",()=>Scene.FindNode(0)),
            SeparatorAction,new("Навигация и презентация…",NavigationSettings)],button,"Масштаб");
    }
    internal void ScaleInput()
    {
        if(Blocked)return;
        var form=Sheet("Масштаб",260);
        var input=Input("Масштаб от 1 до 400 %",Math.Round(Scene.Scale*100,2).ToString(),9);
        var status=Label("От 1 до 400 %");
        void Apply()
        {
            if(!double.TryParse(input.Text?.Trim().TrimEnd('%').Replace(',','.'),System.Globalization.NumberStyles.AllowDecimalPoint,
                System.Globalization.CultureInfo.InvariantCulture,out var number)||number is <1 or >400)
            {status.Text="Введите число от 1 до 400";return;}
            CloseOverlay();Scene.SetZoom(number/100);
        }
        input.KeyDown+=(_,e)=>{if(e.Key==Key.Enter){e.Handled=true;Apply();}};
        form.Children.Add(input);form.Children.Add(status);form.Children.Add(Tool("Применить","Применить масштаб",Apply,true));
        input.Focus();input.SelectAll();
    }
    void NavigationSettings()
    {
        var form=Sheet("MindMap · Навигация и презентация",430);
        form.Children.Add(SettingsFields(Scene.Options,Scene.Options.Save,Scene,()=>{RefreshPath();CanvasView.InvalidateVisual();}));
    }
    internal static StackPanel SettingsFields(MapNavigationOptions options,Action save,AnswerMapScene? scene=null,Action? changed=null)
    {
        var form=new StackPanel();
        TextBlock Label(string title,string? tone=null,bool bold=false)=>new(){Text=title,Margin=new Thickness(3,10,3,4),
            FontSize=bold?15:13,FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal};
        void ChoiceRow(string[] names,int selected,Action<int> set)
        {
            var row=new WrapPanel();
            var buttons=new List<Button>();
            void Pick(int index)
            {
                foreach(var b in buttons)b.Opacity=.7;
                buttons[index].Opacity=1;
                for(int i=0;i<buttons.Count;i++)buttons[i].Content=(index==i?"✓  ":"")+names[i];
            }
            foreach(int i in Enumerable.Range(0,names.Length))
            {
                var button=new Button{Content=names[i],Padding=new Thickness(8,5,8,5),Margin=new Thickness(2),FontSize=13};
                button.Click+=(_,_)=>{Pick(i);set(i);save();changed?.Invoke();};
                buttons.Add(button);row.Children.Add(button);
            }
            Pick(Math.Clamp(selected,0,names.Length-1));form.Children.Add(row);
        }
        form.Children.Add(Label("Навигация","Ink",true));
        void Flag(string label,bool value,Action<bool> set)
        {
            var check=new CheckBox{Content=label,IsChecked=value,Margin=new Thickness(3)};
            check.Click+=(_,_)=>{set(check.IsChecked==true);save();changed?.Invoke();};
            form.Children.Add(check);
        }
        void Values(string title,int current,int[] choices,Action<int> set)
        {
            form.Children.Add(Label(title));
            ChoiceRow(choices.Select(n=>n.ToString()).ToArray(),Array.IndexOf(choices,current),i=>set(choices[i]));
        }
        Flag("Разрешить анимации",options.Motion,x=>options.Motion=x);
        Flag("Плавные переходы",options.Smooth,x=>options.Smooth=x);
        Flag("Анимация раскрытия и сворачивания ветвей",options.FoldMotion,x=>options.FoldMotion=x);
        Flag("Анимация масштаба",options.ZoomMotion,x=>options.ZoomMotion=x);
        Flag("Центрировать при переходе стрелками",options.Center,x=>options.Center=x);
        Flag("Семантическое масштабирование",options.SemanticZoom,x=>options.SemanticZoom=x);
        Flag("Подсвечивать цель",options.Highlight,x=>options.Highlight=x);
        Values("Скорость, %",options.Speed,[50,75,100,150,200],x=>options.Speed=x);
        Values("Подсветка, мс",options.Pulse,[500,1000,1600,2500],x=>options.Pulse=x);
        if(scene!=null)Values("Непрозрачность мини-карты, %",scene.MiniOpacity,[35,55,75,95,100],x=>scene.MiniOpacity=x);
        form.Children.Add(Label("Фокусировка","Ink",true));
        Flag("Подсветка вместо изоляции",options.Dim,x=>options.Dim=x);
        Flag("Показывать путь",options.Breadcrumbs,x=>options.Breadcrumbs=x);
        Flag("Внешние связи",options.Outside,x=>options.Outside=x);
        Flag("Сворачивать предыдущую ветвь",options.AutoCollapse,x=>options.AutoCollapse=x);
        Values("Непрозрачность фона, %",options.Opacity,[10,15,20,30],x=>options.Opacity=x);
        form.Children.Add(Label("Презентация","Ink",true));
        if(!OperatingSystem.IsAndroid()&&!OperatingSystem.IsIOS())
        {
            Flag("Режим докладчика на двух экранах",options.Presenter,x=>options.Presenter=x);
            var screens=MapDisplay.Available();
            form.Children.Add(Label("Экран зрителей"));
            ChoiceRow(["Авто",..screens.Select(s=>s.Label)],Array.FindIndex(screens,s=>s.Id==options.AudienceDisplay)+1,
                i=>options.AudienceDisplay=i==0?"":screens[i-1].Id);
        }
        ChoiceRow(MapPitch.Modes,options.Mode,x=>options.Mode=x);
        ChoiceRow(MapPitch.Reveals,options.Reveal,x=>options.Reveal=x);
        ChoiceRow(["Текущая тема","Светлая","Тёмная"],options.Theme,x=>options.Theme=x);
        Flag("Анимация переходов",options.Transitions,x=>options.Transitions=x);
        Flag("Автоматически переключать шаги",options.AutoPlay,x=>options.AutoPlay=x);
        Values("Время показа шага, с",options.Seconds,[3,5,8,15,30,60],x=>options.Seconds=x);
        Flag("Показывать прогресс",options.Progress,x=>options.Progress=x);
        Flag("Скрывать панель при бездействии",options.AutoHide,x=>options.AutoHide=x);
        form.Children.Add(Label("Лазерный указатель","Ink",true));
        var palette=new WrapPanel();
        var chips=new List<Button>();
        foreach(int i in Enumerable.Range(0,MapInkLayer.Colors.Length))
        {
            var chip=new Button{Content="●",MinWidth=38,FontSize=21,Margin=new Thickness(2),
                Foreground=new SolidColorBrush(MapInkLayer.Colors[i]),Opacity=options.LaserColor==i?1:.55};
            chip.Click+=(_,_)=>{
                options.LaserColor=i;save();
                foreach(var c in chips)c.Opacity=.55;
                chip.Opacity=1;
            };
            chips.Add(chip);palette.Children.Add(chip);
        }
        form.Children.Add(palette);
        Values("Радиус, пкс",options.LaserSize,[4,6,9,12,16],x=>options.LaserSize=x);
        Values("Длительность следа, мс",options.LaserTrail,[0,200,400,800,1200],x=>options.LaserTrail=x);
        return form;
    }
}
