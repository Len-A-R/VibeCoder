using SkiaSharp;

namespace VibeCoder;

internal sealed partial class AnswerMapScene
{
    internal static readonly (string Name,string Palette)[] Palettes=[
        ("VibeCoder",""),("Рассвет","#EF6461,#F59C57,#87CBA9,#54C6E0,#B888E8,#EE85AA"),
        ("Океан","#017A91,#3279CE,#00876B,#7D62DA,#339BAC,#4A87AF"),
        ("Лес","#468645,#21786A,#9FAB51,#B98543,#489F7E,#849546"),
        ("Ягоды","#BB4888,#745EC2,#E37459,#B65264,#DC8AAF,#5B79C8"),
        ("Графит","#50647B,#597389,#708DA0,#696180,#446775,#6A8282")];
    static SKColor Resolve(string hex,SKColor fallback)=>hex.Length==7&&SKColor.TryParse(hex,out var c)?c:fallback;
    static SKColor Contrast(SKColor c)=>c.Red*.299+c.Green*.587+c.Blue*.114>155?new SKColor(29,38,53):SKColors.White;
    static readonly System.Collections.Concurrent.ConcurrentDictionary<(string,int,bool),SKTypeface> faces=new();
    static SKTypeface Font(string name,int weight,bool italic)
    {
        if(name==""&&!italic&&weight!=2)return weight>=3?bold.Value:regular.Value;
        if(faces.Count>220)return weight>=3?bold.Value:regular.Value;
        return faces.GetOrAdd((name,weight,italic),static key=>{
            using var style=new SKFontStyle(key.Item2 switch{3=>700,2=>500,_=>400},5,key.Item3?SKFontStyleSlant.Italic:SKFontStyleSlant.Upright);
            return SKTypeface.FromFamilyName(key.Item1==""?(OperatingSystem.IsWindows()?"Segoe UI":"sans-serif"):key.Item1,style)??SKTypeface.Default;
        });
    }
    internal string Family(MapText text,string value)
    {
        var map=State.Design;
        if(map.Cjk!=""&&value.Any(c=>c is >= '\u2e80' and <= '\u9fff' or >= '\uac00' and <= '\ud7af'))return map.Cjk;
        return text.Font==""?map.Font:text.Font;
    }
    internal string TitleOf(MapNode node)=>State.Number(node,Map.Nodes)+(State.Format(node.Id).Text??new()).Transform(node.Id==EditingNode&&draftTitle!=null?draftTitle:node.Title);
    internal int WeightFor(MapNode node,bool selected)
    {
        var format=State.Format(node.Id);
        if(format.Text?.Weight is >0 and var weight)return weight;
        return node.Depth<2||format.Preset==1||selected?3:1;
    }

    SKColor[] Palette(bool dark)
    {
        string values=State.Design.Palette;
        if(values=="")return dark?night:light;
        return values.Split(',').Select(s=>Resolve(s,light[0])).ToArray();
    }
    SKColor NodeTone(MapNode node,SKColor[] palette,bool dark)
    {
        if(State.Styles.GetValueOrDefault(node.Id)?.Color is >0 and var c)return (dark?customDark:customLight)[c-1];
        if(State.Floating.ContainsKey(node.Id)&&!State.Design.AutoFloat)return dark?customDark[5]:customLight[5];
        int index=Math.Max(0,node.Group)%palette.Length;
        return State.Design.Colored?palette[index]:Resolve(State.Design.BranchColor,palette[0]);
    }

    void TextPaint(SKPaint paint,MapText text,string value,float defaultSize,int defaultWeight,SKColor brush)
    {
        paint.Style=SKPaintStyle.Fill;paint.PathEffect=null;
        paint.Typeface=Font(Family(text,value),text.Weight==0?defaultWeight:text.Weight,text.Italic);
        paint.TextSize=text.Size>0?text.Size:defaultSize;
        paint.Color=Resolve(text.Color,brush);
    }
    static string TrimLine(SKPaint paint,string text,float width)
    {
        if(paint.MeasureText(text)<=width)return text;
        int n=Math.Clamp((int)paint.BreakText(text,Math.Max(width-paint.MeasureText("…"),1)),0,text.Length);
        if(n>0&&char.IsHighSurrogate(text[n-1]))n--;
        return text[..n]+"…";
    }
    static void LabelLine(SKCanvas canvas,SKPaint paint,MapText style,string line,float left,float right,float y,int defaultAlign=1)
    {
        float w=paint.MeasureText(line);
        float x=(style.Align==0?defaultAlign:style.Align) switch{2=>(left+right-w)/2,3=>right-w,_=>left};
        canvas.DrawText(line,x,y,paint);
        if(!style.Underline&&!style.Strike)return;
        paint.StrokeWidth=Math.Max(1,paint.TextSize/16);
        if(style.Underline)canvas.DrawLine(x,y+2,x+w,y+2,paint);
        if(style.Strike)canvas.DrawLine(x,y-paint.TextSize*.32f,x+w,y-paint.TextSize*.32f,paint);
    }
    static SKPathEffect? Pattern(int kind,float factor=1)=>kind switch{
        1=>SKPathEffect.CreateDash([6*factor,4*factor],0),
        2=>SKPathEffect.CreateDash([1.3f*factor,3.8f*factor],0),
        3=>SKPathEffect.CreateDash([9*factor,3*factor,2*factor,3*factor],0),_=>null};
    int ShapeFor(MapNode n,TopicDesign t)
    {
        if(t.Shape!=0)return t.Shape;
        if(State.Summaries.Any(s=>s.Topic==n.Id))return 1;
        if(t.Preset>0)return t.Preset switch{1=>1,2=>2,3=>3,4=>6,_=>5};
        return State.Design.Variant switch{
            1=>n.Id==0?1:6,2=>3,3=>2,4=>n.Depth==0?4:n.Depth==1?3:6,5=>n.Depth==0?5:1,_=>1};
    }
    static SKPath ShapePath(SKRect r,int shape)
    {
        var path=new SKPath();
        switch(shape)
        {
            case 2:path.AddRect(r);break;
            case 3:path.AddRoundRect(r,Math.Min(26,r.Height/2),Math.Min(26,r.Height/2));break;
            case 4:path.AddOval(r);break;
            case 5:
                float cut=Math.Min(22,r.Width*.15f);
                path.MoveTo(r.Left+cut,r.Top);path.LineTo(r.Right-cut,r.Top);path.LineTo(r.Right,r.MidY);
                path.LineTo(r.Right-cut,r.Bottom);path.LineTo(r.Left+cut,r.Bottom);path.LineTo(r.Left,r.MidY);
                path.Close();break;
            case 6:path.MoveTo(r.Left,r.Bottom);path.LineTo(r.Right,r.Bottom);break;
            default:path.AddRoundRect(r,10,10);break;
        }
        return path;
    }

    static SKColor BoxStyle(SKCanvas canvas,SKRect rect,TopicDesign style,int shape,SKColor background,SKColor border,
        SKColor tone,float thickness,bool selected,bool borderOn=true,bool filled=true)
    {
        using var paint=new SKPaint{IsAntialias=true,StrokeJoin=SKStrokeJoin.Round};
        using var path=ShapePath(rect,shape);
        var fill=Resolve(style.FillColor,style.Fill>=2?tone:background);
        if(style.Fill!=1&&(style.Fill!=0||filled))
        {
            paint.Color=fill;
            using var gradient=style.Fill==3?SKShader.CreateLinearGradient(new(rect.Left,rect.Top),new(rect.Right,rect.Bottom),
                [fill,Mix(fill,SKColors.White,.46f)],null,SKShaderTileMode.Clamp):null;
            paint.Shader=gradient;
            if(shape==6&&style.Fill>1)canvas.DrawRect(rect,paint);else canvas.DrawPath(path,paint);
            paint.Shader=null;
        }
        if(style.Border!=1&&(style.Border!=0||borderOn))
        {
            using var dash=Pattern(style.Border-2);
            paint.PathEffect=dash;
            paint.Color=Resolve(style.BorderColor,border);
            paint.Style=SKPaintStyle.Stroke;
            paint.StrokeWidth=style.BorderWidth==0?thickness:style.BorderWidth;
            canvas.DrawPath(path,paint);paint.PathEffect=null;
        }
        if(selected)
        {
            paint.Style=SKPaintStyle.Stroke;paint.Color=new SKColor(35,143,239);paint.StrokeWidth=2;
            if(shape==6)canvas.DrawRoundRect(rect,5,5,paint);
            else canvas.DrawPath(path,paint);
        }
        return fill;
    }

    Dictionary<int,MapPoint>? routedLayout;
    readonly Dictionary<int,Curve> branchRoutes=[];
    (int Id,SKRect Bounds)[] blockers=[];
    internal Curve? BranchRoute(int child)=>branchRoutes.GetValueOrDefault(child);

    Curve AvoidCards(Curve curve,int child,bool vertical)
    {
        if(child<0||pressed!=null||foldOpacity!=null)return curve;
        if(!ReferenceEquals(routedLayout,centers))
        {
            routedLayout=centers;branchRoutes.Clear();
            blockers=State.Styles.Values.Any(s=>s.Design?.Structure>0)?
                centers.Keys.Select(id=>(id,Box(id))).ToArray():[];
        }
        if(blockers.Length==0)return curve;
        if(branchRoutes.TryGetValue(child,out var cached))return cached;
        var start=curve.A;var end=curve.D;
        int parent=Map.Nodes[child].Parent;
        var obstacles=new List<SKRect>();
        var corridor=new SKRect(Math.Min(start.X,end.X),Math.Min(start.Y,end.Y),Math.Max(start.X,end.X),Math.Max(start.Y,end.Y));
        corridor.Inflate(8,8);
        foreach(var (id,bounds) in blockers)
        {
            if(id==parent||id==child||!bounds.IntersectsWith(corridor))continue;
            var rect=bounds;rect.Inflate(5,5);obstacles.Add(rect);
        }
        bool Clear(Curve path)
        {
            var a=path.A;
            for(int i=1;i<=32;i++)
            {
                var b=path.At(i/32f);
                var segment=new SKRect(Math.Min(a.X,b.X),Math.Min(a.Y,b.Y),Math.Max(a.X,b.X),Math.Max(a.Y,b.Y));
                segment.Inflate(.5f,.5f);
                foreach(var rect in obstacles)if(rect.IntersectsWith(segment))return false;
                a=b;
            }
            return true;
        }
        if(obstacles.Count!=0&&!Clear(curve))
        {
            // Prefer a bend in the reserved gap beside the parent, then try the
            // opposite end. Keep the requested curve when its path is clear.
            float from=vertical?start.Y:start.X,to=vertical?end.Y:end.X;
            float offset=Math.Min(16,Math.Abs(from-to)/3)*Math.Sign(to-from);
            foreach(float lane in new[]{from+offset,to-offset,(from+to)/2})
            {
                var bend=new Curve(start,vertical?new(start.X,lane):new(lane,start.Y),
                    vertical?new(end.X,lane):new(lane,end.Y),end,4);
                if(Clear(bend)){curve=bend;break;}
            }
        }
        return branchRoutes[child]=curve;
    }

    void DrawBranch(SKCanvas canvas,SKPoint start,SKPoint finish,MapStroke style,SKColor color,int depth,bool vertical=false,int child=-1)
    {
        float midX=(start.X+finish.X)*.5f,midY=(start.Y+finish.Y)*.5f;
        var curve=new Curve(start,vertical?new(start.X,midY):new(midX,start.Y),
            vertical?new(finish.X,midY):new(midX,finish.Y),finish,style.Shape);
        curve=AvoidCards(curve,child,vertical);
        PaintBranch(canvas,curve,style,color,depth,child);
    }

    void PaintBranch(SKCanvas canvas,Curve curve,MapStroke style,SKColor color,int depth,int child)
    {
        float width=style.Width!=0?style.Width:State.Design.Thickness!=0?State.Design.Thickness:
            depth==1?3.6f:1.75f;
        color=Resolve(style.Color,color);
        if(foldOpacity!=null&&foldOpacity.TryGetValue(child,out var amount))
        {
            if(amount<.03f)return;
            color=color.WithAlpha((byte)(color.Alpha*amount));
        }
        using var paint=new SKPaint{Color=color,IsAntialias=true,Style=SKPaintStyle.Stroke,StrokeJoin=SKStrokeJoin.Round,StrokeWidth=width,StrokeCap=SKStrokeCap.Round};
        PaintCurve(canvas,curve,paint,style,1);
        Marker(canvas,curve.A,curve.At(.035f),style.Start,color,1);
        Marker(canvas,curve.D,curve.At(.965f),style.End,color,1);
    }

    static void PaintCurve(SKCanvas canvas,Curve curve,SKPaint paint,MapStroke stroke,float scale)
    {
        using var path=new SKPath();
        path.MoveTo(curve.A);
        if(curve.Trace is {} trace)
        {
            for(int i=1;i<trace.Length;i++)path.LineTo(trace[i]);
        }
        else if(curve.Mode==0)path.CubicTo(curve.B,curve.C,curve.D);
        else if(curve.Mode==1)path.LineTo(curve.D);
        else {for(int i=1;i<=48;i++)path.LineTo(curve.At(i/48f));}
        using var dash=Pattern(stroke.Dash,scale);
        if(stroke.Taper&&dash==null)
        {
            float w=paint.StrokeWidth;
            var a=curve.A;
            for(int i=1;i<=48;i++)
            {
                var b=curve.At(i/48f);
                paint.StrokeWidth=Math.Max(.8f,w*(1.28f-.55f*i/48f));
                canvas.DrawLine(a,b,paint);a=b;
            }
            paint.StrokeWidth=w;
        }
        else {paint.PathEffect=dash;canvas.DrawPath(path,paint);paint.PathEffect=null;}
    }

    static void Marker(SKCanvas canvas,SKPoint tip,SKPoint inside,int kind,SKColor tone,float scale)
    {
        if(kind==0)return;
        using var paint=new SKPaint{IsAntialias=true,Color=tone};
        if(kind==1){canvas.DrawCircle(tip,4*scale,paint);return;}
        if(kind==4){canvas.DrawRect(tip.X-4*scale,tip.Y-4*scale,8*scale,8*scale,paint);return;}
        float len=Math.Max(.001f,Distance(inside,tip));
        var dir=new SKPoint((inside.X-tip.X)/len,(inside.Y-tip.Y)/len);
        var tail=Offset(tip,dir,(kind==2?12:7)*scale);var normal=new SKPoint(-dir.Y,dir.X);
        using var path=new SKPath();
        path.MoveTo(tip);path.LineTo(Offset(tail,normal,5*scale));
        if(kind==3)path.LineTo(Offset(tail,dir,7*scale));
        path.LineTo(Offset(tail,normal,-5*scale));path.Close();canvas.DrawPath(path,paint);
    }
}
