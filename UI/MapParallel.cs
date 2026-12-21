using VibeCoder.Runtime;
using SkiaSharp;
#if !WINDOWS
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
#endif

namespace VibeCoder;

internal sealed partial class MapRun
{
    internal int Slot;
    internal int Node=-1;
    internal long Usage;
    internal StackPanel? Panel;
    internal string Caption=>TaskSpec.Engine.Agent+" "+(Slot+1);
    internal bool Exclusive;
}

internal sealed partial class AnswerMapPane
{
    MapRun? tracking;
    internal int ActiveCount=>runs.Count(r=>!r.Finished);
    void WatchRun(MapRun run,bool follow)
    {
        if(run.Finished)return;
        tracking=run;
        Scene.Track(run.Id,run.TaskSpec.Engine.Agent,run.Slot,follow?WatchMode.Follow:WatchMode.Free);
        if(run.Node>=0)Scene.Observe(new("map_highlight",run.Node));
        ShowRuns();
    }
    void ShowRuns()
    {
        if(ActiveRun is not {} run||run.Panel==null)return;
        Show(activityBox,true);buildBar.Children.Clear();
        if(ActiveCount>1)
        {
            var tabs=new WrapPanel();
            foreach(var other in runs.Where(r=>!r.Finished))
                tabs.Children.Add(Tool(other.Caption+(other.Paused?" Ⅱ":""),"Следовать · "+other.TaskSpec.Prompt.Short(60),()=>WatchRun(other,true),other==run));
            tabs.Children.Add(Tool("Стоп все","Остановить все задачи этой карты",()=>{
                foreach(var active in runs.Where(r=>!r.Finished).ToArray())active.Cancel();
            }));
            buildBar.Children.Add(tabs);
        }
        buildBar.Children.Add(run.Panel);run.Refresh?.Invoke();
    }
    internal void FollowRun(MapRun run)=>WatchRun(run,true);
}

internal sealed partial class AnswerMapScene
{
    readonly Dictionary<Guid,(int Node,string Agent,int Slot,long At)> pointers=[];
    Guid trackingId;
    int slot;
    internal int PointerCount=>pointers.Count;
    internal void Track(Guid id,string agent,int index,WatchMode mode)
    {
        trackingId=id;slot=index;
        BeginAgent(agent,mode);
    }
    internal void Pointer(Guid id,int node,string agent,int index)
    {
        if(!Valid(node))return;
        pointers[id]=(node,agent,index,Environment.TickCount64);
        Redraw?.Invoke();
    }
    internal void RemovePointer(Guid id){pointers.Remove(id);Redraw?.Invoke();}
    static SKColor MarkerTone(int index)=>index switch{
        1=>new(177,77,39),2=>new(49,92,190),3=>new(146,76,169),_=>new(13,127,111)};
    void OtherPointers(SKCanvas canvas,float density)
    {
        if(pointers.Count==0||exporting||Transient)return;
        canvas.Save();canvas.Scale(density);
        using var paint=new SKPaint{IsAntialias=true,Typeface=bold.Value,TextSize=12};
        foreach(var (id,m) in pointers)
        {
            if(id==trackingId||!Visible(m.Node))continue;
            var box=Box(m.Node);
            var p=Screen(new(box.Right,box.Bottom));
            float x=p.X+6,y=p.Y+12+24*m.Slot;
            float w=paint.MeasureText(m.Agent)+20;
            if(x+w>width)x=p.X-w-6;
            if(y+24>height)y=p.Y-36-24*m.Slot;
            paint.Color=MarkerTone(m.Slot).WithAlpha((byte)(Environment.TickCount64-m.At>1800?165:255));
            paint.StrokeWidth=2;canvas.DrawLine(p.X,p.Y,x+w/2,y+9,paint);canvas.DrawCircle(p.X,p.Y,4,paint);
            canvas.DrawRoundRect(SKRect.Create(x,y,w,22),8,8,paint);
            paint.Color=SKColors.White;canvas.DrawText(m.Agent,x+10,y+15,paint);
        }
        canvas.Restore();
    }
}
