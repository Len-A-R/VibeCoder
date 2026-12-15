using Microsoft.Win32;
using System.Windows.Automation;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

namespace VibeCoder;

internal partial class SettingsWindow : Window
{
    readonly MainWindow host;
    readonly Dictionary<string,TextBox> paths=[];
    readonly Dictionary<string,(PasswordBox Box,CheckBox Remove)> secrets=[];
    readonly TextBox site,user,jql;
    readonly ComboBox auth;
    readonly Func<SignalChannels> finished,question;

    internal SettingsWindow(MainWindow owner,bool jira=false,string? apiAgent=null)
    {
        host=owner;
        Owner=owner;
        MaxHeight=SystemParameters.WorkArea.Height*.94;
        InitializeComponent();
        var pref=owner.Pref;
        (pref.Dark?Dark:Light).IsChecked=true;
        finished=owner.SignalRow(SignalFields,"Агент завершил работу",MainWindow.SignalEvent.Finished,pref.OnFinished);
        question=owner.SignalRow(SignalFields,"Нужен ответ или разрешение",MainWindow.SignalEvent.Question,pref.OnQuestion);

        foreach(var agent in MainWindow.Agents)
        {
            var path=Box(pref.Paths.GetValueOrDefault(agent)??"");
            path.TextChanged+=(_,_)=>Error.Text="";
            paths.Add(agent,path);
            AutomationProperties.SetName(path,agent+" CLI");
            var row=new DockPanel();
            row.Place(Btn("Обзор…",()=>{
                var picker=new OpenFileDialog{Filter="CLI|*.exe;*.mjs"};
                if(picker.ShowDialog(this)==true)path.Text=picker.FileName;
            }),Dock.Right);
            row.Children.Add(path);
            Field(AgentFields,agent,row);
            var detected=AgentProcess.Resolve(agent,pref);
            var current=Text(detected.Length>0?detected:"Не найден",12,"Muted");
            current.Margin=new Thickness(1,3,0,0);
            AgentFields.Children.Add(current);

            var provider=agent switch{"Codex"=>"OpenAI","Claude"=>"Anthropic",_=>"Moonshot"};
            var state=Credentials.Read(Api.Key(agent))!=""?"ключ сохранён":"ключ не задан";
            Secret(ApiFields,agent,$"{provider}   ·   {agent}   ·   {state}");
        }

        site=Box(pref.Jira);
        site.TextChanged+=(_,_)=>Error.Text="";
        Field(JiraFields,"Адрес сервера Jira",site);
        var account=new UniformGrid{Columns=2};
        var mode=new StackPanel{Margin=new Thickness(0,0,8,0)};
        var login=new StackPanel{Margin=new Thickness(8,0,0,0)};
        auth=new ComboBox{ItemsSource=new[]{"Windows","Basic","Bearer"},SelectedItem=pref.JiraAuth};
        user=Box(pref.User);
        Field(mode,"Авторизация",auth);
        Field(login,"Пользователь для Basic",user);
        account.Children.Add(mode);account.Children.Add(login);JiraFields.Children.Add(account);
        Secret(JiraFields,"jira","Пароль Basic или токен Bearer");
        var hint=Text("Оставьте поле пустым, чтобы сохранить текущий пароль или токен.",12,"Muted");
        hint.Margin=new Thickness(1,4,0,0);
        JiraFields.Children.Add(hint);
        jql=Box(pref.Jql,true);jql.Height=66;
        Field(JiraFields,"Мои задачи   ·   JQL",jql);

        if(jira)ShowField(JiraTab,site);
        else if(apiAgent!=null&&secrets.TryGetValue(apiAgent,out var key))ShowField(ApiTab,key.Box);
    }

    void Secret(Panel panel,string name,string label)
    {
        var row=new DockPanel();
        var remove=new CheckBox{Content=name=="jira"?"Удалить":"Удалить ключ",Margin=new Thickness(14,0,0,0),VerticalAlignment=VerticalAlignment.Center};
        var password=new PasswordBox();
        password.PasswordChanged+=(_,_)=>Error.Text="";
        AutomationProperties.SetName(password,label);
        AutomationProperties.SetName(remove,"Удалить ключ "+name);
        secrets.Add(name,(password,remove));
        row.Place(remove,Dock.Right);row.Children.Add(password);
        Field(panel,label,row);
    }

    void ShowField(TabItem tab,FrameworkElement field)
    {
        Tabs.SelectedItem=tab;
        Dispatcher.InvokeAsync(()=>{field.Focus();field.BringIntoView();},DispatcherPriority.Input);
    }

    void Save(object sender,RoutedEventArgs e)
    {
        Error.Text="";
        var url=site.Text.Trim().TrimEnd('/');
        try{if(url!="")url=Jira.Site(url).AbsoluteUri.TrimEnd('/');}
        catch(ArgumentException ex){Error.Text=ex.Message;ShowField(JiraTab,site);return;}
        foreach(var (agent,path) in paths)
        {
            if(path.Text.Trim() is {Length:>0} p&&(!Path.IsPathFullyQualified(p)||!File.Exists(p)))
            {
                Error.Text="Файл "+agent+" не найден.";
                ShowField(AgentsTab,path);
                return;
            }
        }

        var connection=new Preferences{Jira=url,JiraAuth=(string)auth.SelectedItem,User=user.Text.Trim()};
        foreach(var (name,(box,remove)) in secrets)
        {
            if(remove.IsChecked!=true&&box.Password.Length==0)continue;
            var id=name=="jira"?Credentials.JiraKey(connection):Api.Key(name);
            try{Credentials.Set(id,remove.IsChecked==true?"":box.Password);}
            catch(Exception ex){Error.Text=ex.Message;ShowField(name=="jira"?JiraTab:ApiTab,box);return;}
        }
        try
        {
            var pref=host.Pref;
            pref.Jira=connection.Jira;pref.JiraAuth=connection.JiraAuth;pref.User=connection.User;pref.Jql=jql.Text.Trim();
            foreach(var (agent,path) in paths)pref.Paths[agent]=path.Text.Trim();
            pref.OnFinished=finished();pref.OnQuestion=question();
            pref.Dark=Dark.IsChecked==true;
            host.Flush();
            DialogResult=true;
        }
        catch(Exception ex){Error.Text=ex.Message;}
    }
}
