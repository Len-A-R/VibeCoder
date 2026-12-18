using SkiaSharp;

namespace VibeCoder;

internal sealed partial class AnswerMapScene
{
    internal string? Playing;
    void Handles(SKCanvas canvas,SKRect rect,SKColor accent)
    {
        float s=1/Math.Clamp(Scale,.45f,1.3f);
        using var paint=new SKPaint{IsAntialias=true,Color=accent,Style=SKPaintStyle.Stroke,StrokeWidth=1.6f*s};
        canvas.DrawRect(rect,paint);
        for(int i=0;i<4;i++)
        {
            var p=Corner(rect,i);
            var grip=SKRect.Create(p.X-4*s,p.Y-4*s,8*s,8*s);
            paint.Style=SKPaintStyle.Fill;paint.Color=accent;canvas.DrawRoundRect(grip,1,1,paint);
            paint.Style=SKPaintStyle.Stroke;paint.Color=SKColors.White;paint.StrokeWidth=s;canvas.DrawRoundRect(grip,1,1,paint);
        }
    }

    void PaintZones(SKCanvas canvas,bool dark,SKColor ink,SKColor accent)
    {
        using var paint=new SKPaint{IsAntialias=true,Typeface=bold.Value,TextSize=12};
        void Draw(MapZone z,bool selected)
        {
            var rect=ZoneRect(z);
            var color=selected?accent:ink.WithAlpha(185);
            paint.Style=SKPaintStyle.Fill;paint.Color=color.WithAlpha(dark?(byte)16:(byte)8);
            canvas.DrawRoundRect(rect,6,6,paint);
            paint.Style=SKPaintStyle.Stroke;paint.StrokeWidth=1.4f;paint.Color=color;
            canvas.DrawRoundRect(rect,6,6,paint);
            if(selected)Handles(canvas,rect,accent);
            var caption=ZoneCaption(z);
            paint.Style=SKPaintStyle.Fill;canvas.DrawRoundRect(caption,5,5,paint);
            paint.Color=dark&&!selected?SKColors.Black:SKColors.White;
            int n=(int)paint.BreakText(z.Title,caption.Width-11);
            canvas.DrawText(z.Title[..Math.Clamp(n,0,z.Title.Length)],caption.Left+6,caption.Bottom-6,paint);
        }
        foreach(var z in State.Zones)
            if(z.Id!=zoneDraft?.Id)Draw(z,!exporting&&z.Id==ZoneSelection);
        if(!exporting&&zoneDraft!=null)Draw(zoneDraft,true);
    }

    void PaintContents(SKCanvas canvas,int id,SKColor ink,SKColor tone,SKColor paper)
    {
        var card=Card(id);
        if(card==MapCard.Plain)return;
        var details=State.Styles.GetValueOrDefault(id)?.Details??new();
        foreach(var item in card.Items)
        {
            var rect=InsideBox(id,item.Box);
            DrawArt(canvas,details,item.Art,rect,tone);
            if(!exporting&&id==Selected&&item.Index==ArtIndex&&Writable)Handles(canvas,rect,new SKColor(28,139,220));
        }
        using var paint=new SKPaint{IsAntialias=true,StrokeCap=SKStrokeCap.Round,StrokeJoin=SKStrokeJoin.Round};
        foreach(var button in card.Buttons)
        {
            var b=InsideBox(id,button.Box);
            canvas.Save();canvas.Translate(b.Left,b.Top);
            paint.Style=SKPaintStyle.Fill;paint.Color=tone.WithAlpha(24);
            canvas.DrawRoundRect(SKRect.Create(1,1,22,22),6,6,paint);
            paint.Color=tone;paint.Style=SKPaintStyle.Stroke;paint.StrokeWidth=1.6f;
            using var path=new SKPath();
            switch(button.Kind)
            {
                case "note":
                    for(int i=0;i<3;i++)canvas.DrawLine(6,7+5*i,i==2?14:18,7+5*i,paint);
                    break;
                case "url":
                    path.MoveTo(9,12);path.LineTo(13,8);path.CubicTo(19,2,23,10,17,14);path.LineTo(15,16);
                    path.MoveTo(15,12);path.LineTo(11,16);path.CubicTo(5,22,1,14,7,10);path.LineTo(9,8);
                    canvas.DrawPath(path,paint);break;
                case "audio":
                    if(Playing!=null&&State.Styles[id].Details?.Media?[button.Index].Id==Playing)
                    {
                        paint.Style=SKPaintStyle.Fill;canvas.DrawRect(6,5,4,14,paint);canvas.DrawRect(14,5,4,14,paint);break;
                    }
                    paint.Style=SKPaintStyle.Fill;path.MoveTo(8,5);path.LineTo(19,12);path.LineTo(8,19);path.Close();
                    canvas.DrawPath(path,paint);break;
                default:
                    path.MoveTo(16,12);path.LineTo(10,18);path.CubicTo(6,22,2,16,6,12);path.LineTo(14,4);
                    path.CubicTo(17,1,22,6,19,9);path.LineTo(10,16);path.CubicTo(8,18,6,15,8,13);path.LineTo(14,7);
                    canvas.DrawPath(path,paint);break;
            }
            canvas.Restore();
        }
        paint.TextSize=12.5f;paint.Typeface=regular.Value;
        if(card.Note is {} note&&State.Styles.GetValueOrDefault(id) is { } annotated)
        {
            var r=InsideBox(id,note);
            paint.Style=SKPaintStyle.Fill;paint.Color=tone.WithAlpha(22);canvas.DrawRoundRect(r,6,6,paint);
            paint.Color=ink;float top=r.Top+17;
            foreach(string paragraph in annotated.Comment.ReplaceLineEndings("\n").Split('\n'))
            {
                string rest=paragraph;
                do
                {
                    if(top>r.Bottom-2)break;
                    int count=Math.Min(rest.Length,(int)paint.BreakText(rest,r.Width-14));
                    if(count>0&&char.IsHighSurrogate(rest[count-1]))count--;
                    if(count>0)canvas.DrawText(rest[..count],r.Left+7,top,paint);
                    top+=17;if(count==0)break;
                    rest=rest[count..].TrimStart();
                }while(rest.Length>0);
            }
        }
        foreach(var task in card.Tasks)
        {
            var r=InsideBox(id,task.Box);
            paint.Style=SKPaintStyle.Stroke;paint.StrokeWidth=1;paint.Color=ink.WithAlpha(35);
            canvas.DrawLine(r.Left,r.Top,r.Right,r.Top,paint);
            var tick=SKRect.Create(r.Left+3,r.Top+6,13,13);
            paint.Color=tone;paint.StrokeWidth=1.25f;canvas.DrawRoundRect(tick,3,3,paint);
            if(task.Checked)
            {
                paint.Style=SKPaintStyle.Fill;canvas.DrawRoundRect(tick,3,3,paint);
                paint.Style=SKPaintStyle.Stroke;paint.StrokeWidth=1.6f;paint.Color=paper;
                canvas.DrawLine(tick.Left+2,tick.Top+7,tick.Left+5,tick.Top+10,paint);
                canvas.DrawLine(tick.Left+5,tick.Top+10,tick.Left+11,tick.Top+3,paint);
            }
            paint.Style=SKPaintStyle.Fill;paint.Color=task.Checked?ink.WithAlpha(150):ink;
            float y=r.Top+17;
            string text=task.Text;
            while(text!=""&&y<=r.Bottom)
            {
                int count=Math.Clamp((int)paint.BreakText(text,r.Width-26),1,text.Length);
                if(count<text.Length&&char.IsHighSurrogate(text[count-1]))count--;
                if(count<=0)break;
                string row=text[..count];
                canvas.DrawText(row,r.Left+23,y,paint);
                if(task.Checked)canvas.DrawLine(r.Left+23,y-4,r.Left+23+paint.MeasureText(row),y-4,paint);
                text=text[count..].TrimStart();y+=16;
            }
        }
    }

    void PaintDrag(SKCanvas canvas,SKColor accent,SKColor paper)
    {
        if(!artMoving||held==null||exporting)return;
        using var pen=new SKPaint{IsAntialias=true,Color=accent,Style=SKPaintStyle.Stroke,StrokeWidth=2/Scale};
        if(dropNode>=0&&artCorner<0)
        {
            var b=Box(dropNode);
            canvas.DrawRoundRect(b,11,11,pen);pen.StrokeWidth=5/Scale;
            switch(dropSide)
            {
                case 0:canvas.DrawLine(b.Left,b.Top,b.Right,b.Top,pen);break;
                case 1:canvas.DrawLine(b.Right,b.Top,b.Right,b.Bottom,pen);break;
                case 2:canvas.DrawLine(b.Left,b.Bottom,b.Right,b.Bottom,pen);break;
                case 3:canvas.DrawLine(b.Left,b.Top,b.Left,b.Bottom,pen);break;
            }
        }
        pen.Style=SKPaintStyle.Fill;pen.Color=paper.WithAlpha(210);canvas.DrawRect(artGhost,pen);
        DrawArt(canvas,State.Styles[Selected].Details!,held.Art,artGhost,accent);
        Handles(canvas,artGhost,accent);
    }
}
