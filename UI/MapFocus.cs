using SkiaSharp;
#if !WINDOWS
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Controls.Primitives;
#endif

namespace VibeCoder;

internal sealed partial class MapNavigationOptions
{
    public bool Dim {get;set;}
    public int Opacity {get;set;}=15;
    public bool Breadcrumbs {get;set;}=true;
    public bool Outside {get;set;}=true;
    public bool AutoCollapse {get;set;}
}

// Local, reversible visibility. Never pass this projection to Edit, Undo, export or sync.
internal sealed record MapView(MapViewport Camera,int Node,bool Active,int Root,bool Dim,int[] Folds,int[]? Only);
internal sealed partial class AnswerMapScene
{
    internal int FocusRoot {get;private set;}
    internal bool Dim {get;private set;}
    internal bool Restricted=>only!=null;
    internal bool Isolated=>FocusRoot!=0&&!Dim;
    internal int VisibleRoot=>Isolated?FocusRoot:0;
    internal bool Visible(int id)=>centers.ContainsKey(id);
    internal bool Valid(int id)=>(uint)id<Map.Nodes.Count&&!Map.Nodes[id].Omitted;
    internal HashSet<int> Folds=>localFolds??State.Folded;
    HashSet<int>? localFolds,only;
    HashSet<int> focused=[];
    MapView? beforeFocus,beforeStudy;
    int[] reading=[];
    int readingIndex;
    internal bool Studying=>beforeStudy!=null;
    internal string StudyPosition=>$"{readingIndex+1} / {reading.Length}";
    internal MapView CaptureView()=>new(Destination,Selected,HasTopic,FocusRoot,Dim,[..Folds],only?.ToArray());
    internal IEnumerable<int> Ancestors(int id)
    {
        for(int p=id;p>=0;p=Map.Nodes[p].Parent)yield return p;
    }
    internal HashSet<int> Branch(int id)
    {
        var set=Subtree(id).ToHashSet();
        // Summaries live outside the normal branch in the layout.
        bool changed;
        do
        {
            changed=false;
            foreach(var s in State.Summaries)
                if(Valid(s.Topic)&&!set.Contains(s.Topic)&&s.Members.Any(set.Contains)){set.UnionWith(Subtree(s.Topic));changed=true;}
        }while(changed);
        return set;
    }
    internal IEnumerable<MapZone> VisibleZones=>Isolated||only!=null?
        State.Zones.Where(z=>centers.Keys.Any(id=>Box(id).IntersectsWith(ZoneRect(z)))):State.Zones;
    internal IEnumerable<int> ExternalTargets=>FocusRoot==0||!Options.Outside||Relations==RelationView.Hidden?[]:
        State.Links.Where(l=>MatchesFilter(l,Selected)).Where(l=>focused.Contains(l.From)!=focused.Contains(l.To))
        .Select(l=>focused.Contains(l.From)?l.To:l.From).Where(Valid).Distinct();
    HashSet<int> LocalFolds()=>localFolds??=[..State.Folded];
    void OpenPath(int id,HashSet<int> folds,HashSet<int>? seen=null)
    {
        seen??=[];
        if(!seen.Add(id))return;
        foreach(int p in Ancestors(id).Skip(1))folds.Remove(p);
        foreach(var s in State.Summaries)
            if(Ancestors(id).Contains(s.Topic)&&s.Members.Length>0)OpenPath(s.Members[0],folds,seen);
    }
    MapPoint layoutRoot;
    Dictionary<int,MapPoint> ProjectLayout()
    {
        var cards=MeasureCards();
        if(!Valid(FocusRoot)){FocusRoot=0;only=null;beforeFocus=null;}
        focused=FocusRoot==0?[]:Branch(FocusRoot);
        bool restrict=preview==null;
        var state=State;
        if(localFolds!=null||FocusRoot!=0||preview!=null||searchTarget!=null)
        {
            state=State.Copy();state.Folded=[..Folds.Where(Valid)];
            if(FocusRoot!=0)OpenPath(FocusRoot,state.Folded);
            if(preview!=null){OpenPath(preview.From,state.Folded);OpenPath(preview.To,state.Folded);}
            if(searchTarget is int id&&Valid(id))OpenPath(id,state.Folded);
        }
        using var captionPaint=state.Arrangement=="timeline"&&state.Links.Count!=0?new SKPaint():null;
        double Span(MapLink edge)
        {
            var size=CaptionSize(edge,captionPaint!);
            return state.Orientation().Swap?size.Height:size.Width;
        }
        var result=Map.Layout(state,compact,cards,captionPaint==null?null:Span);
        layoutRoot=result[0];
        if(Transient&&pitchTopic>=0)branchOrigin=result.GetValueOrDefault(Map.Nodes[pitchTopic].Parent);
        if(restrict&&(Isolated||only!=null))
        {
            foreach(int id in result.Keys.ToArray())
                if(Isolated&&!focused.Contains(id)||only!=null&&!only.Contains(id))result.Remove(id);
        }
        if(!result.ContainsKey(VisibleRoot))
        {
            FocusRoot=0;only=null;beforeFocus=null;focused.Clear();
            return Map.Layout(state,compact,cards,captionPaint==null?null:Span);
        }
        return result;
    }
    void RepairSelection()
    {
        if(!Valid(Selected))Selected=VisibleRoot;
        while(Selected>0&&!Visible(Selected))Selected=Map.Nodes[Selected].Parent;
        if(!Visible(Selected))Selected=VisibleRoot;
        others.RemoveWhere(i=>!Visible(i)||i==Selected);
    }
    void RepairAfterRemoval(MapState next)
    {
        // Source topics keep their ids. Manual topics are renumbered on deletion.
        // Keep the focus only when its identity is still unambiguous.
        if(FocusRoot!=0&&Map.Custom(FocusRoot)&&
            (!next.Styles.TryGetValue(FocusRoot,out var style)||style.Title!=State.Styles[FocusRoot].Title))
        {ResetTransient();return;}
        only=null;beforeStudy=null;reading=[];searchTarget=null;
        localFolds?.RemoveWhere(Map.Custom);
        if(beforeFocus!=null)beforeFocus=beforeFocus with{Folds=beforeFocus.Folds.Where(i=>!Map.Custom(i)).ToArray()};
    }
    void ResetTransient()
    {
        FocusRoot=0;beforeFocus=beforeStudy=null;only=localFolds=null;reading=[];searchTarget=null;
    }
    internal void RestoreView(MapView view,bool animate=true)
    {
        StopMotion();ClearSelection(false);searchTarget=null;
        FocusRoot=Valid(view.Root)?view.Root:0;Dim=view.Dim;localFolds=view.Folds.Where(Valid).ToHashSet();
        only=view.Only?.Where(Valid).ToHashSet();
        Selected=view.Node;ResetTarget(view.Active);
        centers=Layout();RepairSelection();
        Travel(view.Camera,animate:animate);
    }
    internal void FocusBranch(int id,bool? dim=null)
    {
        if(!Valid(id))return;
        if(id==0){ExitFocus();return;}
        var previous=StopHere();
        beforeFocus??=CaptureView();
        Dim=dim??(FocusRoot==0?Options.Dim:Dim);
        FocusRoot=id;only=null;searchTarget=null;Linking=false;
        if(!Dim)LocalFolds().ExceptWith(Branch(id));
        else if(beforeFocus!=null)localFolds=[..beforeFocus.Folds];
        centers=Layout();Select(id);
        Travel(Fitted(focused),id);Record(previous);
    }
    internal void ExitFocus()
    {
        var previous=StopHere();var view=beforeFocus;beforeFocus=null;
        if(view!=null){RestoreView(view);Record(previous);return;}
        FocusRoot=0;only=null;centers=Layout();RepairSelection();FitMap();
    }
    internal bool EscapeView()
    {
        if(Studying){StopStudy();return true;}
        if(FocusRoot==0&&only==null)return false;
        ExitFocus();return true;
    }
    internal void LocalFold(int id,bool followAgent=false)
    {
        if(!Valid(id))return;
        var before=CaptureFold();
        StopMotion();
        var folds=LocalFolds();
        if(searchTarget is int hit&&Ancestors(hit).Skip(1).Contains(id))folds.Add(id);
        else if(!folds.Add(id))folds.Remove(id);
        searchTarget=null;centers=Layout();RepairSelection();SelectionVersion++;
        if(followAgent)FollowAgent(Watch);
        else if(fit)Frame(fitAll,false);
        AnimateFold(before);Notify();
    }
    internal int Levels(int id)=>Subtree(id).Max(i=>Map.Nodes[i].Depth)-Map.Nodes[id].Depth;
    internal void Depth(int id,int level)
    {
        if(!Valid(id))return;
        var before=CaptureFold();
        var folds=LocalFolds();searchTarget=null;only=null;
        if(id==0){FocusRoot=0;beforeFocus=null;}
        OpenPath(id,folds);
        var branch=Branch(id);
        folds.ExceptWith(branch);
        foreach(int child in branch)
            if(Map.Nodes[child].Children.Count>0&&Map.Nodes[child].Depth-Map.Nodes[id].Depth>=level)folds.Add(child);
        centers=Layout();RepairSelection();SelectionVersion++;
        Travel(Fitted(branch),id);AnimateFold(before);
    }
    internal void ShowPart(int id,string kind)
    {
        if(!Valid(id))return;
        var before=kind is "others" or "next"?CaptureFold():null;
        var folds=LocalFolds();
        searchTarget=null;only=null;
        if(kind=="next")
        {
            var frontier=Subtree(id).Where(i=>Visible(i)&&folds.Contains(i)).ToArray();
            foreach(int i in frontier)
            {
                folds.Remove(i);
                foreach(int child in Map.Nodes[i].Children)if(Map.Nodes[child].Children.Count>0)folds.Add(child);
            }
        }
        else if(kind=="others")
        {
            foreach(var p in Ancestors(id).Skip(1))
                foreach(int sibling in Map.Nodes[p].Children)
                    if(!Ancestors(id).Contains(sibling)&&Map.Nodes[sibling].Children.Count>0)folds.Add(sibling);
        }
        else
        {
            beforeFocus??=CaptureView();
            FocusRoot=0;only=Ancestors(id).ToHashSet();
            if(kind=="links")
                foreach(var e in State.Links.Where(l=>l.From==id||l.To==id))
                    only.UnionWith(Ancestors(e.From==id?e.To:e.From));
            foreach(int node in only)folds.Remove(node);
        }
        centers=Layout();RepairSelection();SelectionVersion++;
        Travel(Fitted(only??(kind=="next"?Branch(id):centers.Keys.ToHashSet())),id);
        AnimateFold(before);
    }
    internal void StartStudy(int id)
    {
        if(!Valid(id))return;
        beforeStudy??=CaptureView();reading=Subtree(id).ToArray();readingIndex=0;
        StudyStep(0);
    }
    internal void StudyStep(int delta)
    {
        if(!Studying)return;
        readingIndex=Math.Clamp(readingIndex+delta,0,reading.Length-1);
        int id=reading[readingIndex];
        if(!Valid(id)){StopStudy();return;}
        if(Options.AutoCollapse)
            localFolds=Map.Nodes.Where(n=>n.Children.Count>0).Select(n=>n.Id).ToHashSet();
        OpenPath(id,LocalFolds());LocalFolds().Remove(id);only=null;
        FindNode(id);
    }
    internal void StopStudy()
    {
        if(beforeStudy is not {} saved)return;
        beforeStudy=null;reading=[];RestoreView(saved);
    }
}

internal sealed partial class AnswerMapPane
{
    readonly StackPanel paths=new();
    string? pathKey;
    void RefreshPath()
    {
        int root=Scene.FocusRoot;
        string key=$"{root}/{Scene.Dim}/{Scene.StudyPosition}/{Scene.Studying}/{Scene.State.Revision}/{Scene.Options.Breadcrumbs}/{Scene.Options.Outside}/{Scene.Restricted}";
        if(key==pathKey)return;
        pathKey=key;paths.Children.Clear();
        if(root==0&&!Scene.Studying&&!Scene.Restricted)return;
        var row=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(7,0,7,4)};
        if(Scene.Studying)
        {
            row.Children.Add(Tool("‹","Назад по ветви",()=>Scene.StudyStep(-1)));
            row.Children.Add(Tool(Scene.StudyPosition,"Завершить изучение",Scene.StopStudy,true));
            row.Children.Add(Tool("›","Дальше по ветви",()=>Scene.StudyStep(1)));
            row.Children.Add(Tool("×","Завершить изучение",Scene.StopStudy));
        }
        if(root!=0||Scene.Restricted)
        {
            row.Children.Add(IconButton("M2 5H10V11H2Z M14 13H22V19H14Z M6 11V16H14","Вся карта",Scene.ExitFocus));
            if(root!=0)
            {
                row.Children.Add(IconButton("M4 13L12 5L20 13M12 5V21","На уровень выше",()=>Scene.FocusBranch(Scene.Map.Nodes[root].Parent)));
                row.Children.Add(IconButton("M3 9V3H9 M15 3H21V9 M21 15V21H15 M9 21H3V15 M9 9H15V15H9Z",
                    "Изолировать ветвь",()=>Scene.FocusBranch(root,false),!Scene.Dim));
                row.Children.Add(IconButton("M2 12Q12 -3 22 12Q12 27 2 12Z M9 12A3 3 0 1 0 15 12A3 3 0 1 0 9 12",
                    "Подсветить ветвь",()=>Scene.FocusBranch(root,true),Scene.Dim));
                if(Scene.Options.Breadcrumbs)foreach(int id in Scene.Ancestors(root).Reverse())
                {
                    if(id!=0)row.Children.Add(Label("›"));
                    var title=Scene.Map.Nodes[id].Title;
                    row.Children.Add(Tool(title.Short(28),title,()=>Scene.FocusBranch(id),id==root));
                }
                foreach(int id in Scene.ExternalTargets)
                {
                    var title=Scene.Map.Nodes[id].Title;
                    row.Children.Add(Tool("↗ "+title.Short(22),"Внешняя связь · "+title,()=>Scene.FindNode(id)));
                }
            }
        }
        paths.Children.Add(new ScrollViewer{Content=row,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled});
    }
    MapAction DepthMenu(int id,string title)
    {
        int max=Scene.Levels(id);
        return new(title,Children:[new("Только корень",()=>Scene.Depth(id,0)),
            ..Enumerable.Range(1,Math.Max(0,max-1)).Select(n=>new MapAction("Глубина · "+n,()=>Scene.Depth(id,n))),
            new("Все уровни",()=>Scene.Depth(id,int.MaxValue))]);
    }
    MapAction ViewActions(int id)=>new("Вид",Children:[
        new("Сфокусироваться на ветви  ·  Ctrl+Shift+F",()=>Scene.FocusBranch(id),id!=0),
        new("Показать всю ветвь",Scene.FitBranch),
        new("Изучить последовательно",()=>Scene.StartStudy(id)),SeparatorAction,
        DepthMenu(id,"Уровни ветви"),new("Раскрыть на один уровень",()=>Scene.ShowPart(id,"next")),
        new("Раскрыть полностью",()=>Scene.Depth(id,int.MaxValue)),
        new("Свернуть вложенные ветви",()=>Scene.Depth(id,1)),
        new("Свернуть остальные ветви",()=>Scene.ShowPart(id,"others")),
        new("Показать только путь к узлу",()=>Scene.ShowPart(id,"path")),
        new("Фокус на связях",()=>FocusRelations(id),Scene.Neighbors(id).Any()),
        new("Показать связанные узлы",()=>Scene.ShowPart(id,"links"))]);
}
