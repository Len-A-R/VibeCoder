using SkiaSharp;
using System.Text.RegularExpressions;

namespace VibeCoder;

internal sealed partial class AnswerMapScene
{
    internal sealed record Piece(TopicRun Run,float Width,float? Offset=null);
    internal event Action<string>? OpenMarkdownLink;
    internal Action<SourceLink>? OpenProjectLink {get;set;}
    static bool Marked(TopicRun run,TopicMark mark)=>(run.Mark&mark)!=0;
    void RunFont(SKPaint paint,MapNode node,TopicRun run)
    {
        var font=State.Format(node.Id).Text??new();
        var family=Marked(run,TopicMark.Code)?OperatingSystem.IsWindows()?"Consolas":"monospace":Family(font,run.Text);
        int weight=Marked(run,TopicMark.Bold)?3:font.Weight>0?font.Weight:1;
        paint.Typeface=Font(family,weight,font.Italic||Marked(run,TopicMark.Italic));
        paint.TextSize=State.FontSize(node)*(Marked(run,TopicMark.Code)?.96f:1);
    }

    Piece[][] WrapRuns(MapNode n,SKPaint paint,float width,int max,IEnumerable<TopicRun> runs)
    {
        var format=State.Format(n.Id).Text??new();
        var rows=new List<Piece[]>();
        var current=new List<Piece>();
        float used=0;
        void Flush(bool hard=false)
        {
            while(current.Count>0&&string.IsNullOrWhiteSpace(current[^1].Run.Text))current.RemoveAt(current.Count-1);
            if(hard||current.Count>0)rows.Add(current.ToArray());
            current.Clear();used=0;
        }
        bool start=true;
        Piece[][] Truncate()
        {
            var last=rows[^1].ToList();
            var ellipsis=new TopicRun("…");
            RunFont(paint,n,ellipsis);
            float dots=paint.MeasureText(ellipsis.Text);
            while(last.Count>0&&last.Sum(p=>p.Width)+dots>width)last.RemoveAt(last.Count-1);
            last.Add(new(ellipsis,dots));rows[^1]=last.ToArray();
            return rows.ToArray();
        }
        foreach(var run in runs)
        {
            RunFont(paint,n,run);
            float inset=Marked(run,TopicMark.Code)?2:0;
            foreach(Match token in Regex.Matches(format.Transform(run.Text),@"\n|[^\S\n]+|\S+"))
            {
                string word=token.Value;
                if(rows.Count>=max)return Truncate();
                if(word=="\n"){Flush(true);start=true;continue;}
                if(string.IsNullOrWhiteSpace(word))
                {
                    if(current.Count==0&&!start)continue;
                    var space=word.Replace("\t","    ");
                    float gap=paint.MeasureText(space);
                    if(start)gap=Math.Min(gap,width*.55f);
                    if(used+gap>width){Flush();continue;}
                    current.Add(new(run with{Text=space},gap));used+=gap;
                    continue;
                }
                start=false;
                foreach(string part in WrapLabel(word,Math.Max(1,width-inset*2),paint))
                {
                    float w=paint.MeasureText(part)+inset*2;
                    if(used+w>width&&current.Count!=0)Flush();
                    if(rows.Count>=max)return Truncate();
                    current.Add(new(run with{Text=part},w));used+=w;
                }
            }
        }
        Flush();return rows.ToArray();
    }

    // Painting and link hit testing use the same positions, including after zoom.
    TopicRun? RichTitle(int id,SKCanvas? canvas,SKColor ink,SKColor paper,SKPoint? hit=null)
    {
        if(Caption(id) is not {Rich:{} rows} label)return null;
        var box=TitleBox(id);var node=Map.Nodes[id];
        var style=State.Format(id).Text??new();
        using var paint=new SKPaint{IsAntialias=true};
        int align=style.Align==0?(State.Summaries.Any(s=>s.Topic==id)||id==0&&State.Design.Variant!=0?2:1):style.Align;
        float y=box.MidY-(label.Footer+label.TextHeight-label.Pitch)/2;
        float left=box.Left+label.Left,right=box.Right-label.Right;
        int band=0,end=-1;
        for(int i=0;i<rows.Length;i++)
        {
            if(label.Bands!=null&&band<label.Bands.Length&&label.Bands[band].Line==i)
            {
                var stripe=label.Bands[band++];
                end=i+stripe.Height;
                if(canvas!=null)DrawTableRow(canvas,stripe,left,y-label.Pitch/2,label.Pitch,ink);
                y+=CellPadding;
            }
            var row=rows[i];
            float total=row.Sum(p=>p.Width);
            float x=align==2?(left+right-total)/2:align==3?right-total:left;
            foreach(var part in row)
            {
                if(part.Offset is {} offset)x=left+offset;
                var run=part.Run;
                var area=SKRect.Create(x,y-label.Pitch/2,part.Width,label.Pitch);
                if(hit is {} point&&area.Contains(point.X,point.Y))return run;
                if(canvas!=null)
                {
                    RunFont(paint,node,run);
                    bool code=Marked(run,TopicMark.Code),highlight=Marked(run,TopicMark.Highlight);
                    var accent=ink.Red>150?new SKColor(125,194,255):new SKColor(32,92,181);
                    if(code||highlight)
                    {
                        paint.Color=highlight?new SKColor(240,189,42,100):Mix(paper,accent,.15f);
                        canvas.DrawRoundRect(area,3,3,paint);
                    }
                    paint.Color=code||run.Url!=null?accent:ink;
                    float baseline=y+paint.TextSize*.34f;
                    canvas.DrawText(run.Text,x+(code&&!string.IsNullOrWhiteSpace(run.Text)?2:0),baseline,paint);
                    paint.StrokeWidth=Math.Max(1,paint.TextSize/16);
                    if(style.Strike||Marked(run,TopicMark.Strike))canvas.DrawLine(x,y,x+part.Width,y,paint);
                    if(style.Underline||Marked(run,TopicMark.Underline)||run.ProjectLink!=null&&OpenProjectLink!=null)canvas.DrawLine(x,baseline+2,x+part.Width,baseline+2,paint);
                }
                x+=part.Width;
            }
            y+=label.Pitch;
            if(i+1==end)y+=CellPadding;
        }
        return null;
    }
}
