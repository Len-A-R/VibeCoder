#if WINDOWS
using System.Windows.Automation;
using System.Windows.Input;
#else
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
#endif

namespace VibeCoder;

internal sealed partial class AnswerMapPane
{
    MapDetails Data(int id)=>Scene.State.Styles.GetValueOrDefault(id)?.Details??new();

    void FormActions(StackPanel form,int revision,Func<MapEdit> apply,Func<MapEdit>? clear=null)
    {
        var error=Label("","Error");form.Children.Add(error);
        var actions=new WrapPanel();
        void Submit(Func<MapEdit> make)
        {
            if(Scene.State.Revision!=revision){error.Text="Карта изменилась. Откройте форму заново.";return;}
            try{_=CommitEdit(make(),error);}catch(Exception ex){error.Text=ex.Message.Short();}
        }
        actions.Children.Add(Tool("Сохранить","Применить к узлам",()=>Submit(apply),true));
        actions.Children.Add(Tool("Отмена","Закрыть без изменений",CloseOverlay));
        if(clear!=null)actions.Children.Add(Tool("Убрать","Убрать с карты",()=>Submit(clear)));
        form.Children.Add(actions);
    }

    internal void InsertDetail(string kind)
    {
        if(Blocked||Scene.SelectionCount!=1)return;
        if(kind is "Вложение" or "Аудиозаметка" or "Локальное изображение"){MediaMenu(kind);return;}
        DetailSheet(kind);
    }

    void DetailSheet(string kind)
    {
        if(Blocked||!Scene.Writable)return;
        int revision=Scene.State.Revision,id=Scene.Selected;
        var ids=Scene.Selection;
        var style=Scene.State.Styles.GetValueOrDefault(id)??new();
        var data=Data(id);
        var summary=Scene.State.Summaries.FirstOrDefault(x=>x.Members.Order().SequenceEqual(ids.Order()));
        string old=kind switch{
            "Сводка"=>summary?.Title??"","Зона"=>data.Zone,"Ярлык"=>data.Tag,
            "Заметка"=>style.Comment,"Список дел"=>data.Checklist,"Ссылка"=>data.Url,
            "Стикер"=>data.Sticker,"Иллюстрация"=>data.Illustration,"Уравнение"=>data.Formula,_=>""};
        var form=Sheet(kind);
        string hint=kind switch{
            "Сводка"=>"Текст рядом со скобкой для выбранных узлов",
            "Зона"=>"Название зоны со сплошной рамкой",
            "Ярлык"=>"Короткая подпись под названием",
            "Список дел"=>"Одна строка на дело. Выполненные пункты отмечаются внизу карты.",
            "Ссылка"=>"Веб-адрес HTTP или HTTPS",
            "Уравнение"=>"Введите формулу. Можно использовать знаки и индексы из палитры.",
            _=>Scene.Current.Title.Short(70)};
        form.Children.Add(Label(hint));
        var input=Input(kind,old,kind switch{"Сводка"=>120,"Зона"=>48,"Ярлык"=>60,"Список дел"=>8000,
            "Заметка"=>4000,"Уравнение"=>512,"Стикер"=>24,"Иллюстрация"=>48,_=>2048});
        if(kind is "Заметка" or "Список дел" or "Уравнение")
        {
            input.Height=kind=="Уравнение"?72:140;
            input.TextWrapping=TextWrapping.Wrap;input.AcceptsReturn=kind!="Уравнение";
        }
        form.Children.Add(input);
        string[] samples=kind switch{
            "Стикер"=>["★","✓","!","?","♥","☀","⚑","◆","→","✎"],
            "Иллюстрация"=>["График","Схема","Горы","Цель"],
            "Уравнение"=>["²","³","₁","₂","√","∑","π","∞","α","β","Δ","±","×","÷","≤","≥","≠","≈","∫","∂"],
            "Зона"=>Scene.State.Styles.Values.Select(s=>s.Details?.Zone).OfType<string>().Where(x=>x!="").Distinct().Take(8).ToArray(),
            "Ярлык"=>Scene.State.Styles.Values.Select(s=>s.Details?.Tag).OfType<string>().Where(x=>x!="").Distinct().Take(8).ToArray(),
            _=>[]};
        if(samples.Length>0)
        {
            var choices=new WrapPanel();
            foreach(var value in samples)
                choices.Children.Add(Tool(value,value,()=>{
                    if(kind=="Уравнение")
                    {
                        var s=input.Text??"";
                        int p=Math.Clamp(input.CaretIndex,0,s.Length);
                        input.Text=s.Insert(p,value);input.Focus();input.CaretIndex=p+value.Length;
                    }
                    else input.Text=value;
                },value==old));
            form.Children.Add(choices);
        }
        MapEdit Write(string value)
        {
            value=value.Trim();
            if(kind=="Сводка")return new("summary",Selection:ids,Label:value);
            if(kind=="Зона")return new("zone",Selection:ids,Label:value);
            if(kind=="Ярлык")return new("metadata",Target:1,Selection:ids,Style:new(Details:new(Tag:value)));
            if(kind=="Заметка")return new("style",id,Style:style with{Comment=value});
            if(kind=="Иллюстрация"&&value!=""&&!samples.Contains(value))throw new IOException("Выберите иллюстрацию из списка.");
            var next=kind switch{
                "Список дел"=>data with{Checklist=value},
                "Ссылка"=>data with{Url=value},
                "Стикер"=>data with{Sticker=value},
                "Иллюстрация"=>data with{Illustration=value},
                "Уравнение"=>data with{Formula=value},_=>data};
            return new("metadata",id,Style:new(Details:next));
        }
        FormActions(form,revision,()=>{
            var value=input.Text??"";
            if(string.IsNullOrWhiteSpace(value))throw new IOException("Заполните поле.");
            return Write(value);
        },old==""?null:()=>Write(""));
        if(kind is not ("Стикер" or "Иллюстрация")){input.Focus();input.SelectAll();}
    }

    void TaskSheet()
    {
        if(Blocked||!Scene.Writable)return;
        var form=Sheet("Длительность и прогресс");
        var ids=Scene.Selection;
        var data=Data(Scene.Selected);
        form.Children.Add(Label(ids.Length==1?Scene.Current.Title.Short(64):"Выбрано узлов · "+ids.Length));
        var time=Input("Длительность",data.Minutes==0?"1":data.Minutes.ToString(),8);
        var unit=new ComboBox{ItemsSource=new[]{"Минуты","Часы","Дни"},SelectedIndex=data.Minutes==0?1:0,MinWidth=110,Margin=new Thickness(3)};
        var row=new WrapPanel();time.Width=120;row.Children.Add(time);row.Children.Add(unit);
        form.Children.Add(Label("Длительность","Ink",true));form.Children.Add(row);
        int start=Math.Max(0,data.Progress);
        var caption=Label("Выполнено · "+start+"%","Ink",true);form.Children.Add(caption);
        var slider=new Slider{Minimum=0,Maximum=100,Value=start,Margin=new Thickness(6),TickFrequency=1,IsSnapToTickEnabled=true};
        AutomationProperties.SetName(slider,"Прогресс");
        slider.ValueChanged+=(_,_)=>caption.Text="Выполнено · "+(int)Math.Round(slider.Value)+"%";
        form.Children.Add(slider);
        var presets=new WrapPanel();
        foreach(int percent in new[]{0,25,50,75,100})presets.Children.Add(Tool(percent+"%",percent+"%",()=>slider.Value=percent));
        form.Children.Add(presets);
        MapEdit Apply(int minutes,int percent)=>new("metadata",Target:2,Selection:ids,Style:new(Details:new(Minutes:minutes,Progress:percent)));
        FormActions(form,Scene.State.Revision,()=>{
            int factor=unit.SelectedIndex switch{1=>60,2=>1440,_=>1};
            if(!int.TryParse(time.Text,out int duration)||duration<0||duration>5256000/factor)throw new IOException("Укажите длительность целым числом.");
            return Apply(duration*factor,(int)Math.Round(slider.Value));
        },()=>Apply(0,-1));
    }

    void DetailInfo(int id,MapDetails data)
    {
        var parts=new List<string>();
        if(data.Zone!="")parts.Add("Зона · "+data.Zone);
        if(data.Tag!="")parts.Add(data.Tag);
        if(data.Progress>=0)parts.Add(AnswerMapScene.TaskText(data));
        if(data.Sticker!="")parts.Add(data.Sticker);
        if(data.Illustration!="")parts.Add(data.Illustration);
        if(parts.Count>0)footer.Children.Add(Label(string.Join("   ·   ",parts),"Brand",true));
        if(data.Formula!=""){var math=Label(data.Formula,"Ink",true);math.FontSize=17;footer.Children.Add(math);}
        if(data.Url!="")footer.Children.Add(Tool(data.Url.Short(48),data.Url,()=>_=OpenUrl(data.Url),true));
        string[] lines=data.Checklist.ReplaceLineEndings("\n").Split('\n');
        for(int i=0;i<lines.Length;i++)
        {
            int index=i;
            var line=lines[i].Trim();
            if(line=="")continue;
            bool marked=line.StartsWith("[x] ",StringComparison.OrdinalIgnoreCase);
            string title=marked||line.StartsWith("[ ] ")?line[4..]:line;
            var check=new CheckBox{IsChecked=marked,Content=Label(title,"Ink"),IsEnabled=Scene.Writable,Margin=new Thickness(4,1,4,1)};
            check.Click+=(_,_)=>{
                lines[index]=(check.IsChecked==true?"[x] ":"")+title;
                _=Scene.Edit(new("metadata",id,Style:new(Details:data with{Checklist=string.Join("\n",lines)})));
            };
            footer.Children.Add(check);
        }
        if(data.Media is {Length:>0})MediaInfo(id,data);
    }

    async Task OpenUrl(string address)
    {
        if(!Uri.TryCreate(address,UriKind.Absolute,out var uri)||uri.Scheme is not ("http" or "https"))return;
        try
        {
#if WINDOWS
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(uri.AbsoluteUri){UseShellExecute=true});
            await Task.CompletedTask;
#else
            if(TopLevel.GetTopLevel(this) is {} top)await top.Launcher.LaunchUriAsync(uri);
#endif
        }
        catch(Exception ex){footer.Children.Add(Label(ex.Message.Short(140),"Error"));}
    }
}
