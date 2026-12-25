using SkiaSharp;

namespace VibeCoder;

internal sealed partial class AnswerMapScene
{
    internal void PaintSlide(SKCanvas canvas,float density,bool dark,PitchStep step,int previewNumber=0)
    {
        float width=previewNumber>0?850:this.width;
        float height=previewNumber>0?600:this.height;
        int number=previewNumber>0?previewNumber:SlideNumber;
        int[] items=previewNumber>0?Map.Nodes[step.Node].Children.Take(6).ToArray():SlideItems;
        var paper=dark?new SKColor(26,32,43):new SKColor(249,251,253);
        var ink=dark?new SKColor(242,246,254):new SKColor(27,39,56);
        var muted=Mix(ink,paper,.38f);
        var accent=dark?new SKColor(101,216,191):new SKColor(22,126,111);
        canvas.Clear(paper);
        var topic=Map.Nodes[step.Node];
        if(step.Cue is {Title.Length:>0} cue)
            topic=topic with{Title=cue.Title,Markup=AnswerMap.ParseTitle(cue.Title)};
        var style=State.Styles.GetValueOrDefault(step.Node);
        bool title=step.Kind==PitchKind.Title;
        using var paint=new SKPaint{IsAntialias=true,Color=accent,Typeface=bold.Value};
        canvas.Save();canvas.Scale(density);
        bool showLinks=previewNumber==0&&!title&&HasPitchLinks&&PitchLinks().Any();
        float contentHeight=showLinks?height-74:height;
        float zoom=Math.Max(.1f,Math.Min(width/850f,(contentHeight-85)/515f));
        if(width<height)zoom=Math.Max(.1f,width/535f);
        canvas.Scale(zoom);
        float w=width/zoom,h=Math.Max(240,(contentHeight-76)/zoom);
        float x=w*.09f,span=w-2*x;
        float y=h*(title?.36f:h>750?.29f:.17f);
        var details=style?.Details;
        if(!title&&Card(step.Node).Items.FirstOrDefault() is {} item&&details!=null&&w>=760)
        {
            var art=SKRect.Create(w*.61f,h*.25f,w*.29f,h*.48f);
            DrawArt(canvas,details,item.Art,art,accent);
            span=w*.46f;
        }
        paint.TextSize=15;paint.Color=accent;
        canvas.DrawRoundRect(SKRect.Create(x,y-10,32,4),2,2,paint);
        string crumb=title?"V I B E C O D E R    /    M I N D M A P":
            number.ToString("00")+"    /    "+string.Join("    ›    ",Ancestors(topic.Id).Skip(1).Reverse().Select(id=>Map.Nodes[id].Title));
        canvas.DrawText(TrimLine(paint,crumb,Math.Max(1,span-48)),x+48,y,paint);
        y+=title?68:56;
        void Text(MapNode node,float size,int rows,SKColor color,bool heading,float left)
        {
            var runs=node.Markup?.Runs??[new TopicRun(node.Title)];
            float cursor=left;
            int lines=1;
            foreach(var run in runs)
            {
                bool code=Marked(run,TopicMark.Code);
                paint.Typeface=Font(code?(OperatingSystem.IsWindows()?"Consolas":"monospace"):Family(new(),run.Text),
                    heading||Marked(run,TopicMark.Bold)?3:1,Marked(run,TopicMark.Italic));
                paint.Color=run.Url!=null||code?accent:color;paint.TextSize=size;
                foreach(string word in run.Text.Split(' '))
                {
                    float length=paint.MeasureText(word);
                    if(cursor>left&&cursor+length>x+span)
                    {
                        if(++lines>rows){canvas.DrawText("…",x+span-12,y,paint);return;}
                        cursor=left;y+=size*1.22f;
                    }
                    canvas.DrawText(TrimLine(paint,word,x+span-left),cursor,y,paint);
                    if(Marked(run,TopicMark.Strike))canvas.DrawLine(cursor,y-size*.3f,cursor+length,y-size*.3f,paint);
                    cursor+=length+paint.MeasureText(" ");
                }
            }
        }
        Text(topic,title?48:36,3,ink,true,x);
        paint.Typeface=regular.Value;
        if(!title&&CommentFor(step.Node) is {} comment)
        {
            paint.TextSize=19;
            var lines=CommentLines(comment,span-32,paint);
            if(previewNumber>0)
            {
                paint.Color=muted;
                foreach(string line in lines.Take(3)){y+=27;canvas.DrawText(line,x,y,paint);}
            }
            else
            {
                int rows=Math.Clamp((int)((h-y-(items.Length==0?64:112))/27),1,lines.Length);
                float bubbleWidth=Math.Min(span,Math.Max(110,lines.Max(line=>paint.MeasureText(line))+32));
                var rect=SKRect.Create(x,y+24,bubbleWidth,rows*27+26);
                DrawComment(canvas,paint,rect,BubbleSide.Below,x+32,y,lines,rows,16,27,paper,ink,accent,zoom);
                y=rect.Bottom;
            }
        }
        y+=26;
        if(!title)
        {
            int count=Math.Max(1,(int)((h-y-18)/36));
            int first=step.Total>1?Math.Max(0,items.Length-count):0;
            foreach(int child in items.Skip(first).Take(count))
            {
                y+=36;paint.Color=accent;canvas.DrawCircle(x+6,y-7,4,paint);
                Text(Map.Nodes[child],22,1,ink,false,x+24);
            }
            if(first+count<items.Length)
            {
                paint.Typeface=regular.Value;paint.TextSize=16;paint.Color=muted;
                canvas.DrawText($"+ {items.Length-count}",x+24,y+24,paint);
            }
            if(details!=null)
            {
                paint.Typeface=regular.Value;paint.TextSize=17;paint.Color=muted;
                foreach(string text in details.Checklist.Split('\n',StringSplitOptions.RemoveEmptyEntries)
                    .Concat((details.Bindings??[]).Select(b=>"↗ "+b.Caption)))
                {
                    if(y+34>h)break;
                    y+=28;canvas.DrawText(TrimLine(paint,text,span),x,y,paint);
                }
            }
        }
        else
        {
            paint.Color=muted;paint.Typeface=regular.Value;paint.TextSize=20;
            canvas.DrawText(TrimLine(paint,string.Join("    /    ",items.Select(id=>Map.Nodes[id].Title)),span),x,y+24,paint);
        }
        canvas.Restore();
        if(showLinks)PaintPitchRelations(canvas,density,dark,paper,ink,true);
    }
}
