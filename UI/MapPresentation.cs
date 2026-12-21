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
        if(d.Issue!=null)text.Add(d.Issue.Caption);
        if(d.Tag!="")text.Add(d.Tag);
        if(d.Progress>=0)text.Add(TaskText(d));
        if(d.Formula!="")text.Add(d.Formula);
        return string.Join(" · ",text);
    }

    static void DrawBadge(SKCanvas canvas,MapDetails data,SKRect box,SKColor color,SKColor background,string text,string[]? rows)
    {
        using var paint=new SKPaint{IsAntialias=true,Color=color,Typeface=regular.Value,TextSize=10.5f};
        int progress=data.Issue?.Percent??data.Progress;
        if(progress>=0)
        {
            float l=box.Left+15,r=box.Right-15;
            paint.StrokeWidth=2;paint.Color=Mix(background,color,.25f);canvas.DrawLine(l,box.Bottom-4,r,box.Bottom-4,paint);
            paint.Color=color;canvas.DrawLine(l,box.Bottom-4,l+(r-l)*progress/100,box.Bottom-4,paint);
        }
        if(text=="")return;
        if(rows is {Length:>0})
        {
            float top=box.Bottom-10-rows.Length*14;
            var pill=SKRect.Create(box.Left+14,top,Math.Min(box.Width-28,rows.Max(line=>paint.MeasureText(line))+12),rows.Length*14+2);
            paint.Color=Mix(background,color,.11f);canvas.DrawRoundRect(pill,5,5,paint);
            paint.Color=color;
            for(int i=0;i<rows.Length;i++)canvas.DrawText(rows[i],pill.Left+6,top+11+i*14,paint);
            return;
        }
        text=TrimLine(paint,text,Math.Max(1,box.Width-45));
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

    void DrawSummaries(SKCanvas canvas,SKColor ink)
    {
        using var pen=new SKPaint{IsAntialias=true,StrokeJoin=SKStrokeJoin.Round};
        for(int i=0;i<State.Summaries.Count;i++)
        {
            if(Bracket(i) is not {} s)continue;
            var summary=State.Summaries[i];
            var brace=State.Format(summary.Topic).Brace??new();
            var rect=s.Box;int side=s.Side;
            float top=s.Top,bottom=s.Bottom,middle=(s.Top+s.Bottom)/2;
            float tip=side>0?rect.Left:rect.Right,x=BraceTip(i,side)-26*side;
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
            curve.MoveTo(x+side*(brace.Shape==1?0:12),middle);curve.LineTo(tip,rect.MidY);
            pen.Style=SKPaintStyle.Stroke;pen.StrokeWidth=brace.Width>0?brace.Width:1.75f;pen.Color=Resolve(brace.Color,ink);
            using var dash=Pattern(brace.Dash);pen.PathEffect=dash;
            canvas.DrawPath(curve,pen);pen.PathEffect=null;
            middle=rect.MidY;
            if(selected&&Writable&&EditingNode!=summary.Topic)
            {
                float cx=SummaryPlus(rect,side),r=AddRadius;
                pen.Style=SKPaintStyle.Fill;pen.Color=new SKColor(35,143,239);canvas.DrawCircle(cx,middle,r,pen);
                pen.Color=SKColors.White;pen.StrokeWidth=r*.16f;
                canvas.DrawLine(cx-r/2,middle,cx+r/2,middle,pen);canvas.DrawLine(cx,middle-r/2,cx,middle+r/2,pen);
            }
        }
    }

    internal float MiniWidth=194,MiniHeight=132;
    internal int MiniOpacity=95;
    MapTrail.Stop? miniStart;
    bool sizing,insideCamera;
    SKPoint miniDown,miniSize;
    Dictionary<int,MapPoint>? miniLayout;
    SKRect extent;
    int miniSelected=-1;
    HashSet<int> miniBranch=[];
    internal (SKRect Area,float Scale,float X,float Y) OverviewBox()
    {
        var box=new SKRect(width-Math.Min(width*.68f,MiniWidth)-10,height-Math.Min((height-74)*.72f,MiniHeight)-64,width-10,height-64);
        if(miniLayout!=centers||pressed>=0)
        {
            miniLayout=centers;extent=default;miniSelected=-2;
            foreach(int id in centers.Keys)extent=extent.IsEmpty?Box(id):SKRect.Union(extent,Box(id));
            foreach(var zone in VisibleZones)extent=SKRect.Union(extent,ZoneRect(zone));
        }
        float scale=Math.Max(.00001f,Math.Min((box.Width-18)/extent.Width,(box.Height-18)/extent.Height));
        return (box,scale,box.MidX-extent.MidX*scale,box.MidY-extent.MidY*scale);
    }
    internal bool MiniZoom(double x,double y,double delta)
    {
        if(!Overview||width<180||height<140)return false;
        var (box,k,cx,cy)=OverviewBox();
        if(!box.Contains((float)x,(float)y))return false;
        Zoom(Math.Pow(1.15,delta),Math.Clamp(tx+(x-cx)*Scale/k,0,width),Math.Clamp(ty+(y-cy)*Scale/k,0,height));
        return true;
    }
    internal bool NavigateOverview(double x,double y,bool drag)
    {
        if(width<180||height<140)return false;
        var (box,k,cx,cy)=OverviewBox();
        if(!drag)
        {
            if(!box.Contains((float)x,(float)y))return false;
            miniStart=StopHere();miniDown=new((float)x,(float)y);miniSize=new(box.Width,box.Height);
            sizing=x<box.Left+20&&y<box.Top+20;
            insideCamera=SKRect.Create(cx-tx*k/Scale,cy-ty*k/Scale,width*k/Scale,height*k/Scale).Contains(miniDown.X,miniDown.Y);
            if(sizing||insideCamera)return true;
        }
        if(sizing)
        {
            MiniWidth=Math.Clamp(miniSize.X+miniDown.X-(float)x,114,600);
            MiniHeight=Math.Clamp(miniSize.Y+miniDown.Y-(float)y,80,480);
            Redraw?.Invoke();return true;
        }
        if(insideCamera&&miniStart?.View is {} start)
        {
            var c=start.View.Camera;
            Place(c with{X=c.X+((float)x-miniDown.X)/k,Y=c.Y+((float)y-miniDown.Y)/k});
        }
        else Place(new((Math.Clamp((float)x,box.Left,box.Right)-cx)/k,(Math.Clamp((float)y,box.Top,box.Bottom)-cy)/k,Scale));
        fit=false;Redraw?.Invoke();return true;
    }
    internal void EndOverview()
    {
        if(miniStart?.View is not {} start)return;
        if(!sizing&&insideCamera&&Viewport==start.View.Camera)
        {
            var (_,k,cx,cy)=OverviewBox();
            Travel(new((miniDown.X-cx)/k,(miniDown.Y-cy)/k,Scale));
        }
        var a=start.View.Camera;var b=Destination;
        if(!sizing&&(Math.Abs(a.X-b.X)*Scale>width*.55||Math.Abs(a.Y-b.Y)*Scale>height*.55))Record(miniStart);
        miniStart=null;
    }

    void DrawOverview(SKCanvas canvas,float density,SKColor ink,SKColor paper,SKColor tone)
    {
        if(width<180||height<140)return;
        var (box,k,cx,cy)=OverviewBox();
        int selected=HasTopic?Selected:-1;
        if(miniSelected!=selected){miniSelected=selected;miniBranch=selected>=0?Branch(selected):[];}
        canvas.Save();canvas.Scale(density);
        using var paint=new SKPaint{IsAntialias=true,Color=paper.WithAlpha((byte)(255*MiniOpacity/100))};
        canvas.DrawRoundRect(box,9,9,paint);paint.Style=SKPaintStyle.Stroke;paint.Color=ink.WithAlpha(70);
        canvas.DrawRoundRect(box,9,9,paint);canvas.ClipRect(box);
        paint.Color=ink.WithAlpha(155);
        for(int i=8;i<17;i+=5)canvas.DrawLine(box.Left+4,box.Top+i,box.Left+i,box.Top+4,paint);
        paint.Style=SKPaintStyle.Fill;
        SKRect focus=default;
        foreach(var (id,p) in centers)
        {
            float x=cx+(float)p.X*k,y=cy+(float)p.Y*k;
            paint.Color=miniBranch.Contains(id)?tone:ink.WithAlpha(95);
            float w=(float)Card(id).Width*k,h=(float)Card(id).Height*k;
            var rect=SKRect.Create(x-w/2,y-h/2,Math.Max(2,w),Math.Max(1,h));
            canvas.DrawRect(rect,paint);
            if(focused.Contains(id))focus=focus.IsEmpty?rect:SKRect.Union(focus,rect);
            if(Matches.Contains(id)){paint.Color=new SKColor(240,150,26);canvas.DrawCircle(x,y,3,paint);}
        }
        foreach(var mark in Marks)
        {
            if(!centers.TryGetValue(Target(mark),out var pt))continue;
            paint.Color=customLight[Math.Clamp(mark.Color,0,5)];
            canvas.DrawCircle(cx+(float)pt.X*k,cy+(float)pt.Y*k-3,3.8f,paint);
        }
        foreach(var marker in pointers.Values)
            if(centers.TryGetValue(marker.Node,out var pt))
            {
                paint.Color=MarkerTone(marker.Slot);canvas.DrawCircle(cx+(float)pt.X*k,cy+(float)pt.Y*k,4,paint);
            }
        if(AgentNode>=0&&centers.TryGetValue(AgentNode,out var target))
        {
            paint.Color=AgentTone;canvas.DrawCircle(cx+(float)target.X*k,cy+(float)target.Y*k,5,paint);
        }
        var camera=SKRect.Create(cx-tx*k/Scale,cy-ty*k/Scale,width*k/Scale,height*k/Scale);
        paint.Color=tone.WithAlpha(28);canvas.DrawRect(camera,paint);
        paint.Style=SKPaintStyle.Stroke;paint.StrokeWidth=1.5f;paint.Color=tone;canvas.DrawRect(camera,paint);
        if(!focus.IsEmpty){focus.Inflate(3,3);paint.Color=customLight[2];canvas.DrawRoundRect(focus,4,4,paint);}
        canvas.Restore();
    }
}
