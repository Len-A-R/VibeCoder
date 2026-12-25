using SkiaSharp;

namespace VibeCoder;

internal sealed partial class AnswerMapScene
{
    // Private to this running application. Never put source material on the system clipboard.
    static MapFragment? clipboard;
    internal bool CanPaste=>clipboard!=null&&Writable&&!Mixed&&SelectionCount<=1;
    internal async Task CopySelection(bool cut)
    {
        if(Saving||Mixed||!HasTopic||cut&&(!Writable||Selection.Contains(0)))return;
        try
        {
            var ids=Selection;
            var fragment=Map.CopyBranches(State,ids);
            if(cut)
            {
                var selected=new HashSet<int>();
                void Add(int id){if(!selected.Add(id))return;foreach(int child in Map.Nodes[id].Children)Add(child);}
                foreach(int id in ids)Add(id);
                foreach(var summary in State.Summaries)
                    if(summary.Members.All(selected.Contains))Add(summary.Topic);
                await Edit(new("delete-set",Selection:selected.ToArray()));
                if(Error!="")return;
            }
            clipboard=fragment;Error="";Notify();
        }
        catch(IOException e){Error=e.Message;Notify();}
    }

    internal Task PasteSelection()=>CanPaste?Edit(new("paste",HasTopic?Selected:0,Fragment:clipboard)):Task.CompletedTask;
    internal bool CanReorder(int delta)
    {
        if(!Writable||SelectionCount!=1||Selected==0||SelectedSummary!=null||State.Floating.ContainsKey(Selected))return false;
        var list=Map.Nodes[Current.Parent].Children;
        return (uint)(list.IndexOf(Selected)+delta)<list.Count;
    }
    internal Task Reorder(int delta)
    {
        if(!CanReorder(delta))return Task.CompletedTask;
        var list=Map.Nodes[Current.Parent].Children;
        int other=list[list.IndexOf(Selected)+delta];
        return Edit(new("reparent",Selected,Current.Parent,delta<0?"before":"after",Item:other));
    }

    sealed record DropTarget(int Anchor,int Parent,string Mode,bool Horizontal,bool Invalid);
    DropTarget? branchDrop;
    int[] dragIds=[];
    bool previewBranch;
    SKPoint dragDelta;
    bool CanPreview(int id)=>id>0&&dragIds.Length==1&&dragIds[0]==id&&!State.Summaries.Any(s=>s.Topic==id);
    DropTarget? LocateDrop(int id,double x,double y)
    {
        if(id<=0||dragIds.Length==0||
            State.Summaries.Any(s=>dragIds.Contains(s.Topic)))return null;
        var cursor=World(x,y);
        int hit=centers.Keys.FirstOrDefault(i=>!moving.ContainsKey(i)&&Box(i).Contains(cursor.X,cursor.Y),-1);
        // Accept the space between siblings and the open end of a branch.
        if(hit<0&&CanPreview(id))
        {
            float best=1;
            foreach(int candidate in centers.Keys)
            {
                if(moving.ContainsKey(candidate))continue;
                var r=Box(candidate);
                bool upDown=State.BranchStructure(candidate,Map.Nodes) is 3 or 4||
                    State.BranchStructure(candidate,Map.Nodes)==0&&State.Orientation(compact).Vertical;
                float dx=Math.Max(0,Math.Abs(cursor.X-r.MidX)-r.Width/2);
                float dy=Math.Max(0,Math.Abs(cursor.Y-r.MidY)-r.Height/2);
                float extra=Math.Clamp(1/Scale,.7f,1.7f);
                float score=upDown?dx/20+dy/64:dx/64+dy/20;
                if(score>=best*extra)continue;
                best=score/extra;hit=candidate;
            }
        }
        if(hit<0)return null;
        var box=Box(hit);
        int parent=Map.Nodes[hit].Parent;
        var axes=State.Orientation(compact);
        int layout=parent<0?0:State.BranchStructure(parent,Map.Nodes);
        bool list=layout==0&&(State.Arrangement=="outline"||compact&&State.Arrangement=="auto");
        bool horizontal=list?axes.Swap:layout is 3 or 4||layout==0&&axes.Vertical;
        float pos=horizontal?(cursor.X-box.Left)/box.Width:(cursor.Y-box.Top)/box.Height;
        if(list&&axes.Reverse)pos=1-pos;
        string mode=hit==VisibleRoot||!Visible(parent)||State.Floating.ContainsKey(hit)||State.Summaries.Any(s=>s.Topic==hit)?"inside":
            pos<.23f?"before":pos>.77f?"after":"inside";
        if(mode=="inside")parent=hit;
        for(int p=parent;p>=0;p=Map.Nodes[p].Parent)
            if(dragIds.Contains(p))return new(hit,parent,mode,horizontal,true);
        return new(hit,parent,mode,horizontal,false);
    }

    bool FinishBranchDrop(int id,double x,double y)
    {
        branchDrop=null;
        bool ghost=previewBranch;previewBranch=false;
        if(LocateDrop(id,x,y) is not {} target)
        {
            if(!ghost)return false;
            if(!State.Floating.ContainsKey(id)&&!State.Design.Free&&Math.Abs(x-down.X)+Math.Abs(y-down.Y)>=46)
            {
                Choose([id]);_=Edit(new("detach",id,X:original.X+dragDelta.X,Y:original.Y+dragDelta.Y));
                return true;
            }
            foreach(var (item,pos) in moving)centers[item]=new(pos.X+dragDelta.X,pos.Y+dragDelta.Y);
            return false;
        }
        centers=Layout();
        if(target.Invalid){Error="Нельзя перенести ветвь в её поддерево.";Notify();return true;}
        Choose(dragIds,id);
        _=Edit(new("reparent",id,target.Parent,target.Mode,Selection:dragIds,Item:target.Anchor));
        return true;
    }

    void PaintBranchDrop(SKCanvas canvas,Action<int> draw,SKColor paper)
    {
        if(exporting)return;
        float k=Math.Clamp(1/Scale,.5f,3);
        if(previewBranch&&pressed is int topic&&topic>0)
        {
            using var shade=new SKPaint{Color=paper.WithAlpha(175),IsAntialias=true};
            canvas.DrawRoundRect(Box(topic),9,9,shade);
            using var alpha=new SKPaint{Color=SKColors.White.WithAlpha(165)};
            canvas.SaveLayer(alpha);
            canvas.Translate(dragDelta.X,dragDelta.Y);draw(topic);canvas.Restore();
        }
        if(branchDrop is not {} drop)return;
        var b=Box(drop.Anchor);
        var tint=drop.Invalid?new SKColor(225,74,87):new SKColor(39,184,233);
        using var paint=new SKPaint{IsAntialias=true,Color=tint,StrokeWidth=2*k,Style=SKPaintStyle.Stroke,StrokeCap=SKStrokeCap.Round};
        if(drop.Invalid)
        {
            canvas.DrawRoundRect(b,9,9,paint);canvas.DrawLine(b.Left,b.Top,b.Right,b.Bottom,paint);return;
        }
        var parent=Box(drop.Parent);
        int layout=State.BranchStructure(drop.Parent,Map.Nodes);
        var axes=State.Orientation(compact);
        bool vertical=layout is 3 or 4||layout==0&&axes.Vertical;
        bool reverse=layout is 2 or 4||layout==0&&axes.Reverse;
        if(layout==6||layout==0&&State.Arrangement=="mind")
        {
            var a=drop.Mode=="inside"?Box(VisibleRoot):parent;
            var z=drop.Mode=="inside"?parent:b;
            reverse=vertical?z.MidY<a.MidY:z.MidX<a.MidX;
        }
        float dir=reverse?-1:1;
        var from=vertical?new SKPoint(parent.MidX,reverse?parent.Top:parent.Bottom):
            new SKPoint(reverse?parent.Left:parent.Right,parent.MidY);
        SKPoint end;
        if(drop.Mode=="inside")
        {
            end=vertical?new(from.X,from.Y+dir*27*k):new(from.X+dir*31*k,from.Y);
            canvas.DrawRoundRect(b,9,9,paint);
        }
        else
        {
            bool before=drop.Mode=="before";
            end=vertical?new(before?b.Left-8*k:b.Right+8*k,reverse?b.Bottom:b.Top)
                :new(reverse?b.Right:b.Left,before?b.Top-8*k:b.Bottom+8*k);
        }
        float mx=(from.X+end.X)/2,my=(from.Y+end.Y)/2;
        using var path=new SKPath();
        path.MoveTo(from);
        if(vertical)path.CubicTo(from.X,my,end.X,my,end.X,end.Y);
        else path.CubicTo(mx,from.Y,mx,end.Y,end.X,end.Y);
        canvas.DrawPath(path,paint);
        paint.Style=SKPaintStyle.Fill;
        float left=vertical?end.X-17*k:reverse?end.X-34*k:end.X;
        float top=vertical?(reverse?end.Y-11*k:end.Y):end.Y-5.5f*k;
        canvas.DrawRoundRect(SKRect.Create(left,top,34*k,11*k),3*k,3*k,paint);
    }
}
