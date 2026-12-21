using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using System.Text.Json;

namespace VibeCoder.Client;

public sealed partial class WorkspaceView
{
    // Match the native Windows palette. Shared brushes update open and parked documents together.
    static readonly SolidColorBrush BackgroundColor=new(),Panel=new(),Paper=new(),Raised=new(),Divider=new(),
        Ink=new(),Muted=new(),Accent=new(),Tint=new(),FileMarkFill=new(),Warn=new(),Solid=new(),CodePaper=new(),Red=new(),Keyword=new(),Quoted=new(),Function=new(),Removed=new(),RemovedInk=new();
    static bool dark;
    static int accentIndex;
    static readonly string[] Accents=["#226F66","#21834F","#0785B8","#2966D3","#5654C7","#9245C4","#C1377D","#B14C27"];
    bool wideChat;
    sealed record Appearance(bool Dark=false,int AccentIndex=0,bool Folded=false,double Width=266,string[]? Stars=null,bool WideChat=false);
    void ReadAppearance()
    {
        Appearance? appearance=null;
        try
        {
            var path=Path.Combine(data,"appearance.json");
            if(File.Exists(path))appearance=JsonSerializer.Deserialize<Appearance>(File.ReadAllText(path));
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or JsonException){}
        appearance??=new();
        stars.UnionWith(appearance.Stars??[]);
        collapsed=appearance.Folded;
        wideChat=appearance.WideChat;
        sidebarWidth=Math.Clamp(appearance.Width,218,440);
        accentIndex=Math.Clamp(appearance.AccentIndex,0,Accents.Length-1);
        ApplyPalette(appearance.Dark);
    }
    void SaveAppearance()
    {
        try{File.WriteAllText(Path.Combine(data,"appearance.json"),JsonSerializer.Serialize(new Appearance(dark,accentIndex,collapsed,sidebarWidth,stars.ToArray(),wideChat)));}
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){Notice("Не удалось сохранить оформление.",true);}
    }
    static void ApplyPalette(bool night)
    {
        dark=night;
        if(Application.Current!=null)Application.Current.RequestedThemeVariant=night?ThemeVariant.Dark:ThemeVariant.Light;
        void Set(SolidColorBrush brush,string light,string dim)=>brush.Color=Avalonia.Media.Color.Parse(night?dim:light);
        Set(BackgroundColor,"#F8F9FA","#1C2023");Set(Panel,"#F0F2F4","#181C1F");
        Set(FileMarkFill,"#FFF2CE","#423724");
        Set(Paper,"#FFFFFF","#212529");Set(Raised,"#EFF2F4","#292E33");
        Set(Divider,"#D9DFE4","#34393E");Set(Ink,"#272C31","#E0E4E6");
        Set(Muted,"#666F79","#A4AFB5");Set(Warn,"#94612C","#E0B687");
        Set(CodePaper,"#F3F5F6","#191D20");Set(Red,"#AB4240","#F0968E");
        Set(Keyword,"#7540A7","#CEABF6");Set(Quoted,"#28733D","#91D79A");Set(Function,"#225BA3","#89BFFF");
        Set(Removed,"#FCEAE9","#41292D");Set(RemovedInk,"#A02C27","#FFB1AC");
        var key=Avalonia.Media.Color.Parse(Accents[accentIndex]);
        Avalonia.Media.Color Blend(Avalonia.Media.Color a,Avalonia.Media.Color b,double weight)
        {
            byte Mix(byte x,byte y)=>(byte)Math.Round(x*(1-weight)+y*weight);
            return Avalonia.Media.Color.FromRgb(Mix(a.R,b.R),Mix(a.G,b.G),Mix(a.B,b.B));
        }
        Solid.Color=night?Blend(key,Colors.Black,.07):key;
        Accent.Color=night?Blend(key,Colors.White,.52):Blend(key,Colors.Black,.11);
        Tint.Color=Blend(Paper.Color,night?Accent.Color:key,night?.18:.12);
        if(accentIndex==0)
        {
            Set(Accent,"#196D65","#8BD0C3");Set(Solid,"#226F66","#286F66");Set(Tint,"#E3F1EE","#263F3C");
        }
    }
    void AppearanceMenu()
    {
        void Apply(bool night,int accent)
        {
            accentIndex=accent;ApplyPalette(night);SaveAppearance();CloseChooser();DrawToolbar();DrawShell();DrawTabs();
        }
        var themes=Columns("*,*",Click("Светлая",()=>Apply(false,accentIndex),!dark),Click("Тёмная",()=>Apply(true,accentIndex),dark));
        foreach(Button b in themes.Children)b.HorizontalAlignment=HorizontalAlignment.Stretch;
        var colors=new WrapPanel();
        for(int i=0;i<Accents.Length;i++)
        {
            int pick=i;
            var swatch=Click(new Border{Background=Color(Accents[i]),Width=25,Height=25,CornerRadius=new CornerRadius(14)},()=>Apply(dark,pick));
            swatch.Padding=new Thickness(5);swatch.Margin=new Thickness(2);
            swatch.Background=Brushes.Transparent;swatch.BorderThickness=new Thickness(1);
            swatch.BorderBrush=i==accentIndex?Accent:Brushes.Transparent;
            colors.Children.Add(swatch);
        }
        Choose("Оформление",Stack(themes,Text("Цвет акцента",13,Muted,true),colors));
    }
}
