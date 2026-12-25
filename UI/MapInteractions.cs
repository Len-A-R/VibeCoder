using SkiaSharp;

namespace VibeCoder;

internal sealed partial class AnswerMapScene
{
    internal SKRect Box(int id)
    {
        var p=centers[id];var c=Card(id);
        return new((float)(p.X-c.Width/2),(float)(p.Y-c.Height/2),(float)(p.X+c.Width/2),(float)(p.Y+c.Height/2));
    }
    internal SKRect InsideBox(int id,CardBox local)
    {
        var box=Box(id);
        return SKRect.Create(box.Left+(float)local.X,box.Top+(float)local.Y,(float)local.Width,(float)local.Height);
    }
    internal SKRect TitleBox(int id)=>InsideBox(id,Card(id).Title);
    internal float ViewHeight=>height;

    // Prefer a free patch of canvas adjacent to the selection, never a neighbouring title.
    internal MapPoint ActionPosition(float w,float h)
    {
        var card=Box(Selected);
        var a=Screen(new(card.Left,card.Top));var b=Screen(new(card.Right,card.Bottom));
        float maxX=Math.Max(4,width-w-4),maxY=Math.Max(4,height-h-4);
        var avoid=new List<SKRect>();
        foreach(var summary in State.Summaries)
        {
            var members=summary.Members.Where(centers.ContainsKey).Select(Box).ToArray();
            if(members.Length<2)continue;
            bool left=members.Average(b=>b.MidX)<centers[VisibleRoot].X;
            float edge=left?members.Min(b=>b.Left):members.Max(b=>b.Right);
            float top=members.Min(b=>b.Top),bottom=members.Max(b=>b.Bottom);
            float pad=70+Math.Min(260,summary.Title.Length*8);
            avoid.Add(new SKRect(left?edge-pad:edge,top,left?edge:edge+pad,bottom));
        }
        foreach(var (x,y) in new (float,float)[]{
            (a.X,a.Y-h-6),(a.X,b.Y+6),(b.X+6,a.Y),(a.X-w-6,a.Y),(b.X+6,b.Y-h),(a.X-w-6,b.Y-h),
            (maxX,6),(6,6),(6,maxY),(maxX,maxY)})
        {
            if(x<2||y<2||x>maxX||y>maxY)continue;
            var l=World(x-2,y-2);var r=World(x+w+2,y+h+2);
            var area=new SKRect(l.X,l.Y,r.X,r.Y);
            if(!centers.Keys.Any(id=>Box(id).IntersectsWith(area))&&!VisibleZones.Any(z=>ZoneCaption(z).IntersectsWith(area))&&
               !avoid.Any(r=>r.IntersectsWith(area)))
                return new(x,y);
        }
        return new(maxX,4);
    }
    internal void Pan(double x,double y)
    {
        if(!double.IsFinite(x)||!double.IsFinite(y))return;
        Manual();StopMotion();tx+=(float)x;ty+=(float)y;fit=false;Redraw?.Invoke();
    }
    internal event Action<int,string,int>? ActivatePart;
    internal event Action<MapZone>? ZoneName;
    internal bool ZoneMode {get;private set;}
    internal string? ZoneSelection {get;private set;}
    internal MapZone? ChosenZone=>VisibleZones.FirstOrDefault(z=>z.Id==ZoneSelection);
    internal int ArtIndex {get;private set;}=-1;
    internal CardItem? SelectedArt=>Card(Selected).Items.FirstOrDefault(i=>i.Index==ArtIndex);
    MapZone? zoneBefore,zoneDraft;
    int zoneCorner=-1,artCorner=-1,dropNode=-1,dropSide;
    bool zoneNew,artMoving;
    CardItem? held;
    SKRect artGhost;
    double proposedSize;
    CardButton? heldButton;
    CardTask? heldTask;
    internal static SKRect ZoneRect(MapZone z)=>SKRect.Create((float)z.X,(float)z.Y,(float)z.Width,(float)z.Height);
    internal static SKRect ZoneCaption(MapZone z)
    {
        float font=z.Design?.Text is {Size:>0} text?text.Size:12;
        float w=Math.Clamp(z.Title.Length*font*.67f+23,48,Math.Max(420,(float)z.Width)),h=font*1.5f+4;
        float offset=z.Design?.Text?.Align switch{2=>((float)z.Width-w)/2,3=>(float)z.Width-w,_=>0};
        return SKRect.Create((float)z.X+Math.Max(0,offset),(float)z.Y-h-2,w,h);
    }
    static SKPoint Corner(SKRect r,int i)=>new(i is 0 or 3?r.Left:r.Right,i is 0 or 1?r.Top:r.Bottom);
    int Grip(SKRect r,SKPoint p)
    {
        for(int i=0;i<4;i++)if(Distance(Corner(r,i),p)*Scale<=8)return i;
        return -1;
    }
    internal void CreateZone()
    {
        if(!Writable||Saving||preview!=null)return;
        var center=World(width/2,height/2);
        ClearSelection(false);
        double w=Math.Clamp(width*.45/Scale,140,450),h=Math.Clamp(height*.36/Scale,110,310);
        _=Edit(new("draw-zone",Zone:new(Guid.NewGuid().ToString("N"),NextZoneName(),center.X-w/2,center.Y-h/2,w,h)));
    }
    internal void DrawZoneMode()
    {
        if(!Writable||Saving||preview!=null)return;
        if(ZoneMode){ClearObject();Notify();return;}
        ClearSelection();ZoneMode=true;SelectionVersion++;Notify();
    }
    void ClearObject()
    {
        ZoneSelection=null;ZoneMode=false;ArtIndex=-1;
        CancelObject();
    }
    void CancelObject()
    {
        zoneBefore=zoneDraft=null;zoneNew=false;held=null;artMoving=false;
        zoneCorner=artCorner=dropNode=-1;heldButton=null;heldTask=null;heldChip=null;
    }
    internal void DeselectObject(){ClearObject();SelectionVersion++;Notify();}
    internal void RemoveObject()
    {
        if(!Writable||Saving)return;
        if(ChosenZone is {} z)_=Edit(new("drop-zone",Zone:z));
        else if(SelectedArt!=null)_=Edit(new("remove-art",Selected,Item:ArtIndex));
    }
    internal bool PreviewImage(double x,double y)
    {
        int id=Hit(x,y);
        if(id<0||Linking||ZoneMode||Simplified(id))return false;
        var point=World(x,y);
        var image=Card(id).Items.FirstOrDefault(item=>item.Art.Kind=="image"&&InsideBox(id,item.Box).Contains(point.X,point.Y));
        if(image==null)return false;
        ActivatePart?.Invoke(id,"image",image.Index);
        return true;
    }
    internal bool CanRename(int id,double x,double y)
    {
        if(id<0||!centers.ContainsKey(id)||ZoneMode||Linking||EdgeSelection!=null)return false;
        var p=World(x,y);
        return !FoldButton(id,p)&&MovingFoldAt(x,y)<0&&TitleBox(id).Contains(p.X,p.Y);
    }
    internal bool Interactive(double x,double y)
    {
        if(ZoneMode||MovingFoldAt(x,y)>=0||TargetPress(x,y,true))return true;
        var p=World(x,y);
        if(ChosenZone is {} chosen&&Grip(ZoneRect(chosen),p)>=0)return true;
        if(SelectedArt is {} art&&Grip(InsideBox(Selected,art.Box),p)>=0)return true;
        return VisibleZones.Any(z=>ZoneCaption(z).Contains(p.X,p.Y));
    }
    bool ObjectPress(double x,double y,int id)
    {
        if(Linking||preview!=null||Saving)return false;
        var p=World(x,y);
        if(ZoneMode&&Writable)
        {
            zoneNew=true;
            zoneDraft=new(Guid.NewGuid().ToString("N"),NextZoneName(),p.X,p.Y,24,24);
            return true;
        }
        if(Writable&&SelectedArt is {} old&&Grip(InsideBox(Selected,old.Box),p) is int grip&&grip>=0)
        {
            held=old;artCorner=grip;artGhost=InsideBox(Selected,old.Box);
            proposedSize=old.Art.Size;dropNode=Selected;dropSide=old.Art.Side;
            return true;
        }
        if(id>=0)
        {
            if(Simplified(id))return false;
            var c=Card(id);var box=Box(id);var px=p.X-box.Left;var py=p.Y-box.Top;
            var art=c.Items.FirstOrDefault(i=>i.Box.Contains(px,py));
            var button=c.Buttons.FirstOrDefault(i=>i.Box.Contains(px,py));
            var task=c.Tasks.FirstOrDefault(i=>i.Box.Contains(px,py));
            var chip=c.Chips.FirstOrDefault(i=>i.Box.Contains(px,py));
            if(art==null&&button==null&&task==null&&chip==null)return false;
            Select(id);
            if(art!=null)
            {
                ArtIndex=art.Index;held=art;artGhost=InsideBox(id,art.Box);proposedSize=art.Art.Size;
                dropNode=id;dropSide=art.Art.Side;
            }
            else {heldButton=button;heldTask=task;heldChip=chip;}
            SelectionVersion++;Notify();return true;
        }
        if(!Writable||LinkAt(x,y)!=null)return false;
        foreach(var z in VisibleZones.AsEnumerable().Reverse())
        {
            var r=ZoneRect(z);
            int corner=ZoneSelection==z.Id?Grip(r,p):-1;
            var hit=r;hit.Inflate(5/Scale,5/Scale);
            var inner=r;inner.Inflate(-5/Scale,-5/Scale);
            bool title=ZoneCaption(z).Contains(p.X,p.Y);
            if(!title&&corner<0&&(!hit.Contains(p.X,p.Y)||inner.Contains(p.X,p.Y)))continue;
            ClearSelection();ZoneSelection=z.Id;zoneBefore=zoneDraft=z;zoneCorner=corner;
            SelectionVersion++;Notify();return true;
        }
        return false;
    }
    string NextZoneName()
    {
        int n=1;while(State.Zones.Any(z=>z.Title=="Зона "+n))n++;
        return "Зона "+n;
    }
    void ObjectMove(double x,double y)
    {
        if(!Writable||Math.Abs(x-down.X)+Math.Abs(y-down.Y)<4&&!dragged)return;
        dragged=true;
        var p=World(x,y);var start=World(down.X,down.Y);
        if(zoneDraft is {} zone)
        {
            if(zoneBefore!=null&&zoneCorner<0)
                zoneDraft=zoneBefore with{X=zoneBefore.X+p.X-start.X,Y=zoneBefore.Y+p.Y-start.Y};
            else
            {
                var origin=zoneNew?start:Corner(ZoneRect(zoneBefore!),(zoneCorner+2)%4);
                zoneDraft=zone with{X=Math.Min(origin.X,p.X),Y=Math.Min(origin.Y,p.Y),
                    Width=Math.Max(24,Math.Abs(p.X-origin.X)),Height=Math.Max(24,Math.Abs(p.Y-origin.Y))};
            }
        }
        if(held is {} item)
        {
            artMoving=true;
            var bounds=InsideBox(Selected,item.Box);
            if(artCorner>=0)
            {
                var fixedPoint=Corner(bounds,(artCorner+2)%4);
                float factor=Distance(fixedPoint,p)/Math.Max(1,Distance(fixedPoint,Corner(bounds,artCorner)));
                proposedSize=Math.Clamp(Math.Round(item.Art.Size*factor),18,480);
                factor=(float)(proposedSize/item.Art.Size);
                artGhost=SKRect.Create(fixedPoint.X-(artCorner is 0 or 3?bounds.Width*factor:0),
                    fixedPoint.Y-(artCorner<2?bounds.Height*factor:0),bounds.Width*factor,bounds.Height*factor);
            }
            else
            {
                bounds.Offset(p.X-start.X,p.Y-start.Y);artGhost=bounds;
                dropNode=Hit(x,y);
                if(dropNode<0)
                {
                    var near=Box(Selected);near.Inflate(56,56);
                    if(near.Contains(p.X,p.Y))dropNode=Selected;
                }
                if(dropNode>=0)
                {
                    var title=TitleBox(dropNode);
                    float u=(p.X-title.MidX)/title.Width,v=(p.Y-title.MidY)/title.Height;
                    dropSide=Math.Abs(u)>Math.Abs(v)?u>0?1:3:v>0?2:0;
                }
            }
        }
        Redraw?.Invoke();
    }
    async Task ObjectRelease(double x,double y)
    {
        if(dragged)ObjectMove(x,y);
        var zone=zoneDraft;var isNew=zoneNew;var art=held;int target=dropNode;
        var task=heldTask;var button=heldButton;var chip=heldChip;
        bool editZone=zoneCorner<0;
        CancelObject();
        if(zone!=null)
        {
            ZoneMode=false;
            if(dragged)
            {
                fit=false;
                await Edit(new(isNew?"draw-zone":"change-zone",Zone:zone));
                if(Error==""){ZoneSelection=zone.Id;SelectionVersion++;Notify();}
            }
            if(editZone&&!isNew&&!dragged&&Error=="")ZoneName?.Invoke(zone);
            SelectionVersion++;Notify();return;
        }
        if(art!=null&&dragged&&target>=0&&Writable)
        {
            int from=Selected;
            int index=target==from?art.Index:Card(target).Items.Count;
            await Edit(new("place-art",from,target,Label:art.Art.Kind,X:proposedSize,Y:dropSide,Item:art.Index));
            if(Error=="")
            {
                Select(target);ArtIndex=index;EnsureVisible(target);SelectionVersion++;Notify();
            }
        }
        else if(!dragged&&task!=null&&Writable)
        {
            var data=State.Styles[Selected].Details!;
            var lines=data.Checklist.ReplaceLineEndings("\n").Split('\n');
            lines[task.Line]=(task.Checked?"":"[x] ")+task.Text;
            await Edit(new("metadata",Selected,Style:new(Details:data with{Checklist=string.Join("\n",lines)})));
        }
        else if(!dragged&&button!=null)ActivatePart?.Invoke(Selected,button.Kind,button.Index);
        else if(!dragged&&chip!=null&&ChipAt(x,y)?.Chip==chip)ActivateBinding?.Invoke(Selected,chip.Binding);
        else if(!dragged&&art?.Art.Kind=="image"&&!Writable)ActivatePart?.Invoke(Selected,"image",art.Index);
        Redraw?.Invoke();
    }
}
