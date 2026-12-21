using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
#if WINDOWS
using System.Windows.Input;
#else
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Brush=Avalonia.Media.IBrush;
using Avalonia.Controls.Primitives;
#endif

namespace VibeCoder;

internal sealed record MapSpot(MapView View,string Target,string Root,MapView? Return,int Revision);
internal sealed record MapBookmark(string Title,int Color,MapSpot Spot);
internal sealed record MapJournal(MapSpot Last,MapBookmark[] Marks,MapTrail.Stop[] Stops,int Index,
    bool Mini,float Width,float Height,int Opacity,int Step=0,int Start=0,Guid Show=default,Guid Cue=default);

internal sealed partial class AnswerMapScene
{
    internal readonly List<MapBookmark> Marks=[];
    internal MapTrail Trail {get;private set;}=new();
    internal string Board {get;private set;}="";
    internal int LastStep,LastStart;
    internal Guid LastShow,LastCue;
    internal bool Transient {get;set;}
    internal readonly HashSet<int> Matches=[];
    internal event Action<int>? TrailRequested;
    internal void Browse(int delta)=>TrailRequested?.Invoke(delta);
    string JournalPath=>Path.Combine(Platform.DataDirectory,"MapViews",Digest(Board)+".json");
    static string Digest(string value)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    string NodeKey(int id)
    {
        if(id==0)return "root";
        if(!Valid(id))return "";
        if(State.Styles.GetValueOrDefault(id)?.Details?.Anchor is {Length:>0} key)return key;
        var n=Map.Nodes[id];
        if(!Map.Custom(id)&&(uint)n.SourceIndex<Map.Sources.Length)return Map.Sources[n.SourceIndex].Key+"."+n.Start;
        // A manual topic has no permanent id until linked. Never follow a recycled index blindly.
        return "m"+Digest(n.EditTitle);
    }
    int ResolveNode(int id,string key)
    {
        if(key=="root")return 0;
        if(string.IsNullOrEmpty(key))return -1;
        if(Valid(id)&&NodeKey(id)==key)return id;
        if(key.StartsWith('m'))return -1;
        return Map.Nodes.FindIndex(n=>!n.Omitted&&NodeKey(n.Id)==key);
    }
    internal int Target(MapBookmark mark)=>ResolveNode(mark.Spot.View.Node,mark.Spot.Target);
    internal MapSpot Spot()=>new(CaptureView(),NodeKey(Selected),NodeKey(FocusRoot),beforeFocus,State.Revision);
    internal MapTrail.Stop StopHere()=>new(Board,View:Spot());
    internal void ConnectJournal(string board,MapTrail? trail=null)
    {
        Board=board;
        if(trail!=null)Trail=trail;
    }
    bool loaded;
    internal void LoadJournal()
    {
        if(loaded||Board==""||ViewWidth<=0||Transient)return;
        loaded=true;
        try
        {
            if(!File.Exists(JournalPath)||new FileInfo(JournalPath).Length>4_000_000)return;
            var data=JsonSerializer.Deserialize<MapJournal>(File.ReadAllText(JournalPath));
            if(data?.Last?.View==null||data.Marks==null||data.Stops==null)return;
            Marks.AddRange(data.Marks.Where(m=>m?.Spot?.View!=null&&m.Title!=null));
            Overview=data.Mini;MiniWidth=Math.Clamp(data.Width,114,600);MiniHeight=Math.Clamp(data.Height,80,480);
            MiniOpacity=Math.Clamp(data.Opacity,25,100);LastStep=data.Step;LastStart=data.Start;LastShow=data.Show;LastCue=data.Cue;
            Trail.Load(data.Stops,data.Index);
            if(data.Last.Revision!=State.Revision&&data.Last.View is {Root:0,Node:0,Only:null}&&
                State.Styles.GetValueOrDefault(0)?.Details?.Issue is {Children:>0})
                Frame();
            else RestoreSpot(data.Last,false);
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or JsonException){Error="Не удалось прочитать положение карты.";}
    }
    internal void SaveJournal()
    {
        if(!loaded||Transient||Board==""||ViewWidth<1)return;
        try
        {
            var data=new MapJournal(Spot(),[..Marks],Trail.Stops,Trail.Index,Overview,MiniWidth,MiniHeight,MiniOpacity,LastStep,LastStart,LastShow,LastCue);
            var file=JournalPath;
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file+".tmp",JsonSerializer.Serialize(data));
            File.Move(file+".tmp",file,true);
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or JsonException)
        {Error="Не удалось сохранить положение карты.";Notify();}
    }
    internal bool RestoreSpot(MapSpot spot,bool animate=true,bool keepCamera=false)
    {
        var v=spot.View;
        if(v==null||v.Folds==null||v.Camera.Zoom is <=0 or >4)return false;
        int target=ResolveNode(v.Node,spot.Target);
        if(target<0)return false;
        int root=Math.Max(0,ResolveNode(v.Root,spot.Root));
        bool same=keepCamera||State.Revision==spot.Revision;
        if(root!=0&&!Branch(root).Contains(target)&&!v.Dim)root=0;
        beforeFocus=root==0&&v.Only==null?null:spot.Return;
        RestoreView(v with{Node=target,Root=root,Only=same?v.Only:null,Folds=same?v.Folds:[..State.Folded]},animate);
        if(!same||!Visible(target))
        {
            OpenPath(target,LocalFolds());centers=Layout();RepairSelection();
            if(Visible(target))Select(target,true);
        }
        return true;
    }
    internal void VisitBookmark(MapBookmark mark)
    {
        var start=StopHere();
        if(RestoreSpot(mark.Spot)){Record(start);Flash(Selected);}
        else{Error="Узел закладки больше недоступен.";Notify();}
    }
    internal void Record(MapTrail.Stop start)
    {
        if(Transient||Studying||Board==""||!loaded)return;
        var end=StopHere();
        if(start.View is {} a&&end.View is {} b&&a.View.Node==b.View.Node&&a.View.Root==b.View.Root&&
            a.View.Dim==b.View.Dim&&a.View.Camera==b.View.Camera&&a.View.Folds.SequenceEqual(b.View.Folds))return;
        Trail.Visit(start,end);
    }
}

internal sealed partial class AnswerMapPane
{
    void InstallJournal()
    {
        Scene.ConnectJournal("answer-"+Scene.Map.Key);
        Scene.TrailRequested+=delta=>_=StepTrail(delta);
        void Open()
        {
            Scene.LoadJournal();
            Scene.Trail.Changed-=HistoryButtons;Scene.Trail.Changed+=HistoryButtons;HistoryButtons();
        }
        void Close(){Scene.Trail.Changed-=HistoryButtons;Scene.SaveJournal();}
#if WINDOWS
        Loaded+=(_,_)=>Open();Unloaded+=(_,_)=>Close();
#else
        AttachedToVisualTree+=(_,_)=>Open();DetachedFromVisualTree+=(_,_)=>Close();
#endif
        CanvasView.SizeChanged+=(_,_)=>Scene.LoadJournal();
        backButton=IconButton("M15 5L8 12L15 19","Назад по переходам между картами",()=>_=StepTrail(-1));
        forwardButton=IconButton("M9 5L16 12L9 19","Вперёд по переходам между картами",()=>_=StepTrail(1));
        utilities.Children.Insert(0,forwardButton);utilities.Children.Insert(0,backButton);
        utilities.Children.Insert(2,IconButton("M6 3H18V21L12 16L6 21Z","Закладки карты",Bookmarks));
    }
    void HistoryButtons()
    {
        if(backButton==null||forwardButton==null)return;
        backButton.IsEnabled=Scene.Trail.CanBack;forwardButton.IsEnabled=Scene.Trail.CanForward;
        backButton.Opacity=backButton.IsEnabled?1:.35;forwardButton.Opacity=forwardButton.IsEnabled?1:.35;
    }
    internal void Bookmarks()
    {
        if(Blocked)return;
        var form=Sheet("Закладки карты",410);
        form.Children.Add(Tool("＋  Сохранить положение","Добавить закладку · Ctrl+D",()=>EditMark(null),true));
        foreach(var mark in Scene.Marks.ToArray())
        {
            bool valid=Scene.Target(mark)>=0;
            var button=Tool(mark.Title.Short(35)+(valid?"":"  ·  узел удалён"),mark.Title,()=>{CloseOverlay();Scene.VisitBookmark(mark);});
            button.IsEnabled=valid;button.HorizontalContentAlignment=HorizontalAlignment.Left;
            button.Foreground=MarkBrush(mark.Color);
            var edit=Tool("…","Изменить закладку",()=>EditMark(mark));
            var remove=Tool("×","Удалить закладку",()=>{Scene.Marks.Remove(mark);Scene.SaveJournal();CloseOverlay();Bookmarks();});
            form.Children.Add(Columns((button,1),(edit,0),(remove,0)));
        }
    }
    Brush MarkBrush(int index)
    {
        var c=AnswerMapScene.customLight[Math.Clamp(index,0,5)];
        return new SolidColorBrush(Color.FromArgb(255,c.Red,c.Green,c.Blue));
    }
    void EditMark(MapBookmark? existing)
    {
        var form=Sheet(existing==null?"Добавить закладку":"Изменить закладку",360);
        var title=Input("Название закладки",existing?.Title??Scene.Current.Title.Short(60),96);
        form.Children.Add(title);
        int colorIndex=existing?.Color??0;
        var palette=new WrapPanel();
        var items=new List<Button>();
        foreach(int i in Enumerable.Range(0,6))
        {
            var b=Tool("●",AnswerMapScene.Colors[i+1],()=>{
                items[Math.Clamp(colorIndex,0,5)].Background=Brushes.Transparent;colorIndex=i;items[i].Background=color("Tint");
            },colorIndex==i);
            b.Foreground=MarkBrush(i);b.FontSize=20;items.Add(b);palette.Children.Add(b);
        }
        form.Children.Add(palette);
        void Save(bool replace)
        {
            if(string.IsNullOrWhiteSpace(title.Text))return;
            var mark=new MapBookmark(title.Text.Trim(),colorIndex,replace||existing==null?Scene.Spot():existing.Spot);
            if(existing==null)Scene.Marks.Add(mark);else Scene.Marks[Scene.Marks.IndexOf(existing)]=mark;
            Scene.SaveJournal();CloseOverlay();CanvasView.InvalidateVisual();
        }
        form.Children.Add(Tool("Сохранить","Сохранить закладку",()=>Save(false),true));
        if(existing!=null)form.Children.Add(Tool("Привязать к текущему виду","Заменить положение",()=>Save(true)));
        title.KeyDown+=(_,e)=>{if(e.Key==Key.Enter){Save(false);e.Handled=true;}};
        title.Focus();title.SelectAll();
    }
}
