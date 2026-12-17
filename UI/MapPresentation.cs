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

    static void DrawComment(SKCanvas canvas,float x,float y,SKColor tone)
    {
        using var paint=new SKPaint{IsAntialias=true,Color=tone};
        canvas.DrawRoundRect(new SKRect(x-4,y-3,x+4,y+3),1.5f,1.5f,paint);
        using var path=new SKPath();path.MoveTo(x-3,y+1);path.LineTo(x-3,y+5);path.LineTo(x+2,y+2);
        canvas.DrawPath(path,paint);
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
        if(d.Sticker!="")text.Add(d.Sticker);
        if(d.Tag!="")text.Add(d.Tag);
        if(d.Progress>=0)text.Add(TaskText(d));
        if(d.Checklist!="")
        {
            var lines=d.Checklist.Split('\n',StringSplitOptions.RemoveEmptyEntries);
            text.Add(lines.Count(x=>x.TrimStart().StartsWith("[x] ",StringComparison.OrdinalIgnoreCase))+"/"+lines.Length);
        }
        if(d.Url!="")text.Add("↗");
        if(d.Media is {Length:>0})text.Add("+"+d.Media.Length);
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
        using var pen=new SKPaint{IsAntialias=true,Typeface=bold.Value,TextSize=11};
        using var dash=SKPathEffect.CreateDash([6,4],0);
        foreach(bool zone in new[]{true,false})
        {
            string Key(KeyValuePair<int,MapStyle> s)=>zone?s.Value.Details?.Zone??"":s.Value.Region;
            foreach(var group in State.Styles.Where(x=>Key(x)!=""&&centers.ContainsKey(x.Key)).GroupBy(Key))
            {
                var pts=group.Select(item=>centers[item.Key]).ToArray();
                float margin=zone?17:8;
                var box=new SKRect((float)pts.Min(p=>p.X)-W/2-margin,(float)pts.Min(p=>p.Y)-H/2-margin,
                    (float)pts.Max(p=>p.X)+W/2+margin,(float)pts.Max(p=>p.Y)+H/2+margin);
                int hash=0;foreach(char ch in group.Key)hash=(hash*31+ch)&0xffff;
                var color=zone?ink:(dark?customDark:customLight)[hash%customLight.Length];
                if(!zone)
                {
                    pen.Style=SKPaintStyle.Fill;pen.Color=color.WithAlpha(25);
                    canvas.DrawRoundRect(box,9,9,pen);
                }
                pen.Style=SKPaintStyle.Stroke;pen.Color=color.WithAlpha(zone?(byte)220:(byte)160);
                pen.PathEffect=zone?null:dash;pen.StrokeWidth=1.5f;
                canvas.DrawRoundRect(box,zone?4:9,zone?4:9,pen);pen.PathEffect=null;
                string title=group.Key;
                while(title.Length>1&&pen.MeasureText(title)>box.Width-23)title=title[..^1];
                var tag=SKRect.Create(box.Left+5,box.Top-18,pen.MeasureText(title)+12,18);
                pen.Style=SKPaintStyle.Fill;pen.Color=color;canvas.DrawRoundRect(tag,4,4,pen);
                pen.Color=dark?new SKColor(26,30,37):SKColors.White;
                canvas.DrawText(title,tag.Left+6,tag.Bottom-5,pen);
            }
        }
    }

    void DrawSummaries(SKCanvas canvas,bool dark,SKColor ink)
    {
        using var pen=new SKPaint{IsAntialias=true,Typeface=bold.Value,TextSize=11};
        foreach(var summary in State.Summaries)
        {
            var positions=summary.Members.Where(centers.ContainsKey).Select(id=>centers[id]).ToArray();
            if(positions.Length<2)continue;
            int side=positions.Average(p=>p.X)<centers[0].X?-1:1;
            float x=(float)(side<0?positions.Min(p=>p.X):positions.Max(p=>p.X))+side*(W/2+15);
            float top=(float)positions.Min(p=>p.Y)-H/2,bottom=(float)positions.Max(p=>p.Y)+H/2,middle=(top+bottom)/2;
            using var curve=new SKPath();
            curve.MoveTo(x,top);curve.CubicTo(x+side*16,top,x+side*16,bottom,x,bottom);
            curve.MoveTo(x+12*side,middle);curve.LineTo(x+24*side,middle);
            pen.Style=SKPaintStyle.Stroke;pen.StrokeWidth=1.8f;pen.Color=ink;
            canvas.DrawPath(curve,pen);
            string title=summary.Title;
            while(title.Length>1&&pen.MeasureText(title)>238)title=title[..^1];
            float width=pen.MeasureText(title)+16;
            var rect=SKRect.Create(x+24*side-(side<0?width:0),middle-12,width,24);
            pen.Style=SKPaintStyle.Fill;canvas.DrawRoundRect(rect,6,6,pen);
            pen.Color=dark?new SKColor(26,30,37):SKColors.White;
            canvas.DrawText(title,rect.Left+8,middle+4,pen);
        }
    }

    (SKRect Area,float Scale,float X,float Y) OverviewBox()
    {
        var box=new SKRect(width-Math.Min(width*.36f,184)-10,height-Math.Min(height*.32f,122)-10,width-10,height-10);
        float x0=(float)centers.Values.Min(p=>p.X)-W/2,x1=(float)centers.Values.Max(p=>p.X)+W/2;
        float y0=(float)centers.Values.Min(p=>p.Y)-H/2,y1=(float)centers.Values.Max(p=>p.Y)+H/2;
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
            canvas.DrawRoundRect(SKRect.Create(x-W*k/2,y-H*k/2,Math.Max(2,W*k),Math.Max(1,H*k)),1,1,paint);
        }
        var camera=SKRect.Create(cx-tx*k/Scale,cy-ty*k/Scale,width*k/Scale,height*k/Scale);
        paint.Color=tone.WithAlpha(28);canvas.DrawRect(camera,paint);
        paint.Style=SKPaintStyle.Stroke;paint.StrokeWidth=1.5f;paint.Color=tone;canvas.DrawRect(camera,paint);
        canvas.Restore();
    }
}
