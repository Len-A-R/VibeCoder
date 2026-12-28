using SkiaSharp;

namespace VibeCoder;

internal enum MapDetail { Silhouette,Branches,Titles,Compact,Full }

internal sealed partial class MapNavigationOptions
{
    public bool SemanticZoom {get;set;}=true;
}

internal sealed partial class AnswerMapScene
{
    float densityFactor=1;
    internal MapDetail Detail(int id)
    {
        if(Map.Original.IsResearch||exporting||!Options.SemanticZoom||id==EditingNode||id==Selected&&ArtIndex>=0)return MapDetail.Full;
        float z=Scale*densityFactor*Math.Clamp(State.FontSize(Map.Nodes[id])/13f,.85f,1.3f);
        // Linked titles and visible thumbnails must keep their actual hit areas at fit-to-window zoom.
        if(z>=.25f&&z<.7f&&(Map.Nodes[id].Markup is {Tables.Length:>0}||State.Styles.GetValueOrDefault(id)?.Details?.Media?.Any(m=>m.Kind=="image")==true||
            OpenProjectLink!=null&&Map.Nodes[id].Markup?.Runs.Any(r=>r.ProjectLink!=null)==true))return MapDetail.Compact;
        // Preserve the status, progress and link captions at common epic fit scales.
        if(z>=.45f&&z<.7f&&State.Styles.GetValueOrDefault(id)?.Details?.Issue!=null)return MapDetail.Compact;
        return Level(z);
    }
    static MapDetail Level(float z)=>z switch{
        >=1=>MapDetail.Full,>=.7f=>MapDetail.Compact,>=.4f=>MapDetail.Titles,>=.2f=>MapDetail.Branches,_=>MapDetail.Silhouette};
    internal bool Simplified(int id)=>id>=0&&Detail(id)<MapDetail.Compact;
    int previewTopic=-1;
    internal int PreviewTopic=>previewTopic;
    void PreviewHover(int id)
    {
        if(id<0||Transient||EditingNode>=0||Linking||Animating||HotChip!=null||
            (Detail(id)==MapDetail.Full&&CommentFor(id)==null))id=-1;
        if(previewTopic==id)return;
        ClearComment();previewTopic=id;Redraw?.Invoke();
    }
    // A picture contains world-space geometry only. Selection, tags and hover stay live.
    SKPicture? silhouette;
    Dictionary<int,MapPoint>? silhouetteLayout;
    bool silhouetteDark;
    internal int PictureBuilds {get;private set;}
    void ClearPicture()
    {
        silhouette?.Dispose();silhouette=null;silhouetteLayout=null;
    }
    void PaintSilhouette(SKCanvas canvas,bool dark,SKColor[] palette,SKColor paper)
    {
        if(silhouette==null||silhouetteLayout!=centers||silhouetteDark!=dark)
        {
            ClearPicture();silhouetteLayout=centers;silhouetteDark=dark;
            using var recorder=new SKPictureRecorder();
            var bounds=SKRect.Empty;
            foreach(int id in centers.Keys)bounds=SKRect.Union(bounds,Box(id));
            bounds.Inflate(40,40);
            var draw=recorder.BeginRecording(bounds);
            using var paint=new SKPaint{IsAntialias=true,StrokeCap=SKStrokeCap.Round};
            foreach(var (id,p) in centers)
            {
                var node=Map.Nodes[id];
                if(!centers.TryGetValue(node.Parent,out var parent)||State.Floating.ContainsKey(id))continue;
                paint.Color=NodeTone(node,palette,dark).WithAlpha(130);
                paint.StrokeWidth=node.Depth==1?7:4;
                draw.DrawLine((float)parent.X,(float)parent.Y,(float)p.X,(float)p.Y,paint);
            }
            foreach(int id in centers.Keys)
            {
                var n=Map.Nodes[id];var box=Box(id);
                paint.Color=Mix(paper,NodeTone(n,palette,dark),n.Depth<2?.92f:.53f);
                draw.DrawRoundRect(box,10,10,paint);
            }
            silhouette=recorder.EndRecording();PictureBuilds++;
        }
        canvas.DrawPicture(silhouette);
    }
    void SmallCard(SKCanvas canvas,SKPaint pen,int id,SKRect box,SKColor ink,SKColor paper,SKColor tone,
        bool selected,MapDetail level,bool basePainted)
    {
        var node=Map.Nodes[id];
        bool key=selected||Matches.Contains(id)||node.Depth<=1||id==FocusRoot||id==flashNode;
        if(!basePainted||key)
        {
            pen.Style=SKPaintStyle.Fill;
            pen.Color=Mix(paper,tone,level==MapDetail.Silhouette?.8f:key?.22f:.09f);
            canvas.DrawRoundRect(box,9,9,pen);
        }
        pen.Style=SKPaintStyle.Stroke;
        pen.Color=Matches.Contains(id)?new SKColor(240,150,26):tone;
        pen.StrokeWidth=Math.Clamp((selected?2.5f:1.1f)/Scale,1.4f,12);
        if(selected||level!=MapDetail.Silhouette||Matches.Contains(id))canvas.DrawRoundRect(box,9,9,pen);
        if(level==MapDetail.Silhouette||level==MapDetail.Branches&&!key)return;
        pen.Style=SKPaintStyle.Fill;
        pen.Typeface=key?bold.Value:regular.Value;
        pen.TextSize=Math.Min(box.Height*.5f,Math.Clamp(11.5f/Scale,14,33));
        pen.Color=ink;
        var style=State.Styles.GetValueOrDefault(id);
        float left=box.Left+12;
        if(style?.Icon is >0){DrawIcon(canvas,style.Icon,left+6,box.MidY,tone);left+=18;}
        bool extra=style?.Details!=null||style?.Comment is {Length:>0};
        var text=TrimLine(pen,node.Title,Math.Max(1,box.Right-left-(extra?29:12)));
        if(style?.Details?.Issue is {} issue&&level>=MapDetail.Titles)
        {
            canvas.DrawText(text,left,box.MidY-3,pen);
            pen.Typeface=regular.Value;pen.TextSize=Math.Min(pen.TextSize,16);
            canvas.DrawText(TrimLine(pen,issue.ProgressText+" · "+issue.Status,box.Width-24),left,box.MidY+pen.TextSize+3,pen);
        }
        else canvas.DrawText(text,left,box.MidY+pen.TextSize*.34f,pen);
        if(extra){pen.Color=tone;canvas.DrawCircle(box.Right-14,box.MidY,4.5f,pen);}
    }
    void PaintPreview(SKCanvas canvas,float density,SKColor paper,SKColor ink,SKColor accent)
    {
        int id=Transient?pitchTopic:previewTopic;
        if(id<0||!Visible(id)||!Valid(id)||pressed!=null||Animating||exporting||EditingNode>=0||Linking||width<130||height<100)return;
        if(CommentFor(id) is {} comment)
        {
            PaintComment(canvas,density,id,comment,paper,ink,accent);
            return;
        }
        if(Transient||Detail(id)==MapDetail.Full)return;
        var style=State.Styles.GetValueOrDefault(id);
        var details=style?.Details;
        using var paint=new SKPaint{IsAntialias=true,Typeface=bold.Value,TextSize=14};
        float desired=details==null?
            Math.Clamp(paint.MeasureText(Map.Nodes[id].Title)+30,145,350):350;
        float w=Math.Min(width-18,desired);
        var title=WrapLabel(Map.Nodes[id].Title.Short(320),w-26,paint).Take(4).ToArray();
        paint.Typeface=regular.Value;paint.TextSize=12.5f;
        var lines=new List<string>();
        void Add(string? text)
        {
            if(string.IsNullOrWhiteSpace(text)||lines.Count>=7)return;
            foreach(string part in text.Short(440).ReplaceLineEndings("\n").Split('\n'))
                lines.AddRange(WrapLabel(part,w-26,paint).Take(Math.Max(0,7-lines.Count)));
        }
        Add(details?.Checklist);Add(Badge(details));Add(details?.Url);
        foreach(var b in details?.Bindings??[])Add(b.KindName+" · "+ChipCaption(b));
        var art=Card(id).Items.FirstOrDefault();
        float media=art!=null&&height>290?80:0;
        float h=Math.Min(height-18,22+title.Length*19+lines.Count*17+media);
        var rect=Box(id);
        var right=Screen(new(rect.Right,rect.MidY));
        float x=right.X+10;
        if(x+w>width-8)x=Screen(new(rect.Left,rect.MidY)).X-w-10;
        x=Math.Clamp(x,8,width-w-8);
        float y=Math.Clamp(right.Y-h/2,8,height-h-8);
        canvas.Save();canvas.Scale(density);
        var card=SKRect.Create(x,y,w,h);
        paint.Color=paper;canvas.DrawRoundRect(card,10,10,paint);
        paint.Style=SKPaintStyle.Stroke;paint.Color=accent;paint.StrokeWidth=1.3f;
        canvas.DrawRoundRect(card,10,10,paint);canvas.ClipRect(card);
        paint.Style=SKPaintStyle.Fill;paint.Color=ink;paint.Typeface=bold.Value;paint.TextSize=14;
        y+=8;
        foreach(var line in title){y+=19;canvas.DrawText(line,x+13,y,paint);}
        if(media>0&&art!=null&&details!=null)
        {
            DrawArt(canvas,details,art.Art,SKRect.Create(x+13,y+7,Math.Min(w-26,125),72),accent);
            y+=media;
        }
        paint.Typeface=regular.Value;paint.TextSize=12.5f;
        foreach(var line in lines){y+=17;canvas.DrawText(line,x+13,y,paint);}
        canvas.Restore();
    }
}
