#if WINDOWS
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
    internal void Properties()
    {
        if(Blocked)return;
        OpenInspector(2);
    }
    void FillProperties(StackPanel form)
    {
        if(Scene.SelectedSummary is {} selectedSummary)
        {
            form.Children.Add(Label("Сводка","Ink",true));
            var title=Input("Название сводки",selectedSummary.Title,160);
            form.Children.Add(title);title.IsReadOnly=!Scene.Writable;
            if(Scene.Writable)
            {
                form.Children.Add(Tool("Добавить подтему","Добавить подтему сводки",()=>_=Scene.Edit(new("child",selectedSummary.Topic)),true));
                if(Scene.Current.Children.Count>0)form.Children.Add(Label("Если убрать сводку, её подтемы останутся у корня карты."));
                FormActions(form,Scene.State.Revision,()=>new("summary",Selection:selectedSummary.Members,Label:
                    string.IsNullOrWhiteSpace(title.Text)?throw new IOException("Введите название сводки."):title.Text),
                    ()=>new("summary",Selection:selectedSummary.Members));
            }
        }
        if(Scene.ChosenZone is {} zone)
        {
            form.Children.Add(Label("Зона","Ink",true));
            var title=Input("Название зоны",zone.Title,80);form.Children.Add(title);
            TextBox Number(string label,double v)
            {
                form.Children.Add(Label(label));
                var field=Input(label,Math.Round(v).ToString(),9);form.Children.Add(field);return field;
            }
            var x=Number("X",zone.X);var y=Number("Y",zone.Y);
            var w=Number("Ширина",zone.Width);var h=Number("Высота",zone.Height);
            int Read(TextBox input)=>int.TryParse(input.Text,out var value)?value:throw new IOException("Введите целое число.");
            FormActions(form,Scene.State.Revision,()=>new("change-zone",Zone:zone with{
                Title=title.Text?.Trim()??"",X=Read(x),Y=Read(y),Width=Read(w),Height=Read(h)}),
                ()=>new("drop-zone",Zone:zone));
            return;
        }
        if(Scene.EdgeSelection is {} link)
        {
            form.Children.Add(Label("Связь","Ink",true));
            form.Children.Add(Label(Scene.Map.Nodes[link.From].Title.Short(48)+" → "+Scene.Map.Nodes[link.To].Title.Short(48)));
            var name=Input("Название связи",link.Label,100);form.Children.Add(name);
            if(!Scene.Writable){name.IsReadOnly=true;return;}
            FormActions(form,Scene.State.Revision,()=>new("relabel",link.From,link.To,name.Text??""),
                ()=>new("unlink",link.From,link.To));
            form.Children.Add(Tool("Сбросить изгиб","Вернуть автоматическую форму",()=>_=Scene.Edit(new("route",link.From,link.To))));
            return;
        }
        if(Scene.SelectedArt is {} item)
        {
            int id=Scene.Selected;
            var art=item.Art;
            form.Children.Add(Label(art.Kind switch{"sticker"=>"Стикер","image"=>"Изображение",_=>"Иллюстрация"},"Ink",true));
            var data=Data(id);
            if(art.Kind=="image")
            {
                var image=data.Media!.First(a=>a.Id==art.Value);
                form.Children.Add(Tool(image.Name.Short(28),"Открыть изображение",()=>_=OpenMedia(image,true),true));
            }
            else
            {
                form.Children.Add(Label(art.Value));
                if(Scene.Writable)
                {
                    var choices=new WrapPanel();
                    string[] values=art.Kind=="sticker"?["★","✓","!","?","♥","☀","⚑","◆","→","✎"]:["График","Схема","Горы","Цель"];
                    foreach(string value in values)
                        choices.Children.Add(Tool(value,"Выбрать "+value,()=>{
                            var objects=MapCard.Objects(data);
                            objects[item.Index]=art with{Value=value};
                            _=Scene.Edit(new("metadata",id,Style:new(Details:MapCard.WithObjects(data,objects)),Item:item.Index+1));
                        },value==art.Value));
                    form.Children.Add(choices);
                }
            }
            if(!Scene.Writable)return;
            if(art.Kind!="image")form.Children.Add(Tool("Добавить ещё","Добавить объект",()=>InsertDetail(art.Kind=="sticker"?"Стикер":"Иллюстрация")));
            form.Children.Add(Label("Положение относительно текста"));
            var position=new ComboBox{ItemsSource=new[]{"Сверху","Справа","Снизу","Слева"},SelectedIndex=art.Side,Margin=new Thickness(3)};
            form.Children.Add(position);
            form.Children.Add(Label("Размер по длинной стороне"));
            var size=Input("Размер объекта",Math.Round(art.Size).ToString(),3);form.Children.Add(size);
            form.Children.Add(Label("От 18 до 480. Пропорции сохраняются."));
            FormActions(form,Scene.State.Revision,()=>{
                if(!int.TryParse(size.Text,out int pixels)||pixels is <18 or >480)throw new IOException("Размер должен быть от 18 до 480.");
                return new("place-art",id,id,X:pixels,Y:position.SelectedIndex,Item:item.Index);
            },()=>new("remove-art",id,Item:item.Index));
            form.Children.Add(Tool("К свойствам узла","Свойства родительского узла",Scene.DeselectObject));
            return;
        }
        if(Scene.SelectionCount>1)
        {
            form.Children.Add(Label("Выделено · "+Scene.SelectionCount,"Ink",true));
            if(Scene.Writable)
            {
                form.Children.Add(Tool("Назначить ярлык","Изменить ярлыки",()=>DetailSheet("Ярлык")));
                form.Children.Add(Tool("Длительность и прогресс","Параметры задач",TaskSheet));
                form.Children.Add(Tool("Группа","Изменить группу",GroupSheet));
                if(Scene.SelectedRegion!=null)form.Children.Add(Tool("Разгруппировать","Убрать из области",()=>_=Scene.Edit(new("group",Selection:Scene.Selection))));
                form.Children.Add(Tool("Удалить выделение","Удалить выделенные ветки",RemoveSelection));
            }
            return;
        }
        var node=Scene.Current;
        if(Scene.SelectedSummary==null)
        {
            if(Scene.Writable)NodeFields(form);
            else form.Children.Add(Label(node.Title,"Ink",true));
        }
        var style=Scene.State.Styles.GetValueOrDefault(node.Id);
        if(style?.Details!=null)DetailInfo(form,node.Id,style.Details);
        if(style?.Comment.Length>0)form.Children.Add(Tool("Заметка","Открыть заметку",()=>ShowNote(node.Id)));
        if(Scene.Writable)
        {
            var links=new WrapPanel();
            links.Children.Add(Tool("Ярлык","Изменить ярлык",()=>DetailSheet("Ярлык")));
            links.Children.Add(Tool("Задача","Параметры задачи",TaskSheet));
            links.Children.Add(Tool("Уравнение","Изменить уравнение",()=>DetailSheet("Уравнение")));
            links.Children.Add(Tool("Ссылка","Изменить ссылку",()=>DetailSheet("Ссылка")));
            links.Children.Add(Tool("Список дел","Изменить список дел",()=>DetailSheet("Список дел")));
            form.Children.Add(links);
        }
        if(node.SourceIndex>=0)
        {
            form.Children.Add(Label("Исходный фрагмент","Muted",true));
            form.Children.Add(excerpt(node));
        }
        foreach(var edge in Scene.Related)
        {
            var other=edge.From==node.Id?edge.To:edge.From;
            string label=(edge.From==node.Id?"→ ":"← ")+(edge.Label==""?"":edge.Label+" · ")+Scene.Map.Nodes[other].Title;
            form.Children.Add(Tool(label.Short(30),label,()=>_=Scene.Reveal(other)));
        }
        foreach(var summary in Scene.State.Summaries.Where(s=>s.Members.Contains(node.Id)))
            form.Children.Add(Tool("Сводка · "+summary.Title.Short(24),summary.Title,()=>_=Scene.Reveal(summary.Topic)));
    }

    void RenameZone(MapZone zone)
    {
        if(Blocked||!Scene.Writable)return;
        var field=inlineName=Input("Название зоны",zone.Title,80);
        field.Margin=new Thickness(0);field.Width=190;
        int revision=Scene.State.Revision;
        positionField=()=>{
            if(Scene.State.Revision!=revision){EndInline();return;}
            var pos=Scene.Screen(new((float)zone.X,(float)zone.Y));
            Canvas.SetLeft(field,Math.Clamp(pos.X,2,Math.Max(2,Scene.ViewWidth-196)));
            Canvas.SetTop(field,Math.Clamp(pos.Y-32,2,Math.Max(2,Scene.ViewHeight-36)));
        };
        void Save()
        {
            if(inlineName!=field)return;
            string name=field.Text?.Trim()??"";
            EndInline();
            if(Scene.State.Revision==revision&&name!=""&&name!=zone.Title)
                _=Scene.Edit(new("change-zone",Zone:zone with{Title=name}));
        }
        field.KeyDown+=(_,e)=>{
            if(e.Key==Key.Escape){e.Handled=true;EndInline();}
            if(e.Key==Key.Enter){e.Handled=true;Save();}
        };
        field.LostFocus+=(_,_)=>Save();
        inlineLayer.Children.Add(field);positionField();field.Focus();field.SelectAll();
    }
}
