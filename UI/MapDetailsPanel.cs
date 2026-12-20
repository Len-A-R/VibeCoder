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

    internal void InsertDetail(string kind)=>_=InsertAndEdit(kind);
    async Task InsertAndEdit(string kind)
    {
        if(Blocked||!Scene.Writable||!Scene.HasTopic)return;
        int id=Scene.Selected;
        var ids=Scene.Selection;
        var style=Scene.State.Styles.GetValueOrDefault(id)??new();
        var data=Data(id);
        if(kind is "Вложение" or "Аудиозаметка" or "Локальное изображение"){MediaMenu(kind);return;}
        if(kind=="Стикер"){StickerPanel();return;}
        if(kind is "Ярлык" or "Задача")
        {
            bool tag=kind=="Ярлык";
            var empty=ids.Where(n=>tag?Data(n).Tag=="":Data(n).Progress<0).ToArray();
            if(empty.Length==0){if(tag)DetailSheet(kind);else TaskSheet();return;}
            await Scene.Edit(new("metadata",Target:tag?1:2,Selection:empty,
                Style:new(Details:tag?new(Tag:"Ярлык"):new(Minutes:60,Progress:0))));
        }
        else if(ids.Length!=1)return;
        else if(kind=="Заметка")
        {
            if(style.Comment!=""){ShowNote(id,true);return;}
            await Scene.Edit(new("style",id,Style:style with{Comment="Заметка"}));
        }
        else
        {
            var next=kind switch{
                "Список дел" when data.Checklist==""=>data with{Checklist="Новое дело"},
                "Ссылка" when data.Url==""&&data.Reference==null&&!data.PendingUrl=>data with{PendingUrl=true},
                "Стикер"=>MapCard.WithObjects(data,[..MapCard.Objects(data),new("sticker","★",46)]),
                "Иллюстрация"=>MapCard.WithObjects(data,[..MapCard.Objects(data),new("illustration","Горы",100)]),
                "Уравнение" when data.Formula==""=>data with{Formula="x = y"},
                _=>null};
            if(next==null){DetailSheet(kind);return;}
            await Scene.Edit(new("metadata",id,Style:new(Details:next),Item:kind is "Стикер" or "Иллюстрация"?MapCard.Objects(next).Length:0));
        }
        if(Scene.Error!=""||Scene.Selected!=id||Blocked)return;
        switch(kind)
        {
            case "Заметка":ShowNote(id,true);break;
            case "Задача":TaskSheet();break;
            case "Стикер" or "Иллюстрация":Properties();break;
            default:DetailSheet(kind);break;
        }
    }

    void DetailSheet(string kind)
    {
        if(kind=="Ссылка"){LinkDialog();return;}
        if(Blocked||!Scene.Writable)return;
        int revision=Scene.State.Revision,id=Scene.Selected;
        var ids=Scene.Selection;
        var data=Data(id);
        string old=kind switch{
            "Ярлык"=>data.Tag,
            "Список дел"=>data.Checklist,"Уравнение"=>data.Formula,_=>""};
        var form=Sheet(kind);
        string hint=kind switch{
            "Ярлык"=>"Короткая подпись под названием",
            "Список дел"=>"Одна строка на дело. Отмечайте пункты прямо в узле.",
            "Уравнение"=>"Введите формулу. Можно использовать знаки и индексы из палитры.",
            _=>Scene.Current.Title.Short(70)};
        form.Children.Add(Label(hint));
        var input=Input(kind,old,kind switch{"Ярлык"=>60,"Список дел"=>8000,
            "Уравнение"=>512,_=>2048});
        if(kind is "Список дел" or "Уравнение")
        {
            input.Height=kind=="Уравнение"?72:140;
            input.TextWrapping=TextWrapping.Wrap;input.AcceptsReturn=kind!="Уравнение";
        }
        form.Children.Add(input);
        string[] samples=kind switch{
            "Уравнение"=>["²","³","₁","₂","√","∑","π","∞","α","β","Δ","±","×","÷","≤","≥","≠","≈","∫","∂"],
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
            if(kind=="Ярлык")return new("metadata",Target:1,Selection:ids,Style:new(Details:new(Tag:value)));
            var next=kind switch{
                "Список дел"=>data with{Checklist=value},
                "Уравнение"=>data with{Formula=value},_=>data};
            return new("metadata",id,Style:new(Details:next));
        }
        FormActions(form,revision,()=>{
            var value=input.Text??"";
            if(string.IsNullOrWhiteSpace(value))throw new IOException("Заполните поле.");
            return Write(value);
        },old==""?null:()=>Write(""));
        input.Focus();input.SelectAll();
    }

    void TaskSheet()
    {
        if(Blocked||!Scene.Writable)return;
        var form=Sheet("Прогресс задачи");
        var ids=Scene.Selection;
        var data=Data(Scene.Selected);
        form.Children.Add(Label(ids.Length==1?Scene.Current.Title.Short(64):"Выбрано узлов · "+ids.Length));
        int initialUnit=data.Minutes>0&&data.Minutes%1440==0?2:data.Minutes%60==0?1:0;
        var time=Input("Длительность",(data.Minutes/(initialUnit==2?1440:initialUnit==1?60:1)).ToString(),8);
        var unit=new ComboBox{ItemsSource=new[]{"Минуты","Часы","Дни"},SelectedIndex=initialUnit,MinWidth=110,Margin=new Thickness(3)};
        var row=new WrapPanel();time.Width=105;row.Children.Add(time);row.Children.Add(unit);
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
        time.Focus();time.SelectAll();
    }

    void DetailInfo(StackPanel form,int id,MapDetails data)
    {
        var parts=new List<string>();
        if(data.Tag!="")parts.Add(data.Tag);
        if(data.Progress>=0)parts.Add(AnswerMapScene.TaskText(data));
        if(data.Sticker!="")parts.Add(data.Sticker);
        if(data.Illustration!="")parts.Add(data.Illustration);
        if(parts.Count>0)form.Children.Add(Label(string.Join("   ·   ",parts),"Brand",true));
        if(data.Formula!=""){var math=Label(data.Formula,"Ink",true);math.FontSize=17;form.Children.Add(math);}
        if(data.Url!="")form.Children.Add(Tool(data.Url.Short(48),data.Url,()=>_=OpenUrl(data.Url),true));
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
                CloseOverlay();_=Scene.Edit(new("metadata",id,Style:new(Details:data with{Checklist=string.Join("\n",lines)})));
            };
            form.Children.Add(check);
        }
        if(data.Media is {Length:>0})MediaInfo(form,id,data);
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
        catch(Exception ex){contextItems.Children.Add(Label(ex.Message.Short(140),"Error"));}
    }
}
