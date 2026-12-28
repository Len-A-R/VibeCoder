#if WINDOWS
using System.Windows.Automation;
using System.Windows.Input;
#else
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using FontWeights=Avalonia.Media.FontWeight;
using Avalonia.Input;
#endif

namespace VibeCoder;

internal sealed partial class AnswerMapPane
{
    Button? selectButton;
    TextBox? inlineName;
    void SelectionToolbar()
    {
        if(!Scene.Writable)return;
        selectButton=IconButton("M3 3L19 12L12 14L9 21Z M12 14L19 21",
            "Выделить несколько узлов или протянуть рамку",()=>{
            if(Blocked)return;
            Scene.SelectionTool();
            CanvasView.Focus();
        });
        bar.Children.Add(selectButton);
        Scene.Quick+=id=>Inline(id,false);
    }

    void BatchTools()
    {
        var tools=new WrapPanel();
        tools.Children.Add(Label("Выделено · "+Scene.ObjectCount,"Brand",true));
        if(Scene.Writable)
        {
            if(Scene.AlignCount>=2)
            {
                Button align=null!;
                align=Tool("Выровнять","Выровнять и распределить",()=>ShowActions(ArrangementMenu().Children!,align,"Выравнивание"),true);
                tools.Children.Add(align);
            }
            if(!Scene.Mixed)tools.Children.Add(Tool("Объединить","Объединить в область · Ctrl+Shift+B",CreateGroup,true));
            if(Scene.Selection.Any(id=>Scene.State.Styles.GetValueOrDefault(id)?.Region.Length>0))
                tools.Children.Add(Tool("Разгруппировать","Убрать из области",()=>_=Scene.Edit(new("group",Selection:Scene.Selection))));
            if(!Scene.Mixed)tools.Children.Add(Tool("Цвет","Цвет выделенных узлов",BatchColor));
            tools.Children.Add(Tool("Удалить","Удалить выделенные ветки",RemoveSelection));
        }
        tools.Children.Add(Tool("Снять выделение","Снять выделение · Esc",()=>Scene.ClearSelection()));
        contextItems.Children.Add(tools);
        if(Scene.Error!="")contextItems.Children.Add(Label(Scene.Error,"Error"));
        contextItems.Children.Add(Label(string.Join("   ·   ",Scene.Selection.Take(6).Select(i=>Scene.Map.Nodes[i].Title.Short(30)))+
            (Scene.SelectionCount>6?"   …":"")));
    }

    void CreateGroup()=>_=AddGroup();
    async Task AddGroup()
    {
        if(Blocked||!Scene.Writable||!Scene.HasTopic)return;
        var ids=Scene.Selection;
        var groups=Scene.State.Styles.Values.Select(s=>s.Region).ToHashSet();
        int n=1;while(groups.Contains("Группа "+n))n++;
        CanvasView.Focus();
        await Scene.Edit(new("group",Selection:ids,Label:"Группа "+n));
        if(Scene.SelectedRegion is {} name&&Scene.Error=="")RenameGroup(name);
    }

    void GroupSheet()
    {
        if(Blocked||!Scene.Writable)return;
        var ids=Scene.Selection;
        int revision=Scene.State.Revision;
        var groups=Scene.State.Styles.Values.Select(s=>s.Region).Where(s=>s!="").Distinct().ToArray();
        int n=1;while(groups.Contains("Группа "+n))n++;
        var fields=Sheet("Группа узлов");
        fields.Children.Add(Label("Выбрано узлов · "+ids.Length));
        var input=Input("Название группы",Scene.SelectedRegion??"Группа "+n,48);
        fields.Children.Add(input);
        var names=new WrapPanel();
        foreach(var name in groups.Take(12))names.Children.Add(Tool(name.Short(23),name,()=>input.Text=name));
        fields.Children.Add(names);
        var feedback=Label("","Error");fields.Children.Add(feedback);
        void Save()
        {
            if(Scene.State.Revision!=revision){feedback.Text="Карта изменилась. Выберите узлы заново.";return;}
            if(string.IsNullOrWhiteSpace(input.Text)){feedback.Text="Введите название группы.";return;}
            _=CommitEdit(new("group",Label:input.Text.Trim(),Selection:ids),feedback);
        }
        var buttons=new WrapPanel();
        buttons.Children.Add(Tool("Объединить","Сохранить группу",Save,true));
        buttons.Children.Add(Tool("Отмена","Закрыть без изменений",CloseOverlay));
        fields.Children.Add(buttons);
        input.KeyDown+=(_,e)=>{if(e.Key==Key.Enter){e.Handled=true;Save();}};
        input.Focus();input.SelectAll();
    }

    internal void BatchColor()=>OpenInspector(1);

    void RemoveSelection()
    {
        if(Blocked||!Scene.Writable)return;
        var ids=Scene.Selection.Where(id=>id!=0).ToArray();
        if(ids.Length==0&&!Scene.Mixed)return;
        if(!Scene.Mixed&&ids.Length==1&&Scene.Map.Custom(ids[0])){ConfirmDelete(ids[0]);return;}
        var remove=ids.ToHashSet();
        foreach(var node in Scene.Map.Nodes.OrderBy(n=>n.Depth))if(!node.Omitted&&remove.Contains(node.Parent))remove.Add(node.Id);
        var parts=Scene.Mixed?Scene.PickedObjects():null;
        var panel=Sheet(Scene.Mixed?"Удалить выделенные объекты?":"Убрать ветки с карты?");
        if(Scene.Mixed)panel.Children.Add(Label("Всего выделено · "+Scene.ObjectCount));
        panel.Children.Add(Label($"Узлов с учётом дочерних · {remove.Count}. Их связи также будут удалены. Диалоги, заметки и файлы сохранятся."));
        var error=Label("","Error");panel.Children.Add(error);
        var actions=new WrapPanel();int revision=Scene.State.Revision;
        actions.Children.Add(Tool("Удалить","Подтвердить удаление выделения",()=>{
            if(Scene.State.Revision!=revision){error.Text="Карта изменилась. Выберите узлы заново.";return;}
            _=CommitEdit(new(parts==null?"delete-set":"delete-objects",Selection:ids,Objects:parts),error);
        },true));
        actions.Children.Add(Tool("Отмена","Оставить ветки",CloseOverlay));
        panel.Children.Add(actions);
    }

    readonly Canvas inlineLayer=new(){ClipToBounds=true};
    Action? positionField;

    void EndInline()
    {
        if(inlineName==null)return;
        var old=inlineName;inlineName=null;positionField=null;
        inlineLayer.Children.Remove(old);
        Scene.EditingNode=-1;Scene.EditingLink=null;Scene.PreviewTitle(null);
        CanvasView.InvalidateVisual();
        if(old.IsFocused)CanvasView.Focus();
    }

    async Task CreateNow(int id,bool sibling)
    {
        if(Blocked||!Scene.Writable||Scene.SelectionCount>1||(!Scene.HasTopic&&!Scene.Empty&&Scene.SelectedSummary==null))return;
        if(Scene.Linking)Scene.ToggleLink();
        if(Scene.SelectionMode&&Scene.SelectedSummary==null)Scene.ClearSelection();
        CanvasView.Focus();
        await Scene.Edit(new(sibling&&Scene.SelectedSummary==null?"sibling":"child",id));
    }

    // A new map starts with its central topic in edit: the typed name becomes the name of the map.
    internal void NameMap()
    {
        void Begin()
        {
            if(Scene.Map.Nodes.Count>0&&inlineName==null)Scene.QuickTitle(0);
        }
#if WINDOWS
        _=Dispatcher.InvokeAsync(Begin,System.Windows.Threading.DispatcherPriority.Loaded);
#else
        Avalonia.Threading.Dispatcher.UIThread.Post(Begin,Avalonia.Threading.DispatcherPriority.Loaded);
#endif
    }

    internal void Inline(int id,bool create,bool sibling=false)
    {
        if(create){_=CreateNow(id,sibling);return;}
        if(Blocked||!Scene.Writable||Scene.Linking||Scene.SelectionCount!=1)return;
        var node=Scene.Map.Nodes[id];
        var field=inlineName=Input("Название на карте",node.EditTitle,Math.Max(node.EditTitle.Length,8000));
        field.Margin=new Thickness(0);field.MinWidth=field.MinHeight=0;field.TextWrapping=TextWrapping.Wrap;
        field.AcceptsReturn=true;
        field.VerticalContentAlignment=VerticalAlignment.Center;
        field.BorderThickness=new Thickness(0);
        field.Background=Brushes.Transparent;field.Foreground=color(Scene.SelectedSummary==null?"Ink":"Paper");
#if WINDOWS
        field.Style=null;field.FocusVisualStyle=null;
        field.FontFamily=new FontFamily("Segoe UI");
        field.CaretBrush=color("Ink");
#else
        field.FontFamily=new FontFamily(OperatingSystem.IsWindows()?"Segoe UI":"sans-serif");
        foreach(var key in new[]{"TextControlBackgroundFocused","TextControlBackgroundPointerOver","TextControlBorderBrushFocused"})
            field.Resources[key]=Brushes.Transparent;
#endif
        var text=Scene.State.Format(node.Id).Text??new();
        var family=Scene.Family(text,node.Title);
        if(family!="")field.FontFamily=new FontFamily(family);
        field.FontWeight=Scene.WeightFor(node,true) switch{3=>FontWeights.Bold,2=>FontWeights.Medium,_=>FontWeights.Normal};
        field.TextAlignment=text.Align switch{2=>TextAlignment.Center,3=>TextAlignment.Right,0 when Scene.SelectedSummary!=null||node.Id==0&&Scene.State.Design.Variant!=0=>TextAlignment.Center,_=>TextAlignment.Left};
#if WINDOWS
        if(text.Italic)field.FontStyle=FontStyles.Italic;
        if(text.Color!="")field.Foreground=new SolidColorBrush((Color)ColorConverter.ConvertFromString(text.Color));
#else
        if(text.Italic)field.FontStyle=FontStyle.Italic;
        if(text.Color!="")field.Foreground=new SolidColorBrush(Color.Parse(text.Color));
#endif
        Scene.EditingNode=id;
        int revision=Scene.State.Revision;
        field.TextChanged+=(_,_)=>{
            if(inlineName==field&&Scene.State.Revision==revision&&Scene.Selected==id)Scene.PreviewTitle(field.Text??"");
        };
        positionField=()=>{
            if(Scene.State.Revision!=revision||Scene.Selected!=id){EndInline();return;}
            var box=Scene.TitleBox(id);var pos=Scene.Screen(new(box.MidX,box.MidY));double scale=Scene.Scale;
            field.Width=box.Width*scale;field.Height=box.Height*scale;
            field.FontSize=Scene.State.FontSize(node)*scale;
            var style=Scene.State.Styles.GetValueOrDefault(id);
            var layout=Scene.Caption(id);
            field.Padding=new Thickness((layout?.Left??AnswerMapScene.TextInset(style))*scale,
                0,(layout?.Right??(node.Children.Count>0?32:11))*scale,
                (layout?.Footer??(AnswerMapScene.HasBadge(style)?20:0))*scale);
            Canvas.SetLeft(field,pos.X-field.Width/2);
            Canvas.SetTop(field,pos.Y-field.Height/2);
        };
        void Save()
        {
            if(inlineName!=field)return;
            string title=field.Text?.Trim()??"";
            EndInline();
            if(Scene.State.Revision!=revision||title==""||title==node.EditTitle)return;
            var old=Scene.State.Styles.GetValueOrDefault(id)??new();
            _=Scene.Edit(new("style",id,Style:old with{Title=title}));
        }
#if WINDOWS
        void HandleKey(object sender,KeyEventArgs e)
        {
            if(e.Key==Key.Enter&&Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))return;
#else
        field.AddHandler(Avalonia.Input.InputElement.KeyDownEvent,(_,e)=>{
            if(e.Key==Key.Enter&&e.KeyModifiers.HasFlag(KeyModifiers.Shift))return;
#endif
            if(e.Key==Key.Escape){e.Handled=true;EndInline();}
            if(e.Key==Key.Enter){e.Handled=true;Save();}
#if WINDOWS
        }
        field.PreviewKeyDown+=HandleKey;
        field.AddHandler(Keyboard.KeyDownEvent,new KeyEventHandler(HandleKey),true);
#else
        },Avalonia.Interactivity.RoutingStrategies.Tunnel);
#endif
        field.LostFocus+=(_,_)=>Save();
        inlineLayer.Children.Add(field);positionField();CanvasView.InvalidateVisual();field.Focus();field.SelectAll();
    }
}
