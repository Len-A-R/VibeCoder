using SkiaSharp;

namespace VibeCoder;

internal sealed partial class AnswerMapScene
{
    // Screen-space decoration, independent of semantic zoom, selection and saved map geometry.
    int pitchTopic=-1;
    int commentPage,commentLimit;
    internal SKRect CommentBox {get;private set;}
    internal int CommentOffset=>commentPage;

    string? CommentFor(int id)
    {
        if(id<0||!Valid(id))return null;
        var text=State.Styles.GetValueOrDefault(id)?.Comment;
        return string.IsNullOrWhiteSpace(text)?null:text.Trim();
    }

    void ClearComment()
    {
        commentPage=commentLimit=0;
        CommentBox=default;
    }

    bool OverComment(double x,double y)
    {
        if(commentLimit==0||CommentBox.IsEmpty)return false;
        // Keep the popup open when crossing the small gap to scroll a long comment.
        var hit=CommentBox;
        hit.Inflate(14,14);
        return hit.Contains((float)x,(float)y);
    }

    internal bool ScrollComment(double x,double y,double delta)
    {
        if(!OverComment(x,y)||delta==0)return false;
        commentPage=Math.Clamp(commentPage-Math.Sign(delta)*3,0,commentLimit);
        Redraw?.Invoke();return true;
    }

    static string[] CommentLines(string text,float width,SKPaint paint)=>
        text.ReplaceLineEndings("\n").Split('\n').SelectMany(p=>WrapLabel(p,width,paint)).ToArray();

    enum BubbleSide { Right,Left,Below,Above }
    void PaintComment(SKCanvas canvas,float density,int id,string text,SKColor paper,SKColor ink,SKColor accent)
    {
        float pad=Transient?16:13,size=Transient?17:14,pitch=Transient?24:20;
        float left=8+Reserve,top=Transient&&pitchHasHeading?62:8,right=width-8,bottom=AvailableHeight-8;
        if(right-left<112||bottom-top<2*pad+pitch)return;
        var box=Box(id);
        var a=Screen(new(box.Left,box.Top));var b=Screen(new(box.Right,box.Bottom));
        if(b.X<0||a.X>width||b.Y<0||a.Y>height)return;
        float cx=Math.Clamp((a.X+b.X)/2,left,right),cy=Math.Clamp((a.Y+b.Y)/2,top,bottom);
        using var paint=new SKPaint{IsAntialias=true,Typeface=regular.Value,TextSize=size};
        if(Transient&&!pitchNotes.IsEmpty)
        {
            var area=pitchNotes;
            string[] note=CommentLines(text,area.Width-2*pad,paint);
            int visible=Math.Min(note.Length,(int)((area.Height-2*pad)/pitch));
            if(visible>0)
            {
                float h=visible*pitch+2*pad;
                var rect=SKRect.Create(area.Left,Math.Clamp(cy-h/2,area.Top,Math.Max(area.Top,area.Bottom-h)),area.Width,h);
                canvas.Save();canvas.Scale(density);
                DrawComment(canvas,paint,rect,noteSide,cx,cy,note,visible,pad,pitch,paper,ink,accent);
                canvas.Restore();return;
            }
        }
        const float gap=13;
        float best=float.PositiveInfinity;
        SKRect chosen=default;
        BubbleSide side=default;
        string[] lines=[];
        int rows=0;
        var wrapped=new Dictionary<float,string[]>();
        void Try(BubbleSide direction,float spaceX,float spaceY)
        {
            if(spaceX<Math.Min(152,right-left)||spaceY<2*pad+pitch)return;
            float limit=Math.Min(spaceX,Transient?450:360)-2*pad;
            if(!wrapped.TryGetValue(limit,out var all))wrapped[limit]=all=CommentLines(text,limit,paint);
            int count=Math.Min(all.Length,(int)((spaceY-2*pad)/pitch));
            if(count<=0)return;
            float w=Math.Min(limit,Math.Max(78,MathF.Ceiling(all.Max(s=>paint.MeasureText(s)))))+2*pad;
            float h=count*pitch+2*pad;
            float x=direction switch{BubbleSide.Right=>b.X+gap,BubbleSide.Left=>a.X-gap-w,_=>cx-w/2};
            float y=direction switch{BubbleSide.Above=>a.Y-gap-h,BubbleSide.Below=>b.Y+gap,_=>cy-h/2};
            // Slide along the edge as well as trying the other sides. The pointer
            // stays on the same node even if the centre of the adjacent lane is busy.
            void Consider(float dx,float dy)
            {
                float score=(all.Length-count)*1000+count*2+(Math.Abs(dx)+Math.Abs(dy))*.02f;
                if(score>=best)return;
                var rect=SKRect.Create(Math.Clamp(x+dx,left,Math.Max(left,right-w)),Math.Clamp(y+dy,top,Math.Max(top,bottom-h)),w,h);
                var p=World(rect.Left,rect.Top);var q=World(rect.Right,rect.Bottom);
                var area=new SKRect(p.X,p.Y,q.X,q.Y);
                if(Overview&&OverviewBox().Area.IntersectsWith(rect))score+=500;
                foreach(int n in centers.Keys)
                {
                    if(n==id)continue;
                    var other=Box(n);
                    if(!area.IntersectsWith(other))continue;
                    var overlap=SKRect.Intersect(area,other);
                    score+=1+80*overlap.Width*overlap.Height/(area.Width*area.Height);
                    if(area.Contains(other.MidX,other.MidY))score+=50;
                }
                if(score>=best)return;
                best=score;chosen=rect;side=direction;lines=all;rows=count;
            }
            Consider(0,0);
            if(direction is BubbleSide.Left or BubbleSide.Right)
            {
                Consider(0,17-h/2);Consider(0,h/2-17);
            }
            else
            {
                Consider(17-w/2,0);Consider(w/2-17,0);
            }
        }
        Try(BubbleSide.Right,right-b.X-gap,bottom-top);
        Try(BubbleSide.Left,a.X-left-gap,bottom-top);
        Try(BubbleSide.Below,right-left,bottom-b.Y-gap);
        Try(BubbleSide.Above,right-left,a.Y-top-gap);
        if(chosen.IsEmpty)
        {
            // A card can fill the entire viewport at high zoom.
            Try(cy<(top+bottom)/2?BubbleSide.Below:BubbleSide.Above,right-left,(bottom-top)*.5f);
            if(chosen.IsEmpty)return;
        }
        canvas.Save();canvas.Scale(density);
        DrawComment(canvas,paint,chosen,side,cx,cy,lines,rows,pad,pitch,paper,ink,accent);
        canvas.Restore();
    }

    void DrawComment(SKCanvas canvas,SKPaint paint,SKRect rect,BubbleSide side,float cx,float cy,
        string[] lines,int rows,float pad,float pitch,SKColor paper,SKColor ink,SKColor accent,float zoom=1)
    {
        CommentBox=new(rect.Left*zoom,rect.Top*zoom,rect.Right*zoom,rect.Bottom*zoom);
        commentLimit=lines.Length-rows;
        commentPage=Math.Clamp(commentPage,0,commentLimit);
        bool beside=side is BubbleSide.Left or BubbleSide.Right;
        float middle=beside?Math.Clamp(cy,rect.Top+17,rect.Bottom-17):Math.Clamp(cx,rect.Left+17,rect.Right-17);
        float edge=side switch{BubbleSide.Right=>rect.Left,BubbleSide.Left=>rect.Right,BubbleSide.Below=>rect.Top,_=>rect.Bottom};
        float point=edge+(side is BubbleSide.Left or BubbleSide.Above?9:-9);
        using var tail=new SKPath();
        tail.MoveTo(beside?edge:middle-7,beside?middle-7:edge);
        tail.LineTo(beside?point:middle,beside?middle:point);
        tail.LineTo(beside?edge:middle+7,beside?middle+7:edge);
        using var pen=new SKPaint{IsAntialias=true,Color=SKColors.Black.WithAlpha(36)};
        using var shadow=SKMaskFilter.CreateBlur(SKBlurStyle.Normal,5);
        var shade=rect;shade.Offset(0,3);
        pen.MaskFilter=shadow;canvas.DrawRoundRect(shade,11,11,pen);pen.MaskFilter=null;
        pen.Color=Mix(paper,accent,.055f);canvas.DrawRoundRect(rect,11,11,pen);
        pen.Style=SKPaintStyle.Stroke;pen.StrokeWidth=1.2f;pen.Color=Mix(paper,accent,.56f);
        canvas.DrawRoundRect(rect,11,11,pen);
        pen.Style=SKPaintStyle.Fill;pen.Color=Mix(paper,accent,.055f);canvas.DrawPath(tail,pen);
        pen.StrokeWidth=2;pen.Style=SKPaintStyle.Stroke;canvas.DrawLine(tail.GetPoint(0),tail.GetPoint(2),pen);
        pen.Color=Mix(paper,accent,.56f);pen.StrokeWidth=1.2f;canvas.DrawPath(tail,pen);
        paint.Color=ink;
        for(int i=0;i<rows;i++)
            canvas.DrawText(lines[commentPage+i],rect.Left+pad,rect.Top+pad+(i+.5f)*pitch+paint.TextSize*.34f,paint);
        if(commentLimit>0)
        {
            float track=rect.Height-16,thumb=Math.Max(12,track*rows/lines.Length);
            pen.Style=SKPaintStyle.Fill;pen.Color=Mix(paper,accent,.75f);
            canvas.DrawRoundRect(SKRect.Create(rect.Right-7,rect.Top+8+(track-thumb)*commentPage/commentLimit,3,thumb),1.5f,1.5f,pen);
        }
    }
}
