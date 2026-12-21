using SkiaSharp;

namespace VibeCoder;

// Project bindings are drawn inside the card. Their volatile state, such as an issue status,
// comes from the host and is never written to the map.
internal sealed partial class AnswerMapScene
{
    readonly Dictionary<string,LinkState> linkStates=[];
    internal LinkState? LinkOf(string id)=>linkStates.GetValueOrDefault(id);
    internal event Action<int,MapBinding?>? ActivateBinding;
    internal event Action? ChipHover;
    internal (int Node,CardChip Chip)? HotChip {get;private set;}
    // The chip under the last context click. The menu then addresses one binding instead of the node.
    internal MapBinding? ContextBinding {get;private set;}
    CardChip? heldChip;
    int flashNode=-1;
    DateTime flashEnd;

    internal void SetLinks(IEnumerable<LinkState> states,bool replace=false)
    {
        bool resized=replace&&linkStates.Count>0;
        if(replace)linkStates.Clear();
        foreach(var state in states)
        {
            var old=linkStates.GetValueOrDefault(state.Id);
            if(old==state)continue;
            resized|=old?.Status!=state.Status||old?.Caption!=state.Caption;
            linkStates[state.Id]=state;
        }
        if(resized&&pressed==null&&!Saving)
        {
            measured=null;centers=Layout();
            if(fit)Frame(fitAll);
        }
        Redraw?.Invoke();
    }
    internal string ChipCaption(MapBinding binding)=>LinkOf(binding.Id) is {Caption:{Length:>0} text}?text:binding.Caption;
    const float ChipFont=11.5f,ChipIcon=19;
    double MeasureChip(MapBinding binding,SKPaint paint)
    {
        float text=paint.MeasureText(ChipCaption(binding));
        float status=LinkOf(binding.Id) is {Status:{Length:>0} label}?paint.MeasureText(label.Short(24))+13:0;
        return Math.Ceiling(ChipIcon+text+8+status);
    }
    Func<MapBinding,double>? ChipMeter(SKPaint paint)
    {
        if(!State.Styles.Values.Any(s=>s.Details?.Bindings!=null))return null;
        paint.Typeface=regular.Value;paint.TextSize=ChipFont;
        return b=>MeasureChip(b,paint);
    }

    internal (int Node,CardChip Chip)? ChipAt(double x,double y)
    {
        int id=Hit(x,y);
        if(id<0||Simplified(id))return null;
        var p=World(x,y);var box=Box(id);
        return Card(id).Chips.FirstOrDefault(c=>c.Box.Contains(p.X-box.Left,p.Y-box.Top)) is {} chip?(id,chip):null;
    }
    internal SKRect ChipBox(int node,CardChip chip)=>InsideBox(node,chip.Box);
    bool HoverChip(double x,double y)
    {
        var chip=ChipAt(x,y);
        if(chip?.Chip!=HotChip?.Chip||chip?.Node!=HotChip?.Node){HotChip=chip;ChipHover?.Invoke();Redraw?.Invoke();}
        return chip!=null;
    }
    void LeaveChip()
    {
        if(HotChip==null)return;
        HotChip=null;ChipHover?.Invoke();
    }

    // A short pulse shows where a followed link landed.
    internal void Flash(int id)
    {
        if(!Options.Highlight||RequestFrame==null)return;
        flashNode=id;flashEnd=DateTime.UtcNow.AddMilliseconds(Math.Clamp(Options.Pulse,100,5000));
        RequestFrame();Redraw?.Invoke();
    }
    void PaintFlash(SKCanvas canvas,SKColor accent)
    {
        if(flashNode<0||exporting||!centers.ContainsKey(flashNode))return;
        double left=(flashEnd-DateTime.UtcNow).TotalSeconds;
        if(left<=0)return;
        float phase=Options.Animate?(float)Math.Clamp(left*1000/Math.Clamp(Options.Pulse,100,5000),0,1):1f;
        var box=Box(flashNode);float grow=5+7*(1-phase);box.Inflate(grow,grow);
        using var paint=new SKPaint{IsAntialias=true,Style=SKPaintStyle.Stroke,StrokeWidth=3,Color=accent.WithAlpha((byte)(230*phase))};
        canvas.DrawRoundRect(box,14,14,paint);
    }

    static SKColor StatusTone(string tone,bool dark)=>tone switch
    {
        "done"=>dark?new SKColor(87,201,138):new SKColor(22,133,78),
        "indeterminate"=>dark?new SKColor(110,170,255):new SKColor(30,99,201),
        "error"=>dark?new SKColor(255,128,128):new SKColor(196,43,43),
        "warn"=>dark?new SKColor(245,186,90):new SKColor(170,104,8),
        _=>dark?new SKColor(160,170,184):new SKColor(92,104,122)
    };

    void PaintChips(SKCanvas canvas,int id,MapCard card,SKColor ink,SKColor tone,SKColor paper)
    {
        if(card.Chips.Count==0)return;
        bool dark=paper.Red<128;
        using var paint=new SKPaint{IsAntialias=true,Typeface=regular.Value,TextSize=ChipFont,StrokeCap=SKStrokeCap.Round,StrokeJoin=SKStrokeJoin.Round};
        foreach(var chip in card.Chips)
        {
            var r=InsideBox(id,chip.Box);
            var state=chip.Binding==null?null:LinkOf(chip.Binding.Id);
            bool hot=!exporting&&HotChip is {} over&&over.Node==id&&over.Chip==chip;
            bool issue=chip.Binding?.Kind=="jira";
            var hue=state?.Broken==true?StatusTone("error",dark):issue?StatusTone(state?.Tone??"",dark):Mix(tone,ink,.35f);
            paint.Style=SKPaintStyle.Fill;paint.Color=Mix(paper,hue,hot?.26f:.11f);
            canvas.DrawRoundRect(r,r.Height/2,r.Height/2,paint);
            paint.Style=SKPaintStyle.Stroke;paint.StrokeWidth=1;paint.Color=Mix(paper,hue,hot?.85f:.48f);
            using var dash=state?.Broken==true?SKPathEffect.CreateDash([3,2.5f],0):null;
            paint.PathEffect=dash;
            canvas.DrawRoundRect(r,r.Height/2,r.Height/2,paint);
            paint.PathEffect=null;
            float baseline=r.MidY-(paint.FontMetrics.Ascent+paint.FontMetrics.Descent)/2;
            if(chip.Binding is not {} binding)
            {
                paint.Style=SKPaintStyle.Fill;paint.Color=Mix(ink,paper,.25f);
                string more="Ещё "+chip.Index;
                canvas.DrawText(more,r.MidX-paint.MeasureText(more)/2,baseline,paint);
                continue;
            }
            paint.Color=hue;paint.StrokeWidth=1.3f;
            canvas.Save();canvas.Translate(r.Left+4,r.MidY-6);
            DrawLinkIcon(canvas,state?.Broken==true?"broken":binding.Kind,paint);
            canvas.Restore();
            paint.Style=SKPaintStyle.Fill;
            float right=r.Right-7;
            var badge=State.Styles.GetValueOrDefault(id)?.Details?.Issue;
            bool snapshot=issue&&badge?.Key==binding.Target;
            if(Detail(id)==MapDetail.Full&&state is {Status:{Length:>0} label}&&(!snapshot||label!=badge!.Status))
            {
                label=label.Short(24);
                float w=paint.MeasureText(label)+10;
                var pill=SKRect.Create(r.Right-w-2,r.Top+2,w,r.Height-4);
                if(pill.Left>r.Left+ChipIcon+18)
                {
                    paint.Color=hue;canvas.DrawRoundRect(pill,pill.Height/2,pill.Height/2,paint);
                    paint.Color=Contrast(hue);canvas.DrawText(label,pill.Left+5,baseline,paint);
                    right=pill.Left-4;
                }
            }
            paint.Color=issue?hue:ink;
            canvas.DrawText(TrimLine(paint,ChipCaption(binding),Math.Max(8,right-r.Left-ChipIcon)),r.Left+ChipIcon,baseline,paint);
            if(state is {Note:{Length:>0},Broken:false})
            {
                paint.Color=StatusTone("warn",dark);canvas.DrawCircle(r.Right-4,r.Top+4,3,paint);
            }
        }
    }

    // Icons are drawn in a 12×12 box with the current stroke colour.
    internal static void DrawLinkIcon(SKCanvas canvas,string kind,SKPaint paint)
    {
        paint.Style=SKPaintStyle.Stroke;
        using var path=new SKPath();
        switch(kind)
        {
            case "code":
                path.MoveTo(2.5f,.5f);path.LineTo(7,.5f);path.LineTo(10,3.5f);path.LineTo(10,11.5f);path.LineTo(2.5f,11.5f);path.Close();
                path.MoveTo(7,.5f);path.LineTo(7,3.5f);path.LineTo(10,3.5f);
                path.MoveTo(4.5f,6.5f);path.LineTo(8,6.5f);path.MoveTo(4.5f,9);path.LineTo(8,9);
                break;
            case "jira":
                path.AddRoundRect(SKRect.Create(1,1,10,10),2.5f,2.5f);
                path.MoveTo(3.5f,6.2f);path.LineTo(5.3f,8);path.LineTo(8.6f,4.2f);
                break;
            case "branch" or "remote":
                path.AddCircle(3,2.5f,1.7f);path.AddCircle(3,9.5f,1.7f);path.AddCircle(9,4,1.7f);
                path.MoveTo(3,4.2f);path.LineTo(3,7.8f);
                path.MoveTo(9,5.7f);path.CubicTo(9,8,3,6,3,7.8f);
                if(kind=="remote"){path.MoveTo(7.5f,10);path.LineTo(11.5f,10);path.MoveTo(9.8f,8.4f);path.LineTo(11.5f,10);path.LineTo(9.8f,11.6f);}
                break;
            case "tag":
                path.MoveTo(1,1);path.LineTo(6,1);path.LineTo(11,6);path.LineTo(6,11);path.LineTo(1,6);path.Close();
                path.AddCircle(3.8f,3.8f,.9f);
                break;
            case "commit":
                path.AddCircle(6,6,2.8f);path.MoveTo(0,6);path.LineTo(3.2f,6);path.MoveTo(8.8f,6);path.LineTo(12,6);
                break;
            case "repo":
                path.AddRoundRect(SKRect.Create(1.5f,.5f,9,11),1.5f,1.5f);
                path.MoveTo(4,.5f);path.LineTo(4,11.5f);path.MoveTo(6,3.5f);path.LineTo(8.5f,3.5f);
                break;
            case "map":
                path.AddRoundRect(SKRect.Create(.5f,4,4.5f,4),1.2f,1.2f);
                path.AddRoundRect(SKRect.Create(8,.5f,3.5f,3),1,1);path.AddRoundRect(SKRect.Create(8,8.5f,3.5f,3),1,1);
                path.MoveTo(5,6);path.CubicTo(7,6,6,2,8,2);path.MoveTo(5,6);path.CubicTo(7,6,6,10,8,10);
                break;
            default:
                path.MoveTo(6,.8f);path.LineTo(11.5f,10.8f);path.LineTo(.5f,10.8f);path.Close();
                path.MoveTo(6,4.5f);path.LineTo(6,7.3f);path.MoveTo(6,9);path.LineTo(6,9.2f);
                break;
        }
        canvas.DrawPath(path,paint);
    }
}
