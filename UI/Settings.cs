namespace VibeCoder;

public partial class MainWindow
{
    internal void Configure(object s,RoutedEventArgs e)=>ShowSettings(jira:s==JiraButton);

    internal bool CanChangeGit=>session.Windows.All(w=>!w.GitRunning&&w.LocalChanges?.IsBusy!=true);
    internal void ShowSettings(bool jira=false,string? apiAgent=null,bool git=false,bool tools=false)
    {
        var dialog=new SettingsWindow(this,jira,apiAgent,git);
        if(tools)dialog.GitPage.Open(3);
        if(dialog.ShowDialog()!=true)return;
        foreach(var window in session.Windows.ToArray())
        {
            window.Pref.UseSettings(Pref);
            window.catalogs.Clear();window.lookups.Clear();
            window.SaveProject();window.ApplyTheme();window.LoadProject();
        }
        Flush();Info("Параметры сохранены");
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
