using SkiaSharp;

namespace VibeCoder;

internal sealed partial class AnswerMapScene
{
    bool exporting;
    internal static readonly SKColor[] customLight=[new(36,99,191),new(17,126,108),new(131,81,176),
        new(184,103,30),new(178,61,103),new(81,99,116)];
    internal static readonly SKColor[] customDark=[new(119,176,255),new(88,207,181),new(197,152,250),
        new(252,182,104),new(244,139,172),new(170,190,206)];
    internal static readonly string[] Colors=["Авто","Синий","Зелёный","Фиолетовый","Оранжевый","Малиновый","Серый"];
    internal static readonly string[] Symbols=["Без значка","Готово","Важно","Вопрос","Звезда","Флаг"];

    static void DrawIcon(SKCanvas canvas,int symbol,float x,float y,SKColor color)
    {
        using var paint=new SKPaint{Color=color,IsAntialias=true,Style=SKPaintStyle.Stroke,
            StrokeCap=SKStrokeCap.Round,StrokeJoin=SKStrokeJoin.Round,StrokeWidth=1.8f};
        canvas.Save();canvas.Translate(x,y);
        using var path=new SKPath();
        switch(symbol)
        {
            case 1:path.MoveTo(-6,0);path.LineTo(-2,4);path.LineTo(6,-5);break;
            case 2:path.MoveTo(0,-6);path.LineTo(0,1);canvas.DrawPoint(0,5,paint);break;
            case 3:path.MoveTo(-4,-3);path.CubicTo(-4,-9,5,-8,4,-3);path.QuadTo(4,-1,1,0);path.LineTo(0,2);
                canvas.DrawPoint(0,6,paint);break;
            case 4:
                for(int i=0;i<10;i++)
                {
                    float angle=i*MathF.PI/5-MathF.PI/2,r=i%2==0?7:3.4f;
                    if(i==0)path.MoveTo(0,-r);else path.LineTo(MathF.Cos(angle)*r,MathF.Sin(angle)*r);
                }
                path.Close();break;
            case 5:path.MoveTo(-4,7);path.LineTo(-4,-6);path.LineTo(6,-3);path.LineTo(-4,1);break;
        }
        canvas.DrawPath(path,paint);canvas.Restore();
    }

    internal static string TaskText(MapDetails d)
    {
        string time=d.Minutes switch{0=>"",var m when m%1440==0=>m/1440+" д · ",var m when m%60==0=>m/60+" ч · ",var m=>m+" мин · "};
        return time+d.Progress+"%";
    }

    static string Badge(MapDetails? details)
    {
        if(details==null)return "";
        var d=details;
        var text=new List<string>();
        if(d.Tag!="")text.Add(d.Tag);
        if(d.Progress>=0)text.Add(TaskText(d));
        if(d.Formula!="")text.Add(d.Formula);
        return string.Join(" · ",text);
    }

    static void DrawBadge(SKCanvas canvas,MapDetails data,SKRect box,SKColor color,SKColor background,string text)
    {
        using var paint=new SKPaint{IsAntialias=true,Color=color,Typeface=regular.Value,TextSize=10.5f};
        if(data.Progress>=0)
        {
            float l=box.Left+15,r=box.Right-15;
            paint.StrokeWidth=2;paint.Color=Mix(background,color,.25f);canvas.DrawLine(l,box.Bottom-4,r,box.Bottom-4,paint);
            paint.Color=color;canvas.DrawLine(l,box.Bottom-4,l+(r-l)*data.Progress/100,box.Bottom-4,paint);
        }
        if(text=="")return;
        while(text.Length>1&&paint.MeasureText(text)>W-45)text=text[..^1];
        float x=box.Left+14,y=box.Bottom-17;
        var bounds=SKRect.Create(x,y-8,paint.MeasureText(text)+12,15);
        paint.Color=Mix(background,color,.11f);canvas.DrawRoundRect(bounds,5,5,paint);
        paint.Color=color;canvas.DrawText(text,x+6,y+3.5f,paint);
    }

    void DrawRegions(SKCanvas canvas,bool dark,SKColor ink)
    {
        using var paint=new SKPaint{IsAntialias=true};
        foreach(var group in State.Styles.Where(x=>x.Value.Region!=""&&centers.ContainsKey(x.Key)).GroupBy(x=>x.Value.Region))
        {
            var (rect,label)=RegionBounds(group.Key,group.Select(e=>e.Key).ToArray());
            var fmt=State.Regions.GetValueOrDefault(group.Key)??new();
            int hash=0;foreach(char c in group.Key)hash=(hash*31+c)&65535;
            var tone=(dark?customDark:customLight)[hash%customLight.Length];
            var outline=Resolve(fmt.BorderColor,tone.WithAlpha(170));
            BoxStyle(canvas,rect,fmt with{Border=fmt.Border==0?3:fmt.Border},fmt.Shape,tone.WithAlpha(23),outline,
                tone.WithAlpha(60),1.2f,!exporting&&SelectedRegion==group.Key);
            var text=fmt.Text??new();
            paint.Style=SKPaintStyle.Fill;
            paint.Color=Resolve(fmt.BorderColor,tone);canvas.DrawRoundRect(label,4,4,paint);
            string title=text.Transform(group.Key);
            TextPaint(paint,text,title,12,3,Contrast(paint.Color));
            LabelLine(canvas,paint,text,TrimLine(paint,title,label.Width-10),label.Left+5,label.Right-5,label.MidY+paint.TextSize*.35f);
        }
    }

    void DrawSummaries(SKCanvas canvas,SKColor ink,Func<MapNode,SKColor> color)
    {
        using var pen=new SKPaint{IsAntialias=true,StrokeJoin=SKStrokeJoin.Round};
        for(int i=0;i<State.Summaries.Count;i++)
        {
            if(Bracket(i) is not {} s)continue;
            var summary=State.Summaries[i];
            var fmt=summary.Design??new();var brace=fmt.Brace??new();
            var rect=s.Box;int side=s.Side;
            float top=s.Top,bottom=s.Bottom,middle=rect.MidY;
            float tip=side>0?rect.Left:rect.Right,x=tip-26*side;
            bool selected=i==SummaryIndex&&!exporting;
            using var curve=new SKPath();
            curve.MoveTo(x,top);
            switch(brace.Shape)
            {
                case 1:curve.LineTo(x,bottom);break;
                case 2:curve.LineTo(x+side*12,top);curve.LineTo(x+side*12,bottom);curve.LineTo(x,bottom);break;
                case 3:
                    curve.CubicTo(x+side*14,top,x,middle,x+side*16,middle);
                    curve.CubicTo(x,middle,x+side*14,bottom,x,bottom);break;
                default:curve.CubicTo(x+side*16,top,x+side*16,bottom,x,bottom);break;
            }
            curve.MoveTo(x+side*(brace.Shape==1?0:12),middle);curve.LineTo(tip,middle);
            pen.Style=SKPaintStyle.Stroke;pen.StrokeWidth=brace.Width>0?brace.Width:1.75f;pen.Color=Resolve(brace.Color,ink);
            using var dash=Pattern(brace.Dash);pen.PathEffect=dash;
            canvas.DrawPath(curve,pen);pen.PathEffect=null;
            float edge=side>0?rect.Right:rect.Left;
            foreach(int id in summary.Branches??[])
                if(centers.ContainsKey(id))
                {
                    var port=Port(id,side>0?4:2);
                    if(ShapeFor(Map.Nodes[id],State.Format(id))==6)port.Y=Box(id).Bottom;
                    DrawBranch(canvas,new(edge,middle),port,fmt.Branch??new(),color(Map.Nodes[id]),1);
                }
            var fill=BoxStyle(canvas,rect,fmt,fmt.Shape,ink,ink,ink,1.3f,selected,false);
            string title=(fmt.Text??new()).Transform(summary.Title);
            var text=fmt.Text??new();
            TextPaint(pen,text,title,13,3,fmt.Fill==1?ink:Contrast(fill));
            LabelLine(canvas,pen,text,TrimLine(pen,title,rect.Width-14),rect.Left+7,rect.Right-7,middle+pen.TextSize*.34f,2);
            if(selected&&Writable)
            {
                float cx=SummaryPlus(rect,side),r=AddRadius;
                pen.Color=new SKColor(35,143,239);canvas.DrawCircle(cx,middle,r,pen);
                pen.Color=SKColors.White;pen.StrokeWidth=r*.16f;
                canvas.DrawLine(cx-r/2,middle,cx+r/2,middle,pen);canvas.DrawLine(cx,middle-r/2,cx,middle+r/2,pen);
            }
        }
    }

    (SKRect Area,float Scale,float X,float Y) OverviewBox()
    {
        var box=new SKRect(width-Math.Min(width*.36f,184)-10,height-Math.Min(height*.32f,122)-10,width-10,height-10);
        float x0=centers.Keys.Min(id=>Box(id).Left),x1=centers.Keys.Max(id=>Box(id).Right);
        float y0=centers.Keys.Min(id=>Box(id).Top),y1=centers.Keys.Max(id=>Box(id).Bottom);
        foreach(var z in State.Zones)
        {
            var r=ZoneRect(z);x0=Math.Min(x0,r.Left);x1=Math.Max(x1,r.Right);
            y0=Math.Min(y0,r.Top);y1=Math.Max(y1,r.Bottom);
        }
        float scale=Math.Max(.00001f,Math.Min((box.Width-18)/(x1-x0),(box.Height-18)/(y1-y0)));
        return (box,scale,box.MidX-(x0+x1)*scale/2,box.MidY-(y0+y1)*scale/2);
    }
    bool NavigateOverview(double x,double y,bool drag)
    {
        if(width<180||height<140)return false;
        var (box,scale,cx,cy)=OverviewBox();
        if(!drag&&!box.Contains((float)x,(float)y))return false;
        fit=false;
        tx=width/2-(Math.Clamp((float)x,box.Left,box.Right)-cx)*Scale/scale;
        ty=height/2-(Math.Clamp((float)y,box.Top,box.Bottom)-cy)*Scale/scale;
        Redraw?.Invoke();return true;
    }

    void DrawOverview(SKCanvas canvas,float density,SKColor ink,SKColor paper,SKColor tone)
    {
        if(width<180||height<140)return;
        var (box,k,cx,cy)=OverviewBox();
        canvas.Save();canvas.Scale(density);
        using var paint=new SKPaint{IsAntialias=true,Color=paper.WithAlpha(246)};
        canvas.DrawRoundRect(box,9,9,paint);paint.Style=SKPaintStyle.Stroke;paint.Color=ink.WithAlpha(70);
        canvas.DrawRoundRect(box,9,9,paint);canvas.ClipRect(box);
        paint.Style=SKPaintStyle.Fill;
        foreach(var (id,p) in centers)
        {
            float x=cx+(float)p.X*k,y=cy+(float)p.Y*k;
            paint.Color=id==Selected?tone:ink.WithAlpha(95);
            float w=(float)Card(id).Width*k,h=(float)Card(id).Height*k;
            canvas.DrawRoundRect(SKRect.Create(x-w/2,y-h/2,Math.Max(2,w),Math.Max(1,h)),1,1,paint);
        }
        var camera=SKRect.Create(cx-tx*k/Scale,cy-ty*k/Scale,width*k/Scale,height*k/Scale);
        paint.Color=tone.WithAlpha(28);canvas.DrawRect(camera,paint);
        paint.Style=SKPaintStyle.Stroke;paint.StrokeWidth=1.5f;paint.Color=tone;canvas.DrawRect(camera,paint);
        canvas.Restore();
    }
}
