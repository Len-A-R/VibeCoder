#if WINDOWS
using System.Windows.Automation;
using System.Windows.Input;
using Element=System.Windows.FrameworkElement;
using Picture=System.Windows.Controls.Image;
#else
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Element=Avalonia.Controls.Control;
using Picture=Avalonia.Controls.Image;
#endif

namespace VibeCoder;

// The sticker library opens next to the topic, like a picker in a drawing app: every click changes the map at once,
// Esc or a click outside closes it, Ctrl+Z undoes. Stickers of one group replace each other.
internal sealed partial class AnswerMapPane
{
    static readonly List<StickerKind> recentStickers=[];
    static readonly StickerKind[] favouriteStickers=[..new[]{"★","✓","!","⚑","①"}.Select(v=>MapStickers.All.First(k=>k.Value==v))];
    static readonly Dictionary<(string,string),object> stickerPictures=[];
    internal static IReadOnlyList<StickerKind> QuickStickers=>recentStickers.Count>0?recentStickers:favouriteStickers;
    static readonly string[] stickerTones=["","#E5484D","#F76B15","#FFB224","#30A46C","#12A594","#3E63DD","#8E4EC6","#D6409F","#687076"];
    static readonly (string Glyph,string Name)[] stickerSides=[("↑","Над текстом"),("→","Справа от текста"),("↓","Под текстом"),("←","Слева от текста")];

    static Picture StickerPicture(string value,string tone,double size)
    {
        if(!stickerPictures.TryGetValue((value,tone),out var source))
        {
            var png=AnswerMapScene.StickerPicture(value,tone,72);
#if WINDOWS
            var bitmap=new System.Windows.Media.Imaging.BitmapImage();
            bitmap.BeginInit();bitmap.CacheOption=System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
            bitmap.StreamSource=new MemoryStream(png);bitmap.EndInit();bitmap.Freeze();
            source=bitmap;
#else
            source=new Avalonia.Media.Imaging.Bitmap(new MemoryStream(png));
#endif
            if(stickerPictures.Count>400)stickerPictures.Clear();
            stickerPictures[(value,tone)]=source;
        }
#if WINDOWS
        return new Picture{Source=(System.Windows.Media.ImageSource)source,Width=size,Height=size};
#else
        return new Picture{Source=(Avalonia.Media.IImage)source,Width=size,Height=size};
#endif
    }

    static void RememberSticker(StickerKind kind)
    {
        recentStickers.RemoveAll(k=>k==kind);
        recentStickers.Insert(0,kind);
        if(recentStickers.Count>8)recentStickers.RemoveAt(8);
    }

    bool HasSticker(int node,StickerKind kind)=>MapCard.Objects(Data(node)).Any(o=>MapStickers.Same(o,kind));

    // Puts the sticker on every topic of the selection, or takes it off when all of them already have it.
    internal async Task ToggleSticker(int[] ids,StickerKind kind)
    {
        if(!Scene.Writable||ids.Length==0||Scene.Saving)return;
        bool all=ids.All(n=>HasSticker(n,kind));
        await Scene.Edit(new("metadata",Target:all?4:3,Selection:ids,
            Style:new(Details:new(Art:[new MapArt("sticker",kind.Value,MapStickers.Medium,0,kind.Color)]))));
        if(!all&&Scene.Error=="")RememberSticker(kind);
    }

    internal void StickerPanel(int focus=-1)
    {
        if(Blocked||!Scene.Writable||!Scene.HasTopic)return;
        if(Scene.Linking)Scene.ToggleLink();
        int node=Scene.Selected;
        var ids=Scene.Selection;
        int current=focus;
        bool busy=false;
        var body=new StackPanel();
        var error=Label("","Error");
        var search=Input("Поиск стикера","",40);
#if !WINDOWS
        search.Watermark="Поиск: «срок», «риск», «готово»…";
#endif
        var head=new Grid();
        head.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
        head.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        var title=Label(ids.Length>1?"Стикеры · узлов "+ids.Length:"Стикеры","Ink",true);title.FontSize=15;title.VerticalAlignment=VerticalAlignment.Center;
        head.Children.Add(title);
        var close=Tool("×","Закрыть стикеры",CloseOverlay);SetColumn(close,1);head.Children.Add(close);
        var layout=new Grid();
        layout.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        layout.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        layout.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});
        layout.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        layout.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        layout.Children.Add(head);
#if WINDOWS
        var searchBox=new Grid();searchBox.Children.Add(search);
        var hint=Label("Поиск: «срок», «риск», «готово»…");hint.Margin=new Thickness(10,7,10,0);hint.IsHitTestVisible=false;
        searchBox.Children.Add(hint);
        search.TextChanged+=(_,_)=>hint.Visibility=search.Text==""?Visibility.Visible:Visibility.Collapsed;
#else
        var searchBox=search;
#endif
        SetRow(searchBox,1);layout.Children.Add(searchBox);
        var scroll=new ScrollViewer{Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
        SetRow(scroll,2);layout.Children.Add(scroll);
        // Colour, size and place stay in sight under the scrolling library.
        var tools=new StackPanel();
        SetRow(tools,3);layout.Children.Add(tools);
        SetRow(error,4);layout.Children.Add(error);
        var card=new Border{Background=color("Paper"),Padding=new Thickness(10,6,8,8),BorderBrush=color("Edge"),
            BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(12),Child=layout};
        AutomationProperties.SetName(card,"Стикеры");
        var layer=new Canvas{Background=Brushes.Transparent,ClipToBounds=true};
        layer.Children.Add(card);overlay=new Border{Child=layer};SetRow(overlay,1);Children.Add(overlay);

        // The sticker whose colour, size and place the lower part changes: the chosen one, else the last one of a single topic.
        int Current()
        {
            if(ids.Length!=1)return -1;
            var objects=MapCard.Objects(Data(node));
            if((uint)current<objects.Length&&objects[current].Kind=="sticker")return current;
            return Array.FindLastIndex(objects,o=>o.Kind=="sticker");
        }
        async Task Change(Func<Task> edit)
        {
            if(busy||Scene.Saving)return;
            busy=true;error.Text="";
            try{await edit();}
            catch(IOException ex){error.Text=ex.Message.Short(160);}
            finally{busy=false;}
            if(Scene.Error!="")error.Text=Scene.Error;
            if(overlay?.Child==layer)Render();
        }
        Button Item(StickerKind kind)
        {
            bool on=ids.All(n=>HasSticker(n,kind));
            var button=Tool("",kind.Label+(on?" · снять":""),()=>_=Change(async ()=>{
                await ToggleSticker(ids,kind);
                if(ids.Length==1&&Scene.Error=="")current=Array.FindIndex(MapCard.Objects(Data(node)),o=>MapStickers.Same(o,kind));
            }),on);
            button.Content=StickerPicture(kind.Value,kind.Color,26);
            button.Width=button.Height=38;button.Padding=new Thickness(3);
            return button;
        }
        Element Section(string caption,IEnumerable<StickerKind> items)
        {
            var group=new StackPanel{Margin=new Thickness(0,2,0,4)};
            group.Children.Add(Label(caption,"Muted",true));
            var row=new WrapPanel();
            foreach(var kind in items)row.Children.Add(Item(kind));
            group.Children.Add(row);
            return group;
        }
        WrapPanel Choices(string caption,Element[] buttons)
        {
            var row=new WrapPanel{Margin=new Thickness(0,1,0,1)};
            var name=Label(caption);name.Width=56;name.VerticalAlignment=VerticalAlignment.Center;
            row.Children.Add(name);
            foreach(var b in buttons)row.Children.Add(b);
            return row;
        }
        void Settings()
        {
            tools.Children.Clear();
            tools.Children.Add(new Border{Height=1,Background=color("Edge"),Margin=new Thickness(0,6,0,6)});
            int index=Current();
            if(index<0)
            {
                if(ids.Length>1)tools.Children.Add(Label("Стикер ставится всем выделенным узлам. Повторный щелчок снимает его у всех."));
                else tools.Children.Add(Label("Стикеры из одной группы заменяют друг друга: приоритет 2 заменит приоритет 1."));
            }
            else
            {
                var art=MapCard.Objects(Data(node))[index];
                tools.Children.Add(Label("Выбранный стикер","Muted",true));
                var tones=stickerTones.Select(tone=>{
                    var b=Tool("",tone==""?"Цвет стикера по умолчанию":"Цвет стикера "+tone,()=>_=Change(async ()=>{
                        var data=Data(node);var objects=MapCard.Objects(data);
                        if((uint)index>=objects.Length)return;
                        objects[index]=objects[index] with{Color=tone};
                        await Scene.Edit(new("metadata",node,Style:new(Details:MapCard.WithObjects(data,objects)),Item:index+1));
                    }),art.Color==tone);
                    b.Width=b.Height=28;b.Padding=new Thickness(2);
                    b.Content=tone==""?StickerPicture(art.Value,"",20):new Border{Width=20,Height=20,CornerRadius=new CornerRadius(10),Background=Solid(tone)};
                    return (Element)b;
                }).ToArray();
                tools.Children.Add(Choices("Цвет",tones));
                var sizes=MapStickers.Sizes.Select((size,i)=>{
                    string name=new[]{"S","M","L","XL"}[i];
                    bool on=Math.Abs(art.Size-size)==MapStickers.Sizes.Min(s=>Math.Abs(art.Size-s));
                    var b=Tool(name,"Размер "+name+" · "+size,()=>_=Change(()=>Scene.Edit(new("place-art",node,node,X:size,Y:art.Side,Item:index))),on);
                    b.MinWidth=38;return (Element)b;
                }).ToArray();
                tools.Children.Add(Choices("Размер",sizes));
                var sides=stickerSides.Select((side,i)=>(Element)Tool(side.Glyph,side.Name,
                    ()=>_=Change(()=>Scene.Edit(new("place-art",node,node,X:art.Size,Y:i,Item:index))),art.Side==i)).ToArray();
                tools.Children.Add(Choices("Место",sides));
                var remove=Tool("Убрать этот стикер","Убрать выбранный стикер",()=>_=Change(async ()=>{
                    await Scene.Edit(new("remove-art",node,Item:index));current=-1;
                }));
                remove.HorizontalAlignment=HorizontalAlignment.Right;tools.Children.Add(remove);
            }
            if(ids.Length>1&&ids.Any(n=>MapCard.Objects(Data(n)).Any(o=>o.Kind=="sticker")))
            {
                var clear=Tool("Убрать все стикеры","Убрать все стикеры у выделенных узлов",()=>_=Change(()=>Scene.Edit(new("metadata",Target:4,Selection:ids,
                    Style:new(Details:new(Art:[new MapArt("sticker","",MapStickers.Medium)]))))));
                clear.HorizontalAlignment=HorizontalAlignment.Right;tools.Children.Add(clear);
            }
        }
        void Render()
        {
            body.Children.Clear();
            string query=search.Text?.Trim()??"";
            bool Match(StickerKind k)=>query==""||k.Label.Contains(query,StringComparison.CurrentCultureIgnoreCase)||k.Value==query;
            if(query==""&&recentStickers.Count>0)body.Children.Add(Section("Недавние",recentStickers));
            int shown=0;
            foreach(var (caption,items) in MapStickers.Sections)
            {
                var found=items.Where(Match).ToArray();
                if(found.Length==0)continue;
                shown+=found.Length;body.Children.Add(Section(caption,found));
            }
            if(shown==0)body.Children.Add(Label("Ничего не найдено. Попробуйте «срок», «готово» или «приоритет»."));
            Settings();
            Place();
        }
        void Place()
        {
            if(Scene.Map.Nodes.Count<=node)return;
            var box=Scene.Box(node);
            var below=Scene.Screen(new(box.MidX,box.Bottom));
            var above=Scene.Screen(new(box.MidX,box.Top));
            double width=Math.Clamp(Scene.ViewWidth-16,240,404);
            double height=Math.Max(160,Math.Min(600,Scene.ViewHeight-12));
            card.Width=width;card.MaxHeight=height;
            card.Measure(new Size(width,height));
            double actual=Math.Min(height,card.DesiredSize.Height);
            double x=below.X-width/2,y;
            if(below.Y+10+actual<=Scene.ViewHeight-5)y=below.Y+10;
            else if(above.Y-10-actual>=5)y=above.Y-actual-10;
            else
            {
                // No room above or below: open beside the topic so it stays visible.
                var right=Scene.Screen(new(box.Right,box.MidY));
                var left=Scene.Screen(new(box.Left,box.MidY));
                y=right.Y-actual/2;
                if(right.X+10+width<=Scene.ViewWidth-6)x=right.X+10;
                else if(left.X-10-width>=6)x=left.X-width-10;
                else y=Scene.ViewHeight-below.Y>above.Y?below.Y+10:above.Y-actual-10;
            }
            Canvas.SetTop(card,Math.Max(5,Math.Min(Scene.ViewHeight-actual-5,y)));
            Canvas.SetLeft(card,Math.Clamp(x,6,Math.Max(6,Scene.ViewWidth-width-6)));
        }
        search.TextChanged+=(_,_)=>Render();
        layer.SizeChanged+=(_,_)=>{if(overlay?.Child==layer)Place();};
#if WINDOWS
        layer.MouseLeftButtonDown+=(_,e)=>{if(e.OriginalSource==layer)CloseOverlay();};
        card.KeyDown+=(_,e)=>{
            if(e.Source is TextBox||!Keyboard.Modifiers.HasFlag(ModifierKeys.Control))return;
            bool shift=Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
#else
        layer.PointerPressed+=(_,e)=>{if(e.Source==layer)CloseOverlay();};
        card.KeyDown+=(_,e)=>{
            if(e.Source is TextBox||(e.KeyModifiers&(KeyModifiers.Control|KeyModifiers.Meta))==0)return;
            bool shift=e.KeyModifiers.HasFlag(KeyModifiers.Shift);
#endif
            if(e.Key==Key.Z){e.Handled=true;_=Change(()=>shift?Scene.Redo():Scene.Undo());}
            else if(e.Key==Key.Y){e.Handled=true;_=Change(Scene.Redo);}
        };
        Render();
        search.Focus();
    }
}
