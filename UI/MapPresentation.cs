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

    void DrawRegions(SKCanvas canvas,bool dark,SKColor ink)
    {
        var palette=dark?customDark:customLight;
        using var paint=new SKPaint{IsAntialias=true,Typeface=bold.Value,TextSize=12};
        foreach(var group in State.Styles.Where(x=>x.Value.Region.Length>0&&centers.ContainsKey(x.Key)).GroupBy(x=>x.Value.Region))
        {
            var points=group.Select(item=>centers[item.Key]).ToArray();
            float left=(float)points.Min(p=>p.X)-W/2-9,top=(float)points.Min(p=>p.Y)-H/2-27;
            var bounds=new SKRect(left,top,(float)points.Max(p=>p.X)+W/2+9,(float)points.Max(p=>p.Y)+H/2+8);
            int hash=0;foreach(char ch in group.Key)hash=(hash*31+ch)&0xffff;
            var tone=palette[hash%palette.Length];
            paint.Style=SKPaintStyle.Fill;paint.Color=tone.WithAlpha(18);canvas.DrawRoundRect(bounds,14,14,paint);
            paint.Style=SKPaintStyle.Stroke;paint.Color=tone.WithAlpha(115);paint.StrokeWidth=1.2f;
            canvas.DrawRoundRect(bounds,14,14,paint);
            paint.Style=SKPaintStyle.Fill;paint.Color=Mix(tone,ink,.25f);
            var title=group.Key;
            while(title.Length>1&&paint.MeasureText(title)>bounds.Width-32)title=title[..^1];
            canvas.DrawText(title+(title==group.Key?"":"…"),left+13,top+18,paint);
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
