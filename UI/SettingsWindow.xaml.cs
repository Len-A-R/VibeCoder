using Microsoft.Win32;
using System.Windows.Automation;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

namespace VibeCoder;

internal partial class SettingsWindow : Window
{
    readonly MainWindow host;
    readonly MapNavigationOptions mapOptions=MapNavigationOptions.Current.Copy();
    internal string? GitRoot {get;}
    internal readonly GitSettingsPage GitPage;
    readonly Dictionary<string,TextBox> paths=[];
    readonly Dictionary<string,(PasswordBox Box,CheckBox Remove)> secrets=[];
    readonly TextBox site,user,jql;
    readonly ComboBox auth;
    readonly Func<SignalChannels> finished,question;
    string accentColor=ThemeAccent.Default;

    void ManageComponents(object sender,RoutedEventArgs args)=>ComponentSetup.Show(this);

    // Kimi Code desktop does not expose its agent. The CLI is installed from npm only on this button.
    internal Button? KimiButton {get;private set;}
    internal TextBlock? KimiStatus {get;private set;}
    readonly CancellationTokenSource closing=new();
    void KimiSetup(TextBox path,TextBlock current,string detected)
    {
        var status=Text(detected.Length>0?"":"Приложение Kimi Code и расширение VS Code не дают внешним программам доступ к агенту. "+
            "Для работы в VibeCoder нужен Kimi Code CLI. Вход в учётную запись общий с приложением.",12,"Muted");
        status.TextWrapping=TextWrapping.Wrap;status.Margin=new Thickness(1,6,0,0);
        Button button=null!;
        button=Btn(detected.Length>0?"Обновить Kimi Code CLI":"Установить Kimi Code CLI",async ()=>{
            button.IsEnabled=false;
            var progress=new Progress<string>(text=>status.Text=text);
            try
            {
                var entry=await Task.Run(()=>KimiInstall.Install(progress,closing.Token),closing.Token);
                // A manual path would hide the installed CLI.
                if(path.Text.Trim().Length>0&&!File.Exists(path.Text.Trim()))path.Text="";
                current.Text=path.Text.Trim().Length>0?path.Text.Trim():entry;
                status.Text="Kimi Code CLI установлен: "+Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(entry))))+
                    ". Если вход ещё не выполнен, войдите в приложении Kimi Code.";
                button.Content="Обновить Kimi Code CLI";
            }
            catch(OperationCanceledException) when(closing.IsCancellationRequested){}
            catch(OperationCanceledException){status.Text="Сервер npm не ответил вовремя. Повторите позже.";}
            catch(Exception ex) when(ex is System.Net.Http.HttpRequestException or IOException or InvalidOperationException or UnauthorizedAccessException or InvalidDataException)
            {
                status.Text=ex.Message.Trim();
            }
            finally{button.IsEnabled=true;}
        },"Tile","Скачать последнюю версию пакета @moonshot-ai/kimi-code из npm, проверить SHA-512 и распаковать в "+KimiInstall.Root);
        button.HorizontalAlignment=HorizontalAlignment.Left;button.Margin=new Thickness(0,8,0,0);button.Foreground=Paint("Brand");
        AgentFields.Children.Add(button);
        AgentFields.Children.Add(status);
        KimiButton=button;KimiStatus=status;
        Closed+=(_,_)=>closing.Cancel();
    }
    internal SettingsWindow(MainWindow owner,bool jira=false,string? apiAgent=null,bool git=false)
    {
        host=owner;
        Owner=owner;
        MaxHeight=SystemParameters.WorkArea.Height*.94;
        InitializeComponent();
        GitRoot=host.CurrentRepository?.Root;
        if(GitRoot==null&&Directory.Exists(host.GitScope))
            for(var dir=new DirectoryInfo(host.GitScope);dir!=null;dir=dir.Parent)
                if(Path.Exists(Path.Combine(dir.FullName,".git"))){GitRoot=dir.FullName;break;}
        MapFields.Children.Add(AnswerMapPane.SettingsFields(mapOptions,()=>{}));
        GitScroll.Content=GitPage=new GitSettingsPage(this,GitRoot);
        var pref=owner.Pref;
        (pref.Dark?Dark:Light).IsChecked=true;
        BuildAccentChoices(pref.AccentColor);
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
            if(agent=="Kimi")KimiSetup(path,current,detected);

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

        if(git)Tabs.SelectedItem=GitTab;
        else if(jira)ShowField(JiraTab,site);
        else if(apiAgent!=null&&secrets.TryGetValue(apiAgent,out var key))ShowField(ApiTab,key.Box);
    }

    void BuildAccentChoices(string saved)
    {
        foreach(var (hex,name) in ThemeAccent.Presets)
        {
            var color=ThemeAccent.Parse(hex);
            var option=new RadioButton{Tag=hex,ToolTip=name,GroupName="AccentColor",Style=(Style)FindResource("AccentChoice"),
                Background=new SolidColorBrush(color),Foreground=ThemeAccent.Luminance(color)>.18?Brushes.Black:Brushes.White};
            AutomationProperties.SetName(option,name);
            option.Checked+=(_,_)=>PreviewAccent(color,name);
            AccentChoices.Children.Add(option);
        }
        SelectAccent(ThemeAccent.Parse(saved));
    }

    internal void SelectAccent(Color color)
    {
        var choices=AccentChoices.Children.OfType<RadioButton>();
        var match=choices.FirstOrDefault(b=>((SolidColorBrush)b.Background).Color==color);
        if(match!=null){match.IsChecked=true;return;}
        foreach(var choice in choices)choice.IsChecked=false;
        PreviewAccent(color,null);
    }

    void PreviewAccent(Color color,string? name)
    {
        accentColor=$"#{color.R:X2}{color.G:X2}{color.B:X2}";
        AccentLabel.Text=name??accentColor;
        CustomSample.Visibility=name==null?Visibility.Visible:Visibility.Collapsed;
        CustomSample.Fill=new SolidColorBrush(color);
        var light=ThemeAccent.Create(color,false);
        var dark=ThemeAccent.Create(color,true);
        Light.Resources["PreviewAccent"]=light.Brand;
        Dark.Resources["PreviewAccent"]=dark.Brand;
        (host.Pref.Dark?dark:light).Apply(Resources);
    }

    void PickAccent(object sender,RoutedEventArgs e)
    {
        if(ThemeAccent.Pick(ThemeAccent.Parse(accentColor)) is {} color)SelectAccent(color);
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

    async void Save(object sender,RoutedEventArgs e)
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

        GitConfig? git;
        try
        {
            SaveButton.IsEnabled=false;
            git=await GitPage.ChangedOptions();
            if(!IsVisible)return;
            if(git!=null&&!host.CanChangeGit)throw new IOException("Дождитесь завершения операции Git.");
        }
        catch(Exception ex){Error.Text=GitOperations.Error(ex);Tabs.SelectedItem=GitTab;return;}
        finally{SaveButton.IsEnabled=true;}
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
            pref.AccentColor=accentColor;
            host.Flush();
            git?.Save(host.Db);
            mapOptions.Apply();
            DialogResult=true;
        }
        catch(Exception ex){Error.Text=ex.Message;}
    }
}
