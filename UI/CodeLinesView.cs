using System.Text;
using SkiaSharp;
#if WINDOWS
using System.Windows.Input;
using System.Windows.Media.Imaging;
using Paint=System.Windows.Media.Brush;
#else
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using FrameworkElement=Avalonia.Controls.Control;
using Paint=Avalonia.Media.IBrush;
#endif

namespace VibeCoder;

// A read-only code view for choosing whole lines: numbers in a gutter, syntax colours and one selected range.
// It paints only the visible lines, so a file with tens of thousands of lines opens at once.
// A click or a drag selects lines, Shift+click extends the range; on a touch screen a tap selects and a long press extends.
internal sealed class CodeLinesView:FrameworkElement
{
    const float FontSize=12.5f,Row=19,Bar=7,Tab=4;
    static readonly Lazy<SKTypeface> mono=new(()=>{
        string[] names=OperatingSystem.IsWindows()?["Cascadia Mono","Consolas"]:["Menlo","DejaVu Sans Mono","Liberation Mono","Noto Sans Mono"];
        foreach(var name in names)
        {
            var face=SKTypeface.FromFamilyName(name);
            if(face!=null&&face.FamilyName.Equals(name,StringComparison.OrdinalIgnoreCase))return face;
        }
        return SKTypeface.FromFamilyName("monospace")??SKTypeface.Default;
    });
    static readonly Lazy<SKTypeface> sans=new(()=>SKTypeface.FromFamilyName(OperatingSystem.IsWindows()?"Segoe UI":"sans-serif")??SKTypeface.Default);
    readonly Func<string,Paint> color;
    readonly Dictionary<int,List<CodeHighlight.Token>> colors=[];
    string[] rows=[];
    string message="",language="";
    int colorFrom=-1,colorTo=-1,anchor,bar,longest;
    CancellationTokenSource? parsing;
    double top,left,grab;
    bool selecting,touch,panning;
    Point pressed;
    double pressedTop,pressedLeft;
    float advance;
    WriteableBitmap? pixels;

    internal int First {get;private set;}
    internal int Last {get;private set;}
    internal int Count=>rows.Length;
    internal double Offset=>top;
    // Ranges of this file that are already chosen. They keep a faint mark so the user sees what is collected.
    internal IReadOnlyList<(int First,int Last)> Marked {get;set;}=[];
    internal event Action? SelectionChanged,Scrolled;
    internal Action? Commit;
    internal IReadOnlyDictionary<int,List<CodeHighlight.Token>> Colors=>colors;

    internal CodeLinesView(Func<string,Paint> color)
    {
        this.color=color;
        Focusable=true;ClipToBounds=true;
        using(var paint=Text())advance=paint.MeasureText("0");
#if WINDOWS
        Cursor=Cursors.IBeam;
        SizeChanged+=(_,_)=>{Clamp();Scrolled?.Invoke();Colorize();};
        MouseLeftButtonDown+=(_,e)=>{
            var p=e.GetPosition(this);
            if(Press(p,Keyboard.Modifiers.HasFlag(ModifierKeys.Shift),false))CaptureMouse();
            e.Handled=true;
        };
        MouseMove+=(_,e)=>{if(IsMouseCaptured)Drag(e.GetPosition(this));};
        MouseLeftButtonUp+=(_,e)=>{if(IsMouseCaptured){Release(e.GetPosition(this));ReleaseMouseCapture();}e.Handled=true;};
        LostMouseCapture+=(_,_)=>{selecting=false;bar=0;};
        MouseWheel+=(_,e)=>{
            if(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))ScrollBy(0,-e.Delta/120d*advance*12);
            else ScrollBy(-e.Delta/120d*Row*3,0);
            e.Handled=true;
        };
        Unloaded+=(_,_)=>{parsing?.Cancel();pixels=null;};
#else
        Cursor=new Cursor(StandardCursorType.Ibeam);
        SizeChanged+=(_,_)=>{Clamp();Scrolled?.Invoke();Colorize();};
        PointerPressed+=(_,e)=>{
            var p=e.GetPosition(this);
            if(Press(p,e.KeyModifiers.HasFlag(KeyModifiers.Shift),e.Pointer.Type==PointerType.Touch))e.Pointer.Capture(this);
            e.Handled=true;
        };
        PointerMoved+=(_,e)=>{if(e.Pointer.Captured==this)Drag(e.GetPosition(this));};
        PointerReleased+=(_,e)=>{if(e.Pointer.Captured==this){Release(e.GetPosition(this));e.Pointer.Capture(null);}e.Handled=true;};
        PointerCaptureLost+=(_,_)=>{selecting=false;bar=0;touch=false;};
        Holding+=(_,e)=>{
            if(e.HoldingState!=HoldingState.Started||rows.Length==0)return;
            touch=false;
            if(First==0)anchor=LineAt(e.Position.Y);
            Extend(LineAt(e.Position.Y));e.Handled=true;
        };
        PointerWheelChanged+=(_,e)=>{ScrollBy(-e.Delta.Y*Row*3,-e.Delta.X*advance*12);e.Handled=true;};
        DetachedFromVisualTree+=(_,_)=>{parsing?.Cancel();pixels?.Dispose();pixels=null;};
#endif
        KeyDown+=(_,e)=>{
#if WINDOWS
            bool shift=Keyboard.Modifiers.HasFlag(ModifierKeys.Shift),ctrl=Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
#else
            bool shift=e.KeyModifiers.HasFlag(KeyModifiers.Shift),ctrl=(e.KeyModifiers&(KeyModifiers.Control|KeyModifiers.Meta))!=0;
#endif
            int page=Math.Max(1,(int)(ViewHeight()/Row)-1);
            switch(e.Key)
            {
                case Key.Down:Step(1,shift);break;
                case Key.Up:Step(-1,shift);break;
                case Key.PageDown:Step(page,shift);break;
                case Key.PageUp:Step(-page,shift);break;
                case Key.Home when ctrl:Step(-rows.Length,shift);break;
                case Key.End when ctrl:Step(rows.Length,shift);break;
                case Key.A when ctrl&&rows.Length>0:anchor=1;Set(1,rows.Length);break;
                case Key.C when ctrl&&First>0:Copy();break;
                case Key.Escape when First>0:Clear();break;
                case Key.Enter when Commit!=null:Commit();break;
                default:return;
            }
            e.Handled=true;
        };
    }

    static SKPaint Text()=>new(){IsAntialias=true,SubpixelText=true,Typeface=mono.Value,TextSize=FontSize};
    double ViewWidth()=>
#if WINDOWS
        ActualWidth;
#else
        Bounds.Width;
#endif
    double ViewHeight()=>
#if WINDOWS
        ActualHeight;
#else
        Bounds.Height;
#endif
    float Gutter=>Math.Max(3,rows.Length.ToString().Length)*advance+22;
    double ContentHeight=>rows.Length*Row+6;
    double ContentWidth=>Gutter+8+longest*advance+18;
    int LineAt(double y)=>Math.Clamp((int)((y+top)/Row)+1,1,Math.Max(1,rows.Length));

    // Shows the lines of a file. The hint is the file name: its extension chooses the grammar.
    internal void Load(string[] lines,string name)
    {
        rows=lines;message="";
        longest=0;
        foreach(var line in lines)longest=Math.Max(longest,Columns(line));
        var extension=Path.GetExtension(name).TrimStart('.');
        var sample=string.Join('\n',lines.Take(40));
        string hint=Path.GetFileName(name).ToLowerInvariant() switch{"jenkinsfile"=>"groovy","dockerfile"=>"dockerfile","makefile"=>"makefile",_=>extension};
        language=CodeHighlight.Language(hint,sample);
        if(language=="")language="none";
        First=Last=anchor=0;top=left=0;
        Restart();
        SelectionChanged?.Invoke();Scrolled?.Invoke();
    }
    internal void ShowMessage(string text)
    {
        rows=[];message=text;longest=0;First=Last=anchor=0;top=left=0;
        Restart();
        SelectionChanged?.Invoke();Scrolled?.Invoke();
    }
    void Restart()
    {
        parsing?.Cancel();colors.Clear();colorFrom=colorTo=-1;
        InvalidateVisual();Colorize();
    }
    static int Columns(string line)
    {
        int column=0;
        foreach(char c in line)column=c=='\t'?(int)((column/(int)Tab+1)*Tab):column+1;
        return column;
    }

    internal void Select(int first,int last,bool reveal=true)
    {
        if(rows.Length==0)return;
        first=Math.Clamp(first,1,rows.Length);last=Math.Clamp(last<first?first:last,first,rows.Length);
        anchor=first;Set(first,last);
        if(!reveal)return;
        double view=ViewHeight();
        // Show the beginning of the range with a little context above it.
        if((first-1)*Row<top||last*Row>top+view)top=Math.Max(0,(first-4)*Row);
        Clamp();InvalidateVisual();Scrolled?.Invoke();Colorize();
    }
    internal void Clear()=>Set(0,0);
    void Set(int first,int last)
    {
        if(first==First&&last==Last)return;
        First=first;Last=last;
        InvalidateVisual();SelectionChanged?.Invoke();
    }
    void Extend(int line)=>Set(Math.Min(anchor,line),Math.Max(anchor,line));
    void Step(int delta,bool extend)
    {
        if(rows.Length==0)return;
        int caret=First==0?0:anchor==First?Last:First;
        int next=Math.Clamp(caret==0?(delta>0?LineAt(0):LineAt(ViewHeight()-1)):caret+delta,1,rows.Length);
        if(extend&&First>0)Extend(next);
        else{anchor=next;Set(next,next);}
        Reveal(next);
    }
    void Reveal(int line)
    {
        double view=ViewHeight();
        if((line-1)*Row<top)top=(line-1)*Row;
        else if(line*Row>top+view)top=line*Row-view+6;
        Clamp();InvalidateVisual();Scrolled?.Invoke();Colorize();
    }
    // The top and bottom of a line in view coordinates, for placing a hint next to the selection.
    internal (double Top,double Bottom) LineBox(int line)=>((line-1)*Row-top,line*Row-top);

    void ScrollBy(double down,double right)
    {
        double oldTop=top,oldLeft=left;
        top+=down;left+=right;Clamp();
        if(oldTop==top&&oldLeft==left)return;
        InvalidateVisual();Scrolled?.Invoke();Colorize();
    }
    void Clamp()
    {
        top=Math.Clamp(top,0,Math.Max(0,ContentHeight-ViewHeight()));
        left=Math.Clamp(left,0,Math.Max(0,ContentWidth-ViewWidth()));
    }

    (SKRect Track,SKRect Thumb)? VerticalBar()
    {
        float w=(float)ViewWidth(),h=(float)ViewHeight();
        if(ContentHeight<=h||h<40)return null;
        float size=Math.Max(28,h*h/(float)ContentHeight);
        float y=(float)(top/(ContentHeight-h))*(h-size);
        return (new SKRect(w-Bar-3,0,w,h),new SKRect(w-Bar-2,y+2,w-2,y+size-2));
    }
    (SKRect Track,SKRect Thumb)? HorizontalBar()
    {
        float w=(float)ViewWidth(),h=(float)ViewHeight();
        if(ContentWidth<=w||w<80)return null;
        float size=Math.Max(28,w*w/(float)ContentWidth);
        float x=(float)(left/(ContentWidth-w))*(w-size-Bar-4);
        return (new SKRect(0,h-Bar-3,w-Bar-4,h),new SKRect(x+2,h-Bar-2,x+size-2,h-2));
    }

    bool Press(Point p,bool shift,bool finger)
    {
        Focus();
        if(VerticalBar() is var (track,thumb)&&track.Contains((float)p.X,(float)p.Y))
        {
            if(!thumb.Contains((float)p.X,(float)p.Y))ScrollBy(p.Y<thumb.Top?-ViewHeight()+Row:ViewHeight()-Row,0);
            bar=1;grab=p.Y-(VerticalBar()?.Thumb.Top??0);return true;
        }
        if(HorizontalBar() is var (across,knob)&&across.Contains((float)p.X,(float)p.Y))
        {
            if(!knob.Contains((float)p.X,(float)p.Y))ScrollBy(0,p.X<knob.Left?-ViewWidth()/2:ViewWidth()/2);
            bar=2;grab=p.X-(HorizontalBar()?.Thumb.Left??0);return true;
        }
        if(rows.Length==0)return false;
        if(finger){touch=true;panning=false;pressed=p;pressedTop=top;pressedLeft=left;return true;}
        int line=LineAt(p.Y);
        if(shift&&First>0)Extend(line);
        else{anchor=line;Set(line,line);}
        selecting=true;
        return true;
    }
    void Drag(Point p)
    {
        if(bar==1&&VerticalBar() is var (_,thumb))
        {
            double h=ViewHeight();
            top=(p.Y-grab)/Math.Max(1,h-thumb.Height-4)*(ContentHeight-h);
            Clamp();InvalidateVisual();Scrolled?.Invoke();Colorize();
        }
        else if(bar==2&&HorizontalBar() is var (_,knob))
        {
            double w=ViewWidth();
            left=(p.X-grab)/Math.Max(1,w-knob.Width-Bar-8)*(ContentWidth-w);
            Clamp();InvalidateVisual();Scrolled?.Invoke();
        }
        else if(touch)
        {
            if(!panning&&Math.Abs(p.X-pressed.X)+Math.Abs(p.Y-pressed.Y)<8)return;
            panning=true;
            top=pressedTop-(p.Y-pressed.Y);left=pressedLeft-(p.X-pressed.X);
            Clamp();InvalidateVisual();Scrolled?.Invoke();Colorize();
        }
        else if(selecting)
        {
            if(p.Y<0)ScrollBy(-Row,0);
            else if(p.Y>ViewHeight())ScrollBy(Row,0);
            Extend(LineAt(Math.Clamp(p.Y,0,ViewHeight()-1)));
        }
    }
    void Release(Point p)
    {
        if(touch&&!panning)
        {
            int line=LineAt(p.Y);
            anchor=line;Set(line,line);
        }
        selecting=touch=panning=false;bar=0;
    }

    void Copy()
    {
        var text=string.Join(Environment.NewLine,rows[(First-1)..Last]);
#if WINDOWS
        try{Clipboard.SetText(text);}catch(System.Runtime.InteropServices.ExternalException){}
#else
        _=TopLevel.GetTopLevel(this)?.Clipboard?.SetTextAsync(text);
#endif
    }

    // TextMate grammars run on a window around the visible lines, so a huge file never blocks the view.
    async void Colorize()
    {
        if(rows.Length==0||language=="none")return;
        int first=LineAt(0)-1,last=LineAt(Math.Max(0,ViewHeight()-1))-1;
        if(colorFrom>=0&&first>=colorFrom&&last<=colorTo)return;
        parsing?.Cancel();
        using var request=new CancellationTokenSource();
        parsing=request;
        try
        {
            int from=Math.Max(0,first-60),to=Math.Min(rows.Length-1,last+100);
            var text=new StringBuilder();
            var starts=new List<int>();
            for(int i=from;i<=to;i++)
            {
                if(text.Length+rows[i].Length>90_000){to=i-1;break;}
                starts.Add(text.Length);text.Append(rows[i]).Append('\n');
            }
            if(to<from)return;
            var tokens=await CodeHighlight.Tokens(text.ToString(),language,request.Token);
            if(request.IsCancellationRequested)return;
            colors.Clear();colorFrom=from;colorTo=to;
            foreach(var token in tokens)
            {
                int index=starts.BinarySearch(token.Start);
                int row=index<0?~index-1:index;
                for(int start=token.Start;row<starts.Count&&start<token.End;row++)
                {
                    int rowEnd=starts[row]+rows[from+row].Length;
                    int end=Math.Min(token.End,rowEnd);
                    if(end>start)
                    {
                        if(!colors.TryGetValue(from+row,out var list))colors[from+row]=list=[];
                        list.Add(new(start-starts[row],end-starts[row],token.Style));
                    }
                    start=rowEnd+1;
                }
            }
            InvalidateVisual();
        }
        finally{if(parsing==request)parsing=null;}
    }

    SKColor Sk(string key)
    {
#if WINDOWS
        if(color(key) is SolidColorBrush b)return new(b.Color.R,b.Color.G,b.Color.B,b.Color.A);
#else
        if(color(key) is ISolidColorBrush b)return new(b.Color.R,b.Color.G,b.Color.B,b.Color.A);
#endif
        return SKColors.Gray;
    }

    void Render(SKCanvas canvas,float scale)
    {
        canvas.Clear(Sk("Code"));
        canvas.Scale(scale);
        float w=(float)ViewWidth(),h=(float)ViewHeight();
        using var fill=new SKPaint{IsAntialias=true};
        using var paint=Text();
        if(rows.Length==0)
        {
            if(message=="")return;
            using var note=new SKPaint{IsAntialias=true,Typeface=sans.Value,TextSize=13,Color=Sk("Muted")};
            canvas.DrawText(message,Math.Max(12,(w-note.MeasureText(message))/2),h/2,note);
            return;
        }
        float gutter=Gutter,x0=gutter+8-(float)left;
        var metrics=paint.FontMetrics;
        float baseline=Row/2-(metrics.Ascent+metrics.Descent)/2;
        fill.Color=Sk("Paper");canvas.DrawRect(0,0,gutter,h,fill);
        int first=LineAt(0)-1,last=Math.Min(rows.Length-1,LineAt(h)-1);
        var brand=Sk("Brand");
        for(int i=first;i<=last;i++)
        {
            float y=(float)(i*Row-top);
            int line=i+1;
            bool on=First>0&&line>=First&&line<=Last;
            if(on)
            {
                fill.Color=Sk("Tint");canvas.DrawRect(0,y,w,Row,fill);
                fill.Color=brand;canvas.DrawRect(0,y,3,Row,fill);
            }
            else if(Marked.Any(m=>m.First==0||line>=m.First&&line<=m.Last))
            {
                fill.Color=brand.WithAlpha(22);canvas.DrawRect(0,y,w,Row,fill);
                fill.Color=brand.WithAlpha(140);canvas.DrawRect(0,y,2,Row,fill);
            }
            string number=line.ToString();
            paint.Color=on?brand:Sk("Muted");
            canvas.DrawText(number,gutter-10-paint.MeasureText(number),y+baseline,paint);
        }
        fill.Color=Sk("Edge");canvas.DrawRect(gutter-1,0,1,h,fill);
        canvas.Save();
        canvas.ClipRect(new SKRect(gutter,0,w,h));
        var ink=Sk("Ink");
        for(int i=first;i<=last;i++)DrawLine(canvas,paint,i,x0,(float)(i*Row-top)+baseline,w,ink);
        canvas.Restore();
        fill.Color=Sk("Muted").WithAlpha(120);
        if(VerticalBar() is var (_,thumb))canvas.DrawRoundRect(thumb,3,3,fill);
        if(HorizontalBar() is var (_,knob))canvas.DrawRoundRect(knob,3,3,fill);
    }

    void DrawLine(SKCanvas canvas,SKPaint paint,int row,float x0,float y,float width,SKColor ink)
    {
        var text=rows[row];
        if(text.Length==0)return;
        var tokens=colors.GetValueOrDefault(row);
        var run=new StringBuilder();
        int column=0,start=0,pos=0,t=0;
        void Flush(SKColor tone)
        {
            if(run.Length==0)return;
            float x=x0+start*advance;
            if(x+run.Length*advance>x0-advance*2&&x<width)DrawRun(canvas,paint,run.ToString(),x,y,tone);
            run.Clear();
        }
        while(pos<text.Length&&x0+column*advance<width)
        {
            int end=text.Length;
            var tone=ink;
            if(tokens!=null)
            {
                while(t<tokens.Count&&tokens[t].End<=pos)t++;
                if(t<tokens.Count&&tokens[t].Start<=pos){tone=Sk(tokens[t].Style);end=Math.Min(end,tokens[t].End);}
                else if(t<tokens.Count)end=Math.Min(end,tokens[t].Start);
            }
            start=column;
            for(;pos<end;pos++)
            {
                char c=text[pos];
                if(c=='\t'){Flush(tone);column=(int)((column/(int)Tab+1)*Tab);start=column;}
                else{run.Append(char.IsControl(c)?' ':c);column++;}
            }
            Flush(tone);
        }
    }

    void DrawRun(SKCanvas canvas,SKPaint paint,string text,float x,float y,SKColor tone)
    {
        paint.Color=tone;
        if(paint.ContainsGlyphs(text)){canvas.DrawText(text,x,y,paint);return;}
        // A symbol the code font lacks takes a fallback font but keeps its column.
        var face=paint.Typeface;
        for(int i=0;i<text.Length;i++)
        {
            string piece=char.IsHighSurrogate(text[i])&&i+1<text.Length?text.Substring(i,2):text[i].ToString();
            paint.Typeface=face;
            if(!paint.ContainsGlyphs(piece))
                paint.Typeface=SKFontManager.Default.MatchCharacter(char.ConvertToUtf32(piece,0))??face;
            canvas.DrawText(piece,x+i*advance,y,paint);
            if(piece.Length==2)i++;
        }
        paint.Typeface=face;
    }

    void Draw(int w,int h,IntPtr address,int stride,double scale)
    {
        using var surface=SKSurface.Create(new SKImageInfo(w,h,SKColorType.Bgra8888,SKAlphaType.Premul),address,stride);
        Render(surface.Canvas,(float)scale);surface.Canvas.Flush();
    }
#if WINDOWS
    protected override void OnRender(DrawingContext dc)
    {
        if(ActualWidth<1||ActualHeight<1)return;
        double scale=VisualTreeHelper.GetDpi(this).DpiScaleX;
        int w=(int)Math.Ceiling(ActualWidth*scale),h=(int)Math.Ceiling(ActualHeight*scale);
        if(pixels==null||pixels.PixelWidth!=w||pixels.PixelHeight!=h)
            pixels=new(w,h,96*scale,96*scale,PixelFormats.Pbgra32,null);
        pixels.Lock();
        try{Draw(w,h,pixels.BackBuffer,pixels.BackBufferStride,scale);pixels.AddDirtyRect(new Int32Rect(0,0,w,h));}
        finally{pixels.Unlock();}
        dc.DrawImage(pixels,new Rect(RenderSize));
    }
#else
    public override void Render(DrawingContext dc)
    {
        if(Bounds.Width<1||Bounds.Height<1)return;
        double scale=TopLevel.GetTopLevel(this)?.RenderScaling??1;
        int w=(int)Math.Ceiling(Bounds.Width*scale),h=(int)Math.Ceiling(Bounds.Height*scale);
        if(pixels==null||pixels.PixelSize.Width!=w||pixels.PixelSize.Height!=h)
        {
            pixels?.Dispose();
            pixels=new(new PixelSize(w,h),new Vector(96,96),PixelFormat.Bgra8888,AlphaFormat.Premul);
        }
        using(var frame=pixels.Lock())Draw(w,h,frame.Address,frame.RowBytes,scale);
        dc.DrawImage(pixels,new Rect(Bounds.Size));
    }
#endif
}
