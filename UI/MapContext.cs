#if WINDOWS
using System.Windows.Controls.Primitives;
#else
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
#endif

namespace VibeCoder;

internal sealed partial class AnswerMapScene
{
    internal event Action? MenuRequested;
    internal void ContextAt(double x,double y)
    {
        if(Saving||preview!=null||Linking||ZoneMode)return;
        ContextBinding=null;
        if(Mixed){MenuRequested?.Invoke();return;}
        var point=World(x,y);
        int id=Hit(x,y);
        if(id>=0)
        {
            if(!Selection.Contains(id)||SelectionCount==1)
            {
                var rect=Box(id);
                var art=Card(id).Items.FirstOrDefault(i=>i.Box.Contains(point.X-rect.Left,point.Y-rect.Top));
                Select(id);
                if(art!=null){ArtIndex=art.Index;SelectionVersion++;Notify();}
                ContextBinding=Card(id).Chips.FirstOrDefault(c=>c.Box.Contains(point.X-rect.Left,point.Y-rect.Top))?.Binding;
            }
        }
        else if(TargetPress(x,y,true))
        {
            // A context click on the small add button must never insert a branch.
            if(SummaryIndex>=0&&Bracket(SummaryIndex) is {} bracket&&
                Distance(point,new(SummaryPlus(bracket.Box,bracket.Side),bracket.Box.MidY))*Scale<=Math.Max(13,AddRadius*Scale+2))return;
            TargetPress(x,y);
        }
        else if(LinkAt(x,y) is {} link)
        {
            ClearSelection(false);EdgeSelection=link;SelectionVersion++;Notify();
        }
        else if(State.Zones.LastOrDefault(z=>ZoneCaption(z).Contains(point.X,point.Y)||
            ZoneRect(z).Contains(point.X,point.Y)) is {} zone)
        {
            ClearSelection(false);ZoneSelection=zone.Id;SelectionVersion++;Notify();
        }
        else return;
        MenuRequested?.Invoke();
    }
}

internal sealed partial class AnswerMapPane
{
    internal sealed record MapAction(string Title,Action? Run=null,bool Enabled=true,bool? Checked=null,MapAction[]? Children=null);
    static readonly MapAction SeparatorAction=new("");
    internal MapAction[] ObjectActions()
    {
        int id=Scene.Selected;
        if(Links!=null&&!Scene.Mixed&&Scene.ContextBinding is {} chip&&Scene.SelectionCount==1&&BindingsOf(id).Any(b=>b.Id==chip.Id))
            return ChipActions(id,chip);
        if(!Scene.Writable)return [new("Подробности",Properties),..LinkActions(id,Scene.SelectionCount==1&&!Scene.Mixed&&Scene.HasTopic)];
        if(Scene.Mixed)
        {
            var selected=new List<MapAction>();
            if(Scene.AlignCount>=2)selected.Add(ArrangementMenu());
            selected.Add(new("Удалить выделение",RemoveSelection));
            selected.Add(new("Снять выделение",()=>Scene.ClearSelection()));
            return selected.ToArray();
        }
        if(Scene.EdgeSelection is {} link)return [
            new("Подпись связи",()=>NameLink(link)),new("Настроить связь",Properties),
            new("Удалить связь",()=>_=Scene.Edit(new("unlink",link.From,link.To)))];
        if(Scene.ChosenZone is {} zone)return [
            new("Переименовать зону",()=>RenameZone(zone)),new("Размер и положение",Properties),new("Удалить зону",Scene.RemoveObject)];
        var ids=Scene.Selection;
        if(ids.Length==0)return [];
        bool one=ids.Length==1;
        var list=new List<MapAction>();
        var art=Scene.SelectedArt;
        if(art!=null)
        {
            list.Add(new("Изменить объект",Properties));
            if(art.Art.Kind!="sticker")list.Add(new("Удалить объект",Scene.RemoveObject));
            list.Add(SeparatorAction);
        }
        void Edit(string kind)
        {
            if(kind=="Задача")TaskSheet();
            else DetailSheet(kind);
        }
        string GroupOf(int n)=>Scene.State.Styles.GetValueOrDefault(n)?.Region??"";
        var groups=Scene.State.Styles.Values.Select(s=>s.Region).Where(s=>s!="").Distinct().Order().ToArray();
        void Assign(string name)=>_=Scene.Edit(new("group",Selection:ids,Label:name));
        var selectedGroups=ids.Select(GroupOf).Where(s=>s!="").ToHashSet();
        var groupMenu=new List<MapAction>{
            new("Создать",CreateGroup),new("Удалить",()=>{
                int[] members=Scene.State.Styles.Where(p=>selectedGroups.Contains(p.Value.Region)).Select(p=>p.Key).ToArray();
                _=Scene.Edit(new("group",Selection:members));
            },selectedGroups.Count==1)};
        if(groups.Length>0)groupMenu.Add(SeparatorAction);
        foreach(var name in groups)
        {
            bool member=ids.All(n=>GroupOf(n)==name);
            groupMenu.Add(new(name,()=>Assign(member?"":name),Checked:member));
        }
        var objects=MapCard.Objects(Data(id));
        int sticker=art?.Art.Kind=="sticker"?art.Index:Array.FindLastIndex(objects,o=>o.Kind=="sticker");
        if(AskAgent!=null&&one)list.Add(new("ИИ",Children:AssistantActions()));
        list.Add(new("Комментарий",()=>ShowNote(id,true),one));
        list.Add(SeparatorAction);
        list.Add(new("Стикер",Enabled:one,Children:[
            new("Добавить",()=>InsertDetail("Стикер")),
            new("Удалить",()=>_=Scene.Edit(new("remove-art",id,Item:sticker)),sticker>=0),
            new("Выбрать цвет",()=>StickerPalette(sticker),sticker>=0)]));
        list.Add(SeparatorAction);
        list.Add(new("Группа",Children:groupMenu.ToArray()));
        if(Scene.SelectedRegion is {} region)list.Add(new("Переименовать группу",()=>RenameGroup(region)));
        list.Add(SeparatorAction);
        list.Add(new("Ярлык",()=>Edit("Ярлык")));
        list.Add(new("Прогресс задачи",()=>Edit("Задача")));
        list.Add(new("Уравнение",()=>Edit("Уравнение"),one));
        list.Add(new("Ссылка",LinkDialog,one));
        list.Add(new("Список дел",()=>Edit("Список дел"),one));
        list.Add(SeparatorAction);
        if(LinkActions(id,one&&art==null) is {Length:>0} bound){list.AddRange(bound);list.Add(SeparatorAction);}
        if(one)
        {
            list.Add(new("Переименовать",()=>Inline(id,false)));
            list.Add(new(Scene.SelectedSummary!=null?"Изменить сводку":"Изменить узел",Properties));
        }
        if(Scene.AlignCount>=2)list.Add(ArrangementMenu());
        list.Add(new("Ветви",Children:[
            new("Переместить выше",()=>_=Scene.Reorder(-1),Scene.CanReorder(-1)),
            new("Переместить ниже",()=>_=Scene.Reorder(1),Scene.CanReorder(1)),
            SeparatorAction,new("Копировать",()=>_=Scene.CopySelection(false)),
            new("Вырезать",()=>_=Scene.CopySelection(true),!ids.Contains(0)),
            new("Вставить как дочерние",()=>_=Scene.PasteSelection(),Scene.CanPaste)]));
        list.Add(new("Удалить выделение",RemoveSelection,ids.Any(i=>i!=0)));
        return list.ToArray();
    }

    internal void ObjectMenu(bool toolbar=false)
    {
        if(Blocked)return;
        ShowActions(ObjectActions(),toolbar?moreTool:null,"Действия");
    }

    void ShowActions(MapAction[] items,Button? anchor,string caption)
    {
        if(items.Length==0)return;
#if !WINDOWS
        if(OperatingSystem.IsAndroid()||OperatingSystem.IsIOS())
        {
            void Choices(string title,MapAction[] actions)
            {
                var sheet=Sheet(title);
                foreach(var option in actions)
                {
                    if(option.Title==""){sheet.Children.Add(new Border{Height=1,Background=color("Edge"),Margin=new Thickness(4)});continue;}
                    var row=Tool((option.Checked==true?"✓  ":"")+option.Title+(option.Children==null?"":"   ›"),option.Title,()=>{
                        CloseOverlay();
                        if(option.Children is {} sub)Choices(option.Title,sub);else option.Run?.Invoke();
                    });
                    row.HorizontalAlignment=HorizontalAlignment.Stretch;row.IsEnabled=option.Enabled;
                    row.HorizontalContentAlignment=HorizontalAlignment.Left;sheet.Children.Add(row);
                }
            }
            Choices(caption,items);return;
        }
#endif
        object Make(MapAction option)
        {
            if(option.Title=="")return new Separator();
            var item=new MenuItem{Header=option.Title,IsEnabled=option.Enabled};
            if(option.Checked is {} check)
            {
#if WINDOWS
                item.IsCheckable=true;
#else
                item.ToggleType=MenuItemToggleType.CheckBox;
#endif
                item.IsChecked=check;
            }
            if(option.Children is {} sub)foreach(var child in sub)item.Items.Add(Make(child));
            if(option.Run is {} run)item.Click+=(_,e)=>{e.Handled=true;run();};
            return item;
        }
        var menu=new ContextMenu{MaxHeight=620};
        foreach(var option in items)menu.Items.Add(Make(option));
#if WINDOWS
        menu.PlacementTarget=anchor!=null?anchor:CanvasView;
        menu.Placement=anchor!=null?PlacementMode.Bottom:PlacementMode.MousePoint;menu.IsOpen=true;
#else
        menu.Placement=anchor!=null?PlacementMode.Bottom:PlacementMode.Pointer;
        menu.Open(anchor!=null?anchor:CanvasView);
#endif
    }

    void StickerPalette(int index)
    {
        var id=Scene.Selected;var data=Data(id);
        var objects=MapCard.Objects(data);
        if((uint)index>=objects.Length||objects[index].Kind!="sticker")return;
        var form=Sheet("Цвет стикера");
        var feedback=Label("","Error");
        void Apply(string color)
        {
            objects[index]=objects[index] with{Color=color};
            _=CommitEdit(new("metadata",id,Style:new(Details:MapCard.WithObjects(data,objects)),Item:index+1),feedback);
        }
        var previous=colorField;
        colorField="Цвет стикера";
        PaletteField(form,colorField,objects[index].Color,Apply,true);
        colorField=previous;
        form.Children.Add(feedback);
    }
}
