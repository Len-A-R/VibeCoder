namespace VibeCoder;

internal static class IconFactory
{
    internal static System.Windows.Shapes.Path Create(string glyph,double size=15,string color="Muted")
    {
        string data=glyph switch
        {
            "\uE710"=>"M12 3 V21 M3 12 H21",
            "\uE70D"=>"M5 8 L12 15 L19 8",
            "\uEDA2"=>"M3 5 H21 V16 H3 Z M6 20 H18 M7 11 H8 M15 11 H16",
            "\uE72B"=>"M21 12 H4 M10 5 L3 12 L10 19",
            "\uE72A"=>"M3 12 H21 M14 5 L21 12 L14 19",
            "\uE74A"=>"M12 21 V3 M5 10 L12 3 L19 10",
            "\uE70F"=>"M4 20 L7 14 L18 3 L21 6 L10 17 Z M16 5 L19 8",
            "\uE721"=>"M3 5 H21 L14 12 V20 L10 17 V12 Z",
            "\uE72C"=>"M20 7 V12 H15 M20 12 A8 8 0 1 1 18 6",
            "\uE890"=>"M2 12 Q12 2 22 12 Q12 22 2 12 Z M12 8 A4 4 0 1 0 12 16 A4 4 0 1 0 12 8 Z",
            "\uE8C8"=>"M8 8 H20 V21 H8 Z M4 16 V3 H16 M4 16 H8",
            "\uE8DE"=>"M3 12 H21 M14 5 L21 12 L14 19",
            "\uE8AC"=>"M4 20 L7 14 L18 3 L21 6 L10 17 Z M16 5 L19 8",
            "\uE8F4"=>"M2 7 H9 L11 9 H22 V21 H2 Z M12 12 V18 M9 15 H15",
            "\uE7C3"=>"M5 2 H14 L20 8 V22 H5 Z M14 2 V8 H20 M12 11 V17 M9 14 H15",
            "\uE74D"=>"M4 6 H20 M9 6 V3 H15 V6 M6 6 L7 22 H17 L18 6 M10 10 V18 M14 10 V18",
            "\uE968"=>"M12 2 A10 10 0 1 0 12 22 A10 10 0 1 0 12 2 M2 12 H22 M12 2 C7 7 7 17 12 22 C17 17 17 7 12 2",
            "\uE8A6"=>"M3 8 H19 M14 3 L19 8 L14 13 M21 16 H5 M10 11 L5 16 L10 21",
            "\uE7B8"=>"M3 7 L12 2 L21 7 V17 L12 22 L3 17 Z M3 7 L12 12 L21 7 M12 12 V22",
            "\uE896"=>"M3 8 H21 V21 H3 Z M12 2 V15 M8 11 L12 15 L16 11",
            "\uE8B1"=>"M8 3 V21 M16 3 V21 M3 8 H8 M16 16 H21 M3 16 H8 M16 8 H21",
            "\uE8FD"=>"M4 6 H20 M4 12 H20 M4 18 H20 M2 6 H2.01 M2 12 H2.01 M2 18 H2.01",
            "up"=>"M12 21 V3 M5 10 L12 3 L19 10",
            "folder"=>"M2 6 H9 L11 8 H22 V21 H2 Z M2 11 H22",
            "image"=>"M3 5 H21 V19 H3 Z M5 17 L10 11 L14 16 L17 13 L21 17 M16 8 H17",
            "pdf"=>"M5 2 H14 L20 8 V22 H5 Z M14 2 V8 H20 M7 17 Q12 16 11 9 Q11 14 17 16",
            "audio"=>"M9 18 V6 L20 3 V15 M9 19 A3 3 0 1 1 3 19 A3 3 0 1 1 9 19 M20 16 A3 3 0 1 1 14 16 A3 3 0 1 1 20 16",
            "video"=>"M3 5 H16 V19 H3 Z M16 10 L22 6 V18 L16 14 Z",
            "code"=>"M7 6 L2 12 L7 18 M17 6 L22 12 L17 18 M14 3 L10 21",
            _=>"M5 2 H14 L20 8 V22 H5 Z M14 2 V8 H20"
        };
        var icon=new System.Windows.Shapes.Path{Data=Geometry.Parse(data),Width=size,Height=size,Stretch=Stretch.Uniform,
            StrokeThickness=1.45,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,
            StrokeLineJoin=PenLineJoin.Round,SnapsToDevicePixels=false};
        icon.SetResourceReference(System.Windows.Shapes.Path.StrokeProperty,color);
        return icon;
    }

    internal static System.Windows.Shapes.Path File(FileRow row)
    {
        if(row.Up)return Create("up",15);
        if(row.Directory)return Create("folder",15,"Warning");
        string glyph=Results.Format(row.Name) switch
        {
            "png" or "jpg" or "bmp" or "tiff" or "webp" or "gif" or "svg"=>"image",
            "pdf"=>"pdf","mp3" or "wav" or "ogg"=>"audio","mp4" or "webm" or "mov"=>"video",
            "html" or "javascript" or "css" or "markdown" or "mermaid"=>"code",_=>"file"
        };
        if(glyph=="file"&&row.Extension is "cs" or "sql" or "pas" or "json" or "xml" or "xaml" or "csproj" or "props" or "ps1" or "py" or "ts" or "tsx" or "cshtml")glyph="code";
        return Create(glyph,15,"Brand");
    }
}
