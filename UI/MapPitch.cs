#if WINDOWS
using System.Windows.Input;
using ControlLike=System.Windows.FrameworkElement;
using System.Windows.Threading;
#else
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using ControlLike=Avalonia.Controls.Control;
using Avalonia.Layout;
using Avalonia.Media;
using FontWeights=Avalonia.Media.FontWeight;
using Avalonia.Threading;
#endif
using SkiaSharp;

namespace VibeCoder;

internal sealed partial class MapNavigationOptions
{
    public int Mode {get;set;}
    public int Theme {get;set;}
    public int Reveal {get;set;}
    public bool Transitions {get;set;}=true;
    public bool AutoPlay {get;set;}
    public int Seconds {get;set;}=8;
    public bool Progress {get;set;}=true;
    public bool AutoHide {get;set;}=true;
}

internal enum PitchKind { Title, Overview, Topic, End }
internal sealed record PitchStep(int Node,PitchKind Kind,int Part=0,int Total=1,MapCue? Cue=null)
{
    internal string Caption(AnswerMapScene scene)=>Cue is {Title.Length:>0}?Cue.Title:Kind switch{
        PitchKind.Overview=>"Обзор карты",PitchKind.End=>"Итоговый обзор",
        _=>scene.Map.Nodes[Node].Title+(Total>1?$" · {Part+1}/{Total}":"")};
}

internal sealed partial class AnswerMapScene
{
    bool pitchHasHeading;
    internal SKRect ParentFragment {get;private set;}
    SKRect pitchNotes;
    BubbleSide noteSide;
    int parentSide;
    MapPoint branchOrigin;

    // The branch is a temporary projection. Keep the upstream side free for
    // the parent's visible edge, and reserve a separate lane for long notes.
    MapViewport BranchCamera(int id,MapViewport initial,bool savedCamera)
    {
        var node=Map.Nodes[id];
        var axes=State.Orientation(compact);
        bool hasParent=node.Parent>=0&&!State.Floating.ContainsKey(id)&&!State.Summaries.Any(s=>s.Topic==id);
        if(hasParent)
        {
            int local=State.BranchStructure(node.Parent,Map.Nodes);
            var p=centers[id];
            bool vertical=local is 3 or 4 or 5||local==0&&axes.Vertical;
            if(local==0&&State.Arrangement=="timeline")vertical=!vertical;
            parentSide=vertical?(branchOrigin.Y<=p.Y?1:3):(branchOrigin.X<=p.X?4:2);
        }
        if(savedCamera||width<220||height<180)return initial;
        var space=new SKRect(18,pitchHasHeading?72:16,width-18,AvailableHeight-12);
        if(HasPitchLinks&&space.Height>300&&PitchLinks().Any(l=>!Visible(l.From)||!Visible(l.To)))
            space.Bottom-=76;
        var bounds=Box(id);
        foreach(int child in centers.Keys)bounds=SKRect.Union(bounds,Box(child));
        if(CommentFor(id)!=null)
        {
            bool wide=bounds.Width>space.Width*.85f&&bounds.Height<space.Height*.8f;
            if(width>=740&&!wide)
            {
                float noteWidth=Math.Clamp(width*.29f,255,450);
                bool left=parentSide==2;
                noteSide=left?BubbleSide.Left:BubbleSide.Right;
                pitchNotes=SKRect.Create(left?space.Left:space.Right-noteWidth,space.Top,noteWidth,space.Height);
                if(left)space.Left+=noteWidth+26;else space.Right-=noteWidth+26;
            }
            else if(space.Height>=320)
            {
                float h=Math.Min(260,space.Height*.32f),w=Math.Min(1020,space.Width);
                noteSide=BubbleSide.Below;
                pitchNotes=SKRect.Create(space.MidX-w/2,space.Bottom-h,w,h);
                space.Bottom-=h+24;
            }
        }
        switch(parentSide)
        {
            case 1:space.Top+=62;break;
            case 2:space.Right-=Math.Min(155,space.Width*.28f);break;
            case 3:space.Bottom-=62;break;
            case 4:space.Left+=Math.Min(155,space.Width*.28f);break;
        }
        if(space.Width<100||space.Height<72){pitchNotes=default;return initial;}
        float Fit()=>Math.Min(space.Width/bounds.Width,space.Height/bounds.Height);
        if(Fit()<.68f)
        {
            bounds=Box(id);
            foreach(int child in SlideItems.Where(Visible))bounds=SKRect.Union(bounds,Box(child));
            if(Fit()<.68f)bounds=Box(id);
        }
        float scale=Math.Clamp(Fit(),.01f,1.55f);
        if(pitchNotes.IsEmpty&&scale>=initial.Zoom&&bounds.Width*scale<=space.Width&&bounds.Height*scale<=space.Height)
        {
            float x=width/2+(bounds.MidX-initial.X)*initial.Zoom,y=height/2+(bounds.MidY-initial.Y)*initial.Zoom;
            if(x-bounds.Width*initial.Zoom/2>=space.Left&&x+bounds.Width*initial.Zoom/2<=space.Right&&
               y-bounds.Height*initial.Zoom/2>=space.Top&&y+bounds.Height*initial.Zoom/2<=space.Bottom)return initial;
        }
        return new(bounds.MidX+(width/2-space.MidX)/scale,bounds.MidY+(height/2-space.MidY)/scale,scale);
    }

    void PaintParentFragment(SKCanvas canvas,SKColor ink,SKColor paper,SKColor accent)
    {
        ParentFragment=default;
        if(!Transient||parentSide==0||!Visible(pitchTopic)||Animating||exporting)return;
        int parent=Map.Nodes[pitchTopic].Parent;
        if(!Valid(parent))return;
        foreach(int side in new[]{parentSide,parentSide%4+1,(parentSide+2)%4+1,(parentSide+1)%4+1})
        {
            var end=Screen(Port(pitchTopic,side));
            if(end.X<0||end.X>width||end.Y<0||end.Y>height)continue;
            bool vertical=side is 1 or 3;
            float w=vertical?Math.Min(width-20,Math.Clamp((float)Card(parent).Width*Scale,160,360)):Math.Min(132,width*.25f);
            float h=vertical?36:Math.Clamp((float)Card(parent).Height*Scale,44,86);
            if(w<=0||h<=0||width<w||height<h)continue;
            var dir=Direction(side);
            var join=Offset(end,dir,Math.Clamp(Scale*26,18,42));
            var center=Offset(join,dir,vertical?h/2:w/2);
            var rect=SKRect.Create(center.X-w/2,center.Y-h/2,w,h);
            if(vertical)rect.Offset(Math.Clamp(rect.Left,0,width-w)-rect.Left,0);
            else rect.Offset(0,Math.Clamp(rect.Top,0,height-h)-rect.Top);
            if(rect.Left<-.5f||rect.Top<(pitchHasHeading?62:-.5f)||rect.Right>width+.5f||rect.Bottom>height+.5f)continue;
            var area=Pad(SKRect.Union(rect,SKRect.Create(end.X,end.Y,1,1)),2);
            if(pitchNotes.IntersectsWith(area))continue;
            var min=World(area.Left,area.Top);var max=World(area.Right,area.Bottom);
            if(centers.Keys.Any(n=>n!=pitchTopic&&Box(n).IntersectsWith(new SKRect(min.X,min.Y,max.X,max.Y))))continue;
            ParentFragment=rect;
            DrawFragment(rect,vertical,dir,join,end);
            return;
        }

        void DrawFragment(SKRect rect,bool vertical,SKPoint dir,SKPoint join,SKPoint end)
        {
            using var paint=new SKPaint{IsAntialias=true,Color=Mix(paper,accent,.65f),StrokeWidth=2};
            canvas.DrawLine(join,end,paint);
            canvas.Save();canvas.ClipRect(Pad(rect,1));
            var full=rect;
            if(vertical)full.Offset(0,dir.Y*12);else full.Offset(dir.X*14,0);
            full.Inflate(vertical?0:14,vertical?12:0);
            paint.Color=Mix(paper,accent,.07f);canvas.DrawRoundRect(full,10,10,paint);
            paint.Style=SKPaintStyle.Stroke;paint.Color=Mix(paper,accent,.45f);paint.StrokeWidth=1.3f;
            canvas.DrawRoundRect(full,10,10,paint);
            paint.Style=SKPaintStyle.Fill;paint.Color=Mix(paper,ink,.76f);paint.TextSize=14;paint.Typeface=bold.Value;
            var title=TrimLine(paint,Map.Nodes[parent].Title.ReplaceLineEndings(" "),rect.Width-20);
            canvas.DrawText(title,rect.MidX-paint.MeasureText(title)/2,rect.MidY+5,paint);
            canvas.Restore();
        }
    }
    internal PitchStep? Slide;
    internal int[] SlideItems=[];
    internal int SlideNumber;
    internal List<PitchStep> Sequence(int root)
    {
        List<PitchStep> steps=[new(root,PitchKind.Title),new(root,PitchKind.Overview)];
        foreach(int id in Subtree(root).Skip(1))
        {
            var n=Map.Nodes[id];
            int total=Options.Reveal switch{
                1=>n.Children.Count,2=>Levels(id),
                3=>n.Children.Select(GroupName).Distinct().Count(),_=>1};
            total=Math.Max(1,total);
            for(int i=0;i<total;i++)steps.Add(new(id,PitchKind.Topic,i,total));
        }
        steps.Add(new(root,PitchKind.End));
        return steps;
    }
    string GroupName(int id)=>State.Styles.GetValueOrDefault(id)?.Region??"";
    internal bool Transitions(PitchStep step)=>step.Cue?.Transition switch{
        MapTransition.Instant=>false,MapTransition.Smooth=>true,_=>Options.Transitions};
    internal void Project(PitchStep step,int index,bool animate)
    {
        Transient=true;SlideNumber=index+1;
        pitchRelations.Clear();relationPage=relationPages=0;
        Slide=null;StopMotion();parentSide=0;pitchNotes=ParentFragment=default;
        var id=step.Node;
        pitchTopic=step.Kind==PitchKind.Topic?id:-1;
        pitchHasHeading=step.Cue is {Title.Length:>0};
        bool title=step.Kind==PitchKind.Title;
        bool overall=step.Kind is PitchKind.Overview or PitchKind.End;
        var mode=step.Cue?.Mode??(MapDelivery)Options.Mode;
        bool branch=mode==MapDelivery.Branch||overall&&id!=0;
        var children=Map.Nodes[id].Children;
        var groups=Options.Reveal==3?children.Select(GroupName).Distinct().Take(step.Part+1).ToHashSet():null;
        SlideItems=children.Where((child,i)=>overall||step.Total==1||Options.Reveal switch{
            1=>i<=step.Part,3=>groups!.Contains(GroupName(child)),_=>true}).ToArray();
        if(title||mode==MapDelivery.Slide&&!overall)
        {
            Slide=step;Redraw?.Invoke();return;
        }
        FocusRoot=branch?id:0;Dim=false;only=null;localFolds=[];
        if(!overall&&step.Total>1&&step.Part<step.Total-1)
        {
            var mask=Branch(id);
            if(Options.Reveal==2)
            {
                foreach(int item in mask)
                    if(Map.Nodes[item].Depth==Map.Nodes[id].Depth+step.Part+1)localFolds.Add(item);
            }
            else
            {
                only=Map.Nodes.Where(n=>!mask.Contains(n.Id)).Select(n=>n.Id).ToHashSet();
                only.Add(id);
                foreach(int child in SlideItems)only.UnionWith(Branch(child));
            }
        }
        centers=Layout();ClearSelection(false);
        if(!overall&&Visible(id))Select(id);
        var target=overall||branch?Fitted(centers.Keys,1.55f):Fitted(new[]{id}.Concat(SlideItems),1.6f);
        // Keep the active topic readable even when its descendants span many screens.
        // Overview steps and manually saved framing still use their full requested extent.
        if(!overall&&target.Zoom<.85f&&Visible(id))target=Fitted([id],1f);
        if(branch&&!overall&&Visible(id))target=BranchCamera(id,target,step.Cue?.Camera!=null);
        if(step.Cue?.Camera is {} shot&&centers.TryGetValue(id,out var center))
            target=new((float)center.X+shot.X,(float)center.Y+shot.Y,shot.Zoom);
        Travel(target,overall?-1:id,animate&&Transitions(step),duration:520);
    }
}

// Read-only projection. Does not borrow a tab's editor, undo stack, focus, camera or timer.
internal sealed partial class MapPitch:Grid
{
    internal static readonly string[] Modes=["Обзор карты","Фокус на ветви","Слайд"];
    internal static readonly string[] Reveals=["Вся ветвь","По одному элементу","По уровням","По группам"];
    readonly AnswerMapScene source,display;
    readonly AnswerMapCanvas canvas;
    readonly MapNavigationOptions options;
    readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromMilliseconds(160)};
    readonly Border mask=new(){Background=Brushes.Black,IsHitTestVisible=false};
    readonly Border progress=new(){Height=3,VerticalAlignment=VerticalAlignment.Bottom,HorizontalAlignment=HorizontalAlignment.Left};
    readonly Grid overview=new();
    readonly Viewbox tools=new(){VerticalAlignment=VerticalAlignment.Bottom,HorizontalAlignment=HorizontalAlignment.Center,
        Stretch=Stretch.Uniform,StretchDirection=StretchDirection.DownOnly,Margin=new Thickness(10,6,10,16)};
    readonly TextBlock counter=new(){VerticalAlignment=VerticalAlignment.Center,FontSize=14,Margin=new Thickness(8,0,8,0)};
    readonly Button pause;
    internal Action? CloseScreen;
    internal readonly List<PitchStep> Steps;
    internal int Index {get;private set;}
    internal bool Running=>timer.IsEnabled;
    readonly int root;
    readonly Guid showId;
    readonly bool preview;
    readonly TextBlock heading=new(){HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Top,
        Padding=new Thickness(16,7,16,7),Margin=new Thickness(14),FontSize=19,FontWeight=FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap};
    internal int StepSeconds=>Steps[Index].Cue is {Seconds:>0} c?c.Seconds:options.Seconds;
    bool paused,blank,choosing,ended,begun;
    readonly bool dark;
    long lastInput,stepStart,fadeStart;
    readonly SolidColorBrush paper,ink,accent,edge;
    static SolidColorBrush Tone(byte r,byte g,byte b)=>new(Color.FromArgb(255,r,g,b));
    static void Visible(ControlLike element,bool show)
    {
#if WINDOWS
        element.Visibility=show?Visibility.Visible:Visibility.Collapsed;
#else
        element.IsVisible=show;
#endif
    }
    Button ButtonFor(string title,Action run)
    {
        var b=new Button{Content=title,FontSize=14,Foreground=ink,Background=Brushes.Transparent,
            Padding=new Thickness(11,7,11,7),Margin=new Thickness(1),MinHeight=38,MinWidth=38,Focusable=false,
            VerticalContentAlignment=VerticalAlignment.Center,HorizontalContentAlignment=HorizontalAlignment.Center};
#if !WINDOWS
        b.CornerRadius=new CornerRadius(8);
#endif
        b.Click+=(_,_)=>{Wake();run();Focus();};
        return b;
    }
    internal MapPitch(AnswerMapPane owner,Func<bool> current,int root,int from,bool resume,List<PitchStep>? manual=null,Guid show=default,bool preview=false)
    {
        showId=show;this.preview=preview;
        source=owner.Scene;options=source.Options;this.root=root;
        folder=owner.PresentationFolder;needsFiles=owner.PresentationFiles;
        dark=options.Theme==0?current():options.Theme==2;
        paper=dark?Tone(36,41,50):Tone(255,255,255);
        ink=dark?Tone(238,243,250):Tone(28,39,55);
        edge=dark?Tone(62,71,86):Tone(209,219,232);
        accent=dark?Tone(77,210,180):Tone(24,128,112);
        Background=paper;Focusable=true;ClipToBounds=true;
        var snapshot=source.State.Copy();snapshot.Folded.Clear();snapshot.HideLinks=source.Relations==RelationView.Hidden;
        if(options.Theme!=0)snapshot.Design=snapshot.Design with{Background=""};
        display=new(source.Map.Original,snapshot,false,_=>throw new InvalidOperationException()){Transient=true};
        Steps=manual??display.Sequence(root);
        Index=resume?Math.Clamp(source.LastStep,0,Steps.Count-1):from<=0?0:Math.Max(0,Steps.FindIndex(s=>s.Node==from));
        if(resume&&show!=Guid.Empty&&Steps.FindIndex(s=>s.Cue?.Id==source.LastCue) is >=0 and var savedIndex)Index=savedIndex;
        canvas=new(display,()=>dark){IsHitTestVisible=false,Focusable=false};
        Children.Add(canvas);heading.Foreground=ink;heading.Background=paper;Children.Add(heading);
        var surface=new Border{Background=Brushes.Transparent};
        Ink=new(display);Children.Add(Ink);Children.Add(surface);ConnectSurface(surface);
        var row=new StackPanel{Orientation=Orientation.Horizontal};
        row.Children.Add(ButtonFor("◀",()=>Move(-1)));
        counter.Foreground=ink;row.Children.Add(counter);
        row.Children.Add(ButtonFor("▶",()=>Move(1)));
        row.Children.Add(ButtonFor("Обзор",Overview));
        InstallPens(row);
        row.Children.Add(pause=ButtonFor("Пауза",TogglePause));
        row.Children.Add(ButtonFor("×",Exit));
        var controls=new StackPanel();controls.Children.Add(tray);controls.Children.Add(row);
        tools.Child=new Border{Background=paper,CornerRadius=new CornerRadius(13),BorderThickness=new Thickness(1),
            BorderBrush=edge,Padding=new Thickness(5,3,5,3),Child=controls};
        overview.Background=paper;progress.Background=accent;
        Children.Add(progress);Children.Add(overview);Children.Add(mask);Children.Add(tools);
        Visible(mask,false);Visible(overview,false);Visible(progress,options.Progress);
        SizeChanged+=(_,_)=>{if(choosing)OverviewPage(Index/PageSize);};
        canvas.SizeChanged+=(_,_)=>{
            if(!begun)return;
            var timing=(stepStart,stepBegan);
            RenderStep(false);
            if(timing.stepStart!=0)(stepStart,stepBegan)=timing;
        };
        KeyDown+=(_,e)=>{
#if WINDOWS
            bool ctrl=Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
#else
            bool ctrl=(e.KeyModifiers&(KeyModifiers.Control|KeyModifiers.Meta))!=0;
#endif
            if(e.Key==Key.Z&&ctrl){Ink.Undo();e.Handled=true;return;}
            e.Handled=HandleKey(e.Key);
        };
#if WINDOWS
        MouseMove+=(_,_)=>Wake();
        Unloaded+=(_,_)=>Finish();
#else
        PointerMoved+=(_,_)=>Wake();
        DetachedFromVisualTree+=(_,_)=>Finish();
#endif
        timer.Tick+=(_,_)=>{
            long now=Environment.TickCount64;RefreshConsole();
            if(fadeStart!=0)
            {
                double t=Math.Clamp((now-fadeStart)/260d,0,1);
                canvas.Opacity=t*t*(3-2*t);
                if(t>=1){fadeStart=0;timer.Interval=TimeSpan.FromMilliseconds(160);}
            }
            if(options.AutoHide&&!choosing&&!paused&&!drawingOpen&&now-lastInput>2800)Visible(tools,false);
            if(options.AutoPlay&&!paused&&!choosing&&!blank&&!Ink.Inking&&now-stepStart>=Math.Clamp(StepSeconds,1,3600)*1000L)
            {
                if(Index==Steps.Count-1)TogglePause();else Move(1);
            }
        };
    }
    internal void Begin()
    {
        began=Environment.TickCount64;begun=true;Wake();Focus();RenderStep(false);timer.Start();
        if(!preview&&folder!="")broadcasts.Add(this);
    }
    void Wake(){lastInput=Environment.TickCount64;Visible(tools,!blank&&!AudienceOnly);}
    internal void Finish()
    {
        if(ended)return;
        ended=true;broadcasts.Remove(this);timer.Stop();EndSpeakerPanel();Ink.Finish();ClearTiles();display.StopMotion();display.ReleaseImages();
        if(preview)return;
        source.LastShow=showId;source.LastCue=Steps[Index].Cue?.Id??default;
        source.LastStep=Index;source.LastStart=root;source.SaveJournal();
    }
    internal void Exit(){Finish();CloseScreen?.Invoke();}
    void RenderStep(bool animate)
    {
        if(ended||display.ViewWidth<1||display.ViewHeight<1)return;
        Ink.Page(Index);
        var step=Steps[Index];
        display.Project(step,Index,animate);
        bool fade=animate&&display.Slide!=null&&options.Animate&&display.Transitions(step);
        canvas.Opacity=fade?0:1;fadeStart=fade?Environment.TickCount64:0;
        timer.Interval=TimeSpan.FromMilliseconds(fade?16:160);
        heading.Text=step.Cue?.Title??"";
        Visible(heading,display.Slide==null&&heading.Text!="");
        counter.Text=$"{Index+1} / {Steps.Count}";
        progress.Width=display.ViewWidth*(Index+1)/Steps.Count;
        stepStart=Environment.TickCount64;stepBegan=ElapsedMs;RefreshConsole();
    }
    internal void TogglePause()
    {
        long now=Environment.TickCount64;
        if(!paused)pausedAt=now;
        else{pausedDuration+=now-pausedAt;pausedAt=0;}
        paused=!paused;pause.Content=paused?"Продолжить":"Пауза";
        stepStart=Environment.TickCount64;Wake();RefreshConsole();
    }
    void AdvanceAt(double x){if(blank){Black();return;}Wake();Move(x<display.ViewWidth*.28?-1:1);}
    internal void Move(int delta)=>Go(Index+delta);
    internal void Go(int index)
    {
        if(blank)Black();
        choosing=false;Visible(overview,false);ClearTiles();UpdatePens();
        Index=Math.Clamp(index,0,Steps.Count-1);
        RenderStep(true);
    }
    void Black(){Ink.Cancel();blank=!blank;Visible(mask,blank);stepStart=Environment.TickCount64;Wake();}
    internal bool HandleKey(Key key)
    {
        Wake();
        switch(key)
        {
            case Key.Escape:Exit();break;
            case Key.Right:case Key.Down:case Key.Space:case Key.PageDown:Move(1);break;
            case Key.Left:case Key.Up:case Key.Back:case Key.PageUp:Move(-1);break;
            case Key.Home:Go(0);break;
            case Key.End:Go(Steps.Count-1);break;
            case Key.L:if(!choosing&&!blank)ChoosePen(PitchTool.Laser);break;
            case Key.P:TogglePause();break;
            case Key.B:Black();break;
            case Key.O:Overview();break;
            default:return false;
        }
        return true;
    }
    internal void Overview()
    {
        if(AudienceOnly)return;
        if(blank)Black();
        choosing=!choosing;Ink.Cancel();UpdatePens();
        Visible(overview,choosing);stepStart=Environment.TickCount64;
        if(choosing)OverviewPage(Index/PageSize);else ClearTiles();
    }
    readonly List<IDisposable> thumbnails=[];
    void ClearTiles()
    {
        overview.Children.Clear();
        foreach(var bitmap in thumbnails)bitmap.Dispose();
        thumbnails.Clear();
    }
    Image Thumbnail(int target,List<IDisposable>? resources=null)
    {
        const int w=425,h=300;
        using var bitmap=new SKBitmap(w,h,SKColorType.Bgra8888,SKAlphaType.Premul);
        using var preview=new SKCanvas(bitmap);
        display.PaintSlide(preview,.5f,dark,Steps[target],target+1);preview.Flush();
#if WINDOWS
        var image=System.Windows.Media.Imaging.BitmapSource.Create(w,h,96,96,PixelFormats.Pbgra32,null,
            bitmap.GetPixels(),bitmap.ByteCount,bitmap.RowBytes);
        image.Freeze();
#else
        var image=new Avalonia.Media.Imaging.Bitmap(Avalonia.Platform.PixelFormat.Bgra8888,Avalonia.Platform.AlphaFormat.Premul,
            bitmap.GetPixels(),new PixelSize(w,h),new Vector(96,96),bitmap.RowBytes);
        (resources??thumbnails).Add(image);
#endif
        return new Image{Source=image,Stretch=Stretch.Uniform,Margin=new Thickness(2)};
    }
    int TileColumns=>display.ViewWidth<620?1:display.ViewWidth<display.ViewHeight?2:3;
    int TileRows=>TileColumns==1?Math.Clamp((int)(display.ViewHeight-140)/76,2,9):
        TileColumns==2?4:display.ViewHeight<650?2:3;
    int PageSize=>TileRows*TileColumns;
    void OverviewPage(int page)
    {
        ClearTiles();
        int pages=(Steps.Count+PageSize-1)/PageSize;
        var head=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Top,Margin=new Thickness(0,10,0,0)};
        head.Children.Add(ButtonFor("‹",()=>OverviewPage(Math.Max(0,page-1))));
        head.Children.Add(ButtonFor($"Обзор   {page+1} / {pages}",Overview));
        head.Children.Add(ButtonFor("›",()=>OverviewPage(Math.Min(pages-1,page+1))));
        overview.Children.Add(head);
        var tiles=new Grid{Margin=new Thickness(12,65,12,82)};
        int columns=TileColumns;
        for(int i=0;i<columns;i++)tiles.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
        for(int i=0;i<TileRows;i++)tiles.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});
        for(int n=0;n<PageSize&&page*PageSize+n<Steps.Count;n++)
        {
            int target=page*PageSize+n;var step=Steps[target];
            var tile=ButtonFor("",()=>Go(target));tile.Padding=new Thickness(3);tile.Margin=new Thickness(5);
            tile.HorizontalAlignment=HorizontalAlignment.Stretch;tile.VerticalAlignment=VerticalAlignment.Stretch;
            tile.HorizontalContentAlignment=HorizontalAlignment.Stretch;tile.VerticalContentAlignment=VerticalAlignment.Stretch;
            tile.BorderBrush=target==Index?accent:edge;tile.BorderThickness=new Thickness(target==Index?2:1);
            var contents=new Grid{Margin=new Thickness(4)};
            if(columns==1)
            {
                contents.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(74)});
                contents.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
            }
            else
            {
                contents.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});
                contents.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            }
            contents.Children.Add(Thumbnail(target));
            var text=new TextBlock{Text=$"{target+1:00}   {step.Caption(display).Short(columns==1?28:40)}",
                FontWeight=FontWeights.SemiBold,Foreground=target==Index?accent:ink,FontSize=columns==1?13:15,
                VerticalAlignment=VerticalAlignment.Center,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(6)};
            if(columns==1)SetColumn(text,1);else SetRow(text,1);
            contents.Children.Add(text);
            tile.Content=contents;SetRow(tile,n/columns);SetColumn(tile,n%columns);tiles.Children.Add(tile);
        }
        overview.Children.Add(tiles);
    }
}
