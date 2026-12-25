using SkiaSharp;

namespace VibeCoder;

internal sealed partial class AnswerMapScene
{
    internal sealed record PitchRelation(MapLink Link,int Other,bool Incoming,SKRect Bounds);
    readonly List<PitchRelation> pitchRelations=[];
    internal IReadOnlyList<PitchRelation> PitchRelations=>pitchRelations;
    int relationPage,relationPages;

    bool HasPitchLinks=>Transient&&pitchTopic>=0&&!State.HideLinks&&Options.Outside&&!exporting;
    IEnumerable<MapLink> PitchLinks()=>State.Links.Where(link=>
        (link.From==pitchTopic||link.To==pitchTopic)&&Valid(link.From)&&Valid(link.To));
    internal bool PageRelations(double x,double y,int delta)
    {
        if(relationPages<=1||!pitchRelations.Any(r=>r.Bounds.Contains((float)x,(float)y)))return false;
        relationPage=(relationPage+delta+relationPages)%relationPages;
        Redraw?.Invoke();return true;
    }

    // Off-branch endpoints are screen-space references. They never enter the
    // projection, so they cannot shrink the branch or affect the next step.
    void PaintPitchRelations(SKCanvas canvas,float density,bool dark,SKColor paper,SKColor ink,bool slide=false)
    {
        pitchRelations.Clear();relationPages=0;
        if(!HasPitchLinks||Animating||width<170||height<180||!slide&&!Visible(pitchTopic))return;
        SKRect ScreenBox(int id)
        {
            var b=Box(id);
            return SKRect.Create(tx+b.Left*Scale,ty+b.Top*Scale,b.Width*Scale,b.Height*Scale);
        }
        var space=new SKRect(14,pitchHasHeading&&!slide?68:12,width-14,height-80);
        if(space.Height<58)return;
        int Other(MapLink link)=>link.From==pitchTopic?link.To:link.From;
        var links=PitchLinks().Where(link=>slide||HideMinorLinks||!Visible(Other(link))||
            !space.IntersectsWith(ScreenBox(Other(link)))).OrderBy(l=>l.From==pitchTopic).ToArray();
        if(links.Length==0)return;
        var topic=slide?default:ScreenBox(pitchTopic);
        const float h=58,step=66;
        float w=Math.Min(space.Width,Math.Clamp(width*.22f,235,325));
        int count=1,side=0;
        var group=SKRect.Create(space.MidX-w/2,space.Bottom-h,w,h);
        if(!slide)
        {
            var busy=centers.Keys.Where(i=>i!=pitchTopic).Select(i=>Pad(ScreenBox(i),9)).ToList();
            if(!ParentFragment.IsEmpty)busy.Add(Pad(ParentFragment,10));
            if(!CommentBox.IsEmpty)busy.Add(Pad(CommentBox,12));
            for(int rows=Math.Min(links.Length,Math.Min(5,(int)((space.Height+8)/step)));rows>=1&&side==0;rows--)
            {
                bool preferLeft=!CommentBox.IsEmpty&&CommentBox.Left>topic.Right;
                foreach(int edge in preferLeft?new[]{4,2,3,1}:new[]{2,4,3,1})
                {
                    bool vertical=edge is 1 or 3;
                    float block=vertical?h:rows*step-8;
                    float span=vertical?rows*(w+8)-8:w;
                    if(span>space.Width)continue;
                    float gap=vertical?(rows>1?84:45):80;
                    float x=edge==2?topic.Right+gap:edge==4?topic.Left-w-gap:
                        Math.Clamp(topic.MidX-span/2,space.Left,Math.Max(space.Left,space.Right-span));
                    float y=edge==3?topic.Bottom+gap:edge==1?topic.Top-block-gap:
                        Math.Clamp(topic.MidY-block/2,space.Top,Math.Max(space.Top,space.Bottom-block));
                    var candidate=SKRect.Create(x,y,span,block);
                    if(!space.Contains(candidate))continue;
                    var port=Screen(Port(pitchTopic,edge));
                    var joins=candidate;
                    if(vertical)joins.Inflate(2-w/2,0);else joins.Inflate(0,2-h/2);
                    var corridor=SKRect.Union(joins,SKRect.Create(port.X,port.Y,1,1));
                    if(busy.Any(b=>b.IntersectsWith(candidate)||b.IntersectsWith(corridor)))continue;
                    side=edge;count=rows;group=candidate;break;
                }
            }
        }
        if(side==0)
        {
            count=Math.Min(links.Length,Math.Max(1,(int)((space.Width+8)/(w+8))));
            group=SKRect.Create(space.MidX-(count*(w+8)-8)/2,space.Bottom-h,w,h);
        }
        relationPages=(links.Length+count-1)/count;
        relationPage=Math.Min(relationPage,relationPages-1);
        using var paint=new SKPaint{IsAntialias=true,Typeface=regular.Value};
        canvas.Save();canvas.Scale(density);
        int row=0;
        foreach(var link in links.Skip(relationPage*count).Take(count))
        {
            bool incoming=link.To==pitchTopic;
            int id=Other(link);
            var tint=incoming?InTone(dark):OutTone(dark);
            bool across=side is 0 or 1 or 3;
            var box=SKRect.Create(group.Left+(across?row*(w+8):0),group.Top+(across?0:row*step),w,h);
            pitchRelations.Add(new(link,id,incoming,box));
            if(side!=0)
            {
                var a=Screen(Port(pitchTopic,side));
                var b=side switch{2=>new SKPoint(box.Left,box.MidY),4=>new SKPoint(box.Right,box.MidY),
                    1=>new SKPoint(box.MidX,box.Bottom),_=>new SKPoint(box.MidX,box.Top)};
                if(incoming)(a,b)=(b,a);
                DrawBranch(canvas,a,b,new(Width:2,Start:1,End:2,Dash:1),tint,2,side is 1 or 3);
            }
            paint.Style=SKPaintStyle.Fill;paint.Color=Mix(paper,tint,.065f);
            canvas.DrawRoundRect(box,10,10,paint);
            paint.Style=SKPaintStyle.Stroke;paint.Color=tint.WithAlpha(155);paint.StrokeWidth=1;
            canvas.DrawRoundRect(box,10,10,paint);
            paint.Style=SKPaintStyle.Fill;paint.Color=tint;paint.TextSize=13;paint.Typeface=regular.Value;
            string label=incoming?"Входящая":"Исходящая";
            if(link.Label.Length!=0)label+="  ·  "+link.Label.ReplaceLineEndings(" ");
            string page=relationPages>1?$"{relationPage+1}/{relationPages}  ›":"";
            float extra=page==""?0:paint.MeasureText(page)+12;
            canvas.DrawText(TrimLine(paint,label,w-26-extra),box.Left+13,box.Top+20,paint);
            if(page!="")canvas.DrawText(page,box.Right-extra,box.Top+20,paint);
            paint.Color=ink;paint.TextSize=16;paint.Typeface=bold.Value;
            canvas.DrawText(TrimLine(paint,Map.Nodes[id].Title.ReplaceLineEndings(" "),w-26),box.Left+13,box.Top+43,paint);
            row++;
        }
        canvas.Restore();
    }
}
