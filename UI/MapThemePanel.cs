using System.Text.Json;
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
    sealed record SavedTheme(MapDesign Map,TopicDesign? Root);
    static string ThemeFile=>System.IO.Path.Combine(Platform.DataDirectory,"MapThemes.json");
    static readonly string[] Variants=["Классика","Линии","Капсулы","Карточки","Орбита","Контур"];
    bool galleryOpen;
    void Appearance(MapDesign design)
    {
        if(!Blocked&&Scene.State.Design!=design)_=Scene.Edit(new("appearance",Design:design));
    }
    void DirectionField(StackPanel form)
    {
        var design=Scene.State.Design;
        Row(form,"Направление",SelectValue("Направление ветвей",
            ["По структуре","Слева направо","Справа налево","Сверху вниз","Снизу вверх"],
            (int)design.Direction,i=>Appearance(design with{Direction=(MapDirection)i})));
    }
    void MapOptions(StackPanel form)
    {
        var d=Scene.State.Design;
        var mode=Structures.First(s=>s.Key==Scene.State.Arrangement);
        var choose=Tool("","Расположение веток",()=>{galleryOpen=!galleryOpen;UpdateInspector(true);},galleryOpen);
        choose.HorizontalAlignment=HorizontalAlignment.Stretch;choose.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        choose.BorderBrush=color("Edge");choose.BorderThickness=new Thickness(1);
        choose.Padding=new Thickness(7);choose.Margin=new Thickness(2,7,2,2);
        var structure=new Shapes.Path{Data=Geometry.Parse(mode.Path),Width=66,Height=29,Stretch=Stretch.Uniform,
            Stroke=color("Brand"),StrokeThickness=1.5,Margin=new Thickness(4)};
        var caption=Label(mode.Title,"Ink",true);caption.VerticalAlignment=VerticalAlignment.Center;
        choose.Content=Columns((structure,0),(caption,1),(Label(galleryOpen?"▴":"▾","Ink"),0));
        form.Children.Add(choose);
        DirectionField(form);
        if(galleryOpen)AddGallery(form,floatingInspector);

        Section(form,"Цветовая тема");
        var palettes=AnswerMapScene.Palettes;
        int selected=Array.FindIndex(palettes,p=>p.Name==d.Theme);
        var names=palettes.Select(p=>p.Name).ToList();
        if(selected<0){selected=names.Count;names.Add(d.Theme);}
        var select=SelectValue("Цветовая тема",names.ToArray(),selected,i=>{
            if(i<palettes.Length)Appearance(d with{Theme=palettes[i].Name,Palette=palettes[i].Palette});
        });
        var tones=(d.Palette==""?"#3278CC,#348D81,#A376C8,#D18B49,#D25482,#6888A0":d.Palette).Split(',');
        var strip=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(3)};
        foreach(string hex in tones)strip.Children.Add(new Border{Background=Solid(hex),Width=12,Height=13});
        form.Children.Add(Columns((strip,0),(select,1),(Tool("＋","Сохранить пользовательскую тему",()=>ThemeSheet(true)),0)));
        for(int row=0;row<2;row++)
        {
            Button Item(int v)
            {
                bool active=v==d.Variant;
                var b=Tool("",Variants[v],()=>Appearance(d with{Variant=v}),active);
                b.MinWidth=0;b.Padding=new Thickness(1);b.Margin=new Thickness(2);
                b.HorizontalAlignment=HorizontalAlignment.Stretch;
                b.BorderBrush=color(active?"Brand":"Edge");b.BorderThickness=new Thickness(active?2:1);
                var preview=new Canvas{Width=76,Height=43};
                for(int k=0;k<4;k++)
                {
                    bool left=k<2,top=k%2==0;
                    int x=left?20:56,y=top?10:33;
                    var brush=Solid(tones[k]);
                    var curve=new Shapes.Path{Stroke=brush,StrokeThickness=1.1,Data=Geometry.Parse(
                        $"M38 21 C{(left?25:51)} 21 {(left?31:45)} {y} {x} {y}")};
                    preview.Children.Add(curve);
                    var card=new Border{Width=18,Height=v==1||v==4?1:7,CornerRadius=new CornerRadius(v==2?4:v==3?0:2),
                        BorderBrush=brush,Background=v==2?brush:color("Paper"),BorderThickness=new Thickness(v==5?0:1)};
                    Canvas.SetLeft(card,left?2:56);Canvas.SetTop(card,y-card.Height/2);preview.Children.Add(card);
                }
                var root=new Border{Width=22,Height=12,CornerRadius=new CornerRadius(v is 2 or 4?6:v==3?0:3),
                    BorderBrush=Solid(tones[0]),Background=v is 2 or 3?Solid(tones[0]):color("Paper"),BorderThickness=new Thickness(1.3)};
                Canvas.SetLeft(root,27);Canvas.SetTop(root,15);preview.Children.Add(root);
                b.Content=new Viewbox{Child=preview,Stretch=Stretch.Uniform,Height=43};return b;
            }
            int first=row*3;
            form.Children.Add(Columns((Item(first),1),(Item(first+1),1),(Item(first+2),1)));
        }
        ColorRow(form,"Цвет фона",d.Background,s=>Appearance(d with{Background=s}));
        Section(form,"Оформление карты");
        Row(form,"Шрифт",FontField("Глобальный шрифт",d.Font,s=>Appearance(d with{Font=s})));
        Row(form,"Толщина линий",ThicknessField("Толщина ветвей",d.Thickness,i=>Appearance(d with{Thickness=i})));
        Switch(form,"Цветные ответвления",d.Colored,b=>Appearance(d with{Colored=b}));
        ColorRow(form,"Цвет ветвей",d.BranchColor,s=>Appearance(d with{BranchColor=s,Colored=s==""}));
        Section(form,"Стиль карты");
        Switch(form,"Выровнять карту",d.Balance,b=>Appearance(d with{Balance=b}));
        Switch(form,"Компактная карта",d.Compact,b=>Appearance(d with{Compact=b}));
        Section(form,"Отображение тем");
        Switch(form,"Подгонять узлы под текст",d.AutoSize,b=>Appearance(d with{AutoSize=b}));
        Switch(form,"Одинаковая ширина тем",d.Uniform,b=>Appearance(d with{Uniform=b}));
        Switch(form,"Показать все заметки",d.Notes,b=>Appearance(d with{Notes=b}));
        Switch(form,"Автоцвет плавающих тем",d.AutoFloat,b=>Appearance(d with{AutoFloat=b}));
        Section(form,"Связи");
        Switch(form,"Цвет линии по теме",d.ThemedLinks,b=>Appearance(d with{ThemedLinks=b}));
        Section(form,"Дополнительные параметры");
        Switch(form,"Свободное размещение веток",d.Free,b=>Appearance(d with{Free=b}));
        Switch(form,"Гибкая плавающая тема",d.Flexible,b=>Appearance(d with{Flexible=b}));
        Switch(form,"Наложение тем",d.Overlap,b=>Appearance(d with{Overlap=b}));
        Row(form,"Шрифт CJK",FontField("Шрифт CJK",d.Cjk,s=>Appearance(d with{Cjk=s})));
        form.Children.Add(Tool("Пользовательские темы","Пользовательские темы",()=>ThemeSheet(false),true));
    }

    void ThemeSheet(bool create)
    {
        if(Blocked)return;
        var fields=Sheet("Пользовательские темы");
        var feedback=Label("","Error");
        fields.Children.Add(feedback);
        List<SavedTheme> themes;
        try
        {
            themes=File.Exists(ThemeFile)?JsonSerializer.Deserialize<List<SavedTheme>>(File.ReadAllText(ThemeFile))??[]:[];
            if(themes.Any(t=>t==null||!AnswerMap.ThemeValid(t.Map)))throw new IOException("Повреждён файл тем.");
        }
        catch(Exception e){feedback.Text=e.Message;return;}
        bool Save(List<SavedTheme> next)
        {
            try
            {
                var temp=ThemeFile+".tmp";
                File.WriteAllText(temp,JsonSerializer.Serialize(next));
                File.Move(temp,ThemeFile,true);
                return true;
            }
            catch(Exception e){feedback.Text=e.Message;return false;}
        }
        if(create)
        {
            fields.Children.Add(Label("Сохраняются оформление карты и стиль корневого узла на этом устройстве."));
            var input=Input("Название темы","Моя тема "+(themes.Count+1),60);fields.Children.Add(input);
            void Add()
            {
                string name=input.Text?.Trim()??"";
                if(name==""||themes.Any(t=>t.Map.Theme==name)||AnswerMapScene.Palettes.Any(p=>p.Name==name))
                {feedback.Text="Введите уникальное название темы.";return;}
                var d=Scene.State.Design with{Theme=name};
                if(!AnswerMap.ThemeValid(d)||!Save([..themes,new(d,Scene.State.Styles.GetValueOrDefault(0)?.Design)]))return;
                CloseOverlay();Appearance(d);
            }
            fields.Children.Add(Tool("Сохранить","Сохранить тему",Add,true));
            input.KeyDown+=(_,e)=>{if(e.Key==Key.Enter){e.Handled=true;Add();}};
            input.Focus();input.SelectAll();return;
        }
        if(themes.Count==0)fields.Children.Add(Label("Здесь появятся сохранённые темы."));
        foreach(var theme in themes)
        {
            var name=theme.Map.Theme;
            var apply=Tool(name.Short(32),"Применить тему "+name,()=>{
                CloseOverlay();_=Scene.Edit(new("theme",Design:theme.Map,Topic:theme.Root));
            },true);
            var remove=Tool("×","Удалить тему "+name,()=>{
                if(!Save(themes.Where(t=>t!=theme).ToList()))return;
                CloseOverlay();ThemeSheet(false);
            });
            fields.Children.Add(Columns((apply,1),(remove,0)));
        }
        fields.Children.Add(Tool("＋ Сохранить текущую тему","Добавить тему",()=>{CloseOverlay();ThemeSheet(true);}));
    }
}
