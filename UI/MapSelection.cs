#if WINDOWS
using System.Windows.Automation;
using System.Windows.Input;
#else
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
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
        selectButton=IconButton("M2 8V3H7 M10 3H14 M17 3H22V8 M22 11V14 M22 17V21H17 M14 21H10 M7 21H2V17 M2 14V11",
            "Выделить несколько узлов или протянуть рамку",()=>{
            if(Blocked)return;
            Scene.SelectionTool();
            CanvasView.Focus();
        });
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

    void BatchColor()
    {
        if(Blocked)return;
        var fields=Sheet("Цвет выделенных узлов");
        var buttons=new WrapPanel();var feedback=Label("","Error");
        var ids=Scene.Selection;int revision=Scene.State.Revision;
        for(int i=0;i<AnswerMapScene.Colors.Length;i++)
        {
            int index=i;
            var name=AnswerMapScene.Colors[i];
            buttons.Children.Add(Tool(name,name,()=>{
                if(Scene.State.Revision!=revision){feedback.Text="Выделение устарело.";return;}
                _=CommitEdit(new("color-set",Target:index,Selection:ids),feedback);
            },true));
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

    void EndInline()
    {
        if(inlineName==null)return;
        var old=inlineName;inlineName=null;Children.Remove(old);
        CanvasView.Focus();
    }

    internal void Inline(int id,bool create,bool sibling=false)
    {
        if(Blocked||!Scene.Writable||Scene.Linking||Scene.SelectionCount>1)return;
        var node=Scene.Map.Nodes[id];
        int parent=sibling&&node.Parent>=0?node.Parent:id;
        var pos=Scene.Position(id);
        var field=inlineName=Input(create?"Новый узел":"Название на карте",create?"":node.Title,160);
#if WINDOWS
        double w=CanvasView.ActualWidth,h=CanvasView.ActualHeight;
#else
        double w=CanvasView.Bounds.Width,h=CanvasView.Bounds.Height;
#endif
        field.Width=Math.Clamp(w-12,80,252);field.FontSize=14;
        field.HorizontalAlignment=HorizontalAlignment.Left;field.VerticalAlignment=VerticalAlignment.Top;
        double x=pos.X-field.Width/2,y=pos.Y-17+(create?48:0);
        field.Margin=new Thickness(Math.Clamp(x,3,Math.Max(3,w-field.Width-4)),Math.Clamp(y,4,Math.Max(4,h-40)),0,0);
        int revision=Scene.State.Revision;
        void Save()
        {
            if(inlineName!=field)return;
            string title=field.Text?.Trim()??"";
            EndInline();
            if(Scene.State.Revision!=revision||title==""||!create&&title==node.Title)return;
            if(create)_=Scene.Edit(new("create",parent,Style:new(title)));
            else
            {
                var old=Scene.State.Styles.GetValueOrDefault(id)??new();
                _=Scene.Edit(new("style",id,Style:old with{Title=title}));
            }
        }
        field.KeyDown+=(_,e)=>{
            if(e.Key==Key.Escape){e.Handled=true;EndInline();}
            if(e.Key==Key.Enter){e.Handled=true;Save();}
        };
        field.LostFocus+=(_,_)=>Save();
        SetRow(field,1);Children.Add(field);field.Focus();field.SelectAll();
    }
}
