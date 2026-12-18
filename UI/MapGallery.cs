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
    int inspectorTab;
    string? inspectorKey;
    void HideView()
    {
        if(inspector==null)return;
        Children.Remove(inspector);inspector=null;inspectorKey=null;lastTarget=null;currentScroll=null;
        viewButton.Background=Brushes.Transparent;
    }
    void ShowView()
    {
        if(Blocked)return;
        if(inspector!=null){HideView();CanvasView.Focus();return;}
        OpenInspector(DefaultTab());
    }
    void OpenInspector(int tab)
    {
        if(Blocked)return;
        inspectorTab=tab;
        if(inspector==null)
        {
            inspector=new Border{BorderBrush=color("Edge"),BorderThickness=new Thickness(1,0,0,0),
                Background=color("Paper"),Padding=new Thickness(8,7,6,6),HorizontalAlignment=HorizontalAlignment.Right};
            SetRowSpan(inspector,2);Children.Add(inspector);
        }
        PlaceInspector();
        viewButton.Background=color("Tint");UpdateInspector(true);
    }
    bool floatingInspector;
    void PlaceInspector()
    {
        if(inspector==null)return;
#if WINDOWS
        double width=ActualWidth;
#else
        double width=Bounds.Width;
#endif
        floatingInspector=width<780;
        inspector.Width=Math.Min(322,Math.Max(width-16,235));
        SetColumn(inspector,floatingInspector?0:1);
    }
    StackPanel? propertyForm;
    StackPanel PropertyForm(string name)
    {
        propertyForm=new StackPanel();
        OpenInspector(2);
        var form=propertyForm!;
        propertyForm=null;
        form.Children.Add(Label(name,"Ink",true));
        return form;
    }

    string? lastTarget;
    int lastTab;
    ScrollViewer? currentScroll;
    int DefaultTab()=>Scene.Empty?0:Scene.SelectedArt!=null||!Scene.Writable?2:1;
    void UpdateInspector(bool force=false)
    {
        if(inspector==null)return;
        var target=Scene.InspectorTarget;
        bool switched=lastTarget!=target;
        if(!force&&switched&&(inspectorTab!=2||Scene.Empty||target=="art"||lastTarget=="art"))inspectorTab=DefaultTab();
        if(Scene.Empty&&propertyForm==null)inspectorTab=0;
        var key=$"{Scene.State.Arrangement}-{Scene.Overview}-{inspectorTab}-{target}-{Scene.SelectionVersion}-{Scene.State.Revision}";
        if(!force&&inspectorKey==key)return;
        var previous=switched||lastTab!=inspectorTab?null:currentScroll;
        if(previous==null)colorField=null;
        lastTarget=target;lastTab=inspectorTab;
#if WINDOWS
        double offset=previous?.VerticalOffset??0;
#else
        double offset=previous?.Offset.Y??0;
#endif
        inspectorKey=key;
        var fields=new StackPanel{Margin=new Thickness(1,3,7,10)};
        Button Tab(int id,string title,string hint,bool enabled=true)
        {
            var b=Tool(title,hint,()=>{inspectorTab=id;UpdateInspector(true);},inspectorTab==id);
            b.IsEnabled=enabled;b.HorizontalAlignment=HorizontalAlignment.Stretch;
            b.Padding=new Thickness(2,5,2,5);return b;
        }
        var header=Columns((Tab(0,"Карта","Виды карты"),1),
            (Tab(1,"Стиль","Стиль выделения",Scene.Writable&&!Scene.Empty&&target!="art"),1),
            (Tab(2,"Свойства","Свойства выделения",!Scene.Empty),1.25),(Tool("×","Скрыть панель карты",HideView),0));
        var container=new Grid();
        container.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        container.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});
        container.Children.Add(header);
        inspector.Child=null;
        if(zoomStrip?.Parent is StackPanel old)old.Children.Remove(zoomStrip);
        if(inspectorTab==2&&propertyForm!=null)fields.Children.Add(propertyForm);
        else if(inspectorTab==2)FillProperties(fields);
        else if(inspectorTab==1)StylePanel(fields);
        else
        {
            if(Scene.Writable)MapOptions(fields);
            AddZoom(fields);
        }
        var scroll=currentScroll=new ScrollViewer{Content=fields,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
        SetRow(scroll,1);container.Children.Add(scroll);inspector.Child=container;
        if(offset<=0)return;
#if WINDOWS
        scroll.Loaded+=(_,_)=>scroll.ScrollToVerticalOffset(offset);
#else
        scroll.Loaded+=(_,_)=>scroll.Offset=new Vector(0,offset);
#endif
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
    }

    void AddZoom(StackPanel form)
    {
        if(zoomStrip!=null){zoomStrip.HorizontalAlignment=HorizontalAlignment.Center;form.Children.Add(zoomStrip);}
        var mini=Tool(Scene.Overview?"Скрыть мини-карту":"Показать мини-карту","Мини-карта",()=>{
            Scene.ToggleOverview();if(floatingInspector)HideView();
        },true);
        form.Children.Add(mini);
    }

    async Task SelectStructure(string mode,bool compact)
    {
        if(editorBusy||Scene.Saving||reviewing)return;
        await Scene.Edit(new("arrange",Label:mode));
        if(floatingInspector)HideView();
        CanvasView.Focus();
    }
}
