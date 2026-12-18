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
        var root=centers[0];
        float baseline=(float)root.Y;
        var branches=Map.Nodes[0].Children.Where(id=>centers.ContainsKey(id)&&!independent.Contains(id)).ToArray();
        if(branches.Length==0)return;
        if(mode is "fishbone" or "timeline")
        {
            bool fish=mode=="fishbone";
            float Head(MapPoint p)=>(float)(p.X+Math.Abs(p.Y-baseline)*MapStructures.FishSlope);
            float start=fish?branches.Min(id=>Head(centers[id]))-38:(float)root.X+W/2;
            float end=fish?(float)root.X-W/2:branches.Max(id=>(float)centers[id].X)+66;
            paint.Color=Mix(bg,ink,.58f);paint.StrokeWidth=3;
            canvas.DrawLine(start,baseline,end,baseline,paint);
            canvas.DrawLine(end,baseline,end-10,baseline-6,paint);
            canvas.DrawLine(end,baseline,end-10,baseline+6,paint);
            if(fish)
            {
                canvas.DrawLine(start,baseline,start-14,baseline-10,paint);
                canvas.DrawLine(start,baseline,start-14,baseline+10,paint);
            }
            int order=0;
            foreach(int id in branches)
            {
                var point=centers[id];float x=(float)point.X,y=(float)point.Y;
                float baseX=fish?Head(point):x;
                paint.Color=Mix(bg,color(Map.Nodes[id]),.85f);paint.StrokeWidth=2.6f;
                var rootStroke=State.Format(0).Branch??new(Taper:true);
                DrawBranch(canvas,new(baseX,baseline),new(x,y),rootStroke with{Shape=1},paint.Color,1);
                if(fish&&State.BranchStructure(id,Map.Nodes)==0)
                {
                    foreach(int child in Map.Nodes[id].Children)
                    {
                        if(!centers.TryGetValue(child,out var p))continue;
                        float cy=(float)p.Y,join=baseX-Math.Abs(cy-baseline)*(float)MapStructures.FishSlope;
                        paint.StrokeWidth=1.6f;
                        canvas.DrawLine((float)p.X+W/2,cy,join,cy,paint);
                        canvas.DrawCircle(join,cy,2.7f,paint);
                    }
                }
                else if(!fish)
                {
                    string label=(++order).ToString();
                    paint.TextSize=12;paint.Typeface=bold.Value;
                    float r=Math.Max(12,paint.MeasureText(label)*.5f+6);
                    canvas.DrawCircle(baseX,baseline,r,paint);
                    paint.Color=bg;canvas.DrawText(label,baseX-paint.MeasureText(label)*.5f,baseline+4,paint);
                }
            }
        }
        else if(mode=="table")
        {
            float pitch=(float)MapStructures.RowPitch(State);
            bool uniform=State.Styles.Values.All(s=>s.Design?.Structure is null or 0);
            float end=centers.Keys.Where(i=>!independent.Contains(i)).Max(i=>Box(i).Right)+14;
            (float Top,float Bottom) Cell(int id)
            {
                var actual=Box(id);
                float margin=(pitch-H)/2,top=actual.Top-margin,bottom=actual.Bottom+margin;
                bool leaf=true;
                bool local=State.Format(id).Structure!=0;
                if(!local)foreach(int child in Map.Nodes[id].Children)
                {
                    if(independent.Contains(child)||!centers.ContainsKey(child))continue;
                    var span=Cell(child);leaf=false;
                    top=Math.Min(top,span.Top);bottom=Math.Max(bottom,span.Bottom);
                }
                var box=new SKRect(actual.Left-14,top,leaf&&uniform?end:actual.Right+14,bottom);
                paint.Style=SKPaintStyle.Fill;paint.Color=color(Map.Nodes[id]).WithAlpha((byte)(id==0?22:10));
                canvas.DrawRect(box,paint);paint.Style=SKPaintStyle.Stroke;paint.Color=ink.WithAlpha(65);paint.StrokeWidth=1;
                canvas.DrawRect(box,paint);
                return(top,bottom);
            }
            Cell(0);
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

    bool StructureEdge(SKCanvas canvas,SKPaint paint,int child,float x,float y,float a,float b)
    {
        var mode=State.Arrangement;
        var depth=Map.Nodes[child].Depth;
        if(mode=="table"||mode=="fishbone"&&depth<=2||mode is "timeline" or "grid"&&depth==1)return true;
        if(mode=="two-sided")
        {
            if(depth==1)DrawBranch(canvas,new(x,y),new(a,b),new(Shape:3,Taper:true),paint.Color,1,true);
            else {canvas.DrawLine(x,y,x,b,paint);canvas.DrawLine(x,b,a,b,paint);}
            return true;
        }
        if(mode is "grid" or "timeline")
        {
            float spine=x-W/2+7;
            canvas.DrawLine(spine,y,spine,b,paint);canvas.DrawLine(spine,b,a,b,paint);
            return true;
        }
        if(mode=="mind")paint.StrokeWidth=depth==1?3.5f:2;
        return false;
    }
}
