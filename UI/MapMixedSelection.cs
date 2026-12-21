using SkiaSharp;

namespace VibeCoder;

internal sealed partial class AnswerMapScene
{
    readonly HashSet<string> pickedZones=[];
    readonly HashSet<MapPartId> pickedLinks=[],pickedArt=[];
    internal bool Mixed=>pickedZones.Count+pickedLinks.Count+pickedArt.Count>0;
    internal int ObjectCount=>SelectionCount+pickedZones.Count+pickedLinks.Count+pickedArt.Count;
    internal int AlignCount=>SelectionCount+pickedZones.Count;
    internal MapObjectEdit PickedObjects()=>new([..pickedZones],[..pickedLinks],[..pickedArt]);
    void ClearPicks(){pickedZones.Clear();pickedLinks.Clear();pickedArt.Clear();}
    static void Flip<T>(HashSet<T> set,T value){if(!set.Remove(value))set.Add(value);}

    // Unify the ordinary single-object selection with Ctrl-click without triggering
    // a checkbox, opening an image, following a link, or renaming a zone.
    bool TogglePart(int id,double x,double y)
    {
        if(Linking||ZoneMode||Saving||preview!=null)return false;
        var point=World(x,y);
        var topics=Selection.ToHashSet();
        var zones=pickedZones.ToHashSet();
        var links=pickedLinks.ToHashSet();
        var art=pickedArt.ToHashSet();
        if(ChosenZone is {} z)zones.Add(z.Id);
        if(EdgeSelection is {} link){links.Add(new(link.From,link.To));topics.Clear();}
        if(SelectedArt is {} image){art.Add(new(Selected,image.Index));topics.Clear();}
        if(fresh){topics.Clear();zones.Clear();links.Clear();art.Clear();}
        if(id>=0)
        {
            var hit=Simplified(id)?null:Card(id).Items.FirstOrDefault(i=>InsideBox(id,i.Box).Contains(point.X,point.Y));
            if(hit!=null)Flip(art,new(id,hit.Index));
            else if(Mixed||SelectedArt!=null||ChosenZone!=null||EdgeSelection!=null)Flip(topics,id);
            else return false;
        }
        else if(LinkAt(x,y) is {} edge)Flip(links,new(edge.From,edge.To));
        else
        {
            foreach(var group in State.Styles.Where(p=>p.Value.Region!="").GroupBy(p=>p.Value.Region))
            {
                var ids=group.Select(p=>p.Key).Where(centers.ContainsKey).ToArray();
                var (rect,label)=RegionBounds(group.Key,ids);
                var outer=rect;outer.Inflate(4/Scale,4/Scale);
                var inner=rect;inner.Inflate(-4/Scale,-4/Scale);
                if(ids.Length==0||!label.Contains(point.X,point.Y)&&(!outer.Contains(point.X,point.Y)||inner.Contains(point.X,point.Y)))continue;
                if(ids.All(topics.Contains))topics.ExceptWith(ids);else topics.UnionWith(ids);
                SetPicks(topics,zones,links,art);return true;
            }
            var zone=VisibleZones.LastOrDefault(a=>ZoneCaption(a).Contains(point.X,point.Y)||ZoneRect(a).Contains(point.X,point.Y));
            if(zone==null)return false;
            Flip(zones,zone.Id);
        }
        SetPicks(topics,zones,links,art);return true;
    }

    void SetPicks(HashSet<int> topics,HashSet<string> zones,HashSet<MapPartId> links,HashSet<MapPartId> art)
    {
        bool multi=SelectionMode;
        int lead=Selected;
        ClearSelection(false);SelectionMode=multi;fresh=false;Error="";
        if(topics.Count>0)
        {
            Selected=topics.Contains(lead)?lead:topics.Min();ResetTarget(true);
            others.UnionWith(topics);others.Remove(Selected);
        }
        pickedZones.UnionWith(zones);pickedLinks.UnionWith(links);pickedArt.UnionWith(art);
        SelectionVersion++;Notify();
    }

    void Marquee(SKRect bounds,int[] ids)
    {
        var topics=additive?Selection.ToHashSet():new HashSet<int>();
        topics.UnionWith(ids);
        var zones=additive?pickedZones.ToHashSet():new HashSet<string>();
        var edges=additive?pickedLinks.ToHashSet():new HashSet<MapPartId>();
        var art=additive?pickedArt.ToHashSet():new HashSet<MapPartId>();
        bool Inside(SKRect b)
        {
            var a=Screen(new(b.Left,b.Top));var c=Screen(new(b.Right,b.Bottom));
            return bounds.Contains(a.X,a.Y)&&bounds.Contains(c.X,c.Y);
        }
        foreach(var z in VisibleZones)if(Inside(ZoneRect(z)))zones.Add(z.Id);
        if(!State.HideLinks&&!HideMinorLinks)
            foreach(var link in State.Links)
            {
                if(Simplified(link.From)||PathFor(link) is not {} curve||link.Label=="")continue;
                if(Inside(LinkLabel(curve,link.Label,link.Design?.Text))&&(!topics.Contains(link.From)||!topics.Contains(link.To)))
                    edges.Add(new(link.From,link.To));
            }
        SetPicks(topics,zones,edges,art);
    }

    MapPoint pickedDelta;
    bool MovingSelection(int id,double x,double y)
    {
        if(!Mixed||AlignCount==0||!Writable||Saving||Linking||preview!=null)return false;
        var p=World(x,y);
        if(id>=0?!Selection.Contains(id):!VisibleZones.Any(z=>pickedZones.Contains(z.Id)&&
            (ZoneRect(z).Contains(p.X,p.Y)||ZoneCaption(z).Contains(p.X,p.Y))))return false;
        moving=Selection.ToDictionary(i=>i,i=>centers[i]);
        pickedDelta=default;pressed=-7;
        return true;
    }
    void MovePicked(double x,double y)
    {
        if(!dragged&&Math.Abs(x-down.X)+Math.Abs(y-down.Y)<5)return;
        fit=false;dragged=true;
        pickedDelta=new((x-down.X)/Scale,(y-down.Y)/Scale);
        foreach(var (id,p) in moving)centers[id]=new(p.X+pickedDelta.X,p.Y+pickedDelta.Y);
        Redraw?.Invoke();
    }
    void FinishPicked()
    {
        var delta=pickedDelta;pickedDelta=default;
        if(!dragged)return;
        var changes=PickedObjects() with{
            TopicShifts=moving.Keys.ToDictionary(i=>i,_=>delta),
            ZoneShifts=pickedZones.ToDictionary(i=>i,_=>delta)};
        _=Edit(new("position-set",Objects:changes));
    }

    internal Task ArrangeSelection(string mode)
    {
        if(!Writable||Saving||AlignCount<2)return Task.CompletedTask;
        var items=Selection.Select(id=>(Id:id,Zone:"",Rect:Box(id))).ToList();
        items.AddRange(VisibleZones.Where(z=>pickedZones.Contains(z.Id)).Select(z=>(-1,z.Id,ZoneRect(z))));
        bool horizontal=mode is "left" or "center" or "right" or "horizontal";
        bool distribute=mode is "horizontal" or "vertical";
        if(distribute&&items.Count<3)return Task.CompletedTask;
        float Start(SKRect r)=>horizontal?r.Left:r.Top;
        float End(SKRect r)=>horizontal?r.Right:r.Bottom;
        float Size(SKRect r)=>End(r)-Start(r);
        float start=items.Min(i=>Start(i.Rect)),end=items.Max(i=>End(i.Rect));
        float gap=Math.Max(0,(end-start-items.Sum(i=>Size(i.Rect)))/(items.Count-1));
        float cursor=start;
        var shifts=new Dictionary<int,MapPoint>();
        var zones=new Dictionary<string,MapPoint>();
        foreach(var (id,zone,r) in items.OrderBy(i=>Start(i.Rect)))
        {
            float target=mode switch{
                "left" or "top"=>start,
                "right" or "bottom"=>end-Size(r),
                "middle" or "center"=>(start+end-Size(r))/2,
                _=>cursor};
            float delta=target-Start(r);cursor+=Size(r)+gap;
            var shift=horizontal?new MapPoint(delta,0):new MapPoint(0,delta);
            if(id>=0)shifts[id]=shift;else zones[zone]=shift;
        }
        // Aligning topics that originally shared a row must not stack their cards.
        if(!distribute)
        {
            float edge=float.NegativeInfinity;
            foreach(var item in items.Where(i=>i.Id>=0).OrderBy(i=>horizontal?i.Rect.Top:i.Rect.Left))
            {
                var rect=item.Rect;
                float cross=horizontal?rect.Top:rect.Left;
                float offset=Math.Max(0,edge-cross);
                var shift=shifts[item.Id];
                shifts[item.Id]=horizontal?shift with{Y=offset}:shift with{X=offset};
                edge=(horizontal?rect.Bottom:rect.Right)+offset+12;
            }
        }
        return Edit(new("position-set",Objects:PickedObjects() with{TopicShifts=shifts,ZoneShifts=zones}));
    }
}

internal sealed partial class AnswerMapPane
{
    MapAction ArrangementMenu()
    {
        var labels=new (string Key,string Name)[]{
            ("left","По левому краю"),("center","По центру по горизонтали"),("right","По правому краю"),
            ("top","По верхнему краю"),("middle","По центру по вертикали"),("bottom","По нижнему краю"),
            ("horizontal","Распределить по горизонтали"),("vertical","Распределить по вертикали")};
        var actions=new List<MapAction>();
        foreach(var (key,name) in labels)
        {
            if(key is "top" or "horizontal")actions.Add(SeparatorAction);
            actions.Add(new(name,()=>_=Scene.ArrangeSelection(key),Scene.AlignCount>=(key is "horizontal" or "vertical"?3:2)));
        }
        return new("Выравнивание",Children:actions.ToArray());
    }
}
