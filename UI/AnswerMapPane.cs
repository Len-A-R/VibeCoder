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
        zoom=Tool("100%","Масштаб 100%",()=>Scene.Zoom(1/Scene.Scale));
        bar.Children.Add(links=IconButton("M9 6L11 4A6 6 0 0 1 20 12L17 15 M15 18L13 20A6 6 0 0 1 4 12L7 9 M8 16L16 8","Скрыть или показать связи",()=>_=Scene.Edit(new("toggle"))));
        if(expand!=null)utilities.Children.Add(IconButton("M3 14V21H10 M14 3H21V10 M3 21L21 3","Развернуть карту",expand));
        if(close!=null)utilities.Children.Add(IconButton("M3 3L21 21M3 21L21 3","Закрыть карту",close,false,13));
        CanvasView=new(scene,dark);
        InstallEditor();
        AutomationProperties.SetName(CanvasView,"Карта ответа. Ctrl-клик, Shift и стрелки выделяют узлы. Tab добавляет потомка, Enter — соседа, Ctrl+Enter открывает источник.");
        var stage=new Grid();stage.Children.Add(CanvasView);stage.Children.Add(inlineLayer);
        scene.Redraw+=()=>positionField?.Invoke();
        var surface=new Border{BorderBrush=color("Edge"),BorderThickness=new Thickness(0,1,0,1),Child=stage,ClipToBounds=true};
        SetRow(surface,1);Children.Add(surface);
        footer.Margin=new Thickness(10,6,10,7);
        var details=new ScrollViewer{Content=footer,MaxHeight=205,
            VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
        bottom.Children.Insert(0,details);SetRow(bottom,2);Children.Add(bottom);
        scene.Jump+=n=>{if(n.SourceIndex>=0&&!reviewing)jump(n);};
        scene.RenameLink+=NameLink;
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
    void NameLink(MapLink link)
    {
        if(Blocked||!Scene.Writable||Scene.PathFor(link)==null)return;
        var field=inlineName=Input("Подпись связи",link.Label,100);
        field.Margin=new Thickness(0);field.MinHeight=25;field.Height=30;field.FontSize=13;
        field.Width=Math.Clamp(link.Label.Length*8+32,128,280);
        field.HorizontalContentAlignment=HorizontalAlignment.Center;
        int revision=Scene.State.Revision;
        Scene.EditingLink=link;
        positionField=()=>{
            if(Scene.State.Revision!=revision||Scene.PathFor(link) is not {} curve){EndInline();return;}
            var middle=Scene.Screen(Scene.LabelPoint(curve,link.Label));
            Canvas.SetLeft(field,Math.Clamp(middle.X-field.Width/2,1,Math.Max(1,Scene.ViewWidth-field.Width-1)));
            Canvas.SetTop(field,middle.Y-field.Height/2);
        };
        void Save()
        {
            if(inlineName!=field)return;
            var text=field.Text?.Trim()??"";EndInline();
            if(Scene.State.Revision==revision&&text!=link.Label)
                _=Scene.Edit(new("relabel",link.From,link.To,text));
        }
        field.KeyDown+=(_,e)=>{
            if(e.Key==Key.Escape){e.Handled=true;EndInline();}
            if(e.Key==Key.Enter){e.Handled=true;Save();}
        };
        field.LostFocus+=(_,_)=>Save();
        inlineLayer.Children.Add(field);positionField();CanvasView.InvalidateVisual();field.Focus();field.SelectAll();
    }

    void LinkInfo(MapLink link)
    {
        var tools=new WrapPanel();
        tools.Children.Add(Label(Scene.Map.Nodes[link.From].Title.Short(30)+" → "+Scene.Map.Nodes[link.To].Title.Short(30),"Ink",true));
        if(Scene.Writable)
        {
            tools.Children.Add(Tool("Подпись","Переименовать связь",()=>NameLink(link)));
            tools.Children.Add(Tool("Сбросить изгиб","Вернуть автоматическую форму",()=>_=Scene.Edit(new("route",link.From,link.To))));
            tools.Children.Add(Tool("Удалить","Удалить связь",()=>_=Scene.Edit(new("unlink",link.From,link.To))));
        }
        tools.Children.Add(Tool("×","Снять выделение связи",Scene.ResetEdge));
        footer.Children.Add(tools);
        if(Scene.Writable)footer.Children.Add(Label("Потяните за опорные точки, чтобы изменить изгиб. Перенесите конец линии на другую грань узла."));
    }

    internal void Refresh()
    {
        zoom.Content=Scene.Scale<.01?"<1%":Math.Round(Scene.Scale*100)+"%";
        ToolbarState();
        links.Foreground=color(Scene.State.HideLinks?"Muted":"Brand");
        links.Background=Scene.State.HideLinks?Brushes.Transparent:color("Tint");
        if(undoButton!=null)undoButton.IsEnabled=Scene.CanUndo&&!reviewing;
        if(redoButton!=null)redoButton.IsEnabled=Scene.CanRedo&&!reviewing;
        UpdateInspector();
        if(reviewing)return;
        var n=Scene.Current;
        var key=(n.Id,Scene.State.Revision,Scene.Linking,Scene.Error,Scene.SelectionVersion);
        if(selectButton!=null)
        {
            selectButton.Background=Scene.SelectionMode?color("Tint"):Brushes.Transparent;
            selectButton.Foreground=color(Scene.SelectionMode?"Brand":"Ink");
        }
        if(detailState==key)return;
        detailState=key;
        footer.Children.Clear();
        if(Scene.EdgeSelection is {} edgeInfo){LinkInfo(edgeInfo);return;}
        if(Scene.SelectionCount>1){BatchTools();return;}
        if(Scene.SelectionMode)footer.Children.Add(Label("Касайтесь узлов по очереди или протяните рамку на свободном месте.","Brand"));
        var actions=new WrapPanel();
        if(n.SourceIndex>=0)actions.Children.Add(Tool(project?"К источнику ↗":"К ответу ↗",project?"Открыть источник":"Показать в ответе",Scene.ShowSource,true));
        if(n.SourceIndex>=0&&question!=null)actions.Children.Add(Tool("Уточнить","Добавить фрагмент к черновику вопроса",()=>question(n)));
        if(!Scene.Writable&&Scene.State.Folded.Count>0)actions.Children.Add(Tool("Раскрыть всё","Раскрыть все ветки",()=>_=Scene.Edit(new("expand"))));
        if(actions.Children.Count!=0)footer.Children.Add(actions);
        if(Scene.Error!="")footer.Children.Add(Label(Scene.Error,"Error"));
        if(Scene.Linking)footer.Children.Add(Label("Выберите второй узел на карте","Brand",true));
        else if(Scene.Map.Custom(n.Id))footer.Children.Add(Label("Свой узел   ·   "+Scene.Map.Nodes[n.Parent].Title.Short(60),"Muted",true));
        else if(n.SourceIndex<0)footer.Children.Add(Label(Scene.Map.Nodes.Count==1?"Нажмите «＋» вверху, чтобы добавить первую ветку.":"Начало карты","Muted",true));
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
            if(style.Region!="")footer.Children.Add(Label("Группа · "+style.Region,"Brand",true));
            if(style.Comment!="")footer.Children.Add(Label(style.Comment,"Ink"));
            if(style.Details!=null)DetailInfo(n.Id,style.Details);
        }
        foreach(var summary in Scene.State.Summaries.Where(s=>s.Members.Contains(n.Id)))
            footer.Children.Add(Tool("Сводка · "+summary.Title.Short(52),summary.Title,()=>Scene.Choose(summary.Members,n.Id),true));
        if(Scene.Map.Custom(n.Id)||n.SourceIndex<0)footer.Children.Add(Label(n.Title,"Ink",true));
        else footer.Children.Add(excerpt(n));
    }
}
