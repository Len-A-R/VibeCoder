using System.Windows.Threading;

namespace VibeCoder;

public partial class MainWindow
{
    bool importing,allHistory;

    internal void ShowAllHistory()
    {
        SelectCategory("chats",false);
        allHistory=true;chatSection=ChatSection.Dialogs;UpdateNav();
    }
    void ProjectChats(object sender,RoutedEventArgs e){chatSection=ChatSection.Dialogs;SelectCategory("chats",false);}

    void HistoryScopeChanged(object sender,RoutedEventArgs e)
    {
        if(!IsLoaded)return;
        ListScroll.ScrollToHome();
        QueueNav();
    }

    void HistoryMenu(object sender,RoutedEventArgs e)
    {
        Popup(ImportButton,[
            ("Диалоги всех проектов",ShowAllHistory),
            ("-",()=>{}),
            ("Загрузить новые диалоги всех проектов",()=>_=ImportLocalHistory()),
            ("Выбрать сеанс Codex в этом проекте…",()=>ImportCodex(ImportButton,new()))
        ]);
    }

    internal async Task ImportLocalHistory()
    {
        if(importing||stopping)return;
        importing=true;
        ImportButton.IsEnabled=false;
        var label=ImportButton.Content;
        ImportButton.ContentTemplate=null;
        ImportButton.Content="Чтение истории…";
        try
        {
            var known=StoredConversations.Where(p=>p.Session!="").Select(p=>p.Agent+"/"+p.Session).ToArray();
            var progress=new Progress<string>(text=>{if(importing&&!stopping)Info(text);});
            var home=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var report=await Task.Run(()=>LocalHistory.Scan(home,known,lifetime.Token,progress),lifetime.Token);
            if(stopping)return;
            Info("Сохранение диалогов…");
            await Dispatcher.Yield(DispatcherPriority.Background);
            if(stopping)return;
            var count=MergeHistory(report.Chats);
            if(count>0)
            {
                ChatAgent.SelectedIndex=0;ShowAllHistory();
            }
            Info($"Загружено диалогов: {count}  ·  "+report.Summary);
        }
        catch(OperationCanceledException) when(lifetime.IsCancellationRequested){}
        catch(Exception ex){if(!stopping)Info("Импорт истории: "+ex.GetBaseException().Message.Short());}
        finally
        {
            importing=false;
            ImportButton.Content=label;
            ImportButton.ContentTemplate=MenuButtonLabel;
            ImportButton.IsEnabled=true;
        }
    }

    internal int MergeHistory(IEnumerable<PageState> source)
    {
        var ids=StoredConversations.Where(d=>d.Session!="")
            .Select(d=>d.Agent+"/"+d.Session).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var added=source.Where(d=>d.Imported&&d.Kind==Kind.Chat&&d.Session!=""&&d.History.Count!=0&&
            !Catalog.WasRemoved(d)&&ids.Add(d.Agent+"/"+d.Session)).ToList();
        if(added.Count==0)return 0;
        Db.SaveBatch(added);
        foreach(var d in added){Observe(d);Pages.Add(d);}
        foreach(var folder in added.Select(p=>p.Folder).Distinct(StringComparer.OrdinalIgnoreCase))
            if(Directory.Exists(folder)&&!Pref.Projects.Contains(folder,StringComparer.OrdinalIgnoreCase))
                Pref.Projects.Add(folder);
        Flush();QueueNav();
        return added.Count;
    }
}
