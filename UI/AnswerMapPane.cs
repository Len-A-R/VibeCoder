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
    readonly StackPanel contextItems=new();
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
        SizeChanged+=(_,_)=>PlaceInspector();
#else
        SizeChanged+=(_,_)=>PlaceInspector();
#endif
        isDark=dark;this.project=project;Scene=scene;this.color=color;this.excerpt=excerpt;this.question=question;
        RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});
        Background=color("Paper");ClipToBounds=true;
        zoom=Tool("100%","Ввести масштаб",ScaleInput);
        bar.Children.Add(links=IconButton("M9 6L11 4A6 6 0 0 1 20 12L17 15 M15 18L13 20A6 6 0 0 1 4 12L7 9 M8 16L16 8","Скрыть или показать связи",()=>_=Scene.Edit(new("toggle"))));
        if(expand!=null)utilities.Children.Add(IconButton("M3 14V21H10 M14 3H21V10 M3 21L21 3","Развернуть карту",expand));
        if(close!=null)utilities.Children.Add(IconButton("M3 3L21 21M3 21L21 3","Закрыть карту",close,false,13));
        CanvasView=new(scene,dark);
        InstallJournal();InstallEditor();InstallWorkWatch();
        AutomationProperties.SetName(CanvasView,"Карта ответа. Ctrl-клик, Shift и стрелки выделяют узлы. Tab добавляет потомка, Enter — соседа, Ctrl+Enter открывает источник.");
        var stage=sheetStage=new Grid();stage.Children.Add(CanvasView);stage.Children.Add(inlineLayer);
        scene.Redraw+=()=>{
            positionField?.Invoke();
            if(scene.Animating)zoom.Content=Scene.Scale<.01?"<1%":Math.Round(Scene.Scale*100)+"%";
        };
        var surface=new Border{BorderBrush=color("Edge"),BorderThickness=new Thickness(0,1,0,1),Child=stage,ClipToBounds=true};
        SetRow(surface,1);Children.Add(surface);
        var flyout=new Border{Child=contextItems,MaxWidth=390,Background=color("Paper"),CornerRadius=new CornerRadius(8),
            BorderBrush=color("Edge"),BorderThickness=new Thickness(1),Padding=new Thickness(3),Margin=new Thickness(8),
            VerticalAlignment=VerticalAlignment.Top,HorizontalAlignment=HorizontalAlignment.Left};
        flyout.SizeChanged+=(_,_)=>PlaceActions(flyout);
        contextItems.LayoutUpdated+=(_,_)=>VisibleActions(flyout);
        scene.Redraw+=()=>PlaceActions(flyout);
        stage.Children.Insert(1,flyout);
        // Keep navigation in viewport coordinates, independent of pan and zoom.
        stage.Children.Insert(2,new Viewbox{Child=zoomStrip,Stretch=Stretch.Uniform,
            StretchDirection=StretchDirection.DownOnly,HorizontalAlignment=HorizontalAlignment.Right,
            VerticalAlignment=VerticalAlignment.Bottom,Margin=new Thickness(9,5,12,10)});
        if(toolStrip!=null)
        {
            stage.Children.Insert(3,toolStrip);
            CanvasView.SizeChanged+=(_,_)=>PlaceToolStrip();
        }
        InstallActivity(stage);
        scene.ActivatePart+=ActivatePart;
        scene.OpenMarkdownLink+=url=>_=OpenUrl(url);
        scene.ZoneName+=RenameZone;
        scene.MenuRequested+=()=>ObjectMenu();
        InstallPlayback();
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
            var pill=Scene.LinkLabel(curve,link.Label,link.Design?.Text);
            var middle=Scene.Screen(new(pill.MidX,pill.MidY));
            field.Width=Math.Clamp(pill.Width*Scene.Scale+12,128,Math.Max(128,Scene.ViewWidth-12));
            field.Height=Math.Max(30,pill.Height*Scene.Scale+4);
            field.FontSize=Math.Clamp((link.Design?.Text is {Size:>0} t?t.Size:13)*Scene.Scale,11,72);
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

    void VisibleActions(Border flyout)
    {
        bool visible=contextItems.Children.Count>0;
#if WINDOWS
        if(visible!=(flyout.Visibility==Visibility.Visible))flyout.Visibility=visible?Visibility.Visible:Visibility.Collapsed;
#else
        if(flyout.IsVisible!=visible)flyout.IsVisible=visible;
#endif
    }

    void PlaceActions(Border flyout)
    {
        flyout.Opacity=Scene.PreviewTopic>=0?0:1;
        if(Scene.ViewWidth<=0||Scene.ViewHeight<=0)return;
#if WINDOWS
        var w=flyout.ActualWidth;var h=flyout.ActualHeight;
#else
        var w=flyout.Bounds.Width;var h=flyout.Bounds.Height;
#endif
        flyout.MaxWidth=Math.Max(90,Math.Min(390,Scene.ViewWidth-20));
        if(reviewing||Scene.Error!=""||Scene.ZoneMode||Scene.Mixed||Scene.SelectionCount>1)
        {flyout.Margin=new Thickness(8);return;}
        var p=Scene.ActionPosition((float)w,(float)h);
        flyout.Margin=new Thickness(p.X,p.Y,0,0);
    }

    internal void Refresh()
    {
        zoom.Content=Scene.Scale<.01?"<1%":Math.Round(Scene.Scale*100)+"%";
        RefreshPath();ToolbarState();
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
        contextItems.Children.Clear();
        if(Scene.Error!="")contextItems.Children.Add(Label(Scene.Error,"Error"));
        if(Scene.ZoneMode){contextItems.Children.Add(Label("Протяните рамку зоны на карте. Esc — отмена.","Brand"));return;}
        if(Scene.Linking){contextItems.Children.Add(Label("Выберите второй узел или порт.","Brand"));return;}
        if(Scene.Mixed){BatchTools();return;}
        if(Scene.Empty||Scene.SelectedSummary!=null||Scene.SelectedRegion!=null)return;
        if(Scene.SelectionCount>1){BatchTools();return;}
        if(Scene.SelectedArt!=null||Scene.ZoneSelection!=null||Scene.EdgeSelection!=null)return;
        if(Scene.SelectionMode){contextItems.Children.Add(Label("Выберите узлы касаниями или рамкой.","Brand"));return;}
        if(n.SourceIndex>=0)
        {
            var actions=new WrapPanel();
            actions.Children.Add(IconButton("M5 5H13M5 5V20H20V12M10 15L21 4M14 4H21V11",
                project?"Открыть источник":"Показать в ответе",Scene.ShowSource));
            if(question!=null)actions.Children.Add(IconButton("M3 4H21V16H11L6 20V16H3Z M9 10H15 M12 7V13",
                "Добавить фрагмент к черновику вопроса",()=>question(n)));
            contextItems.Children.Add(actions);
        }
    }
}
