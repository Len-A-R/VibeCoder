using System.Globalization;

namespace VibeCoder;

internal record ThemeAccent(SolidColorBrush Brand,SolidColorBrush Accent,SolidColorBrush Tint)
{
    internal const string Default=Platform.DefaultAccent;
    internal static readonly (string Hex,string Name)[] Presets=
    [
        (Default,"Бирюзовый"),("#21834F","Зелёный"),("#0785B8","Голубой"),
        ("#2966D3","Синий"),("#5654C7","Индиго"),("#9245C4","Фиолетовый"),
        ("#C1377D","Розовый"),("#D24642","Красный"),("#CA661C","Оранжевый")
    ];

    internal static Color? Pick(Color initial)
    {
        using var picker=new System.Windows.Forms.ColorDialog
        {
            FullOpen=true,Color=System.Drawing.Color.FromArgb(initial.R,initial.G,initial.B)
        };
        return picker.ShowDialog()==System.Windows.Forms.DialogResult.OK
            ?Color.FromRgb(picker.Color.R,picker.Color.G,picker.Color.B):null;
    }

    internal static Color Parse(string? hex)
    {
        if(hex is {Length:7}&&hex[0]=='#'&&uint.TryParse(hex.AsSpan(1),NumberStyles.AllowHexSpecifier,CultureInfo.InvariantCulture,out var rgb))
            return Color.FromRgb((byte)(rgb>>16),(byte)(rgb>>8),(byte)rgb);
        return (Color)ColorConverter.ConvertFromString(Default);
    }

    internal static double Luminance(Color c)=>.2126*c.ScR+.7152*c.ScG+.0722*c.ScB;

    static Color Mix(Color a,Color b,double t)
    {
        byte Blend(byte x,byte y)=>(byte)Math.Round(x+(y-x)*t);
        return Color.FromRgb(Blend(a.R,b.R),Blend(a.G,b.G),Blend(a.B,b.B));
    }

    // Only adjust shades that would lose contrast against the text or background.
    static Color Tone(Color color,double min,double max)
    {
        double light=Luminance(color);
        if(light>=min&&light<=max)return color;
        var end=light<min?Colors.White:Colors.Black;
        double low=0,high=1;
        for(int i=0;i<9;i++)
        {
            double mid=(low+high)/2;
            var value=Luminance(Mix(color,end,mid));
            if(light<min?value<min:value>max)low=mid;
            else high=mid;
        }
        return Mix(color,end,high);
    }

    internal static ThemeAccent Create(Color color,bool dark)
    {
        static SolidColorBrush Brush(Color c)
        {
            var brush=new SolidColorBrush(c);brush.Freeze();return brush;
        }
        if(color==Parse(Default))
            return dark?new(Brush(Parse("#8BD0C3")),Brush(Parse("#286F66")),Brush(Parse("#263F3C")))
                       :new(Brush(Parse("#196D65")),Brush(color),Brush(Parse("#E3F1EE")));

        var brand=dark?Tone(color,.48,1):Tone(color,0,.13);
        var accent=Tone(color,dark ? .105 : 0,.17);
        var tint=dark?Mix(Parse("#212529"),brand,.17):Mix(Colors.White,brand,.11);
        return new(Brush(brand),Brush(accent),Brush(tint));
    }

    internal void Apply(ResourceDictionary resources)
    {
        resources["Brand"]=Brand;
        resources["Accent"]=Accent;
        resources["Tint"]=Tint;
    }
}
