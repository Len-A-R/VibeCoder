using Microsoft.Win32;

namespace VibeCoder;

public partial class MainWindow
{
    internal void Configure(object s,RoutedEventArgs e)
    {
        var w=Dialog(this,"Параметры VibeCoder",670,730);
        var root=new DockPanel{Margin=new Thickness(25,18,25,20)};
        var content=new StackPanel{Margin=new Thickness(0,0,14,10)};
        var dark=new CheckBox{Content="Тёмная тема",IsChecked=Pref.Dark,Margin=new Thickness(0,0,0,18)};
        content.Children.Add(dark);
        content.Children.Add(Text("Уведомления",20,"Ink",true));
        var finished=SignalRow(content,"Агент завершил работу",SignalEvent.Finished,Pref.OnFinished);
        var question=SignalRow(content,"Нужен ответ или разрешение",SignalEvent.Question,Pref.OnQuestion);
        var tip=Text("Баннеры показываются через системный трей. Их видимость зависит от настроек уведомлений Windows.",12,"Muted");
        tip.Margin=new Thickness(0,0,0,18);content.Children.Add(tip);
        content.Children.Add(Text("Агенты",20,"Ink",true));
        content.Children.Add(Text("Оставьте путь пустым для автоматического поиска. Для CLI используйте штатный вход в учётную запись.",13,"Muted"));
        Dictionary<string,TextBox> paths=[];
        Dictionary<string,PasswordBox> keys=[];
        Dictionary<string,CheckBox> clear=[];
        void Secret(string name,string label)
        {
            var row=new DockPanel();
            var remove=new CheckBox{Content="Удалить ключ",Margin=new Thickness(14,0,0,0),VerticalAlignment=VerticalAlignment.Center};
            clear[name]=remove;row.Place(remove,System.Windows.Controls.Dock.Right);
            var password=new PasswordBox{Padding=new Thickness(7,6,7,6)};
            keys[name]=password;row.Children.Add(password);
            Field(content,label,row);
        }
        foreach(var agent in Agents)
        {
            var path=Box(Pref.Paths.GetValueOrDefault(agent)??"");paths.Add(agent,path);
            var row=new DockPanel();
            row.Place(Btn("Обзор…",()=>{
                var picker=new OpenFileDialog{Filter="CLI|*.exe;*.mjs"};
                if(picker.ShowDialog(w)==true)path.Text=picker.FileName;
            }),System.Windows.Controls.Dock.Right);
            row.Children.Add(path);Field(content,agent+"   ·   CLI",row);
            var current=Text(AgentProcess.Resolve(agent,Pref) is {Length:>0} detected?detected:"Не найден",11,"Muted");
            content.Children.Add(current);
            Secret(agent,(agent=="Codex"?"OpenAI":agent=="Claude"?"Anthropic":"Moonshot")+" API"+
                (Credentials.Read(Api.Key(agent))!=""?"   ·   ключ сохранён":"   ·   ключ не задан"));
        }
        var jiraTitle=Text("Jira",20,"Ink",true);jiraTitle.Margin=new Thickness(0,24,0,0);content.Children.Add(jiraTitle);
        var site=Box(Pref.Jira);Field(content,"Адрес сервера Jira",site);
        var auth=new ComboBox{ItemsSource=new[]{"Windows","Basic","Bearer"},SelectedItem=Pref.JiraAuth};
        Field(content,"Авторизация",auth);
        var user=Box(Pref.User);Field(content,"Пользователь для Basic",user);
        Secret("jira","Пароль Basic или токен Bearer");
        var jql=Box(Pref.Jql,true);jql.Height=78;Field(content,"Мои задачи   ·   JQL",jql);
        content.Children.Add(Text("Ключи хранятся в диспетчере учётных данных Windows. Пустое поле оставляет сохранённый ключ без изменений.",13,"Muted"));
        var footer=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,15,0,0)};
        footer.Children.Add(Btn("Отмена",w.Close));
        footer.Children.Add(Btn("Сохранить",()=>{
            try
            {
                var url=site.Text.Trim().TrimEnd('/');
                if(url!="")url=Jira.Site(url).AbsoluteUri.TrimEnd('/');
                foreach(var agent in Agents)
                {
                    if(paths[agent].Text.Trim() is {Length:>0} p && (!Path.IsPathFullyQualified(p)||!File.Exists(p)))
                        throw new ArgumentException("Файл "+agent+" не найден.");
                }
                Pref.Jira=url;Pref.JiraAuth=(string)auth.SelectedItem;Pref.User=user.Text.Trim();Pref.Jql=jql.Text.Trim();
                foreach(var (name,box) in keys)
                {
                    var id=name=="jira"?Credentials.JiraKey(Pref):Api.Key(name);
                    if(clear[name].IsChecked==true)Credentials.Set(id,"");
                    else if(box.Password.Length>0)Credentials.Set(id,box.Password);
                }
                foreach(var (key,path) in paths)Pref.Paths[key]=path.Text.Trim();
                Pref.OnFinished=finished();Pref.OnQuestion=question();
                Pref.Dark=dark.IsChecked==true;Flush();catalogs.Clear();lookups.Clear();w.DialogResult=true;
            }
            catch(Exception ex){MessageBox.Show(w,ex.Message,"Настройки");}
        },"Solid"));
        root.Place(footer,System.Windows.Controls.Dock.Bottom);
        var scroll=new ScrollViewer{Content=content,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        if(s==JiraButton)scroll.Loaded+=(_,_)=>scroll.ScrollToEnd();
        root.Children.Add(scroll);w.Content=root;
        if(w.ShowDialog()==true)
        {
            SaveLayout("~");ApplyTheme();Restore("~");UpdateNav();Info("Параметры сохранены");
        }
    }

    async void SyncJira(object s,RoutedEventArgs e)
    {
        if(Pref.Jira==""){Configure(JiraButton,e);if(Pref.Jira=="")return;}
        JiraButton.IsEnabled=false;Info("Загрузка задач Jira…");
        try
        {
            var settings=System.Text.Json.JsonSerializer.Deserialize<Preferences>(System.Text.Json.JsonSerializer.Serialize(Pref))!;
            var list=await Jira.Search(settings,lifetime.Token);
            if(stopping)return;
            foreach(var d in list)
            {
                var old=Pages.Find(x=>x.Kind==Kind.Issue&&x.Folder==d.Folder&&x.Site==d.Site&&x.Ticket==d.Ticket);
                if(old==null)Add(d);
                else {old.Body=d.Body;old.Title=d.Title;old.Status=d.Status;old.Usage=d.Usage;old.JiraInfo=d.JiraInfo;}
            }
            Db.Set("issues/"+settings.Folder+"|"+settings.Jira,System.Text.Json.JsonSerializer.Serialize(list.Select(x=>x.Ticket)));
            Flush();QueueNav();Info($"Jira  ·  загружено {list.Count} задач"+(list.Count==500?" (лимит 500)":""));
        }
        catch(Exception ex){if(!stopping)Info(ex.Message);}
        finally {JiraButton.IsEnabled=true;}
    }
    async void ImportCodex(object s,RoutedEventArgs e)
    {
        if(s is not Button button)return;
        button.IsEnabled=false;
        var folder=Pref.Folder;
        using var cancel=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        cancel.CancelAfter(TimeSpan.FromSeconds(30));
        try
        {
            var list=await Codex.History(Pref,cancel.Token);
            if(stopping||folder!=Pref.Folder)return;
            if(list.Count==0){Info("В этой папке нет доступных диалогов Codex.");return;}
            Popup(button,list.Select(d=>(d.Title,(Action)(async ()=>{
                try
                {
                    if(folder!=Pref.Folder)return;
                    var existing=Pages.Find(x=>x.Agent=="Codex"&&x.Session==d.Session);
                    if(existing!=null){Open(existing);return;}
                    await Codex.ReadHistory(d,Pref,lifetime.Token);
                    if(stopping)return;
                    Add(d);Open(d);
                }
                catch(Exception ex){Info(ex.Message);}
            }))));
        }
        catch(Exception ex){if(!stopping)Info(ex.Message);}
        finally{button.IsEnabled=true;}
    }
}
