namespace VibeCoder;

public partial class MainWindow
{
    internal Window PromptWindow(PageState page,string title,int height)
    {
        var window=Dialog(this,page.Agent+(page.MainChat==null?"  ·  ":"  ·  Боковой чат  ·  ")+title,710,height);
        if(!IsVisible||WindowState==WindowState.Minimized)
        {
            window.ShowInTaskbar=true;
            window.WindowStartupLocation=WindowStartupLocation.CenterScreen;
        }
        return window;
    }

    internal IDisposable? RemoteQuestion(PageState page,Window dialog,string message,AgentQuestion[] questions,
        Action<Dictionary<string,string[]>> apply)
    {
        if(link is not {Running:true} device||!device.CanAnswer(page)||questions.Any(q=>q.Secret))return null;
        var prompt=new Runtime.Prompt(Guid.NewGuid().ToString("N"),message,questions.Select(q=>
            new Runtime.Question(q.Key,q.Title,q.Choices.Select(c=>c.Label).ToArray(),q.Multiple,false)).ToArray());
        device.Prompts[page.Id]=(prompt,reply=>{
            if(!dialog.IsVisible)return;
            if(reply.Accept&&reply.Answers!=null)apply(reply.Answers);
            dialog.DialogResult=reply.Accept;
        });
        session.DeviceRevision++;
        return new EndQuestion(()=>{device.Prompts.Remove(page.Id);session.DeviceRevision++;});
    }

    sealed class EndQuestion(Action finish):IDisposable
    {
        public void Dispose()=>finish();
    }

    Dictionary<string,string[]>? AskQuestions(PageState page,AgentQuestion[] questions)
    {
        var dialog=PromptWindow(page,"Нужен ваш ответ",545);
        var panel=new DockPanel{Margin=new Thickness(22)};
        var body=new StackPanel{Margin=new Thickness(0,0,14,0)};
        var answers=new Dictionary<string,string[]>();
        var collect=new List<(string Key,Func<string[]> Read)>();
        var actions=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,14,0,0)};
        var hint=Text("",13,"Error");
        actions.Children.Add(Btn("Отмена",dialog.Close));
        actions.Children.Add(Btn("Ответить",()=>{
            answers.Clear();
            foreach(var (key,read) in collect)
            {
                var response=read();
                if(response.Length==0){hint.Text="Выберите вариант или введите ответ для каждого вопроса.";return;}
                answers[key]=response;
            }
            dialog.DialogResult=true;
        },"Solid"));
        panel.Place(actions,System.Windows.Controls.Dock.Bottom);
        panel.Place(hint,System.Windows.Controls.Dock.Bottom);
        panel.Place(Text(page.Title+"   ·   "+page.Folder,13,"Muted",true));
        foreach(var q in questions)
        {
            var title=Text(q.Title,16,"Ink",true);title.Margin=new Thickness(0,17,0,9);body.Children.Add(title);
            if(q.Secret)
            {
                var password=new PasswordBox{Padding=new Thickness(8)};
                body.Children.Add(password);
                collect.Add((q.Key,()=>password.Password.Length==0?[]:[password.Password]));
                continue;
            }
            var boxes=new List<CheckBox>();
            var custom=Box("",true);custom.MinHeight=50;custom.MaxHeight=120;
            foreach(var (label,description) in q.Choices)
            {
                var choice=new CheckBox{Tag=label,Margin=new Thickness(1,4,0,6)};
                var content=new StackPanel{MaxWidth=557};
                content.Children.Add(Text(label,14,"Ink",true));
                if(description!="")content.Children.Add(Text(description,13,"Muted"));
                choice.Content=content;body.Children.Add(choice);boxes.Add(choice);
                choice.Checked+=(_,_)=>{
                    if(q.Multiple)return;
                    foreach(var b in boxes)if(b!=choice)b.IsChecked=false;
                    custom.Clear();
                };
            }
            custom.TextChanged+=(_,_)=>{
                if(!q.Multiple&&custom.Text.Trim().Length>0)foreach(var b in boxes)b.IsChecked=false;
            };
            Field(body,boxes.Count>0?"Свой вариант":"Ответ",custom);
            collect.Add((q.Key,()=>boxes.Where(b=>b.IsChecked==true).Select(b=>(string)b.Tag)
                .Append(custom.Text.Trim()).Where(v=>v.Length>0).ToArray()));
        }
        panel.Children.Add(new ScrollViewer{Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        dialog.Content=panel;
        using var pending=RemoteQuestion(page,dialog,"",questions,value=>answers=value);
        return dialog.ShowDialog()==true?answers:null;
    }
}
