#if WINDOWS
using System.Windows.Automation;
using System.Windows.Input;
using Element=System.Windows.FrameworkElement;
#else
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Input;
using Element=Avalonia.Controls.Control;
using Brush=Avalonia.Media.IBrush;
using FontWeights=Avalonia.Media.FontWeight;
#endif

namespace VibeCoder;

internal sealed partial class AnswerMapPane:Grid
{
    internal readonly AnswerMapScene Scene;
    internal readonly AnswerMapCanvas CanvasView;
    readonly StackPanel footer=new();
    readonly WrapPanel bar=new(){Margin=new Thickness(7,5,7,5)};
    readonly Button zoom,links;
    readonly Action<MapNode>? question;
    readonly Func<MapNode,Element> excerpt;
    readonly Func<string,Brush> color;
    bool naming;
    readonly bool project;
    (int Id,int Revision,bool Linking,string Error,int SelectionVersion)? detailState;

    internal AnswerMapPane(AnswerMapScene scene,Func<bool> dark,Func<string,Brush> color,
        Func<MapNode,Element> excerpt,Action<MapNode> jump,Action<MapNode>? question,Action? close=null,Action? expand=null,bool project=false)
    {
        ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
        ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
#if WINDOWS
        SizeChanged+=(_,_)=>{if(ActualWidth<760)HideView();};
#else
        SizeChanged+=(_,_)=>{if(Bounds.Width<760)HideView();};
#endif
        this.project=project;Scene=scene;this.color=color;this.excerpt=excerpt;this.question=question;
        RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});
        RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        Background=color("Paper");ClipToBounds=true;
        bar.Children.Add(Tool("−","Уменьшить",()=>Scene.Zoom(1/1.2)));
        bar.Children.Add(zoom=Tool("100%","Масштаб 100%",()=>Scene.Zoom(1/Scene.Scale)));
        bar.Children.Add(Tool("+","Увеличить",()=>Scene.Zoom(1.2)));
        bar.Children.Add(Tool("Вписать","Показать всю карту",()=>Scene.Frame()));
        bar.Children.Add(links=Tool("Связи","Скрыть или показать связи",()=>_=Scene.Edit(new("toggle"))));
        if(expand!=null)bar.Children.Add(Tool("⤢","Развернуть карту",expand));
        if(close!=null)bar.Children.Add(Tool("×","Закрыть карту",close));
        CanvasView=new(scene,dark);
        InstallEditor();
        AutomationProperties.SetName(CanvasView,"Карта ответа. Ctrl-клик, Shift и стрелки выделяют узлы. Tab добавляет потомка, Enter — соседа, Ctrl+Enter открывает источник.");
        var surface=new Border{BorderBrush=color("Edge"),BorderThickness=new Thickness(0,1,0,1),Child=CanvasView,ClipToBounds=true};
        SetRow(surface,1);Children.Add(surface);
        footer.Margin=new Thickness(10,6,10,7);
        var details=new ScrollViewer{Content=footer,MaxHeight=205,
            VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
        SetRow(details,2);Children.Add(details);
        scene.Jump+=n=>{if(n.SourceIndex>=0&&!reviewing)jump(n);};
        scene.LinkRequested+=NameLink;
        scene.Changed+=Refresh;
        Refresh();
    }

    Button Tool(string label,string hint,Action run,bool accent=false)
    {
        var b=new Button{Content=label,MinHeight=29,MinWidth=29,Margin=new Thickness(1,1,1,1),
            FontSize=label.Length==1?16:12,Padding=new Thickness(7,3,7,3),
            VerticalContentAlignment=VerticalAlignment.Center,HorizontalContentAlignment=HorizontalAlignment.Center,
            Background=accent?color("Tint"):Brushes.Transparent,Foreground=color(accent?"Brand":"Ink")};
        AutomationProperties.SetName(b,hint);
#if WINDOWS
        b.ToolTip=hint;
#else
        b.CornerRadius=new CornerRadius(7);ToolTip.SetTip(b,hint);
        if(OperatingSystem.IsAndroid()||OperatingSystem.IsIOS()){b.MinWidth=36;b.MinHeight=36;}
#endif
        b.Click+=(_,_)=>run();
        return b;
    }
    TextBlock Label(string value,string brush="Muted",bool strong=false)=>new(){Text=value,TextWrapping=TextWrapping.Wrap,
        FontSize=12.5,FontWeight=strong?FontWeights.SemiBold:FontWeights.Normal,Foreground=color(brush),Margin=new Thickness(3,3,3,3)};
    void NameLink(int from,int to)
    {
        naming=true;detailState=null;footer.Children.Clear();
        footer.Children.Add(Label(Scene.Map.Nodes[from].Title.Short(48)+" → "+Scene.Map.Nodes[to].Title.Short(48),"Ink",true));
        footer.Children.Add(Label("Подпись связи · необязательно"));
        var field=new TextBox{MaxLength=100,Margin=new Thickness(3,3,3,5)};
        AutomationProperties.SetName(field,"Подпись связи");
        footer.Children.Add(field);
        void Save()
        {
            if(!naming)return;
            naming=false;_=Scene.Edit(new("link",from,to,field.Text??""));
        }
        void Cancel(){naming=false;Refresh();}
        field.KeyDown+=(_,e)=>{
            if(e.Key==Key.Enter){e.Handled=true;Save();}
            if(e.Key==Key.Escape){e.Handled=true;Cancel();}
        };
        var actions=new WrapPanel();
        actions.Children.Add(Tool("Создать связь","Создать связь",Save,true));
        actions.Children.Add(Tool("Отмена","Отменить связь",Cancel));
        footer.Children.Add(actions);
        field.Focus();
    }

    internal void Refresh()
    {
        zoom.Content=Scene.Scale<.01?"<1%":Math.Round(Scene.Scale*100)+"%";
        links.Content="Связи · "+Scene.State.Links.Count;
        links.Foreground=color(Scene.State.HideLinks?"Muted":"Brand");
        links.Background=Scene.State.HideLinks?Brushes.Transparent:color("Tint");
        if(undoButton!=null)undoButton.IsEnabled=Scene.CanUndo&&!reviewing&&!naming;
        if(redoButton!=null)redoButton.IsEnabled=Scene.CanRedo&&!reviewing&&!naming;
        UpdateInspector();
        if(naming||reviewing)return;
        var n=Scene.Current;
        var key=(n.Id,Scene.State.Revision,Scene.Linking,Scene.Error,Scene.SelectionVersion);
        if(selectButton!=null)
        {
            selectButton.Background=Scene.SelectionMode?color("Tint"):Brushes.Transparent;
            selectButton.Foreground=color(Scene.SelectionMode?"Brand":"Ink");
            selectButton.Content=Scene.SelectionMode?"Готово":"Выделить";
        }
        if(detailState==key)return;
        detailState=key;
        footer.Children.Clear();
        if(Scene.SelectionCount>1){BatchTools();return;}
        if(Scene.SelectionMode)footer.Children.Add(Label("Касайтесь узлов по очереди или протяните рамку на свободном месте.","Brand"));
        var actions=new WrapPanel();
        if(n.SourceIndex>=0)actions.Children.Add(Tool(project?"К источнику ↗":"К ответу ↗",project?"Открыть источник":"Показать в ответе",Scene.ShowSource,true));
        if(Scene.Writable&&!Scene.Linking)
        {
            actions.Children.Add(Tool("+ Узел","Добавить дочерний узел",()=>NodeEditor(true),true));
            actions.Children.Add(Tool("Изменить","Изменить узел",()=>NodeEditor(false)));
            if(n.Id!=0)actions.Children.Add(Tool("Удалить","Убрать ветку с карты",RemoveSelection));
            if(Scene.State.Excluded.Count>0)actions.Children.Add(Tool("Вернуть ветки","Вернуть исключённые ветки источников",()=>_=Scene.Edit(new("include"))));
            if(Scene.State.Styles.GetValueOrDefault(n.Id)?.Region is {Length:>0} region)
                actions.Children.Add(Tool("Выбрать группу","Выделить область "+region,()=>Scene.Choose(
                    Scene.State.Styles.Where(p=>p.Value.Region==region).Select(p=>p.Key),n.Id)));
        }
        if(Scene.Writable)actions.Children.Add(Tool(Scene.Linking?"Отменить":"Связать","Выбрать второй узел для связи",Scene.ToggleLink,Scene.Linking));
        if(n.SourceIndex>=0&&question!=null)actions.Children.Add(Tool("Уточнить","Добавить фрагмент к черновику вопроса",()=>question(n)));
        if(Scene.State.Folded.Count>0)actions.Children.Add(Tool("Раскрыть всё","Раскрыть все ветки",()=>_=Scene.Edit(new("expand"))));
        if(Scene.Writable&&Scene.State.Offsets.Count>0)actions.Children.Add(Tool("Разложить","Вернуть узлы на исходные места",()=>_=Scene.Edit(new("layout"))));
        footer.Children.Add(actions);
        if(Scene.Error!="")footer.Children.Add(Label(Scene.Error,"Error"));
        if(Scene.Linking)footer.Children.Add(Label("Выберите второй узел на карте","Brand",true));
        else if(Scene.Map.Custom(n.Id))footer.Children.Add(Label("Свой узел   ·   "+Scene.Map.Nodes[n.Parent].Title.Short(60),"Muted",true));
        else if(n.SourceIndex<0)footer.Children.Add(Label(Scene.Map.Nodes.Count==1?"Нажмите «+ Узел» для создания первой ветки.":"Начало карты","Muted",true));
        else if(project)
        {
            var branch=Scene.Map.Nodes[Scene.Map.Original.Nodes[0].Children[n.SourceIndex]];
            footer.Children.Add(Label(branch.Title.Short(65)+(n.Depth>2?"   ·   "+Scene.Map.Nodes[n.Parent].Title.Short(45):""),"Muted",true));
        }
        else footer.Children.Add(Label((Scene.Map.Keys==null?"":"Ответ №"+(n.SourceIndex+1)+"  ·  ")+
            (n.Parent<0?"Начало ответа":Scene.Map.Nodes[n.Parent].Title.Short(60)),"Muted",true));
        if(!Scene.State.HideLinks)
            foreach(var edge in Scene.Related)
            {
                var other=edge.From==n.Id?edge.To:edge.From;
                var line=new WrapPanel();
                var title=(edge.Ai?"ИИ · ":"")+(edge.From==n.Id?"→ ":"← ")+(edge.Label==""?"":edge.Label+" · ")+Scene.Map.Nodes[other].Title;
                line.Children.Add(Tool(title.Short(29),title,()=>_=Scene.Reveal(other),true));
                if(Scene.Writable)line.Children.Add(Tool("×","Удалить связь",()=>_=Scene.Edit(new("unlink",edge.From,edge.To))));
                footer.Children.Add(line);
            }
        if(Scene.State.Styles.GetValueOrDefault(n.Id) is {} style)
        {
            if(style.Region!="")footer.Children.Add(Label("Область · "+style.Region,"Brand",true));
            if(style.Comment!="")footer.Children.Add(Label(style.Comment,"Ink"));
        }
        if(Scene.Map.Custom(n.Id)||n.SourceIndex<0)footer.Children.Add(Label(n.Title,"Ink",true));
        else footer.Children.Add(excerpt(n));
    }
}
