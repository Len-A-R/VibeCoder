#if WINDOWS
using Shapes=System.Windows.Shapes;
#else
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Shapes=Avalonia.Controls.Shapes;
#endif

namespace VibeCoder;

internal sealed partial class AnswerMapPane
{
    internal static readonly (string Key,string Title,string Path)[] Structures=[
        ("mind","Интеллект-карта","M0 5H17Q21 5 24 16H37M0 27H17Q21 27 24 16M38 11H58V21H38Z M58 16H69Q72 5 77 5H96M69 16Q72 27 77 27H96"),
        ("two-sided","Двустороннее дерево","M35 0H61V7H35Z M48 7V33M18 17H78M18 30H78M0 13H18V21H0Z M78 13H96V21H78Z M0 26H18V34H0Z M78 26H96V34H78Z"),
        ("timeline","Хронология","M0 17H96L91 12M96 17L91 22M17 17V1M5 1H29M46 17V33M34 33H58M74 17V1M62 1H86"),
        ("fishbone","Исикава","M0 11L8 17L0 23M8 17H76M76 12H96V22H76Z M20 1L32 17L20 33M49 1L61 17L49 33M11 9H26M11 25H26M40 9H55M40 25H55"),
        ("table","Древовидная таблица","M0 0H96V34H0Z M30 0V34M62 0V34M30 17H96M62 8H96M62 26H96 M7 17H22 M37 9H55 M37 25H55"),
        ("grid","Сетка","M35 0H61V6H35Z M0 13H27V34H0Z M34 13H61V34H34Z M68 13H95V34H68Z M6 20H21M6 27H21M40 20H55M40 27H55M74 20H89M74 27H89"),
        ("tree","Слева направо","M0 12H24V22H0Z M24 17H33Q37 17 37 10T42 3H63 M33 17Q37 17 37 24T42 31H63 M63 3H71V11H95 M71 3H95 M63 31H71V23H95M71 31H95"),
        ("vertical","Сверху вниз","M36 0H60V7H36Z M48 7V16M12 16H84M12 16V26M48 16V26M84 16V26 M0 26H24V34H0Z M36 26H60V34H36Z M72 26H96V34H72Z"),
        ("outline","Список","M0 1H50M6 1V29H71M6 10H71M20 10V20H95M32 29V36H95"),
        ("auto","Авто","M0 9V0H12M0 25V34H12M84 0H96V9M84 34H96V25M14 13H34V21H14Z M34 17H47V8H79M47 17V26H79")
    ];
    Border? inspector;
    bool inspectorStyle;
    string? inspectorKey;
    void HideView()
    {
        if(inspector==null)return;
        Children.Remove(inspector);inspector=null;inspectorKey=null;
        viewButton.Background=Brushes.Transparent;
    }
    void ShowView()
    {
        if(Blocked)return;
        if(inspector!=null){HideView();CanvasView.Focus();return;}
#if WINDOWS
        bool dock=ActualWidth>=800;
#else
        bool dock=Bounds.Width>=800;
#endif
        inspectorStyle=false;
        if(!dock)
        {
            HideView();
            var fields=Sheet("Вид карты");
            AddGallery(fields,true);
            return;
        }
        if(inspector==null)
        {
            inspector=new Border{Width=274,BorderBrush=color("Edge"),BorderThickness=new Thickness(1,0,0,0),
                Background=color("Paper"),Padding=new Thickness(9,8,7,5)};
            SetRowSpan(inspector,3);SetColumn(inspector,1);Children.Add(inspector);
        }
        viewButton.Background=color("Tint");UpdateInspector(true);
    }

    void UpdateInspector(bool force=false)
    {
        if(inspector==null)return;
        var key=$"{Scene.State.Arrangement}-{Scene.Overview}-{inspectorStyle}"+
            (inspectorStyle?$"-{Scene.SelectionVersion}-{Scene.State.Revision}":"");
        if(!force&&inspectorKey==key)return;
        inspectorKey=key;
        var fields=new StackPanel();
        var header=new WrapPanel();
        header.Children.Add(Tool("Карта","Виды карты",()=>{inspectorStyle=false;UpdateInspector();},!inspectorStyle));
        if(Scene.Writable)header.Children.Add(Tool("Стиль","Стиль выделения",()=>{inspectorStyle=true;UpdateInspector();},inspectorStyle));
        header.Children.Add(Tool("×","Скрыть панель карты",HideView));
        fields.Children.Add(header);
        if(inspectorStyle)
        {
            fields.Children.Add(Label("Выделено · "+Scene.SelectionCount,"Ink",true));
            fields.Children.Add(Label("Цвет узлов"));
            var choices=new WrapPanel();
            for(int i=0;i<AnswerMapScene.Colors.Length;i++)
            {
                int index=i;
                var b=Tool(i==0?"Авто":"●",AnswerMapScene.Colors[i],()=>{
                    if(!Blocked)_=Scene.Edit(new("color-set",Target:index,Selection:Scene.Selection));
                },Scene.Selection.All(id=>(Scene.State.Styles.GetValueOrDefault(id)?.Color??0)==i));
                if(i!=0)
                {
                    var c=AnswerMapScene.customLight[i-1];
                    b.Foreground=new SolidColorBrush(Color.FromRgb(c.Red,c.Green,c.Blue));b.FontSize=19;
                }
                choices.Children.Add(b);
            }
            fields.Children.Add(choices);
            fields.Children.Add(Tool("Объединить в область","Задать общую область",GroupSheet,true));
            if(Scene.SelectionCount==1)fields.Children.Add(Tool("Свойства узла","Оформление и комментарий",()=>NodeEditor(false)));
            fields.Children.Add(Label("Ctrl + клик добавляет узел к выделению. Shift + перетаскивание выделяет рамкой."));
        }
        else AddGallery(fields,false);
        inspector.Child=new ScrollViewer{Content=fields,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
    }

    void AddGallery(StackPanel form,bool compact)
    {
        if(Scene.Writable)
        {
            form.Children.Add(Label("Расположение веток","Ink",true));
            var choices=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Center,MaxWidth=246};
            foreach(var (mode,title,path) in Structures)
            {
                var active=Scene.State.Arrangement==mode;
                var caption=Label(title,active?"Brand":"Ink",active);
                caption.TextAlignment=TextAlignment.Center;
                caption.FontSize=11.5;caption.Margin=new Thickness(1,6,1,1);
                var children=new StackPanel();
                children.Children.Add(new Shapes.Path{Data=Geometry.Parse(path),Width=81,Height=29,Stretch=Stretch.Uniform,
                    Stroke=color(active?"Brand":"Muted"),StrokeThickness=1.45,HorizontalAlignment=HorizontalAlignment.Center});
                children.Children.Add(caption);
                var item=Tool("",title,()=>_=SelectStructure(mode,compact),active);
                item.Padding=new Thickness(4);item.Content=children;item.Width=116;item.Height=78;item.Margin=new Thickness(2);
                item.BorderThickness=new Thickness(1);item.BorderBrush=color(active?"Brand":"Edge");
                choices.Children.Add(item);
            }
            form.Children.Add(choices);
            form.Children.Add(Label("Смена вида сбросит ручные смещения. Их можно вернуть отменой."));
        }
        var mini=Tool(Scene.Overview?"Скрыть мини-карту":"Показать мини-карту","Мини-карта",()=>{
            Scene.ToggleOverview();if(compact)CloseOverlay();
        },true);
        form.Children.Add(mini);
    }

    async Task SelectStructure(string mode,bool compact)
    {
        if(editorBusy||Scene.Saving||reviewing||naming)return;
        await Scene.Edit(new("arrange",Label:mode));
        if(compact)CloseOverlay();
        CanvasView.Focus();
    }
}
