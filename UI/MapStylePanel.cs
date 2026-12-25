#if WINDOWS
using System.Windows.Automation;
using System.Windows.Input;
using Element=System.Windows.FrameworkElement;
using Shapes=System.Windows.Shapes;
#else
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Input;
using Element=Avalonia.Controls.Control;
using Shapes=Avalonia.Controls.Shapes;
using FontWeights=Avalonia.Media.FontWeight;
#endif

namespace VibeCoder;

internal sealed partial class AnswerMapPane
{
    void StylePanel(StackPanel form)
    {
        if(Scene.EdgeSelection is {} link)
        {
            var design=link.Design??LinkDesign.Default;
            void Edge(LinkDesign? look)=>_=Scene.Edit(new("link-format",link.From,link.To,Link:look));
            StrokeFields(form,"Связь",design.Stroke,s=>Edge(design with{Stroke=s}),true);
            TextFields(form,design.Text,t=>Edge(design with{Text=t}));
            Reset(form,()=>Edge(null));
            return;
        }
        int id=Scene.Selected;
        var state=Scene.State;
        var kind=Scene.InspectorTarget;
        var region=Scene.SelectedRegion;
        var zone=Scene.ChosenZone;
        int[] selection=Scene.Selection;
        var value=zone?.Design??
            (region!=null?state.Regions.GetValueOrDefault(region):null)??
            (kind is "summary" or "root" or "node" or "multi"?state.Format(id):new());
        void Set(TopicDesign? style)
        {
            if(Blocked||Scene.State!=state)return;
            _=Scene.Edit(kind switch{
                "region"=>new("region-format",Label:region!,Topic:style),
                "zone"=>new("change-zone",Zone:zone! with{Design=style}),
                _=>new(style==null?"reset-style":"format",id,Selection:selection,Topic:style)
            });
        }
        if(kind=="summary")StrokeFields(form,"Линия сводки",value.Brace??new(),s=>Set(value with{Brace=s}),brace:true);
        if(kind is "node" or "multi")
        {
            Section(form,kind=="multi"?"Выделено · "+selection.Length:"Стиль узла");
            form.Children.Add(SelectValue("Стиль узла",["Из темы карты","Основная тема","Карточка","Капсула","Подчёркнутый","Шестиугольник"],
                value.Preset,i=>Set(value with{Preset=i,Shape=0})));
        }
        Section(form,kind switch{"summary"=>"Тема сводки","region"=>"Группа","zone"=>"Зона","root"=>"Корневой узел",_=>"Форма"});
        Row(form,"Форма",SelectValue("Форма",["Из темы","Скруглённая","Прямоугольник","Капсула","Овал","Шестиугольник","Линия"],
            value.Shape,i=>Set(value with{Shape=i})));
        void Paint(string title,string field,string[] options,int index,string hex,Action<int> change,Action<string> tint)
        {
            Row(form,title,Columns((SelectValue(title,options,index,change),1),(ColorField(field,hex),.48)),2.3);
            PaletteField(form,field,hex,tint);
        }
        Paint("Заливка","Цвет заливки",["Из темы","Нет","Цвет","Градиент"],value.Fill,value.FillColor,
            i=>Set(value with{Fill=i}),s=>Set(value with{FillColor=s,Fill=s!=""&&value.Fill<2?2:value.Fill}));
        Paint("Граница","Цвет границы",["Из темы","Нет","Сплошная","Штрихи","Точки"],value.Border,value.BorderColor,
            i=>Set(value with{Border=i}),s=>Set(value with{BorderColor=s,Border=s!=""&&value.Border<2?2:value.Border}));
        Row(form,"Толщина",ThicknessField("Толщина границы",value.BorderWidth,i=>Set(value with{BorderWidth=i})));
        if(kind is not ("region" or "zone"))
            LengthField(form,value.Width,Scene.Card(id).Width,
                i=>Set(value with{Width=i}));
        TextFields(form,value.Text??new(),t=>Set(value with{Text=t}));
        if(kind is "region" or "zone"){Reset(form,()=>Set(null));return;}
        if(kind!="summary")
        {
            Section(form,"Структура");
            if(kind=="root")
            {
                form.Children.Add(SelectValue("Вид карты",Structures.Select(s=>s.Title).ToArray(),
                    Array.FindIndex(Structures,s=>s.Key==state.Arrangement),i=>_=SelectStructure(Structures[i].Key,false)));
                DirectionField(form);
                form.Children.Add(SelectValue("Порядок ветвей",["Поочерёдно","По часовой стрелке","Против часовой стрелки"],
                    state.Design.Order,i=>Appearance(state.Design with{Order=i})));
            }
            else form.Children.Add(SelectValue("Структура ветки",["Как у родителя","Слева направо","Справа налево","Сверху вниз",
                "Снизу вверх","Список","В обе стороны"],value.Structure,i=>Set(value with{Structure=i})));
        }
        bool inherit=value.InheritBranchShape||id!=0&&value.Branch==null;
        StrokeFields(form,"Ответвления",Scene.BranchStyle(id),
            s=>Set(value with{Branch=s,InheritBranchShape=inherit}),inherit:inherit,branchShape:shape=>{
                if(!Blocked&&Scene.State==state)_=Scene.Edit(new("branch-shape",id,shape,Selection:selection));
            });
        if(kind=="root")Switch(form,"Цветные ответвления",state.Design.Colored,v=>Appearance(state.Design with{Colored=v}));
        if(kind is "node" or "multi")
        {
            Row(form,"Нумерация",SelectValue("Нумерация",["Нет","1.  2.  3.","1)  2)  3)","A.  B.  C.","1.1  1.2"],value.Numbering,
                i=>Set(value with{Numbering=i})));
            if(kind=="node")form.Children.Add(Tool("Применить к узлам этого уровня","Применить к элементам того же уровня",
                ()=>_=Scene.Edit(new("format-level",id)),true));
        }
        if(kind!="summary")NodeTones(form);
        Reset(form,()=>Set(null));
    }
    void Reset(StackPanel form,Action action)
    {
        var reset=Tool("Сбросить настройки стиля","Сбросить настройки стиля",action);
        reset.Margin=new Thickness(2,10,2,6);reset.HorizontalAlignment=HorizontalAlignment.Stretch;
        reset.Background=color("Tint");form.Children.Add(reset);
    }

    void NodeTones(StackPanel form)
    {
        Section(form,"Цвет узлов");
        var choices=new WrapPanel();
        for(int i=0;i<AnswerMapScene.Colors.Length;i++)
        {
            int index=i;
            bool active=Scene.Selection.All(id=>(Scene.State.Styles.GetValueOrDefault(id)?.Color??0)==i);
            var b=Tool(i==0?"Авто":active?"✓":"●",AnswerMapScene.Colors[i],()=>{
                if(!Blocked)_=Scene.Edit(new("color-set",Target:index,Selection:Scene.Selection));
            },active);
            if(i!=0)
            {
                var c=AnswerMapScene.customLight[i-1];
                var tone=new SolidColorBrush(Color.FromRgb(c.Red,c.Green,c.Blue));
                b.Foreground=active?Brushes.White:tone;if(active)b.Background=tone;
                b.FontSize=17;
            }
            choices.Children.Add(b);
        }
        form.Children.Add(choices);
    }

    void StrokeFields(StackPanel form,string title,MapStroke line,Action<MapStroke> change,bool edge=false,bool brace=false,
        bool inherit=false,Action<int>? branchShape=null)
    {
        Section(form,title);
        var shape=branchShape!=null
            ?SelectValue("Форма · "+title,["Как у родителя","Кривая","Прямая","Ступени","Угол"],
                inherit?0:line.Shape+1,i=>branchShape(i-1))
            :SelectValue("Форма · "+title,brace?["Дуга","Прямая","Скобка","Фигурная"]:
                ["Кривая","Прямая","Ступени","Угол","Скруглённые ступени"],line.Shape,i=>change(line with{Shape=i}));
        if(branchShape!=null&&Scene.Selected==0)
        {
            const string hint="Для корня «Как у родителя» возвращает стандартную форму карты.";
#if WINDOWS
            shape.ToolTip=hint;
#else
            ToolTip.SetTip(shape,hint);
#endif
        }
        Row(form,"Форма",shape);
        string[] markers=["Нет","Точка","Стрелка","Ромб","Квадрат"];
        var dash=SelectValue("Линия · "+title,["Сплошная","Штрихи","Точки","Штрих-точка"],line.Dash,i=>change(line with{Dash=i}));
        if(brace)Row(form,"Линия",dash);
        else
        {
            var end=SelectValue("Конец · "+title,markers,line.End,i=>change(line with{End=i}));
            if(edge)
            {
                var start=SelectValue("Начало связи",markers,line.Start,i=>change(line with{Start=i}));
                form.Children.Add(Columns((Label("Начало"),1),(Label("Линия"),1.2),(Label("Конец"),1)));
                form.Children.Add(Columns((start,1),(dash,1.2),(end,1)));
            }
            else
            {
                form.Children.Add(Columns((Label("Линия"),1.3),(Label("Конец"),1)));
                form.Children.Add(Columns((dash,1.3),(end,1)));
            }
        }
        var name="Цвет · "+title;
        Row(form,"Толщина",Columns((ThicknessField("Толщина · "+title,line.Width,i=>change(line with{Width=i})),1),
            (ColorField(name,line.Color),.66)),2.3);
        PaletteField(form,name,line.Color,c=>change(line with{Color=c}));
        if(!brace&&!edge)Switch(form,"Сужение линии",line.Taper,b=>change(line with{Taper=b}));
    }

    void TextFields(StackPanel form,MapText text,Action<MapText> change)
    {
        Section(form,"Текст");
        var family=FontField("Шрифт",text.Font,s=>change(text with{Font=s}));
        var sizes=new[]{"Авто"}.Concat(Enumerable.Range(8,65).Select(i=>i.ToString())).ToArray();
        var size=SelectValue("Размер шрифта",sizes,text.Size==0?0:text.Size-7,i=>change(text with{Size=i==0?0:i+7}));
        form.Children.Add(Columns((family,2),(size,1)));
        var weight=SelectValue("Насыщенность",["Из темы","Обычный","Средний","Жирный"],text.Weight,i=>change(text with{Weight=i}));
        form.Children.Add(Columns((weight,2),(ColorField("Цвет текста",text.Color),1)));
        PaletteField(form,"Цвет текста",text.Color,c=>change(text with{Color=c}));
        var bold=Tool("B","Жирный",()=>change(text with{Weight=text.Weight==3?1:3}),text.Weight==3);
        bold.FontWeight=FontWeights.Bold;
        var italic=Tool("I","Курсив",()=>change(text with{Italic=!text.Italic}),text.Italic);
#if WINDOWS
        italic.FontStyle=FontStyles.Italic;
#else
        italic.FontStyle=FontStyle.Italic;
#endif
        var strike=Tool("S̶","Зачёркнутый",()=>change(text with{Strike=!text.Strike}),text.Strike);
        var underline=Tool("U̲","Подчёркнутый",()=>change(text with{Underline=!text.Underline}),text.Underline);
        var casing=SelectValue("Регистр",["Как есть","АБВ","абв","Абв"],text.Case,i=>change(text with{Case=i}));
        form.Children.Add(Columns((bold,1),(italic,1),(strike,1),(underline,1),(casing,2.4)));
        Button Align(int align,string title,string path)
        {
            var b=IconButton(path,title,()=>change(text with{Align=align==text.Align?0:align}),text.Align==align,14);
            b.Width=double.NaN;b.HorizontalAlignment=HorizontalAlignment.Stretch;
            return b;
        }
        form.Children.Add(Columns((Align(1,"Слева","M2 4H22 M2 10H15 M2 16H22 M2 22H12"),1),
            (Align(2,"По центру","M2 4H22 M6 10H18 M2 16H22 M7 22H17"),1),
            (Align(3,"Справа","M2 4H22 M9 10H22 M2 16H22 M12 22H22"),1)));
    }
}
