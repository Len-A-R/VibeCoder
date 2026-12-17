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
        tools.Children.Add(Label("Выделено · "+Scene.SelectionCount,"Brand",true));
        if(Scene.Writable)
        {
            tools.Children.Add(Tool("Объединить","Объединить в область · Ctrl+Shift+B",GroupSheet,true));
            if(Scene.Selection.Any(id=>Scene.State.Styles.GetValueOrDefault(id)?.Region.Length>0))
                tools.Children.Add(Tool("Разгруппировать","Убрать из области",()=>_=Scene.Edit(new("group",Selection:Scene.Selection))));
            tools.Children.Add(Tool("Цвет","Цвет выделенных узлов",BatchColor));
            tools.Children.Add(Tool("Удалить","Удалить выделенные ветки",RemoveSelection));
        }
        tools.Children.Add(Tool("Снять выделение","Снять выделение · Esc",Scene.ClearSelection));
        footer.Children.Add(tools);
        if(Scene.Error!="")footer.Children.Add(Label(Scene.Error,"Error"));
        footer.Children.Add(Label(string.Join("   ·   ",Scene.Selection.Take(6).Select(i=>Scene.Map.Nodes[i].Title.Short(30)))+
            (Scene.SelectionCount>6?"   …":"")));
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
        var input=Input("Название группы","Группа "+n,48);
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

    internal void BatchColor()
    {
        if(Blocked)return;
        var fields=Sheet("Цвет выделенных узлов");
        var buttons=new WrapPanel();var feedback=Label("","Error");
        var ids=Scene.Selection;int revision=Scene.State.Revision;
        for(int i=0;i<AnswerMapScene.Colors.Length;i++)
        {
            int index=i;
            var name=AnswerMapScene.Colors[i];
            var swatch=Tool(index==0?"Авто":"●",name,()=>{
                if(Scene.State.Revision!=revision){feedback.Text="Выделение устарело.";return;}
                _=CommitEdit(new("color-set",Target:index,Selection:ids),feedback);
            },Scene.Selection.All(id=>(Scene.State.Styles.GetValueOrDefault(id)?.Color??0)==index));
            if(index>0)
            {
                var c=AnswerMapScene.customLight[index-1];
                swatch.FontSize=22;swatch.Foreground=new SolidColorBrush(Color.FromRgb(c.Red,c.Green,c.Blue));
            }
            buttons.Children.Add(swatch);
        }
        fields.Children.Add(buttons);fields.Children.Add(feedback);
    }

    void RemoveSelection()
    {
        if(Blocked||!Scene.Writable)return;
        var ids=Scene.Selection.Where(id=>id!=0).ToArray();
        if(ids.Length==0)return;
        if(ids.Length==1&&Scene.Map.Custom(ids[0])){ConfirmDelete(ids[0]);return;}
        var remove=ids.ToHashSet();
        foreach(var node in Scene.Map.Nodes)if(!node.Omitted&&remove.Contains(node.Parent))remove.Add(node.Id);
        var panel=Sheet("Убрать ветки с карты?");
        panel.Children.Add(Label($"Узлов с учётом дочерних · {remove.Count}. Их связи также будут удалены. Диалоги, заметки и файлы сохранятся."));
        var error=Label("","Error");panel.Children.Add(error);
        var actions=new WrapPanel();int revision=Scene.State.Revision;
        actions.Children.Add(Tool("Удалить","Подтвердить удаление выделения",()=>{
            if(Scene.State.Revision!=revision){error.Text="Карта изменилась. Выберите узлы заново.";return;}
            _=CommitEdit(new("delete-set",Selection:ids),error);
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
        Scene.EditingNode=-1;Scene.EditingLink=null;
        CanvasView.InvalidateVisual();
        if(old.IsFocused)CanvasView.Focus();
    }

    async Task CreateNow(int id,bool sibling)
    {
        if(Blocked||!Scene.Writable||Scene.SelectionCount>1)return;
        if(Scene.Linking)Scene.ToggleLink();
        if(Scene.SelectionMode)Scene.ClearSelection();
        await Scene.Edit(new(sibling?"sibling":"child",id));
        CanvasView.Focus();
    }

    internal void Inline(int id,bool create,bool sibling=false)
    {
        if(create){_=CreateNow(id,sibling);return;}
        if(Blocked||!Scene.Writable||Scene.Linking||Scene.SelectionCount>1)return;
        var node=Scene.Map.Nodes[id];
        var field=inlineName=Input("Название на карте",node.Title,160);
        field.Margin=new Thickness(0);field.MinWidth=field.MinHeight=0;field.TextWrapping=TextWrapping.Wrap;
        field.VerticalContentAlignment=VerticalAlignment.Center;
        field.BorderThickness=new Thickness(0);
        field.Background=Brushes.Transparent;field.Foreground=color("Ink");
#if WINDOWS
        field.Style=null;field.FocusVisualStyle=null;
        field.FontFamily=new FontFamily("Segoe UI");
        field.CaretBrush=color("Ink");
#else
        field.FontFamily=new FontFamily(OperatingSystem.IsWindows()?"Segoe UI":"sans-serif");
        foreach(var key in new[]{"TextControlBackgroundFocused","TextControlBackgroundPointerOver","TextControlBorderBrushFocused"})
            field.Resources[key]=Brushes.Transparent;
#endif
        field.FontWeight=FontWeights.Bold;
        Scene.EditingNode=id;
        int revision=Scene.State.Revision;
        positionField=()=>{
            if(Scene.State.Revision!=revision||Scene.Selected!=id){EndInline();return;}
            var pos=Scene.Position(id);double scale=Scene.Scale;
            field.Width=AnswerMap.Width*scale;field.Height=AnswerMap.Height*scale;
            field.FontSize=AnswerMapScene.NodeFont(node)*scale;
            var style=Scene.State.Styles.GetValueOrDefault(id);
            field.Padding=new Thickness(AnswerMapScene.TextInset(style)*scale,
                0,(node.Children.Count>0?32:11)*scale,AnswerMapScene.HasBadge(style)?20*scale:0);
            Canvas.SetLeft(field,pos.X-field.Width/2);
            Canvas.SetTop(field,pos.Y-field.Height/2);
        };
        void Save()
        {
            if(inlineName!=field)return;
            string title=field.Text?.Trim()??"";
            EndInline();
            if(Scene.State.Revision!=revision||title==""||title==node.Title)return;
            var old=Scene.State.Styles.GetValueOrDefault(id)??new();
            _=Scene.Edit(new("style",id,Style:old with{Title=title}));
        }
        field.KeyDown+=(_,e)=>{
            if(e.Key==Key.Escape){e.Handled=true;EndInline();}
            if(e.Key==Key.Enter){e.Handled=true;Save();}
        };
        field.LostFocus+=(_,_)=>Save();
        inlineLayer.Children.Add(field);positionField();CanvasView.InvalidateVisual();field.Focus();field.SelectAll();
    }
}
