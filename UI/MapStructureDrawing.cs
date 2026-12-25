using SkiaSharp;

namespace VibeCoder;

internal sealed partial class AnswerMapScene
{
    // Draw the structure in map coordinates, including in the full-size image and PDF.
    void Structure(SKCanvas canvas,SKColor ink,SKColor bg,Func<MapNode,SKColor> color,HashSet<int> independent)
    {
        if(centers.Count<2)return;
        var mode=State.Arrangement;
        using var paint=new SKPaint{IsAntialias=true,StrokeWidth=2,StrokeCap=SKStrokeCap.Round};
        var axes=State.Orientation(compact);
        MapPoint Local(int id)
        {
            var p=centers[id];return axes.Local(p.X,p.Y);
        }
        SKPoint Point(double x,double y)
        {
            var p=axes.World(x,y);return new((float)p.X,(float)p.Y);
        }
        void Line(float x,float y,float a,float b)=>canvas.DrawLine(Point(x,y),Point(a,b),paint);
        SKRect LocalBox(int id)
        {
            var p=Local(id);var c=Card(id);
            float w=(float)(axes.Swap?c.Height:c.Width),h=(float)(axes.Swap?c.Width:c.Height);
            return SKRect.Create((float)p.X-w/2,(float)p.Y-h/2,w,h);
        }
        var root=Local(VisibleRoot);
        float baseline=(float)root.Y;
        var branches=Map.Nodes[VisibleRoot].Children.Where(id=>centers.ContainsKey(id)&&!independent.Contains(id)).ToArray();
        if(branches.Length==0)return;
        if(mode is "fishbone" or "timeline")
        {
            bool rib=Isolated&&mode=="fishbone"&&Map.Nodes[VisibleRoot].Depth==1;
            if(Isolated&&!rib)return;
            if(rib)
            {
                baseline=(float)axes.Local(layoutRoot.X,layoutRoot.Y).Y;
                branches=[VisibleRoot];
            }
            bool fish=mode=="fishbone";
            float Head(MapPoint p)=>(float)(p.X+Math.Abs(p.Y-baseline)*MapStructures.FishSlope);
            float start=fish?branches.Min(id=>Head(Local(id)))-38:LocalBox(VisibleRoot).Right;
            float end=fish?LocalBox(VisibleRoot).Left:branches.Max(id=>(float)Local(id).X)+66;
            if(!rib)
            {
                paint.Color=Mix(bg,ink,.58f);paint.StrokeWidth=3;
                Line(start,baseline,end,baseline);
                Line(end,baseline,end-10,baseline-6);
                Line(end,baseline,end-10,baseline+6);
                if(fish)
                {
                    Line(start,baseline,start-14,baseline-10);
                    Line(start,baseline,start-14,baseline+10);
                }
            }
            int order=0;
            foreach(int id in branches)
            {
                var point=Local(id);float x=(float)point.X,y=(float)point.Y;
                float baseX=fish?Head(point):x;
                paint.Color=Mix(bg,color(Map.Nodes[id]),.85f);paint.StrokeWidth=2.6f;
                var rootStroke=State.Format(0).Branch??new(Taper:true);
                float reach=rib?Map.Nodes[id].Children.Where(Visible)
                    .Select(n=>(float)Math.Abs(Local(n).Y-baseline)).DefaultIfEmpty(Math.Abs(y-baseline)).Min():0;
                DrawBranch(canvas,Point(baseX-reach*MapStructures.FishSlope,baseline+Math.Sign(y-baseline)*reach),
                    Point(x,y),rootStroke with{Shape=1},paint.Color,1);
                if(fish&&State.BranchStructure(id,Map.Nodes)==0)
                {
                    foreach(int child in Map.Nodes[id].Children)
                    {
                        if(!Visible(child))continue;
                        var p=Local(child);
                        float cy=(float)p.Y,join=baseX-Math.Abs(cy-baseline)*(float)MapStructures.FishSlope;
                        paint.StrokeWidth=1.6f;
                        Line(LocalBox(child).Right,cy,join,cy);
                        canvas.DrawCircle(Point(join,cy),2.7f,paint);
                    }
                }
                else if(!fish)
                {
                    string label=(++order).ToString();
                    paint.TextSize=12;paint.Typeface=bold.Value;
                    float r=Math.Max(12,paint.MeasureText(label)*.5f+6);
                    var dot=Point(baseX,baseline);
                    canvas.DrawCircle(dot,r,paint);
                    paint.Color=bg;canvas.DrawText(label,dot.X-paint.MeasureText(label)*.5f,dot.Y+4,paint);
                }
            }
        }
        else if(mode=="table")
        {
            float pitch=(float)MapStructures.RowPitch(State);
            bool uniform=State.Styles.Values.All(s=>s.Design?.Structure is null or 0);
            float end=centers.Keys.Where(i=>!independent.Contains(i)).Select(i=>LocalBox(i).Right)
                .DefaultIfEmpty(LocalBox(VisibleRoot).Right).Max()+14;
            (float Top,float Bottom) Cell(int id)
            {
                var actual=LocalBox(id);
                float margin=(pitch-H)/2,top=actual.Top-margin,bottom=actual.Bottom+margin;
                bool leaf=true;
                bool local=State.Format(id).Structure!=0;
                if(!local)foreach(int child in Map.Nodes[id].Children)
                {
                    if(independent.Contains(child)||!centers.ContainsKey(child))continue;
                    var span=Cell(child);leaf=false;
                    top=Math.Min(top,span.Top);bottom=Math.Max(bottom,span.Bottom);
                }
                var start=Point(actual.Left-14,top);var finish=Point(leaf&&uniform?end:actual.Right+14,bottom);
                var box=new SKRect(Math.Min(start.X,finish.X),Math.Min(start.Y,finish.Y),
                    Math.Max(start.X,finish.X),Math.Max(start.Y,finish.Y));
                paint.Style=SKPaintStyle.Fill;paint.Color=color(Map.Nodes[id]).WithAlpha((byte)(id==0?22:10));
                canvas.DrawRect(box,paint);paint.Style=SKPaintStyle.Stroke;paint.Color=ink.WithAlpha(65);paint.StrokeWidth=1;
                canvas.DrawRect(box,paint);
                return(top,bottom);
            }
            Cell(VisibleRoot);
        }
        else if(mode=="grid")
        {
            var groups=centers.Where(p=>p.Key!=0&&!independent.Contains(p.Key)).GroupBy(p=>Map.Nodes[p.Key].Group);
            foreach(var group in groups)
            {
                var pts=group.Select(p=>Box(p.Key)).ToArray();
                var bounds=new SKRect(pts.Min(p=>p.Left)-13,pts.Min(p=>p.Top)-13,
                    pts.Max(p=>p.Right)+13,pts.Max(p=>p.Bottom)+13);
                var tone=color(Map.Nodes[group.First().Key]);
                paint.Color=tone.WithAlpha(15);paint.Style=SKPaintStyle.Fill;canvas.DrawRoundRect(bounds,14,14,paint);
                paint.Color=tone.WithAlpha(92);paint.Style=SKPaintStyle.Stroke;paint.StrokeWidth=1;
                canvas.DrawRoundRect(bounds,14,14,paint);
            }
        }
    }

    internal MapStroke BranchStyle(int parent)=>State.Format(parent).Branch??
        (parent==0?new(Taper:true):State.Format(0).Branch is {} basis?basis with{Taper=false}:new());

    // A timeline column and a list share a stem. Only the short final arm
    // changes shape. Work in list coordinates so axes and mirrors agree with layout.
    internal readonly record struct ListSegment(Curve Path,int Child,bool Stem);
    internal IEnumerable<ListSegment> ListSegments(int parent,MapStroke style,bool local,HashSet<int> detached)
    {
        var axes=local?new MapOrientation(false,1,1,MapDirection.Down):State.Orientation(compact);
        SKPoint World(float x,float y)
        {
            var p=axes.World(x,y);
            return new((float)p.X,(float)p.Y);
        }
        SKRect LocalBox(int id)
        {
            var p=centers[id];var c=axes.Local(p.X,p.Y);var card=Card(id);
            float scale=foldOpacity!=null&&foldOpacity.TryGetValue(id,out var alpha)?FoldSize(alpha):1;
            float w=(float)(axes.Swap?card.Height:card.Width)*scale;
            float h=(float)(axes.Swap?card.Width:card.Height)*scale;
            return SKRect.Create((float)c.X-w/2,(float)c.Y-h/2,w,h);
        }
        var box=LocalBox(parent);
        var children=Map.Nodes[parent].Children.Where(i=>Visible(i)&&!detached.Contains(i))
            .Select(i=>(Id:i,Box:LocalBox(i))).ToArray();
        if(children.Length==0)yield break;
        float spine=Math.Min(box.Left+7,children.Min(c=>c.Box.Left)-12);
        foreach(var side in children.GroupBy(item=>item.Box.MidY>=box.MidY?1:-1))
        {
            int sign=side.Key;
            var last=side.MaxBy(item=>sign*item.Box.MidY);
            float origin=spine<=box.Left?box.MidY:sign>0?box.Bottom:box.Top;
            int shape=ShapeFor(Map.Nodes[parent],State.Format(parent));
            if(shape==6&&!axes.Swap)origin=box.Bottom;
            else if(spine>box.Left&&shape is 3 or 4 or 5)
            {
                // A capsule or oval does not extend to the corners of its bounds.
                using var outline=ShapePath(Box(parent),shape);
                float inside=box.MidY,outside=origin;
                for(int i=0;i<10;i++)
                {
                    float mid=(inside+outside)/2;
                    var point=World(spine,mid);
                    if(outline.Contains(point.X,point.Y))inside=mid;else outside=mid;
                }
                origin=inside;
            }
            var start=World(spine,origin);
            foreach(var (id,card) in side)
            {
                float reach=card.Left-spine;
                float y=card.MidY;
                if(!axes.Swap&&ShapeFor(Map.Nodes[id],State.Format(id))==6)y=card.Bottom;
                float bend=style.Shape switch{0=>Math.Min(reach,21),1=>Math.Min(reach*.55f,16),2=>Math.Min(reach*.65f,14),_=>0};
                float join=y-sign*Math.Min(bend,Math.Max(0,sign*(y-origin)));
                var a=World(spine,join);var d=World(card.Left,y);
                if(id==last.Id)
                {
                    var edge=World(Math.Max(spine,box.Left),origin);
                    var stem=new Curve(edge,edge,a,a,1);
                    if(spine<box.Left)stem=stem with{Trace=[edge,start,a]};
                    yield return new(stem,id,true);
                }
                if(Appearing(id))d=Between(a,d,Phase);
                var path=style.Shape switch{
                    0=>new Curve(a,World(spine,join+(y-join)*.65f),World(spine+reach*.35f,y),d),
                    2=>new Curve(a,World(spine+reach/2,join),World(spine+reach/2,y),d,2),
                    _=>new Curve(a,a,d,d,1)
                };
                yield return new(path,id,false);
            }
        }
    }

    void DrawListBranches(SKCanvas canvas,int parent,MapStroke style,bool local,Func<MapNode,SKColor> color,HashSet<int> detached)
    {
        var stem=style with{End=0};
        var arm=style with{Start=0};
        foreach(var line in ListSegments(parent,style,local,detached))
        {
            var node=Map.Nodes[line.Child];
            PaintBranch(canvas,line.Path,line.Stem?stem:arm,color(line.Stem?Map.Nodes[parent]:node),node.Depth,node.Id);
        }
    }

    bool StructureEdge(SKCanvas canvas,SKPaint paint,int child,float x,float y,float a,float b)
    {
        var mode=State.Arrangement;
        var depth=Map.Nodes[child].Depth;
        if(mode=="table"||mode=="fishbone"&&depth<=2||mode is "timeline" or "grid"&&depth==1)return true;
        if(mode=="two-sided")
        {
            bool vertical=State.Orientation(compact).Vertical;
            if(depth==1)DrawBranch(canvas,new(x,y),new(a,b),new(Shape:3,Taper:true),paint.Color,1,vertical);
            else
            {
                var joint=vertical?new SKPoint(x,b):new SKPoint(a,y);
                canvas.DrawLine(new(x,y),joint,paint);canvas.DrawLine(joint,new(a,b),paint);
            }
            return true;
        }
        if(mode=="mind")paint.StrokeWidth=depth==1?3.5f:2;
        return false;
    }
}
