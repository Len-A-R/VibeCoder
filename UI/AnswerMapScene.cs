using SkiaSharp;

namespace VibeCoder;

// Shared hit testing, camera and drawing for WPF and Avalonia. All coordinates are DIPs.
internal sealed partial class AnswerMapScene
{
    const float W=(float)AnswerMap.Width,H=(float)AnswerMap.Height;
    internal AnswerMap Map {get;private set;}
    readonly List<(MapState State,int Selected)> undo=[],redo=[];
    string lastAgentTask="";
    internal bool CanUndo=>Writable&&undo.Count!=0&&!Saving;
    internal bool CanRedo=>Writable&&redo.Count!=0&&!Saving;
    internal bool Overview {get;private set;}
    internal void ToggleOverview(){Overview=!Overview;Notify();}
    internal int[] Search(string input)
    {
        string filter=input.Trim();
        if(filter=="")return [];
        bool Match(string? s)=>s?.Contains(filter,StringComparison.OrdinalIgnoreCase)==true;
        var connected=State.Links.Where(l=>Match(l.Label)).SelectMany(l=>new[]{l.From,l.To}).ToHashSet();
        return Map.Nodes.Where(n=>{
            if(n.Omitted)return false;
            var style=State.Styles.GetValueOrDefault(n.Id);
            var d=style?.Details;
            return Match(n.Title)||Match(n.Text)||Match(style?.Comment)||Match(style?.Region)||connected.Contains(n.Id)||
                Match(d?.Zone)||Match(d?.Tag)||Match(d?.Checklist)||Match(d?.Formula)||Match(d?.Url);
        }).Select(n=>n.Id).ToArray();
    }
    internal MapState State {get;private set;}
    internal int Selected {get;private set;}
    internal int EditingNode=-1;
    internal MapLink? EditingLink;
    internal static float NodeFont(MapNode node)=>node.Depth==0?14:13;
    internal static float TextInset(MapStyle? style)=>style?.Icon is >0?35:16;
    internal static bool HasBadge(MapStyle? style)=>Badge(style?.Details)!="";
    internal MapNode Current=>Map.Nodes[Selected];
    internal bool Linking {get;private set;}
    internal bool Saving {get;private set;}
    internal bool Writable {get;}
    internal string Error {get;private set;}="";
    internal float Scale {get;private set;}=1;
    internal event Action? Changed,Redraw;
    internal event Action<MapNode>? Jump;
    readonly Func<MapEdit,Task<MapState>> save;
    Dictionary<int,MapPoint> centers;
    float width,height,tx,ty;
    bool fit=true,fitAll,dragged,compact;
    int? pressed;
    MapPoint down,original,origin;
    internal AnswerMapScene(AnswerMap map,MapState state,bool writable,Func<MapEdit,Task<MapState>> save)
    {
        Map=map.Edited(state);State=state;Writable=writable;this.save=save;
        fitAll=MapStructures.Special(state.Arrangement)||state.Summaries.Count>0||state.ImportedImages is {Count:>0}&&Map.Nodes.Count<=24;
        centers=Layout();
        Selected=0;
    }

    void Notify(){Changed?.Invoke();Redraw?.Invoke();}
    internal void Resize(double w,double h)
    {
        if(w<=0||h<=0)return;
        if(EditingNode>=0||EditingLink!=null)
        {
            StopMotion();width=(float)w;height=(float)h;
            if(EditingNode>=0&&centers.ContainsKey(EditingNode))EnsureVisible(EditingNode);
            if(EditingLink is {} link&&PathFor(link) is {} curve)
            {
                var pill=LinkLabel(curve,link.Label,link.Design?.Text);
                var point=Screen(new(pill.MidX,pill.MidY));
                tx+=Bound(point.X,width,85);ty+=Bound(point.Y,AvailableHeight,24);
            }
            Redraw?.Invoke();return;
        }
        if(compact!=(w<455))
        {
            compact=w<455;fit=true;
            centers=Layout();
        }
        if(!fit){tx+=((float)w-width)/2;ty+=((float)h-height)/2;}
        width=(float)w;height=(float)h;
        if(fit)Frame(fitAll);else Redraw?.Invoke();
    }
    static float Bound(float value,float span,float padding)
    {
        padding=Math.Min(padding,span/2);
        return Math.Clamp(value,padding,span-padding)-value;
    }
    // The navigation overlay stays pinned when the keyboard resizes the viewport.
    float AvailableHeight=>Math.Max(height*.5f,height-60);
    void EnsureVisible(int id)
    {
        var title=TitleBox(id);var p=Screen(new(title.MidX,title.MidY));
        float dx=Bound(p.X,width,title.Width*Scale/2+12);
        float dy=Bound(p.Y,AvailableHeight,title.Height*Scale/2+8);
        if(dx!=0||dy!=0){tx+=dx;ty+=dy;fit=false;}
    }
    // Width at the left edge taken by the floating tools. A fitted map stays clear of it.
    internal float Reserve;
    internal void Frame(bool all=true,bool notify=true)
    {
        StopMotion();fit=true;fitAll=all;
        float reserve=this.width>Reserve*5?Reserve:0;
        float width=this.width-reserve;
        double x0=centers.Values.Min(p=>p.X)-W/2,x1=centers.Values.Max(p=>p.X)+W/2;
        double y0=centers.Values.Min(p=>p.Y)-H/2,y1=centers.Values.Max(p=>p.Y)+H/2;
        DecorationBounds(ref x0,ref y0,ref x1,ref y1);
        if(State.Arrangement is "table" or "grid"){x0-=15;x1+=15;y0-=23;y1+=23;}
        float minimum=all?.0001f:compact?.94f:.70f;
        Scale=Math.Clamp((float)Math.Min((width-28)/(x1-x0),(AvailableHeight-28)/(y1-y0)),minimum,1.12f);
        tx=(float)(reserve+width/2-(x0+x1)*Scale/2);
        ty=(float)(AvailableHeight/2-(y0+y1)*Scale/2);
        if(!all)
        {
            if((x1-x0)*Scale>width-28)tx=(float)(reserve+14-x0*Scale);
            if((y1-y0)*Scale>AvailableHeight-28)ty=(float)(14-y0*Scale);
        }
        if(notify)Notify();
    }
    internal void Zoom(double factor,double? x=null,double? y=null)
    {
        StopMotion();
        Manual();
        var center=new MapPoint(x??width/2,y??height/2);
        TransformView(Scale*factor,Scale,MapAnchor(center),center);Notify();
    }
    MapPoint MapAnchor(MapPoint screen)=>new((screen.X-tx)/Scale,(screen.Y-ty)/Scale);
    // Keep the map point under the fingers anchored, even at the zoom limits.
    void TransformView(double target,float initial,MapPoint anchor,MapPoint center)
    {
        Scale=Math.Clamp((float)target,Math.Min(.01f,initial),4f);
        tx=(float)(center.X-anchor.X*Scale);
        ty=(float)(center.Y-anchor.Y*Scale);
        fit=false;
    }
    internal bool Pinching {get;private set;}
    MapPoint pinchAnchor;
    float pinchScale;
    double pinchSpan;
    static MapPoint Midpoint(MapPoint a,MapPoint b)=>new((a.X+b.X)/2,(a.Y+b.Y)/2);
    static double FingerSpan(MapPoint a,MapPoint b)=>Math.Max(8,double.Hypot(a.X-b.X,a.Y-b.Y));
    internal void BeginPinch(MapPoint a,MapPoint b)
    {
        if(pressed!=null)CancelDrag();
        StopMotion();Manual();Pinching=true;
        pinchScale=Scale;pinchAnchor=MapAnchor(Midpoint(a,b));pinchSpan=FingerSpan(a,b);
    }
    internal void Pinch(MapPoint a,MapPoint b)
    {
        if(!Pinching)return;
        TransformView(pinchScale*FingerSpan(a,b)/pinchSpan,pinchScale,pinchAnchor,Midpoint(a,b));
        Redraw?.Invoke();
    }
    internal void EndPinch()
    {
        if(!Pinching)return;
        Pinching=false;Notify();
    }
    internal void Select(int id,bool center=false)
    {
        if(!centers.TryGetValue(id,out var p))return;
        if(Linking)
        {
            if(Selected!=id)_=FinishLink(id);
            Notify();return;
        }
        AnalysisCamera?.Invoke();
        ClearEdge();ClearObject();ResetSelection();ResetTarget(true);Selected=id;Error="";
        if(center)
        {
            Travel(new((float)p.X,(float)p.Y,Math.Max(.85f,Scale)),id);return;
        }
        Notify();
    }
    internal void ToggleLink()=>StartLink();
    internal void ShowSource()=>Jump?.Invoke(Current);
    MapLink? preview;
    int? searchTarget;
    internal void FindNode(int? id,bool record=true)
    {
        var previous=StopHere();
        if(id is int target)
        {
            if(!Valid(target))return;
            Linking=false;
            if(FocusRoot!=0&&!focused.Contains(target)||only!=null&&!only.Contains(target))
            {FocusRoot=0;only=null;beforeFocus=null;}
        }
        searchTarget=id;
        centers=Layout();
        if(id is int node){Select(node,true);if(record)Record(previous);}
        else
        {
            RepairSelection();
            Select(Selected,true);
        }
    }
    (float Zoom,float X,float Y,bool Fit) beforePreview;
    Dictionary<int,MapPoint> Layout()=>ProjectLayout();
    internal void Preview(MapLink? link)
    {
        StopMotion();
        if(preview==null)beforePreview=(Scale,tx,ty,fit);
        pressed=null;preview=link;centers=Layout();
        if(link==null)
        {
            RepairSelection();
            (Scale,tx,ty,fit)=beforePreview;
            if(fit)Frame(fitAll);else Notify();return;
        }
        Travel(Fitted([link.From,link.To],1.1f));
    }
    internal void RenameProject(AnswerMap renamed)
    {
        Map=renamed.Edited(State);
        centers=Layout();
        if(fit)Frame(fitAll);else Notify();
    }
    internal void UpdateState(MapState state)
    {
        if(Saving||state.Revision<=State.Revision)return;
        StopMotion();pressed=null;
        undo.Clear();redo.Clear();preview=null;searchTarget=null;Linking=false;ResetSelection();ClearEdge();ClearObject();ResetTarget(HasTopic);
        if(state.Arrangement!=State.Arrangement||state.Design.Direction!=State.Design.Direction)fit=fitAll=true;
        if(state.Parents.Count<State.Parents.Count)RepairAfterRemoval(state);
        State=state;Map=Map.Original.Edited(state);centers=Layout();
        if(Selected>=Map.Nodes.Count)Selected=0;
        RepairSelection();
        if(fit)Frame(fitAll);else Notify();
    }
    internal IEnumerable<MapLink> Related=>State.Links.Where(e=>e.From==Selected||e.To==Selected);
    internal Task Edit(MapEdit edit)=>Change(edit,0);
    internal Task Undo()=>CanUndo?Change(new("restore",Snapshot:undo[^1].State),-1):Task.CompletedTask;
    internal Task Redo()=>CanRedo?Change(new("restore",Snapshot:redo[^1].State),1):Task.CompletedTask;
    async Task Change(MapEdit edit,int direction)
    {
        if(Saving||preview!=null&&edit.Action is not ("accept" or "accept-all"))return;
        if(!Writable&&edit.Action is not ("fold" or "expand" or "toggle"))return;
        var beforeFold=edit.Action is "fold" or "expand"?CaptureFold():null;
        bool insertedTopic=false,reorient=false;
        StopMotion();Saving=true;
        try
        {
            Error="";
            var before=(State,Selected);
            var next=Writable?await save(edit with{Expected=State.Revision}):Map.Apply(State,edit);
            if(Writable)
            {
                if(direction!=0)
                {
                    var history=direction<0?undo:redo;
                    Selected=history[^1].Selected;history.RemoveAt(history.Count-1);
                }
                else redo.Clear();
                var stack=direction<0?redo:undo;
                if(edit.Author==null||edit.Author.TaskId!=lastAgentTask)
                {
                    stack.Add(before);if(stack.Count>40)stack.RemoveAt(0);
                }
                lastAgentTask=edit.Author?.TaskId??"";
            }
            if(direction!=0||edit.Action is "restore-version" or "delete" or "delete-set" or "create" or "child" or "sibling" or "fold" or "include")ResetSelection();
            if(edit.Action=="delete-set"){Selected=0;SelectionMode=fresh=false;}
            if(edit.Action=="delete-objects")ClearSelection(false);
            if(edit.Action=="delete")
            {
                int parent=Map.Nodes[edit.Node].Parent;
                var removed=new HashSet<int>{edit.Node};
                foreach(var n in Map.Nodes.OrderBy(n=>n.Depth))if(removed.Contains(n.Parent))removed.Add(n.Id);
                Selected=parent-removed.Count(i=>i<parent&&Map.Custom(i));
            }
            if(edit.Action is "delete" or "delete-set" or "fold" or "restore" or "create" or "child" or "sibling")searchTarget=null;
            insertedTopic=next.Parents.Count>State.Parents.Count;
            if(edit.Action=="fold"&&localFolds!=null)
            {
                if(next.Folded.Contains(edit.Node))localFolds.Add(edit.Node);
                else localFolds.Remove(edit.Node);
            }
            if(edit.Action=="expand")localFolds=null;
            if(edit.Action=="restore-version")ResetTransient();
            else if(next.Parents.Count<State.Parents.Count)RepairAfterRemoval(next);
            reorient=next.Design.Direction!=State.Design.Direction;
            ClearObject();State=next;Map=Map.Original.Edited(next);AfterLinkChange(edit);
            if(edit.Action is "change-zone" or "draw-zone")ZoneSelection=edit.Zone?.Id;
            if(edit.Action=="metadata"&&edit.Item>0&&Selected==edit.Node)ArtIndex=edit.Item-1;
            if(edit.Action=="place-art"&&edit.Node==edit.Target&&Selected==edit.Node)ArtIndex=edit.Item;
            RepairTarget(edit);
            if(edit.Action is "create" or "child" or "sibling" or "floating")
            {
                Selected=Map.Nodes.Count-1;ResetSelection();searchTarget=null;
            }
            if(edit.Action=="summary")
            {
                ClearSelection(false);
                var owners=(edit.Selection??[edit.Node]).Distinct().Order();
                if(next.Summaries.FirstOrDefault(s=>s.Members.Order().SequenceEqual(owners)) is {} added)
                {Selected=added.Topic;ResetTarget(true);}
            }
            if(edit.Action=="paste"&&edit.Fragment is {} fragment)
            {
                Selected=Map.Nodes.Count-fragment.Topics.Length;ResetSelection();ResetTarget(true);searchTarget=null;
            }
            if(edit.Action=="link")Selected=edit.Node;
        }
        catch(Exception ex){Error=ex.Message.Short(140);}
        finally
        {
            Saving=false;
            if(insertedTopic||edit.Action=="reparent")
            {
                only=null;
                if(FocusRoot!=0&&Valid(FocusRoot)&&!Branch(FocusRoot).Contains(Selected))FocusRoot=0;
                if(Valid(Selected)&&localFolds!=null)OpenPath(Selected,localFolds);
            }
            centers=Layout();
            RepairSelection();
            others.RemoveWhere(i=>!centers.ContainsKey(i)||i==Selected);
            if(edit.Action is "layout" or "arrange" or "restore-version"||reorient)Frame();
            else if(edit.Action is "create" or "child" or "sibling" or "floating" or "summary" or "paste" or "reparent"&&Error=="")
            {
                if(fit)Frame(fitAll);
                EnsureVisible(Selected);Notify();
            }
            else if(fit)Frame(fitAll);
            else Notify();
        }
        if(Error=="")AnimateFold(beforeFold);
        if(Error==""&&Writable)
        {
            if(insertedTopic&&edit.Action is "child" or "sibling" or "summary" or "floating" or "create")
                Quick?.Invoke(Selected);
            if(edit.Action=="draw-zone"&&ChosenZone is {} zone)ZoneName?.Invoke(zone);
        }
    }
    internal Task Reveal(int id)
    {
        if(Valid(id))
        {
            OpenPath(id,LocalFolds());
            FindNode(id);
        }
        return Task.CompletedTask;
    }

    internal MapPoint Position(int id)=>new(centers[id].X*Scale+tx,centers[id].Y*Scale+ty);
    internal int Hit(double x,double y)
    {
        var point=World(x,y);
        if(centers.ContainsKey(Selected)&&Box(Selected).Contains(point.X,point.Y))return Selected;
        foreach(var id in centers.Keys)if(Box(id).Contains(point.X,point.Y))return id;
        return -1;
    }
    readonly HashSet<int> others=[];
    int anchor=-1;
    bool additive,range,boxMode,fresh;
    MapPoint corner;
    Dictionary<int,MapPoint> moving=[];
    internal bool SelectionMode {get;private set;}
    internal int[] Selection=>HasTopic?[Selected,..others.Order()]:[];
    internal int SelectionCount=>HasTopic?1+others.Count:0;
    internal int SelectionVersion {get;private set;}
    internal event Action<int>? Quick;
    internal void QuickTitle(int id)
    {
        if(!Writable||Saving||Linking||preview!=null||!centers.ContainsKey(id))return;
        Select(id);Quick?.Invoke(id);
    }
    void ResetSelection()
    {
        ClearPicks();others.Clear();anchor=-1;SelectionVersion++;
    }
    internal void SelectionTool()
    {
        if(Saving||preview!=null)return;
        ClearObject();ClearEdge();Linking=false;SelectionMode=!SelectionMode;fresh=SelectionMode;
        if(!SelectionMode)ResetSelection();
        SelectionVersion++;Notify();
    }
    internal void ClearSelection(bool notify=true)
    {
        ClearObject();ClearEdge();SelectionMode=fresh=Linking=false;ResetSelection();ResetTarget();Selected=VisibleRoot;
        if(notify)Notify();
    }
    internal void Choose(IEnumerable<int> ids,int lead=-1)
    {
        AnalysisCamera?.Invoke();
        ClearPicks();ClearObject();ClearEdge();var set=ids.Where(centers.ContainsKey).ToHashSet();
        if(set.Count==0){ClearSelection();return;}
        ResetTarget(true);Selected=set.Contains(lead)?lead:set.Min();
        others.Clear();others.UnionWith(set);others.Remove(Selected);
        fresh=false;Error="";SelectionVersion++;Notify();
    }
    int[] VisibleOrder()
    {
        var ids=new List<int>();
        void Visit(int id)
        {
            if(!centers.ContainsKey(id))return;
            ids.Add(id);
            foreach(int child in Map.Nodes[id].Children)Visit(child);
        }
        Visit(VisibleRoot);return ids.ToArray();
    }
    internal void SelectAll()=>Choose(VisibleOrder().Where(i=>i>0),Selected);
    void Extend(int id)
    {
        if(anchor<0||!centers.ContainsKey(anchor))anchor=Selected;
        var ids=VisibleOrder();
        int a=Array.IndexOf(ids,anchor),b=Array.IndexOf(ids,id);
        Choose(ids.Skip(Math.Min(a,b)).Take(Math.Abs(a-b)+1),id);
    }
    internal void Press(double x,double y,bool toggle=false,bool shift=false,bool pan=false,bool touch=false)
    {
        if(!pan&&!toggle&&!shift&&MovingFoldAt(x,y) is >=0 and var movingFold)
        {
            pressed=-9;pressedFold=movingFold;down=new(x,y);dragged=false;return;
        }
        previewTopic=-1;StopMotion();
        if(!pan&&!Linking&&HintAt(x,y) is {} hint){downHint=hint;pressed=-8;return;}
        if(pan){Manual();pressed=-5;dragged=false;down=new(x,y);origin=new(tx,ty);return;}
        if(Overview&&NavigateOverview(x,y,false)){Manual();pressed=-2;return;}
        ClearPicture();previewBranch=false;branchDrop=null;dragIds=[];
        int id=Hit(x,y);pressed=id;dragged=false;
        down=corner=new(x,y);origin=new(tx,ty);
        if(!toggle&&!shift&&!SelectionMode&&MovingSelection(id,x,y))return;
        if((toggle||SelectionMode)&&!shift&&TogglePart(id,x,y)){pressed=-6;return;}
        if(id<0&&!toggle&&!shift&&!SelectionMode&&TargetPress(x,y)){pressed=-6;return;}
        if(!toggle&&!shift&&(!SelectionMode||ZoneMode)&&ObjectPress(x,y,id)){pressed=-4;return;}
        if(!toggle&&!shift&&EdgePress(x,y,id)){pressed=-3;return;}
        additive=toggle;range=shift;
        boxMode=id<0&&(!touch||SelectionMode||toggle||shift)&&!Linking&&preview==null;
        moving.Clear();
        if(id>=0)
        {
            original=centers[id];
            dragIds=Selection.Contains(id)&&SelectionCount>1?AnswerMap.TopLevel(Map.Nodes,Selection):[id];
            if(others.Count>0&&(id==Selected||others.Contains(id)))
                foreach(int item in Selection)moving[item]=centers[item];
            else
            {
                moving[id]=original;
                if((State.Design.Free&&Map.Nodes[id].Depth==1||State.Floating.ContainsKey(id)||SelectedSummary?.Topic==id)&&others.Count==0)
                {
                    void Include(int n)
                    {
                        foreach(int child in Map.Nodes[n].Children)
                            if(centers.TryGetValue(child,out var point)){moving[child]=point;Include(child);}
                    }
                    Include(id);
                }
            }
        }
    }
    internal void Move(double x,double y)
    {
        if(pressed is not int id)return;
        if(id is -6 or -8 or -9)return;
        if(id==-7){MovePicked(x,y);return;}
        if(id==-5)
        {
            if(!dragged&&Math.Abs(x-down.X)+Math.Abs(y-down.Y)<5)return;
            dragged=true;tx=(float)(origin.X+x-down.X);ty=(float)(origin.Y+y-down.Y);fit=false;Redraw?.Invoke();return;
        }
        if(id==-4){ObjectMove(x,y);return;}
        if(id==-2){NavigateOverview(x,y,true);return;}
        if(id==-3){DragLink(x,y);return;}
        double dx=x-down.X,dy=y-down.Y;
        if(!dragged&&Math.Abs(dx)+Math.Abs(dy)<5)return;
        dragged=true;
        if(boxMode){corner=new(x,y);Redraw?.Invoke();return;}
        fit=false;
        if(id<0||!Writable||Linking||Saving||preview!=null){Manual();tx=(float)(origin.X+dx);ty=(float)(origin.Y+dy);}
        else
        {
            dragDelta=new((float)(dx/Scale),(float)(dy/Scale));
            previewBranch=CanPreview(id);
            if(!previewBranch)foreach(var (item,pos) in moving)centers[item]=new(pos.X+dx/Scale,pos.Y+dy/Scale);
            branchDrop=LocateDrop(id,x,y);
        }
        Redraw?.Invoke();
    }
    internal void CancelDrag(){previewBranch=false;pickedDelta=default;branchDrop=null;dragIds=[];CancelObject();pressed=null;dragEdge=pressedEdge=null;handle=-1;boxMode=false;centers=Layout();Redraw?.Invoke();}
    SKRect Rectangle()=>new((float)Math.Min(down.X,corner.X),(float)Math.Min(down.Y,corner.Y),
        (float)Math.Max(down.X,corner.X),(float)Math.Max(down.Y,corner.Y));
    void DrawSelection(SKCanvas canvas,float density,SKColor accent)
    {
        canvas.Save();canvas.Scale(density);
        using var paint=new SKPaint{IsAntialias=true,Color=accent.WithAlpha(40)};
        var bounds=Rectangle();canvas.DrawRect(bounds,paint);
        paint.Style=SKPaintStyle.Stroke;paint.Color=accent;paint.StrokeWidth=1.4f;
        canvas.DrawRect(bounds,paint);canvas.Restore();
    }
    internal void Release(double x,double y)
    {
        if(pressed is not int id)return;
        pressed=null;
        if(id==-9)
        {
            if(Visible(pressedFold)&&Math.Abs(x-down.X)+Math.Abs(y-down.Y)<5)ToggleBranch(pressedFold);
            return;
        }
        if(id==-8)
        {
            if(downHint is {} hint&&HintAt(x,y)?.Node==hint.Node){Manual();_=Reveal(hint.Node);}
            downHint=null;return;
        }
        if(id==-7){FinishPicked();return;}
        if(id==-5){if(!dragged&&Math.Abs(x-down.X)+Math.Abs(y-down.Y)<5)ContextAt(x,y);return;}
        if(id==-2){EndOverview();return;}
        if(id==-6||preview!=null)return;
        if(id==-4){_=ObjectRelease(x,y);return;}
        if(id==-3){EndLink(x,y);return;}
        if(boxMode&&dragged)
        {
            boxMode=false;corner=new(x,y);anchor=-1;
            var bounds=Rectangle();
            var set=centers.Keys.Where(i=>{
                var pos=Position(i);
                var card=Card(i);
                return bounds.IntersectsWith(SKRect.Create((float)(pos.X-card.Width*Scale/2),(float)(pos.Y-card.Height*Scale/2),
                    (float)card.Width*Scale,(float)card.Height*Scale));
            }).ToArray();
            Marquee(bounds,set);
            return;
        }
        boxMode=false;
        if(id<0)
        {
            if(!dragged&&!Linking)
            {
                ClearSelection();
                var point=World(x,y);
                if(Writable&&VisibleZones.LastOrDefault(z=>ZoneRect(z).Contains(point.X,point.Y)) is {} zone)
                {ZoneSelection=zone.Id;SelectionVersion++;Notify();ZoneName?.Invoke(zone);}
            }
            return;
        }
        if(!centers.ContainsKey(id))return;
        if(dragged)
        {
            if(!Writable||Linking||Saving)return;
            if(FinishBranchDrop(id,x,y))return;
            if(State.Floating.ContainsKey(id))
            {
                if(!State.Design.Flexible)
                {
                    var p=World(x,y);
                    int parent=centers.Keys.FirstOrDefault(n=>n<id&&Box(n).Contains(p.X,p.Y),-1);
                    if(parent>=0){_=Edit(new("attach",id,parent));return;}
                }
                moving.Clear();
            }
            if(moving.Count>1&&others.Count==0&&State.Summaries.Any(s=>s.Topic==id))moving.Clear();
            if(moving.Count>1)
            {
                _=Edit(new("move-set",Selection:moving.Keys.ToArray(),X:centers[id].X-original.X,Y:centers[id].Y-original.Y));
                return;
            }
            var delta=State.Offsets.GetValueOrDefault(id);
            ResetTarget(true);Selected=id;ResetSelection();
            _=Edit(new("move",id,X:delta.X+centers[id].X-original.X,Y:delta.Y+centers[id].Y-original.Y));
            return;
        }
        if(Hit(x,y)!=id)return;
        if(!Linking&&range){Extend(id);return;}
        if(!Linking&&(additive||SelectionMode))
        {
            anchor=-1;
            if(fresh&&!additive){Choose([id],id);return;}
            var set=Selection.ToHashSet();
            if(!set.Add(id)&&set.Count>1)set.Remove(id);
            Choose(set,id);return;
        }
        if(!Linking&&!Simplified(id)&&RichTitle(id,null,default,default,World(x,y)) is {} run)
        {
            if(run.ProjectLink is {} file&&OpenProjectLink!=null){OpenProjectLink(file);return;}
            if(run.Url is {} url&&Uri.TryCreate(url,UriKind.Absolute,out var uri)&&uri.Scheme is "http" or "https")
            {OpenMarkdownLink?.Invoke(url);return;}
        }
        if(!Linking&&FoldButton(id,World(x,y))){ToggleBranch(id);return;}
        Select(id);
    }
    internal void Step(int delta,bool extend=false)
    {
        if(preview!=null)return;
        var ids=VisibleOrder();
        int id=ids[Math.Clamp(Array.IndexOf(ids,Selected)+delta,0,ids.Length-1)];
        if(!extend){Select(id,Options.Center);if(!Options.Center)EnsureVisible(id);return;}
        Extend(id);
        var p=Position(id);
        if(p.X<0||p.X>width||p.Y<0||p.Y>height)
        {
            var target=centers[id];Travel(new((float)target.X,(float)target.Y,Scale),id);
        }
    }

    static readonly SKColor[] light=[new(36,99,191),new(17,126,108),new(131,81,176),new(184,103,30),new(178,61,103)];
    static readonly SKColor[] night=[new(119,176,255),new(88,207,181),new(197,152,250),new(252,182,104),new(244,139,172)];
    static readonly Lazy<SKTypeface> regular=new(()=>SKTypeface.FromFamilyName(OperatingSystem.IsWindows()?"Segoe UI":"sans-serif")??SKTypeface.Default);
    static readonly Lazy<SKTypeface> bold=new(()=>SKTypeface.FromFamilyName(OperatingSystem.IsWindows()?"Segoe UI":"sans-serif",SKFontStyle.Bold)??SKTypeface.Default);
    static SKColor Mix(SKColor a,SKColor b,float t)=>new((byte)(a.Red*(1-t)+b.Red*t),(byte)(a.Green*(1-t)+b.Green*t),(byte)(a.Blue*(1-t)+b.Blue*t));
    internal Action<int>? Painted {get;set;}
    internal void Paint(SKCanvas canvas,float density,bool dark)
    {
        if(foldTransition is {} motion&&!exporting&&!Transient)
        {
            PaintFold(canvas,density,dark,motion);return;
        }
        if(effect==null||Phase>=1||previousPositions==null||Interacting||effect.Tool.Contains("delete"))
        {PaintFrame(canvas,density,dark);return;}
        var current=centers;
        float t=Phase;t=t*t*(3-2*t);
        var animated=new Dictionary<int,MapPoint>(current.Count);
        foreach(var (id,p) in current)
            animated[id]=previousPositions.TryGetValue(id,out var old)?new(old.X+(p.X-old.X)*t,old.Y+(p.Y-old.Y)*t):p;
        try{centers=animated;PaintFrame(canvas,density,dark);}
        finally{centers=current;}
    }
    void PaintFrame(SKCanvas canvas,float density,bool dark)
    {
        CommentBox=default;
        densityFactor=Math.Clamp(MathF.Sqrt(density),1,1.15f);
        bool silhouetteMode=!exporting&&Options.SemanticZoom&&Scale*densityFactor<.15f&&
            pressed is null or -5 or -2&&!Linking&&EditingNode<0&&EdgeSelection==null&&preview==null&&(FocusRoot==0||!Dim);
        if(!silhouetteMode)ClearPicture();
        if(Slide is {} slide){PaintSlide(canvas,density,dark,slide);return;}
        var bg=dark?new SKColor(30,34,40):new SKColor(248,250,252);
        bg=Resolve(State.Design.Background,bg);
        if(State.Design.Background!="")dark=Contrast(bg)==SKColors.White;
        var paper=dark?new SKColor(41,46,53):SKColors.White;
        var ink=dark?new SKColor(232,237,245):new SKColor(33,43,59);
        var palette=Palette(dark);
        var edge=Mix(bg,ink,.19f);
        var independent=new HashSet<int>();
        var attached=new Dictionary<int,SKColor>();
        void MarkBranch(int id,SKColor? tint)
        {
            independent.Add(id);
            if(tint is {} c)attached[id]=c;
            foreach(int child in Map.Nodes[id].Children)MarkBranch(child,tint);
        }
        foreach(var summary in State.Summaries)
        {
            var tone=Resolve(State.Format(summary.Topic).Branch?.Color??"",NodeTone(Map.Nodes[summary.Members[0]],palette,dark));
            MarkBranch(summary.Topic,tone);
        }
        foreach(int id in State.Floating.Keys)MarkBranch(id,null);
        SKColor ColorFor(MapNode node)=>attached.TryGetValue(node.Id,out var tone)&&State.Styles.GetValueOrDefault(node.Id)?.Color is not >0?
            tone:NodeTone(node,palette,dark);
        var active=Related.Where(ShowRelation).Select(e=>e.From==Selected?e.To:e.From).ToHashSet();
        canvas.Clear(bg);canvas.Save();canvas.Scale(density);
        using var paint=new SKPaint{IsAntialias=true,Color=Mix(bg,ink,.10f)};
        if(!exporting&&State.Design.Background==""&&State.Design.Variant==0)for(float x=tx%21;x<width;x+=21)for(float y=ty%21;y<height;y+=21)canvas.DrawCircle(x,y,.9f,paint);
        PaintParentFragment(canvas,ink,paper,palette[0]);
        canvas.Translate(tx,ty);canvas.Scale(Scale);
        PaintZones(canvas,dark,ink,palette[0]);
        if(!silhouetteMode&&MapStructures.Special(State.Arrangement))Structure(canvas,ink,bg,ColorFor,independent);
        DrawRegions(canvas,dark,ink);
        paint.Style=SKPaintStyle.Stroke;paint.StrokeCap=SKStrokeCap.Round;
        var detached=State.Summaries.Select(s=>s.Topic).Concat(State.Floating.Keys).ToHashSet();
        bool highlight=FocusRoot!=0&&Dim&&preview==null;
        void Branches(bool front)
        {
            HashSet<int>? lists=null;
            foreach(int id in centers.Keys)
            {
                if(id==0||detached.Contains(id)||highlight&&(focused.Contains(id)&&id!=FocusRoot)!=front)continue;
                var n=Map.Nodes[id];int a=n.Parent;
                if(!centers.TryGetValue(a,out var from))continue;
                var to=centers[id];
                if(!exporting)
                {
                    var parentBox=Box(a);var childBox=Box(id);
                    if(tx+Math.Max(parentBox.Right,childBox.Right)*Scale < -24||
                       ty+Math.Max(parentBox.Bottom,childBox.Bottom)*Scale < -24||
                       tx+Math.Min(parentBox.Left,childBox.Left)*Scale > width+24||
                       ty+Math.Min(parentBox.Top,childBox.Top)*Scale > height+24)continue;
                }
                var inherited=State.BranchStructure(a,Map.Nodes);
                var configured=State.ResolveBranch(a,Map.Nodes);
                var stroke=configured??new(Taper:a==0);
                if(inherited==5||inherited==0&&!independent.Contains(id)&&
                   (State.Arrangement=="outline"||State.Arrangement=="auto"&&compact||
                    a!=0&&State.Arrangement is "timeline" or "grid"))
                {
                    if((lists??=[]).Add(a))
                        DrawListBranches(canvas,a,stroke,inherited==5,ColorFor,detached);
                    continue;
                }
                var tint=ColorFor(n);
                paint.Color=Resolve(stroke.Color,tint);paint.StrokeWidth=stroke.Width==0?1.7f:stroke.Width;
                if(!independent.Contains(id)&&inherited==0&&
                   (n.Depth==1&&State.Arrangement is "timeline" or "fishbone"||configured==null)&&
                   StructureEdge(canvas,paint,id,
                    (float)from.X,(float)from.Y,(float)to.X,(float)to.Y))continue;
                var axes=State.Orientation(compact);
                bool vertical=inherited is 3 or 4||inherited==0&&(!independent.Contains(id)&&
                    State.Arrangement is "tree" or "vertical" or "mind" or "auto" or "fishbone"?axes.Vertical:
                    Math.Abs(to.X-from.X)<W*.75&&Math.Abs(to.Y-from.Y)>H);
                int side=vertical?(to.Y>from.Y?3:1):(to.X>from.X?2:4);
                var start=Port(a,side);var finish=Port(id,(side+1)%4+1);
                if(!vertical&&ShapeFor(Map.Nodes[a],State.Format(a))==6)start.Y=Box(a).Bottom;
                if(!vertical&&ShapeFor(n,State.Format(id))==6)finish.Y=Box(id).Bottom;
                if(Appearing(id))finish=new(start.X+(finish.X-start.X)*Phase,start.Y+(finish.Y-start.Y)*Phase);
                DrawBranch(canvas,FoldPort(a,start),FoldPort(id,finish),stroke,tint,n.Depth,vertical,id);
            }
        }
        if(silhouetteMode)PaintSilhouette(canvas,dark,palette,paper);
        else
        {
            Branches(false);
            DrawLinks(canvas,paper,ink,palette,false);
        }
        using var small=new SKPaint{IsAntialias=true};
        void Node(int id)
        {
            if(Proof!=null&&!Proof.Contains(id))
            {
                using var faded=new SKPaint{Color=SKColors.White.WithAlpha(72)};
                canvas.SaveLayer(faded);
                try{DrawNode(id);}finally{canvas.Restore();}
            }
            else if(foldOpacity!=null&&foldOpacity.TryGetValue(id,out float opacity))FoldCard(canvas,id,opacity,DrawNode);
            else DrawNode(id);
        }
        void DrawNode(int id)
        {
            CardBody(id);
            if(!exporting&&!Transient&&Scale>.34f&&State.Protection.Count>0&&State.Guard(Map.Nodes,id)!=MapProtection.None)
            {
                var rect=Box(id);float x=rect.Right,y=rect.Top;
                small.Style=SKPaintStyle.Fill;small.Color=ink;
                canvas.DrawCircle(x,y,10,small);small.Color=paper;
                canvas.DrawRoundRect(SKRect.Create(x-4.5f,y-1,9,6),1,1,small);
                small.Style=SKPaintStyle.Stroke;small.StrokeWidth=1.6f;
                canvas.DrawRoundRect(SKRect.Create(x-3,y-5,6,6),3,3,small);
            }
            if(!Appearing(id))return;
            small.Style=SKPaintStyle.Fill;small.Color=bg.WithAlpha((byte)(245*(1-Phase)));
            canvas.DrawRoundRect(Box(id),10,10,small);
        }
        void CardBody(int id)
        {
            var box=Box(id);
            if(tx+box.Right*Scale<0||ty+box.Bottom*Scale<0||tx+box.Left*Scale>width||ty+box.Top*Scale>height)return;
            Painted?.Invoke(id);
            var n=Map.Nodes[id];var tone=ColorFor(n);
            bool selected=!exporting&&HasTopic&&SelectedRegion==null&&(Selected==id||others.Contains(id));
            if(silhouetteMode&&!selected&&!Matches.Contains(id))return;
            var detail=Detail(id);
            if(detail<MapDetail.Compact)
            {
                SmallCard(canvas,small,id,box,ink,paper,tone,selected,detail,silhouetteMode);
                return;
            }
            var style=State.Styles.GetValueOrDefault(id);
            var look=style?.Design??new();
            int shape=ShapeFor(n,look);
            bool line=shape==6,plain=look.Fill==1||line&&look.Fill==0;
            bool strong=State.Design.Variant==2&&n.Depth<=1||State.Design.Variant==3&&id==0;
            bool summary=State.Summaries.Any(s=>s.Topic==id);
            var background=summary?ink:strong?tone:Mix(paper,tone,id==0?.18f:selected?.14f:n.Depth==1?.075f:0);
            var border=line?tone:!exporting&&active.Contains(id)?palette[2]:n.Depth<2?Mix(tone,edge,.60f):edge;
            bool proposed=preview?.From==id||preview?.To==id;
            if(proposed)border=palette[3];
            bool multiple=selected&&SelectionCount>1;
            var fill=BoxStyle(canvas,box,look,shape,background,border,tone,proposed?2.8f:line?2:1.3f,
                selected,!summary&&(State.Design.Variant!=5||id==0),line==false);
            var fore=plain?Contrast(bg):Contrast(fill);
            if(multiple)
            {
                paint.Color=palette[0];paint.Style=SKPaintStyle.Fill;
                canvas.DrawCircle(box.Left+6,box.Top+5,7,paint);
                paint.Style=SKPaintStyle.Stroke;paint.Color=paper;paint.StrokeWidth=1.6f;
                canvas.DrawLine(box.Left+3,box.Top+5,box.Left+5,box.Top+7,paint);
                canvas.DrawLine(box.Left+5,box.Top+7,box.Left+9,box.Top+3,paint);
            }
            PaintContents(canvas,id,ink,tone,paper);
            box=TitleBox(id);var y=box.MidY;
            paint.Color=tone;paint.StrokeWidth=3;paint.Style=SKPaintStyle.Stroke;
            if(!summary&&State.Design.Variant==0&&look.Shape==0)canvas.DrawLine(box.Left+7,y-9,box.Left+7,y+9,paint);
            bool parent=n.Children.Count!=0&&!exporting&&!Transient;
            float indent=TextInset(style);
            if(style?.Icon is >0)DrawIcon(canvas,style.Icon,box.Left+22,y,tone);
            if(parent)
            {
                float cx=box.Right-17;
                paint.StrokeWidth=1.5f;
                canvas.DrawCircle(cx,y,9,paint);canvas.DrawLine(cx-4,y,cx+4,y,paint);
                if(Folds.Contains(id))canvas.DrawLine(cx,y-4,cx,y+4,paint);
            }
            var badge=Badge(style?.Details);
            bool marked=badge!="";
            if(style?.Details is {} info)
            {
                if(marked)DrawBadge(canvas,info,box,tone,paper,badge,Caption(id)?.Badge);
            }
            if(EditingNode==id)return;
            var font=look.Text??new();
            string value=TitleOf(n);
            TextPaint(paint,font,value,State.FontSize(n),WeightFor(n,selected),fore);
            if(Caption(id)?.Rich!=null){RichTitle(id,canvas,paint.Color,paper);return;}
            if(Caption(id) is {} caption)
            {
                float first=y-(caption.Footer+(caption.Lines.Length-1)*caption.Pitch)*.5f-
                    (paint.FontMetrics.Ascent+paint.FontMetrics.Descent)*.5f;
                for(int row=0;row<caption.Lines.Length;row++)
                    LabelLine(canvas,paint,font,caption.Lines[row],box.Left+caption.Left,box.Right-caption.Right,
                        first+row*caption.Pitch,summary||id==0&&State.Design.Variant!=0?2:1);
                return;
            }
            float lhs=box.Left+indent,rhs=box.Right-(parent?32:11);
            if(shape is 4 or 5){lhs+=7;rhs-=7;}
            float available=Math.Max(4,rhs-lhs);
            for(int i=0;i<(marked?1:2)&&value!="";i++)
            {
                int count=(int)paint.BreakText(value,available);
                if((i==1||marked)&&count<value.Length)count=(int)paint.BreakText(value,available-14);
                count=Math.Clamp(count,1,value.Length);
                if(i==0&&!marked&&count<value.Length&&value.LastIndexOf(' ',count) is var split&&split>count/2)count=split;
                if(count<value.Length&&char.IsHighSurrogate(value[count-1]))count--;
                bool more=count<value.Length;
                string segment=value[..count]+((i==1||marked)&&more?"…":"");
                float lineY=y+(marked?-.35f:i==0?(more?-.27f:.35f):.92f)*paint.TextSize;
                LabelLine(canvas,paint,font,segment,lhs,rhs,lineY,summary||id==0&&State.Design.Variant!=0?2:1);
                value=value[count..].TrimStart();
            }
        }
        if(highlight)
        {
            foreach(int id in centers.Keys)if(!focused.Contains(id))Node(id);
            canvas.DrawColor(bg.WithAlpha((byte)(255*(100-Math.Clamp(Options.Opacity,5,80))/100)));
            Branches(true);
        }
        foreach(int id in centers.Keys)if(id!=Selected&&(!highlight||focused.Contains(id)))Node(id);
        if(Visible(Selected))Node(Selected);
        if(!silhouetteMode)DrawLinks(canvas,paper,ink,palette,true);
        DrawSummaries(canvas,ink);
        if(!exporting&&!Transient&&HighlightedEdge is {} hot&&pressed==null&&!Linking&&preview==null)
            Spotlight(canvas,hot,bg,ink,paper,palette,Node);
        PaintReview(canvas);PaintAgentChange(canvas,paper);PaintFlash(canvas,palette[0]);
        PaintDrag(canvas,palette[0],paper);
        PaintBranchDrop(canvas,Node,paper);
        canvas.Restore();
        OtherPointers(canvas,density);PaintAgent(canvas,density);
        if(Overview&&!exporting)DrawOverview(canvas,density,ink,paper,palette[1]);
        PaintHints(canvas,density,paper,ink);
        PaintPreview(canvas,density,paper,ink,palette[0]);
        if(Transient)PaintPitchRelations(canvas,density,dark,paper,ink);
        if(boxMode&&dragged)DrawSelection(canvas,density,palette[0]);
    }
}
