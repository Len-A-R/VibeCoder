#if WINDOWS
using System.Windows.Threading;
using Shapes=System.Windows.Shapes;
using VisualItem=System.Windows.FrameworkElement;
#else
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Shapes=Avalonia.Controls.Shapes;
using VisualItem=Avalonia.Controls.Control;
#endif

namespace VibeCoder;

internal sealed partial class AnswerMapPane
{
    internal int RelationCenter {get;private set;}=-1;
    // Keep the original canvas mounted: even unsaved folds, manual offsets and camera
    // are untouched when the reader explores a chain and then presses Escape.
    internal void FocusRelations(int start)
    {
        if(Blocked||!Scene.Valid(start))return;
        if(Scene.Linking)Scene.ToggleLink();
        Scene.StopMotion();Scene.PointerGone();
        var revision=Scene.State.Revision;
        var history=new Stack<int>();
        var body=new Grid();
        body.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        body.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});
        body.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        var scroll=new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto};
        SetRow(scroll,1);body.Children.Add(scroll);
        var heading=Label("Связи узла","Ink",true);heading.VerticalAlignment=VerticalAlignment.Center;
        var close=Tool("×","Вернуться к карте · Esc",CloseOverlay);
        var back=Tool("‹","Предыдущий узел схемы",()=>{});
        var exit=Tool("На карте","Перейти к центральному узлу на карте",()=>{
            int id=RelationCenter;CloseOverlay();_=Scene.Reveal(id);
        },true);
        body.Children.Add(Columns((back,0),(heading,1),(exit,0),(close,0)));
        var help=Label("Выберите соседний узел, чтобы посмотреть его связи.   Esc — вернуться к карте.");
        SetRow(help,2);body.Children.Add(help);
        var surface=overlay=new Border{Child=body,Padding=new Thickness(10),Background=color("Paper")};
        SetColumnSpan(surface,2);SetRowSpan(surface,2);Children.Add(surface);
        top.IsEnabled=false;CanvasView.IsEnabled=false;contextItems.IsEnabled=false;
        var incoming=new SolidColorBrush(Color.FromRgb(56,128,209));
        var outgoing=new SolidColorBrush(Color.FromRgb(15,159,131));
        void Render(int node)
        {
            if(revision!=Scene.State.Revision||!Scene.Valid(node)){CloseOverlay();return;}
            RelationCenter=node;back.IsEnabled=history.Count!=0;
            var links=Scene.Neighbors(node).ToArray();
            heading.Text=$"Связи узла   ·   {links.Length} из {Scene.State.Links.Count}";
            var left=links.Where(l=>l.To==node).ToArray();
            var right=links.Where(l=>l.From==node).ToArray();
#if WINDOWS
            double available=ActualWidth;
#else
            double available=Bounds.Width;
#endif
            bool compact=available<740;
            var narrow=new StackPanel{Margin=new Thickness(8)};
            double w=Math.Clamp(available-56,680,1180);
            double cw=w*.215,gap=(w-3*cw-8)/2,cx=(w-cw)/2;
            int rows=Math.Max(1,Math.Max(left.Length,right.Length));
            double height=80+rows*98,cy=40+rows*49,cardHeight=Math.Max(70,rows*15);
            var diagram=new Canvas{Width=w,Height=height,HorizontalAlignment=HorizontalAlignment.Center,
                VerticalAlignment=VerticalAlignment.Center};
            void Put(VisualItem element,double x,double y)
            {
                Canvas.SetLeft(element,x);Canvas.SetTop(element,y);diagram.Children.Add(element);
            }
            void Card(int id,double x,double y,bool center,string verb="")
            {
                var name=Scene.Map.Nodes[id].Title;
                var b=Tool("",center?name:"Показать связи · "+name,()=>{
                    if(center)return;
                    history.Push(node);Render(id);
                },center);
                var title=Label(name.Short(84),center?"Brand":"Ink",true);
                title.TextAlignment=TextAlignment.Center;
                if(!compact){title.Width=cw-30;title.MaxHeight=58;}
                b.Content=title;b.Margin=new Thickness(0);b.Padding=new Thickness(1);
                b.HorizontalContentAlignment=HorizontalAlignment.Center;
                if(center)b.IsHitTestVisible=false;
                var tile=new Border{Background=color(center?"Tint":"Rail"),Child=b,BorderBrush=color(center?"Brand":"Edge"),
                    BorderThickness=new Thickness(center?2:1),CornerRadius=new CornerRadius(10)};
                if(compact)
                {
                    if(verb!="")narrow.Children.Add(Label(verb,"Brand"));
                    tile.Margin=new Thickness(0,2,0,6);narrow.Children.Add(tile);
                }
                else
                {
                    tile.Width=cw;tile.Height=center?cardHeight:70;
                    Put(tile,x,y-tile.Height/2);
                }
            }
            Card(node,cx,cy,true);
            foreach(bool isLeft in new[]{true,false})
            {
                var group=isLeft?left:right;
                var brush=isLeft?incoming:outgoing;
                var section=Label((isLeft?"Входящие":"Исходящие")+" · "+group.Length,"Ink",true);
                section.Foreground=brush;
                double x=isLeft?4:w-4-cw;
                if(compact)narrow.Children.Add(section);
                else {section.Width=cw;section.TextAlignment=TextAlignment.Center;Put(section,x,5);}
                for(int i=0;i<group.Length;i++)
                {
                    var link=group[i];int other=isLeft?link.From:link.To;
                    double delta=i-(group.Length-1)/2d;
                    double y=cy+delta*98,portY=cy+delta*Math.Min(32,(cardHeight-24)/group.Length);
                    string verb=link.Label==""?"Связь":link.Label;
                    Card(other,x,y,false,(isLeft?"←  ":"→  ")+verb);
                    if(compact)continue;
                    double a=isLeft?x+cw:cx+cw,b=a+gap,sy=isLeft?y:portY,ey=isLeft?portY:y;
                    double bend=isLeft?b-gap*.25:a+gap*.25;
                    var curve=FormattableString.Invariant($"M{a},{sy} C{bend},{sy} {bend},{ey} {b},{ey}");
                    Put(new Shapes.Path{Data=Geometry.Parse(curve),Stroke=brush,StrokeThickness=2,IsHitTestVisible=false},0,0);
                    Put(new Shapes.Ellipse{Width=8,Height=8,Fill=brush},a-4,sy-4);
                    Put(new Shapes.Path{Data=Geometry.Parse("M0 0L10 5L0 10Z"),Fill=brush},b-10,ey-5);
                    double labelWidth=Math.Min(gap-32,Math.Max(60,verb.Length*7.7+20));
                    var caption=Label(verb.Short(Math.Max(5,(int)((labelWidth-12)/7))),"Ink",true);
                    caption.TextAlignment=TextAlignment.Center;caption.TextWrapping=TextWrapping.NoWrap;
                    var label=new Border{Child=caption,Width=labelWidth,Height=28,CornerRadius=new CornerRadius(7),
                        Background=color("Paper"),BorderBrush=brush,BorderThickness=new Thickness(1)};
#if WINDOWS
                    label.ToolTip=Scene.DescribeLink(link);
#else
                    ToolTip.SetTip(label,Scene.DescribeLink(link));
#endif
                    Put(label,a+gap/2-labelWidth/2,y-14);
                }
            }
            if(!compact)
            {
                var selected=Label("Выбранный узел","Muted",true);
                selected.Width=cw;selected.TextAlignment=TextAlignment.Center;Put(selected,cx,5);
            }
            VisualItem page=compact?narrow:diagram;
            scroll.Content=page;close.Focus();
#if WINDOWS
            scroll.ScrollToTop();
#else
            scroll.Offset=default;
#endif
            if(!Scene.Options.Animate)return;
            var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(16)};
            var began=Environment.TickCount64;page.Opacity=.3;
            timer.Tick+=(_,_)=>{
                page.Opacity=Math.Min(1,.3+(Environment.TickCount64-began)/190d);
                if(page.Opacity>=1||overlay!=surface||scroll.Content!=page)timer.Stop();
            };
            timer.Start();
        }
        back.Click+=(_,_)=>{if(history.TryPop(out int id))Render(id);};
        Render(start);
    }
}
