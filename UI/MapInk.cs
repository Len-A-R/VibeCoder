#if WINDOWS
using System.Windows.Input;
using System.Windows.Threading;
using ControlLike=System.Windows.FrameworkElement;
#else
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using ControlLike=Avalonia.Controls.Control;
#endif

namespace VibeCoder;

internal enum PitchTool { Navigate,Laser,Pencil,Highlighter,Arrow,Eraser }

internal sealed partial class MapNavigationOptions
{
    public int LaserColor {get;set;}
    public int LaserSize {get;set;}=6;
    public int LaserTrail {get;set;}=400;
}

// A transparent layer over the projection. Pointer movement never repaints the underlying map.
internal sealed class MapInkLayer:ControlLike
{
    internal static readonly Color[] Colors=[
        Color.FromRgb(241,62,81),Color.FromRgb(255,172,26),Color.FromRgb(25,182,133),
        Color.FromRgb(45,133,250),Color.FromRgb(167,95,239)];
    readonly AnswerMapScene scene;
    readonly DispatcherTimer fade=new(){Interval=TimeSpan.FromMilliseconds(16)};
    readonly List<(Point P,long Time)> trail=[];
    readonly Dictionary<int,List<Stroke>> pages=[];
    readonly Stack<Action> undo=[];
    sealed record Stroke(PitchTool Tool,Color Color,List<Point> Points);
    Stroke? stroke;
    readonly List<Stroke> erased=[];
    Point? laser;
    int page;
    internal PitchTool Tool {get;private set;}
    internal int InkColor;
    internal bool Inking {get;private set;}
    internal bool Fading=>fade.IsEnabled;
    internal int Count=>pages.GetValueOrDefault(page)?.Count??0;
    internal int TrailCount=>trail.Count;
    internal bool CanUndo=>undo.Count!=0;
    internal MapInkLayer(AnswerMapScene projection)
    {
        scene=projection;IsHitTestVisible=false;ClipToBounds=true;
        scene.Redraw+=InvalidateVisual;
        fade.Tick+=(_,_)=>{
            long now=Environment.TickCount64;
            trail.RemoveAll(p=>now-p.Time>=TrailTime);
            if(trail.Count==0)fade.Stop();
            InvalidateVisual();
        };
    }
    int TrailTime=>scene.Options.Animate?Math.Clamp(scene.Options.LaserTrail,0,1800):0;
    internal void SetTool(PitchTool tool)
    {
        Cancel();Tool=tool;
    }
    internal void Page(int index)
    {
        Cancel();page=index;
    }
    internal void Cancel()
    {
        Inking=false;stroke=null;laser=null;trail.Clear();fade.Stop();
        if(erased.Count!=0){PageMarks().AddRange(erased);erased.Clear();}
        InvalidateVisual();
    }
    internal void Finish()
    {
        Cancel();scene.Redraw-=InvalidateVisual;undo.Clear();pages.Clear();
    }
    List<Stroke> PageMarks()
    {
        if(!pages.TryGetValue(page,out var marks))pages[page]=marks=[];
        return marks;
    }
    internal void ClearAll()
    {
        Cancel();
        if(pages.Count==0)return;
        var previous=pages.ToArray();pages.Clear();
        undo.Push(()=>{foreach(var (index,list) in previous)pages[index]=list;});
        InvalidateVisual();
    }
    internal void Undo()
    {
        Cancel();if(undo.TryPop(out var action))action();InvalidateVisual();
    }
    // Slide points are fractions of the presentation area. Map points are in world coordinates.
    internal Point Topic(int id)
    {
        var p=scene.Position(id);
        return new(p.X,p.Y);
    }
    internal Point Local(Point p)
    {
        if(scene.Slide!=null)return new(p.X/Math.Max(1,scene.ViewWidth),p.Y/Math.Max(1,scene.ViewHeight-76));
        var v=scene.Viewport;
        return new(v.X+(p.X-scene.ViewWidth/2)/v.Zoom,v.Y+(p.Y-scene.ViewHeight/2)/v.Zoom);
    }
    internal Point ScreenPoint(Point p)
    {
        if(scene.Slide!=null)return new(p.X*scene.ViewWidth,p.Y*Math.Max(1,scene.ViewHeight-76));
        var v=scene.Viewport;
        return new((p.X-v.X)*v.Zoom+scene.ViewWidth/2,(p.Y-v.Y)*v.Zoom+scene.ViewHeight/2);
    }
    static double Distance(Point p,Point a,Point b)
    {
        double x=b.X-a.X,y=b.Y-a.Y;
        double t=Math.Clamp(((p.X-a.X)*x+(p.Y-a.Y)*y)/Math.Max(.0001,x*x+y*y),0,1);
        return Math.Sqrt(Math.Pow(p.X-a.X-x*t,2)+Math.Pow(p.Y-a.Y-y*t,2));
    }
    bool Hit(Stroke mark,Point at)
    {
        Point previous=ScreenPoint(mark.Points[0]);
        foreach(var sample in mark.Points)
        {
            var point=ScreenPoint(sample);
            if(Distance(at,previous,point)<(mark.Tool==PitchTool.Highlighter?16:10))return true;
            previous=point;
        }
        return false;
    }
    internal void Start(Point p)
    {
        if(Tool==PitchTool.Navigate||Inking)return;
        if(Tool==PitchTool.Laser){Track(p);return;}
        scene.StopMotion();
        Inking=true;
        if(Tool!=PitchTool.Eraser)stroke=new(Tool,Colors[InkColor],[Local(p)]);
        Track(p);
    }
    internal void Track(Point p)
    {
        if(Tool==PitchTool.Laser)
        {
            if(laser is {} prev&&TrailTime>0)
            {
                trail.Add((prev,Environment.TickCount64));
                if(trail.Count>180)trail.RemoveAt(0);
                if(!fade.IsEnabled)fade.Start();
            }
            laser=p;InvalidateVisual();return;
        }
        if(!Inking)return;
        if(Tool==PitchTool.Eraser)
        {
            var marks=PageMarks();
            for(int i=marks.Count-1;i>=0;i--)
                if(Hit(marks[i],p)){erased.Add(marks[i]);marks.RemoveAt(i);}
        }
        else if(stroke!=null)
        {
            var points=stroke.Points;
            var last=ScreenPoint(points[^1]);
            if(Math.Abs(p.X-last.X)+Math.Abs(p.Y-last.Y)<1)return;
            if(Tool==PitchTool.Arrow&&points.Count>1)points[1]=Local(p);
            else points.Add(Local(p));
        }
        InvalidateVisual();
    }
    internal void End(Point p)
    {
        if(!Inking)return;
        Track(p);Inking=false;
        var marks=PageMarks();
        if(stroke is {} mark)
        {
            stroke=null;
            marks.Add(mark);undo.Push(()=>marks.Remove(mark));
        }
        if(erased.Count>0)
        {
            var removed=erased.ToArray();erased.Clear();
            undo.Push(()=>marks.AddRange(removed));
        }
        InvalidateVisual();
    }
    internal void Leave(){laser=null;InvalidateVisual();}
    static SolidColorBrush Brush(Color color,double opacity=1)=>new(Color.FromArgb((byte)(Math.Clamp(opacity,0,1)*255),color.R,color.G,color.B));
    void DrawMark(DrawingContext dc,Stroke mark)
    {
        var fill=Brush(mark.Color,mark.Tool==PitchTool.Highlighter?.38:1);
        double size=mark.Tool==PitchTool.Highlighter?19:3.5;
        var pen=new Pen(fill,size);
        var a=ScreenPoint(mark.Points[0]);
        if(mark.Points.Count==1){dc.DrawEllipse(fill,null,a,size/2,size/2);return;}
        var geometry=new StreamGeometry();
        using(var path=geometry.Open())
        {
#if WINDOWS
            path.BeginFigure(a,false,false);
#else
            path.BeginFigure(a,false);
#endif
            for(int i=1;i<mark.Points.Count;i++)
            {
#if WINDOWS
                path.LineTo(ScreenPoint(mark.Points[i]),true,true);
#else
                path.LineTo(ScreenPoint(mark.Points[i]));
#endif
            }
#if !WINDOWS
            path.EndFigure(false);
#endif
        }
#if WINDOWS
        geometry.Freeze();
#endif
        dc.DrawGeometry(null,pen,geometry);
        if(mark.Tool!=PitchTool.Arrow)return;
        var b=ScreenPoint(mark.Points[^1]);double angle=Math.Atan2(b.Y-a.Y,b.X-a.X);
        foreach(int sign in new[]{-1,1})
        {
            double theta=angle+.52*sign;
            dc.DrawLine(pen,b,new(b.X-18*Math.Cos(theta),b.Y-18*Math.Sin(theta)));
        }
    }
#if WINDOWS
    protected override void OnRender(DrawingContext dc)
#else
    public override void Render(DrawingContext dc)
#endif
    {
        if(pages.TryGetValue(page,out var marks))foreach(var mark in marks)DrawMark(dc,mark);
        if(stroke!=null)DrawMark(dc,stroke);
        if(Tool!=PitchTool.Laser)return;
        var color=Colors[Math.Clamp(scene.Options.LaserColor,0,Colors.Length-1)];
        double radius=Math.Clamp(scene.Options.LaserSize,3,18);
        long now=Environment.TickCount64;
        for(int i=0;i<trail.Count;i++)
        {
            double t=1-(double)(now-trail[i].Time)/Math.Max(1,TrailTime);
            if(t<=0)continue;
            var next=i+1<trail.Count?trail[i+1].P:laser??trail[i].P;
            dc.DrawLine(new Pen(Brush(color,.72*t*t),radius*1.35*t),trail[i].P,next);
        }
        if(laser is not {} dot)return;
        for(int i=3;i>1;i--)dc.DrawEllipse(Brush(color,.10),null,dot,radius*i,radius*i);
        dc.DrawEllipse(Brush(color),new Pen(Brushes.White,1),dot,radius,radius);
        dc.DrawEllipse(Brush(Color.FromRgb(255,255,255),.86),null,dot,radius*.32,radius*.32);
    }
}
