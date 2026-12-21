#if WINDOWS
using Shapes=System.Windows.Shapes;
using System.Windows.Media.Effects;
#else
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Shapes=Avalonia.Controls.Shapes;
#endif

namespace VibeCoder;

internal sealed partial class AnswerMapPane
{
    readonly WrapPanel utilities=new(){HorizontalAlignment=HorizontalAlignment.Right};
    readonly StackPanel primary=new(){Orientation=Orientation.Vertical};
    readonly Grid header=new();
    readonly StackPanel zoomTools=new(){Orientation=Orientation.Horizontal};
    StackPanel? palette;
    Border? zoomStrip,toolStrip;
    Button? connectTool,groupTool,summaryTool,doneTool,addTool,moreTool,zoneTool,tagTool;
    Button viewButton=null!;
    TextBlock? topicCount;

    // Draw the same stroke icons at native resolution in WPF and Avalonia.
    internal Button IconButton(string path,string hint,Action run,bool active=false,int size=16)
    {
        var b=Tool("",hint,run,active);
        var icon=new Shapes.Path{Data=Geometry.Parse(path),Width=size,Height=size,StrokeThickness=1.55,
            Stretch=Stretch.Uniform,Stroke=color(active?"Brand":"Ink")};
#if WINDOWS
        icon.StrokeStartLineCap=icon.StrokeEndLineCap=PenLineCap.Round;icon.StrokeLineJoin=PenLineJoin.Round;
#else
        icon.StrokeLineCap=PenLineCap.Round;icon.StrokeJoin=PenLineJoin.Round;
#endif
        b.Content=icon;b.Padding=new Thickness(4);b.Margin=new Thickness(0);
        b.Width=b.MinWidth=32;b.Height=b.MinHeight=32;
        return b;
    }

    Border ZoomBar(StackPanel line)
    {
        var frame=new Border{Child=line,CornerRadius=new CornerRadius(10),BorderBrush=color("Edge"),
            BorderThickness=new Thickness(1),Background=color("Paper"),Padding=new Thickness(4,3,4,3),
            VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center};
#if WINDOWS
        frame.Effect=new DropShadowEffect{BlurRadius=12,ShadowDepth=2,Direction=270,Opacity=.14};
#else
        frame.BoxShadow=BoxShadows.Parse("0 2 10 0 #20000000");
#endif
        return frame;
    }

    internal void ProjectTools(int count,bool pinned,Action parts,Action add,Action pin,Action reload)
    {
        bar.Children.Insert(1,IconButton("M2 7H9L11 4H21V20H2Z M2 10H21","Источники · "+count,parts));
        if(Scene.Writable)bar.Children.Insert(2,IconButton("M4 3H15L20 8V13M4 3V21H12 M15 3V8H20 M18 14V22M14 18H22",
            "Добавить источники",add));
        if(Scene.Writable)utilities.Children.Add(IconButton("M8 3H16M9 3V10L6 15H18L15 10V3M12 15V22",pinned?"Открепить":"Закрепить",pin,pinned));
        utilities.Children.Add(IconButton("M20 11A8 8 0 1 1 17 5L20 8M20 2V8H14","Обновить карту",reload));
        PlaceToolbar();
    }

    void BuildToolbar()
    {
        header.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
        header.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        header.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
        header.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        header.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        header.Margin=new Thickness(7,6,7,6);
        bar.Margin=new Thickness(0);bar.VerticalAlignment=utilities.VerticalAlignment=VerticalAlignment.Center;
        header.Children.Add(bar);header.Children.Add(utilities);SetColumn(utilities,2);
        if(Scene.Writable)
        {
            primary.Children.Add(connectTool=IconButton("M2 14A1.5 1.5 0 1 0 5 14A1.5 1.5 0 1 0 2 14 M3.5 12C3 0 18 0 18 14L18 17M14 13L18 17L22 13",
                "Связать узлы",()=>{if(!Blocked){CanvasView.Focus();Scene.StartLink();}}));
            primary.Children.Add(summaryTool=IconButton("M3 3Q6 3 6 6V9Q6 12 9 12Q6 12 6 15V18Q6 21 3 21 M10 12H13 M14 9H22V15H14Z",
                "Сводка выбранных узлов",CreateSummary));
            primary.Children.Add(groupTool=IconButton("M2 8V3H7 M10 3H14 M17 3H22V8 M22 11V14 M22 17V21H17 M14 21H10 M7 21H2V17 M2 14V11",
                "Группировка выделенных элементов",CreateGroup));
            primary.Children.Add(zoneTool=IconButton("M4 3H20Q22 3 22 5V19Q22 21 20 21H4Q2 21 2 19V5Q2 3 4 3Z M2 10H9Q12 10 12 7V3",
                "Добавить зону",()=>{if(!Blocked){CanvasView.Focus();Scene.CreateZone();}}));
            primary.Children.Add(tagTool=IconButton("M2 13L12 3H20Q21 3 21 4V12L11 22Z M15 8A1.2 1.2 0 1 0 17.4 8A1.2 1.2 0 1 0 15 8",
                "Ярлык узла",()=>InsertDetail("Ярлык")));
            primary.Children.Add(doneTool=IconButton("M10 19H4Q2 19 2 17V5Q2 3 4 3H18Q20 3 20 5V10 M6 8H16 M6 12H10 M12 17A5 5 0 1 0 22 17A5 5 0 1 0 12 17 M14.5 17L16.5 19L19.5 15",
                "Длительность и прогресс",()=>InsertDetail("Задача")));
            primary.Children.Add(addTool=IconButton("M2 12H22M12 2V22","Добавить дочерний узел",()=>Inline(Scene.Selected,true),false,17));
            var more=moreTool=IconButton("M7 2L16 11L7 20","Ещё действия",MoreActions,false,10);
            more.Height=more.MinHeight=20;primary.Children.Add(more);
            palette=primary;
            // Editing tools float over the left edge of the canvas, so the row above never competes for width.
            toolStrip=ZoomBar(primary);
            toolStrip.Padding=new Thickness(3,4,3,4);toolStrip.Margin=new Thickness(9,8,0,8);
            toolStrip.HorizontalAlignment=HorizontalAlignment.Left;toolStrip.VerticalAlignment=VerticalAlignment.Center;
            Scene.Reserve=ToolStripWidth;
        }
        ScreenTools();
        utilities.Children.Add(IconButton("M2 10A8 8 0 1 0 18 10A8 8 0 1 0 2 10 M16 16L22 22","Найти на карте · Ctrl+F",Find));
        fileButton=Tool("Файл ▾","Файл",ShowFileMenu);
        fileButton.Width=fileButton.MinWidth=61;fileButton.Padding=new Thickness(4);fileButton.Height=32;
        bar.Children.Insert(0,fileButton);
        utilities.Children.Add(viewButton=IconButton("M4 3H20Q22 3 22 5V19Q22 21 20 21H4Q2 21 2 19V5Q2 3 4 3Z M14 3V21M17 7H19M17 11H19",
            "Раскладка и мини-карта",ShowView));
        top.Children.Add(header);Children.Add(top);
        topicCount=Label("","Muted");topicCount.VerticalAlignment=VerticalAlignment.Center;
        zoom.Width=56;zoom.Padding=new Thickness(2);
        zoomTools.Children.Add(topicCount);
        var minus=Tool("−","Уменьшить",()=>Scene.SetZoom(Scene.Destination.Zoom/1.2));
        minus.Width=minus.MinWidth=32;minus.Margin=new Thickness(0);minus.Padding=new Thickness(3);
        zoomTools.Children.Add(minus);
        zoomTools.Children.Add(zoom);
        Button menu=null!;
        menu=IconButton("M4 8L12 16L20 8","Масштаб и навигация",()=>ScaleMenu(menu),false,11);
        menu.Width=menu.MinWidth=21;zoomTools.Children.Add(menu);
        zoomTools.Children.Add(IconButton("M3 12H21M12 3V21","Увеличить",()=>Scene.SetZoom(Scene.Destination.Zoom*1.2),false,12));
        zoomTools.Children.Add(IconButton("M2 9V2H9 M15 2H22V9 M22 15V22H15 M9 22H2V15","Показать всю карту",Scene.FitMap));
        zoomTools.Children.Add(IconButton("M1 3H23V21H1Z M5 7H14V14H5Z M17 17H20","Переключить мини-карту",Scene.ToggleOverview));
        zoomStrip=ZoomBar(zoomTools);
        zoomStrip.HorizontalAlignment=HorizontalAlignment.Right;
        header.SizeChanged+=(_,_)=>PlaceToolbar();
        PlaceToolbar();
    }

    const float ToolStripWidth=50;
    // Tools of the strip that moved into the "more" menu because the canvas is low.
    int foldedTools;
    void PlaceToolbar()
    {
#if WINDOWS
        var width=header.ActualWidth;
#else
        var width=header.Bounds.Width;
#endif
        double Span(Panel group)=>group.Children.OfType<Button>().Sum(b=>b==fileButton?61:32.0);
        // Keep touch targets usable, including narrow split panes.
        int left=bar.Children.Count+1,right=Math.Max(1,utilities.Children.Count);
        bool stacked=width>0&&width<(left+right)*26+4;
        SetRow(utilities,stacked?1:0);SetColumn(utilities,stacked?0:2);
        SetColumnSpan(utilities,stacked?3:1);SetColumnSpan(bar,stacked?3:1);
        bool tight=!stacked&&width>0&&Span(bar)+Span(utilities)+10>width;
        header.ColumnDefinitions[0].Width=tight?new GridLength(left,GridUnitType.Star):GridLength.Auto;
        header.ColumnDefinitions[1].Width=tight?GridLength.Auto:new GridLength(1,GridUnitType.Star);
        header.ColumnDefinitions[2].Width=tight?new GridLength(right,GridUnitType.Star):GridLength.Auto;
        var size=stacked?Math.Clamp(Math.Floor((width-4)/Math.Max(left,right)),25,34):tight?Math.Clamp(Math.Floor((width-2)/(left+right)),24,32):32;
        foreach(var b in bar.Children.OfType<Button>().Concat(utilities.Children.OfType<Button>()))
            b.Width=b.MinWidth=b==fileButton?(tight?Math.Max(53,size*2-2):61):size;
    }
    void PlaceToolStrip()
    {
        if(toolStrip==null)return;
#if WINDOWS
        var height=CanvasView.ActualHeight;
#else
        var height=CanvasView.Bounds.Height;
#endif
        // The least used tools give way first. Linking, adding a node and the menu always stay.
        Button?[] optional=[zoneTool,tagTool,doneTool,groupTool,summaryTool];
        const double full=7*32+20+8+16;
        int folded=0;
        if(height>0)while(folded<optional.Length&&full-32*folded>height)folded++;
        foldedTools=folded;
        for(int i=0;i<optional.Length;i++)if(optional[i] is {} tool)Show(tool,i>=folded);
    }

    bool AllDone()=>Scene.Selection.All(id=>Scene.State.Styles.GetValueOrDefault(id)?.Details?.Progress==100);
    void ToolbarState()
    {
        if(topicCount!=null)topicCount.Text="Темы: "+Scene.Map.Nodes.Count(n=>!n.Omitted);
        if(palette==null)return;
        palette.IsEnabled=!reviewing&&!Scene.Saving;
        connectTool!.IsEnabled=Scene.SelectionCount is 1 or 2;
        addTool!.IsEnabled=Scene.SelectionCount==1||Scene.Empty||Scene.SelectedSummary!=null;
        summaryTool!.IsEnabled=Scene.SelectionCount>0;
        tagTool!.IsEnabled=doneTool!.IsEnabled=Scene.SelectionCount>0;
        groupTool!.IsEnabled=Scene.SelectionCount>1;
        connectTool.Background=Scene.Linking?color("Tint"):Brushes.Transparent;
        zoneTool!.Background=Scene.ZoneMode?color("Tint"):Brushes.Transparent;
        doneTool!.Background=Scene.SelectionCount>0&&AllDone()?color("Tint"):Brushes.Transparent;
    }

    void CreateSummary()
    {
        if(Blocked||!Scene.Writable||!Scene.HasTopic)return;
        var ids=Scene.Selection.Order().ToArray();
        int existing=Scene.State.Summaries.FindIndex(s=>s.Members.Order().SequenceEqual(ids));
        CanvasView.Focus();
        if(existing>=0)Scene.PickSummary(existing);
        else _=Scene.Edit(new("summary",Selection:ids,Label:"Сводка"));
    }

    void MoreActions()
    {
        if(Blocked)return;
        var choices=new List<(string Title,Action Run)>();
        void Item(string label,Action action)=>choices.Add((label,action));
        // Tools that left the narrow toolbar stay one click away.
        if(foldedTools>4&&Scene.SelectionCount>0)Item("Сводка выбранных узлов",CreateSummary);
        if(foldedTools>3&&Scene.SelectionCount>1)Item("Группировка выделенных элементов",CreateGroup);
        if(foldedTools>2&&Scene.SelectionCount>0)Item("Длительность и прогресс",()=>InsertDetail("Задача"));
        if(foldedTools>1&&Scene.SelectionCount>0)Item("Ярлык узла",()=>InsertDetail("Ярлык"));
        if(foldedTools>0)Item("Добавить зону",()=>{CanvasView.Focus();Scene.CreateZone();});
        if(!Scene.Empty)Item("Контекстное меню",()=>ObjectMenu(true));
        if(Scene.CanPaste)Item("Вставить ветви",()=>_=Scene.PasteSelection());
        Item("Нарисовать зону рамкой",()=>{Scene.DrawZoneMode();CanvasView.Focus();});
        Item("Плавающая тема",()=>Scene.AddFloating(Scene.ViewWidth*.72,Scene.ViewHeight*.26));
        if(Scene.SelectionCount==1)
        {
            foreach(string kind in new[]{"Заметка","Список дел","Ссылка","Вложение","Аудиозаметка","Стикер","Иллюстрация","Локальное изображение","Уравнение"})
                Item(kind,()=>InsertDetail(kind));
            Item(Scene.SelectedSummary!=null?"Изменить сводку":"Изменить узел",()=>NodeEditor(false));
            Item("Цвет узла",BatchColor);
            Item("Быстро добавить потомка · Tab",()=>Inline(Scene.Selected,true));
            Item("Добавить соседний узел · Enter",()=>Inline(Scene.Selected,true,true));
            Item("Переименовать на карте",()=>Inline(Scene.Selected,false));
        }
        if(Scene.SelectedRegion!=null)Item("Изменить группу",GroupSheet);
        if(Scene.HasTopic&&Scene.State.Styles.GetValueOrDefault(Scene.Selected)?.Region is {Length:>0} region)
            Item("Выбрать группу · "+region,()=>Scene.Choose(Scene.State.Styles.Where(p=>p.Value.Region==region).Select(p=>p.Key),Scene.Selected));
        if(Scene.EdgeSelection!=null)Item("Изменить связь",Properties);
        if(Scene.ZoneSelection!=null||Scene.ArtIndex>=0)
        {
            Item("Изменить объект",Properties);
            Item("Удалить объект",Scene.RemoveObject);
        }
        Item("Выделить все ветки · Ctrl+A",Scene.SelectAll);
        if(Scene.Folds.Count>0)Item("Раскрыть все ветки",()=>Scene.Depth(0,int.MaxValue));
        if(Scene.State.Offsets.Count>0||Scene.State.Adjustments.Count>0)Item("Сбросить ручные смещения",()=>_=Scene.Edit(new("layout")));
        if(Scene.Selection.Any(id=>id!=0))Item("Удалить выделение · Delete",RemoveSelection);
        if(Scene.State.Excluded.Count>0)Item("Вернуть исключённые ветки",()=>_=Scene.Edit(new("include")));
#if !WINDOWS
        if(OperatingSystem.IsAndroid()||OperatingSystem.IsIOS())
        {
            var panel=Sheet("Действия с узлами");
            foreach(var option in choices)
                panel.Children.Add(Tool(option.Title,option.Title,()=>{CloseOverlay();option.Run();}));
            return;
        }
#endif
        var menu=new ContextMenu{MaxHeight=620};
        foreach(var option in choices)
        {
            if(option.Title is "Вложение" or "Стикер" or "Изменить узел" or "Быстро добавить потомка · Tab" or "Выделить все ветки · Ctrl+A")
                menu.Items.Add(new Separator());
            var item=new MenuItem{Header=option.Title};
            item.Click+=(_,_)=>option.Run();
            menu.Items.Add(item);
        }
#if WINDOWS
        menu.PlacementTarget=moreTool;menu.Placement=System.Windows.Controls.Primitives.PlacementMode.Right;
        menu.IsOpen=true;
#else
        menu.Placement=Avalonia.Controls.PlacementMode.Right;
        menu.Open(moreTool!);
#endif
    }
}
