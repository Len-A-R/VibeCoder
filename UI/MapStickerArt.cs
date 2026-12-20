using SkiaSharp;

namespace VibeCoder;

// Vector drawings of the built-in stickers on a 32×32 grid. They stay the same without a symbol or emoji font.
// Shape: a filled outline with a darker rim. Badge: a coloured circle with a white symbol (Fill and Line paths) or text.
// Pie: a progress ring filled by Part.
internal static class StickerArt
{
    internal sealed record Look(string Shape="",string Fill="",string Rim="",string Inner="",string Line="",string Text="",float Part=-1,string Ink="FFFFFF");
    static Look Shape(string path,string fill,string rim)=>new(Shape:path,Fill:fill,Rim:rim);
    static Look Badge(string fill,string inner="",string line="",string text="")=>new(Shape:Circle,Fill:fill,Rim:"",Inner:inner,Line:line,Text:text);
    const string Circle="M16 2A14 14 0 1 1 15.99 2Z";
    static readonly Dictionary<string,Look> looks=new(){
        ["★"]=Shape("M16 2 L20.3 11 30 12 23 19 24.7 29 16 24 7.3 29 9 19 2 12 11.7 11Z","FFC84A","CB7219"),
        ["♥"]=Shape("M16 28 C14 27 2 19 2 11 C2 3 12 1 16 8 C20 1 30 3 30 11 C30 19 18 27 16 28Z","FF6885","AD355F"),
        ["✓"]=Shape("M2 16L7 11L13 17L25 4L30 9L13 28Z","45C1A2","177466"),
        ["!"]=Shape("M12 3H20L18 20H14Z M13 24H19V30H13Z","FF9260","BB5032"),
        ["?"]=Shape("M6 10C7 -2 27 -1 27 10C27 16 19 17 19 21H13C13 13 21 14 21 10C21 6 13 6 12 11Z M13 25H19V30H13Z","9F89EF","6145BD"),
        ["☀"]=Shape("M16 1L20 6L27 5L26 12L31 16L26 20L27 27L20 26L16 31L12 26L5 27L6 20L1 16L6 12L5 5L12 6Z","FFD755","E58933"),
        ["⚑"]=Shape("M5 3H8V4C16 1 18 10 28 5V20C18 25 16 16 8 19V30H5Z","FF735A","BE432B"),
        ["◆"]=Shape("M2 12L9 4H23L30 12L16 29Z","52C7FD","287BAA"),
        ["→"]=Shape("M2 13H17V5L30 16L17 27V19H2Z","64ACFF","2C63C5"),
        ["←"]=Shape("M30 13H15V5L2 16L15 27V19H30Z","64ACFF","2C63C5"),
        ["↑"]=Shape("M13 30V15H5L16 2L27 15H19V30Z","64ACFF","2C63C5"),
        ["↓"]=Shape("M13 2V17H5L16 30L27 17H19V2Z","64ACFF","2C63C5"),
        ["↗"]=Shape("M4.5 24L17.5 11L12.5 6H26V19.5L21 14.5L8 27.5Z","45C1A2","177466"),
        ["✎"]=Shape("M4 20L21 3L29 11L12 28L2 30Z","EFAD56","9C5C25"),
        ["▲"]=Shape("M16 3L30 27H2Z","FF6369","B22A30"),
        ["▼"]=Shape("M2 5H30L16 29Z","6E9BFF","2F57C2"),
        ["⚠"]=new(Shape:"M16 2.5L30.5 28H1.5Z",Fill:"FFC53D",Rim:"B47A00",Inner:"M14.6 11H17.4L17 20H15Z M14.6 22.3H17.4V25H14.6Z",Ink:"3D2A00"),
        ["①"]=Badge("E5484D",text:"1"),["②"]=Badge("F76B15",text:"2"),["③"]=Badge("FFB224",text:"3"),
        ["④"]=Badge("30A46C",text:"4"),["⑤"]=Badge("3E63DD",text:"5"),
        ["○"]=new(Fill:"30A46C",Part:0),["◔"]=new(Fill:"30A46C",Part:.25f),["◑"]=new(Fill:"30A46C",Part:.5f),
        ["◕"]=new(Fill:"30A46C",Part:.75f),["●"]=new(Fill:"30A46C",Part:1),
        ["▶"]=Badge("3E63DD","M13 10L22.5 16L13 22Z"),
        ["⏸"]=Badge("F5A524","M11 10H14.5V22H11Z M17.5 10H21V22H17.5Z"),
        ["⏳"]=Badge("8E4EC6",line:"M11 9H21 M11 23H21 M12 9C12 14 20 18 20 23 M20 9C20 14 12 18 12 23"),
        ["✗"]=Badge("E5484D",line:"M11 11L21 21 M21 11L11 21"),
        ["⛔"]=Badge("D9363E","M8.5 14H23.5V18H8.5Z"),
        ["💡"]=Badge("F5A524",line:"M12.6 18C10.2 16 10 9 16 9C22 9 21.8 16 19.4 18V20.5H12.6Z M13 23.5H19"),
        ["🐞"]=Badge("E5484D","M12 13.5H20V20.5C20 23 18.2 24.6 16 24.6C13.8 24.6 12 23 12 20.5Z",
            "M13 13C13 9.6 19 9.6 19 13 M8.5 16H12 M20 16H23.5 M8.5 21H12 M20 21H23.5"),
        ["🎯"]=Badge("E5484D",line:"M16 8.5A7.5 7.5 0 1 1 15.99 8.5Z M16 13A3 3 0 1 1 15.99 13Z"),
        ["⏰"]=Badge("0090FF",line:"M16 8.5A7.5 7.5 0 1 1 15.99 8.5Z M16 11.5V16.5L19.5 18.5"),
        ["🔍"]=Badge("12A594",line:"M14.5 8.5A5.5 5.5 0 1 1 14.49 8.5Z M18.6 18.6L23.5 23.5"),
        ["📌"]=Badge("E5484D","M12.5 8H19.5L18.5 14L21.5 17V18.5H10.5V17L13.5 14Z M15.2 18.5H16.8L16 25.5Z"),
        ["🔥"]=Badge("F76B15","M16 7C17 11 21 12.5 21 18C21 21.5 18.8 24 16 24C13.2 24 11 21.5 11 18.5C11 15.5 13 14 13.5 11.5C14.8 12.8 15 14.5 15 15.5C16.5 13.5 16.8 10 16 7Z"),
        ["❄"]=Badge("4CA4E8",line:"M16 8V24 M9 12L23 20 M23 12L9 20 M13.8 9.6L16 11.6L18.2 9.6 M13.8 22.4L16 20.4L18.2 22.4"),
        ["👍"]=Badge("30A46C","M8.5 15H12V24H8.5Z M13.5 15L17 8.5C18.8 8.5 19.6 10 19.1 12L18.5 14H22.6C23.8 14 24.5 15.1 24.1 16.2L22.1 22.6C21.8 23.4 21.1 24 20.2 24H13.5Z"),
        ["👎"]=Badge("E5484D","M8.5 8H12V17H8.5Z M13.5 17L17 23.5C18.8 23.5 19.6 22 19.1 20L18.5 18H22.6C23.8 18 24.5 16.9 24.1 15.8L22.1 9.4C21.8 8.6 21.1 8 20.2 8H13.5Z"),
        ["💬"]=Badge("3E63DD","M9 9.5H23V20H15.5L11 24V20H9Z"),
        ["🔒"]=Badge("687076","M10.5 15H21.5V24H10.5Z","M13 15V12.5C13 8.4 19 8.4 19 12.5V15"),
        ["📎"]=Badge("687076",line:"M20 13L14 19C12.8 20.2 14.6 22 15.8 20.8L21.6 15C24 12.6 20.6 9.2 18.2 11.6L12 17.8C9.6 20.2 13 23.6 15.4 21.2"),
        ["🚀"]=Badge("3E63DD","M16 7C20 9.5 21 14 20 19H12C11 14 12 9.5 16 7Z M12 18.5L9 23L12.6 22Z M20 18.5L23 23L19.4 22Z M14.6 20.5H17.4L16 25Z"),
        ["₽"]=Badge("30A46C",text:"₽"),
        ["👤"]=Badge("6E56CF","M16 8.5A3.8 3.8 0 1 1 15.99 8.5Z M9.5 23.5C9.5 18.6 12.5 16.6 16 16.6C19.5 16.6 22.5 18.6 22.5 23.5Z"),
        ["👥"]=Badge("6E56CF","M12.5 10A3 3 0 1 1 12.49 10Z M7 23C7 19 9.3 17.2 12.5 17.2C15.7 17.2 18 19 18 23Z M20 10.5A2.7 2.7 0 1 1 19.99 10.5Z M19.3 17C22.3 17 25 18.6 25 22.5H19.8C19.8 20.2 19.2 18.3 17.8 17.3C18.3 17.1 18.8 17 19.3 17Z"),
        ["👑"]=Badge("F5A524","M8 21.5L9.5 11L13.5 15L16 9L18.5 15L22.5 11L24 21.5Z"),
        ["↻"]=Badge("12A594",line:"M22.2 12A7 7 0 1 0 23 17 M22.5 7.5V12.3H17.7"),
    };
    static readonly Dictionary<string,SKPath> paths=[];
    static SKPath Path(string data)
    {
        lock(paths)
        {
            if(!paths.TryGetValue(data,out var path))paths[data]=path=SKPath.ParseSvgPathData(data);
            return path;
        }
    }
    static SKColor Hex(string value)=>SKColor.Parse("#"+value);

    internal static bool Known(string value)=>looks.ContainsKey(value);

    // Draws the sticker into rect. Color overrides the main colour, as chosen for this sticker on the map.
    internal static bool Draw(SKCanvas canvas,SKRect rect,string value,string color,SKTypeface face)
    {
        if(!looks.TryGetValue(value,out var look))return false;
        var main=color.Length==7&&SKColor.TryParse(color,out var chosen)?chosen:Hex(look.Fill);
        canvas.Save();canvas.Translate(rect.Left,rect.Top);canvas.Scale(rect.Width/32,rect.Height/32);
        using var paint=new SKPaint{IsAntialias=true,StrokeJoin=SKStrokeJoin.Round,StrokeCap=SKStrokeCap.Round};
        if(look.Part>=0)
        {
            // A white halo keeps the ring readable on any topic colour.
            paint.Style=SKPaintStyle.Fill;paint.Color=SKColors.White;canvas.DrawCircle(16,16,15,paint);
            paint.Style=SKPaintStyle.Stroke;paint.StrokeWidth=2.6f;paint.Color=main;canvas.DrawCircle(16,16,12.4f,paint);
            if(look.Part>0)
            {
                paint.Style=SKPaintStyle.Fill;
                if(look.Part>=1)canvas.DrawCircle(16,16,9.6f,paint);
                else
                {
                    using var wedge=new SKPath();
                    wedge.MoveTo(16,16);wedge.ArcTo(new SKRect(6.4f,6.4f,25.6f,25.6f),-90,360*look.Part,false);wedge.Close();
                    canvas.DrawPath(wedge,paint);
                }
            }
            canvas.Restore();return true;
        }
        var shape=Path(look.Shape);
        paint.Style=SKPaintStyle.Stroke;paint.StrokeWidth=4;paint.Color=SKColors.White;canvas.DrawPath(shape,paint);
        paint.Style=SKPaintStyle.Fill;paint.Color=main;canvas.DrawPath(shape,paint);
        paint.Style=SKPaintStyle.Stroke;paint.StrokeWidth=1.35f;
        paint.Color=look.Rim!=""&&color==""?Hex(look.Rim):new SKColor((byte)(main.Red*.68),(byte)(main.Green*.68),(byte)(main.Blue*.68));
        canvas.DrawPath(shape,paint);
        var ink=Hex(look.Ink);
        if(look.Inner!=""){paint.Style=SKPaintStyle.Fill;paint.Color=ink;canvas.DrawPath(Path(look.Inner),paint);}
        if(look.Line!=""){paint.Style=SKPaintStyle.Stroke;paint.StrokeWidth=2.3f;paint.Color=ink;canvas.DrawPath(Path(look.Line),paint);}
        if(look.Text!="")
        {
            using var text=new SKPaint{IsAntialias=true,Color=ink,Typeface=face,TextSize=18};
            var bounds=new SKRect();text.MeasureText(look.Text,ref bounds);
            canvas.DrawText(look.Text,16-bounds.MidX,16-bounds.MidY,text);
        }
        canvas.Restore();return true;
    }

    // A small picture of the sticker for the library panel, drawn exactly as on the map.
    internal static byte[] Png(string value,string color,int pixels,SKTypeface face)
    {
        using var surface=SKSurface.Create(new SKImageInfo(pixels,pixels,SKColorType.Rgba8888,SKAlphaType.Premul));
        surface.Canvas.Clear(SKColors.Transparent);
        float pad=pixels*.06f;
        if(!Draw(surface.Canvas,new SKRect(pad,pad,pixels-pad,pixels-pad),value,color,face))
        {
            using var text=new SKPaint{IsAntialias=true,Color=new SKColor(80,90,110),Typeface=face,TextSize=pixels*.7f};
            var bounds=new SKRect();text.MeasureText(value,ref bounds);
            surface.Canvas.DrawText(value,pixels/2f-bounds.MidX,pixels/2f-bounds.MidY,text);
        }
        using var image=surface.Snapshot();
        using var data=image.Encode(SKEncodedImageFormat.Png,100);
        return data.ToArray();
    }
}
