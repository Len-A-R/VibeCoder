using SkiaSharp;

namespace VibeCoder;

internal sealed partial class AnswerMapScene
{
    // Private to this running application. Never put source material on the system clipboard.
    static MapFragment? clipboard;
    internal bool CanPaste=>clipboard!=null&&Writable&&SelectionCount<=1;
    internal async Task CopySelection(bool cut)
    {
        if(Saving||!HasTopic||cut&&(!Writable||Selection.Contains(0)))return;
        try
        {
            var ids=Selection;
            var fragment=Map.CopyBranches(State,ids);
            if(cut)
            {
                var removed=fragment.Summaries.Select(s=>s.Title).ToHashSet();
                var selected=ids.ToHashSet();
                void Add(int id){selected.Add(id);foreach(int child in Map.Nodes[id].Children)Add(child);}
                foreach(int id in ids)Add(id);
                foreach(var summary in State.Summaries)
                    if(removed.Contains(summary.Title)&&summary.Members.All(selected.Contains))Add(summary.Topic);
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
    DropTarget? LocateDrop(int id,double x,double y)
    {
        if(id<=0||dragIds.Length==0||State.Floating.ContainsKey(id)&&State.Design.Flexible||
            State.Summaries.Any(s=>dragIds.Contains(s.Topic)))return null;
        var cursor=World(x,y);
        int hit=centers.Keys.FirstOrDefault(i=>!moving.ContainsKey(i)&&Box(i).Contains(cursor.X,cursor.Y),-1);
        if(hit<0)return null;
        var box=Box(hit);
        int parent=Map.Nodes[hit].Parent;
        bool horizontal=parent>=0&&(State.BranchStructure(parent,Map.Nodes) is 3 or 4||
            State.BranchStructure(parent,Map.Nodes)==0&&State.Arrangement=="vertical");
        float pos=horizontal?(cursor.X-box.Left)/box.Width:(cursor.Y-box.Top)/box.Height;
        string mode=hit==0||State.Floating.ContainsKey(hit)||State.Summaries.Any(s=>s.Topic==hit)?"inside":
            pos<.23f?"before":pos>.77f?"after":"inside";
        if(mode=="inside")parent=hit;
        for(int p=parent;p>=0;p=Map.Nodes[p].Parent)
            if(dragIds.Contains(p))return new(hit,parent,mode,horizontal,true);
        return new(hit,parent,mode,horizontal,false);
    }

    bool FinishBranchDrop(int id,double x,double y)
    {
        branchDrop=null;
        if(LocateDrop(id,x,y) is not {} target)return false;
        centers=Layout();
        if(target.Invalid){Error="Нельзя перенести ветвь в её поддерево.";Notify();return true;}
        Choose(dragIds,id);
        _=Edit(new("reparent",id,target.Parent,target.Mode,Selection:dragIds,Item:target.Anchor));
        return true;
    }

    void PaintBranchDrop(SKCanvas canvas)
    {
        if(branchDrop is not {} drop||exporting)return;
        var b=Box(drop.Anchor);
        float k=1/Math.Max(.15f,Scale);
        var tint=drop.Invalid?new SKColor(225,74,87):new SKColor(27,149,215);
        using var paint=new SKPaint{IsAntialias=true,Color=tint,StrokeWidth=3*k,Style=SKPaintStyle.Stroke,StrokeCap=SKStrokeCap.Round};
        bool before=drop.Mode=="before";
        if(drop.Mode=="inside"||drop.Invalid)
        {
            b.Inflate(3*k,3*k);
            canvas.DrawRoundRect(b,9,9,paint);paint.Color=tint.WithAlpha(42);paint.Style=SKPaintStyle.Fill;
            canvas.DrawRoundRect(b,9,9,paint);
        }
        else if(drop.Horizontal)
        {
            float x=before?b.Left-4*k:b.Right+4*k;
            canvas.DrawLine(x,b.Top,x,b.Bottom,paint);
        }
        else
        {
            float y=before?b.Top-4*k:b.Bottom+4*k;
            canvas.DrawLine(b.Left,y,b.Right,y,paint);
        }
        string name=drop.Invalid?"Перенос невозможен":drop.Mode=="inside"?"Вложить":before?"Вставить перед":"Вставить после";
        paint.Style=SKPaintStyle.Fill;paint.TextSize=12*k;paint.Typeface=bold.Value;
        float width=paint.MeasureText(name)+18*k;
        var label=SKRect.Create(b.MidX-width/2,b.Top-31*k,width,22*k);
        paint.Color=tint;canvas.DrawRoundRect(label,5*k,5*k,paint);
        paint.Color=SKColors.White;canvas.DrawText(name,label.Left+9*k,label.Top+15*k,paint);
    }
}
