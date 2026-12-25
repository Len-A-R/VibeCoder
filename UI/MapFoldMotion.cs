using System.Diagnostics;
using SkiaSharp;

namespace VibeCoder;

internal sealed partial class AnswerMapScene
{
    // Layout and hit testing use the final tree. Only painting keeps disappearing
    // nodes alive until they have folded back into their nearest visible ancestor.
    sealed record FoldStart(Dictionary<int,MapPoint> Points,Dictionary<int,float> Opacity,MapViewport Camera);
    readonly record struct FoldTrack(MapPoint Start,MapPoint End,double From,double To);
    sealed record FoldTransition(Dictionary<int,FoldTrack> Tracks,long Start,double Duration)
    {
        internal float Progress;
        internal float Eased=>Progress*Progress*(3-2*Progress);
    }
    FoldTransition? foldTransition;
    Dictionary<int,float>? foldOpacity;
    internal bool Folding=>foldTransition!=null;

    FoldStart? CaptureFold()
    {
        if(!Options.Animate||!Options.FoldMotion||RequestFrame==null||Transient||exporting||width<1||height<1)return null;
        return foldTransition is {} current?SampleFold(current):new(centers,[],Viewport);
    }

    FoldStart SampleFold(FoldTransition motion)
    {
        double t=motion.Eased;
        var positions=new Dictionary<int,MapPoint>(motion.Tracks.Count);
        Dictionary<int,float> opacity=[];
        foreach(var (id,track) in motion.Tracks)
        {
            var a=track.Start;var b=track.End;
            positions[id]=new(a.X+(b.X-a.X)*t,a.Y+(b.Y-a.Y)*t);
            if(track.From!=1||track.To!=1)opacity[id]=(float)(track.From+(track.To-track.From)*t);
        }
        return new(positions,opacity,Viewport);
    }

    void AnimateFold(FoldStart? before)
    {
        if(before==null||!Options.Animate||!Options.FoldMotion||RequestFrame==null)return;
        if(before.Points.Count==centers.Count&&before.Opacity.Count==0&&before.Points.Keys.All(centers.ContainsKey))return;
        MapPoint Anchor(int node,Dictionary<int,MapPoint> layout)
        {
            for(int i=Map.Nodes[node].Parent;i>=0;i=Map.Nodes[i].Parent)
                if(layout.TryGetValue(i,out var parent))return parent;
            return layout.Values.First();
        }
        var tracks=new Dictionary<int,FoldTrack>();
        foreach(var (id,end) in centers)
        {
            bool common=before.Points.TryGetValue(id,out var start);
            tracks[id]=new(common?start:Anchor(id,before.Points),end,common?before.Opacity.GetValueOrDefault(id,1):0,1);
        }
        foreach(var (id,start) in before.Points)
            if(!centers.ContainsKey(id)&&Valid(id))
                tracks[id]=new(start,Anchor(id,centers),before.Opacity.GetValueOrDefault(id,1),0);

        double ms=240d*100/Math.Clamp(Options.Speed,40,250);
        long began=Stopwatch.GetTimestamp();
        foldTransition=new(tracks,began,ms);
        if(flight==null&&fit&&before.Camera!=Viewport&&Options.ZoomMotion)
        {
            flight=new(before.Camera,Viewport,began,ms,false,-1);
            Place(before.Camera);
        }
        RequestFrame.Invoke();
        Redraw?.Invoke();
    }

    void PaintFold(SKCanvas canvas,float density,bool dark,FoldTransition motion)
    {
        var frame=SampleFold(motion);
        var final=centers;
        try
        {
            centers=frame.Points;foldOpacity=frame.Opacity;
            PaintFrame(canvas,density,dark);
        }
        finally{foldOpacity=null;centers=final;}
    }

    static float FoldSize(float amount)=>.25f+.75f*amount;

    SKPoint FoldPort(int id,SKPoint port)
    {
        if(foldOpacity==null||!foldOpacity.TryGetValue(id,out var amount))return port;
        var center=centers[id];
        return Between(new((float)center.X,(float)center.Y),port,FoldSize(amount));
    }

    bool FoldButton(int id,SKPoint point)=>!Simplified(id)&&Map.Nodes[id].Children.Count>0&&
        Distance(point,new(TitleBox(id).Right-17,TitleBox(id).MidY))<=14;

    int pressedFold;
    int MovingFoldAt(double x,double y)
    {
        if(foldTransition is not {} motion||Linking||SelectionMode||ZoneMode)return -1;
        var point=World(x,y);
        float t=motion.Eased;
        foreach(var (id,end) in centers)
        {
            if(Map.Nodes[id].Children.Count==0||!motion.Tracks.TryGetValue(id,out var track)||track.From<1)continue;
            var hit=new SKPoint(point.X+(float)((end.X-track.Start.X)*(1-t)),point.Y+(float)((end.Y-track.Start.Y)*(1-t)));
            if(FoldButton(id,hit))return id;
        }
        return -1;
    }

    void ToggleBranch(int id)
    {
        ResetTarget(true);Selected=id;ResetSelection();LocalFold(id);
    }

    void FoldCard(SKCanvas canvas,int id,float amount,Action<int> draw)
    {
        if(amount<.03f)return;
        var box=Box(id);
        if(tx+box.Right*Scale<0||ty+box.Bottom*Scale<0||tx+box.Left*Scale>width||ty+box.Top*Scale>height)return;
        canvas.Save();
        try
        {
            float size=FoldSize(amount);
            canvas.Scale(size,size,box.MidX,box.MidY);
            canvas.ClipRect(Pad(box,12));
            using var fade=new SKPaint{Color=SKColors.White.WithAlpha((byte)(255*amount))};
            canvas.SaveLayer(fade);
            try{draw(id);}finally{canvas.Restore();}
        }
        finally{canvas.Restore();}
    }
}
