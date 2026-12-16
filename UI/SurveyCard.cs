using System.Windows.Automation;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace VibeCoder;

internal sealed class SurveyCard : Border
{
    internal AgentSurvey Survey {get;}
    readonly Action<Dictionary<string,string[]>?> respond;
    readonly DockPanel panel=new();
    readonly Dictionary<string,string> passwords=[];
    readonly TextBlock error=Text("",12,"Error");
    readonly ScrollViewer viewer=new(){HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
    readonly Button back,submit;
    readonly TextBlock progress=Text("",12,"Muted",true);
    readonly StackPanel options=new();
    internal SurveyCard(AgentSurvey survey,Action<Dictionary<string,string[]>?> respond)
    {
        Survey=survey;this.respond=respond;
        Background=Paint("Rail");BorderBrush=Paint("Edge");BorderThickness=new Thickness(1);
        CornerRadius=new CornerRadius(14);Padding=new Thickness(14,11,14,12);
        Margin=new Thickness(16,6,16,12);
        AutomationProperties.SetLiveSetting(this,AutomationLiveSetting.Polite);
        var title=new DockPanel{Margin=new Thickness(0,0,0,7)};
        title.Place(progress,System.Windows.Controls.Dock.Right);
        title.Children.Add(Text("Нужен ваш ответ",13,"Brand",true));
        panel.Place(title);
        var actions=new DockPanel{Margin=new Thickness(0,9,0,0)};
        submit=Btn("Ответить",Next,"Solid","Отправить выбранный ответ · Ctrl+Enter");
        back=Btn("Назад",()=>{Survey.Index--;Draw();});
        back.Margin=new Thickness(0,0,5,0);
        actions.Place(submit,System.Windows.Controls.Dock.Right);
        actions.Place(back,System.Windows.Controls.Dock.Right);
        var skip=Btn("Пропустить",()=>{IsEnabled=false;respond(null);});
        skip.Foreground=Paint("Muted");skip.HorizontalAlignment=HorizontalAlignment.Left;
        actions.Children.Add(skip);
        panel.Place(actions,System.Windows.Controls.Dock.Bottom);
        error.Visibility=Visibility.Collapsed;
        panel.Place(error,System.Windows.Controls.Dock.Bottom);
        viewer.Content=options;panel.Children.Add(viewer);Child=panel;
        PreviewKeyDown+=(_,e)=>{
            if(e.Key==Key.Enter&&e.KeyboardDevice.Modifiers==ModifierKeys.Control){e.Handled=true;Next();}
        };
        Draw();
    }
    void Draw()
    {
        error.Visibility=Visibility.Collapsed;options.Children.Clear();
        var i=Survey.Index;
        var q=Survey.Questions[i];
        progress.Text=Survey.Questions.Length>1?$"{i+1} из {Survey.Questions.Length}":"";
        back.Visibility=i==0?Visibility.Collapsed:Visibility.Visible;
        submit.Content=i+1<Survey.Questions.Length?"Далее":"Ответить";
        var heading=Text(q.Title,15,"Ink",true);heading.Margin=new Thickness(0,0,8,7);
        if(q.Header!=""&&q.Header!=q.Title)options.Children.Add(Text(q.Header,12,"Muted",true));
        options.Children.Add(heading);
        if(q.Secret)
        {
            var password=new PasswordBox{Padding=new Thickness(8),Password=passwords.GetValueOrDefault(q.Key,"")};
            password.PasswordChanged+=(_,_)=>passwords[q.Key]=password.Password;
            options.Children.Add(password);
        }
        else
        {
            if(q.Multiple)options.Children.Add(Text("Можно выбрать несколько вариантов",12,"Muted"));
            if(!Survey.Selected.TryGetValue(q.Key,out var picks))Survey.Selected[q.Key]=picks=[];
            var own=Box(Survey.Text.GetValueOrDefault(q.Key,""),true);
            own.MinHeight=36;own.MaxHeight=88;own.TextWrapping=TextWrapping.Wrap;
            var buttons=new List<ToggleButton>();
            foreach(var (choice,index) in q.Choices.Select((v,n)=>(v,n)))
            {
                var lines=new StackPanel();
                lines.Children.Add(Text(choice.Label,14,"Ink",true));
                if(choice.Hint!="")lines.Children.Add(Text(choice.Hint,13,"Muted"));
                ToggleButton radio=q.Multiple?new CheckBox():new RadioButton{GroupName=Survey.Id+"-"+i};
                radio.IsChecked=picks.Contains(index);radio.VerticalAlignment=VerticalAlignment.Top;
                radio.Margin=new Thickness(0,2,10,0);
                AutomationProperties.SetName(radio,choice.Label);
                buttons.Add(radio);
                var content=new DockPanel();
                content.Place(radio,System.Windows.Controls.Dock.Left);content.Children.Add(lines);
                var box=PanelBox(content,"Paper",10);
                box.Cursor=Cursors.Hand;box.Margin=new Thickness(0,2,5,3);
                void Mark()
                {
                    bool selected=radio.IsChecked==true;
                    box.BorderBrush=Paint(selected?"Brand":"Edge");
                    box.Background=Paint(selected?"Tint":"Paper");
                    if(selected)
                    {
                        if(!q.Multiple){picks.Clear();own.Clear();}
                        picks.Add(index);
                    }
                    else picks.Remove(index);
                    error.Visibility=Visibility.Collapsed;
                }
                radio.Checked+=(_,_)=>Mark();radio.Unchecked+=(_,_)=>Mark();
                box.MouseLeftButtonUp+=(_,e)=>{
                    if(e.Handled||radio.IsMouseOver)return;
                    radio.IsChecked=!q.Multiple||radio.IsChecked!=true;
                    radio.Focus();e.Handled=true;
                };
                Mark();options.Children.Add(box);
            }
            own.TextChanged+=(_,_)=>{
                Survey.Text[q.Key]=own.Text;error.Visibility=Visibility.Collapsed;
                if(!q.Multiple&&!string.IsNullOrWhiteSpace(own.Text))
                    foreach(var b in buttons)b.IsChecked=false;
            };
            var placeholder=Text(q.Choices.Length==0?"Введите ответ…":"Свой вариант…",13,"Muted");
            placeholder.IsHitTestVisible=false;placeholder.Margin=new Thickness(11,7,0,0);
            void Hint()=>placeholder.Visibility=own.Text.Length==0?Visibility.Visible:Visibility.Collapsed;
            own.TextChanged+=(_,_)=>Hint();Hint();
            var field=new Grid{Margin=new Thickness(0,5,5,0)};
            field.Children.Add(own);field.Children.Add(placeholder);
            options.Children.Add(field);
        }
        viewer.ScrollToTop();
    }
    string[] Read(AgentQuestion q)
    {
        if(q.Secret)return passwords.GetValueOrDefault(q.Key) is {Length:>0} value?[value]:[];
        return q.Choices.Where((_,n)=>Survey.Selected.GetValueOrDefault(q.Key)?.Contains(n)==true).Select(c=>c.Label)
            .Append(Survey.Text.GetValueOrDefault(q.Key,"").Trim()).Where(x=>x!="").ToArray();
    }
    void Next()
    {
        var questions=Survey.Questions;
        if(Read(questions[Survey.Index]).Length==0)
        {error.Visibility=Visibility.Visible;error.Text="Выберите вариант или введите свой ответ.";return;}
        if(Survey.Index+1<questions.Length){Survey.Index++;Draw();return;}
        var values=questions.ToDictionary(q=>q.Key,Read);
        if(!Survey.Valid(values)){error.Visibility=Visibility.Visible;error.Text="Проверьте ответы на вопросы.";return;}
        IsEnabled=false;respond(values);
    }
}
