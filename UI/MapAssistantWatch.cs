using VibeCoder.Runtime;
#if WINDOWS
using System.Windows.Automation;
#else
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
#endif

namespace VibeCoder;

internal sealed partial class AnswerMapPane
{
    internal sealed class AssistantSession
    {
        internal string? Provider;
        // The model picked for map requests, per agent and connection. Absent means the model of the dialog.
        internal readonly Dictionary<string,string> Models=[];
        internal MapEngine? AutoLinks;
        internal bool AutoUpdates;
        internal string? LastAnalysis;
    }
    internal AssistantSession Automation {get;private set;}=new();
    Func<Task<BoardOption[]>>? fetchUpdates;
    Func<BoardRef[],Task>? appendUpdates;
    CancellationTokenSource? monitoring,autoAnalysis;
    bool updating;
    readonly WrapPanel aiNotice=new(){Margin=new Thickness(9,0,9,3)};
    MapSuggestion[] pendingLinks=[];
    string? pendingSignature;

    internal void Follow(Func<Task<BoardOption[]>> fetch,Func<BoardRef[],Task> append)
    {
        fetchUpdates=fetch;appendUpdates=append;
    }

    void ToggleAutoUpdates()
    {
        if(Automation.AutoUpdates){Automation.AutoUpdates=false;NotifyAutomation();return;}
        var form=Sheet("Новые ответы диалога",420);
        form.Children.Add(Label("Пока карта открыта, завершённые ответы из связанных диалогов будут добавляться как новые ветви. Ручные правки сохранятся. Отключить обновление можно в этом же меню."));
        if(!project)form.Children.Add(Label("Карта диалога объединяет до "+AnswerMap.SourceLimit+" ответов. Исходная карта останется доступна отдельно."));
        if(Automation.AutoLinks!=null)form.Children.Add(Label("Автопоиск связей будет учитывать и новые ответы.","Brand"));
        form.Children.Add(Tool("Включить","Включить обновление из диалога",()=>{Automation.AutoUpdates=true;CloseOverlay();StartWatch();NotifyAutomation();_=CheckUpdates(true);},true));
    }

    async Task ApplyUpdates(BoardRef[] refs,int revision)
    {
        if(Scene.State.Revision!=revision||Scene.Saving)throw new IOException("Карта изменилась. Проверьте ответы ещё раз.");
        if(refs.Length==0)throw new IOException("Выберите ответы.");
        if(!project&&Scene.Map.Sources.Length+refs.Length>AnswerMap.SourceLimit)
            throw new IOException("Достигнут предел ответов. Сохраните карту в проекте или выберите меньше ответов.");
        await appendUpdates!(refs);
    }
    internal async Task CheckUpdates(bool automatic)
    {
        if(updating||fetchUpdates==null||appendUpdates==null||Blocked)return;
        updating=true;
        int revision=Scene.State.Revision;
        var panel=automatic?null:Sheet("Обновить из диалога");
        var owner=overlay;
        var status=Label("Ищу новые ответы…");
        panel?.Children.Add(status);
        try
        {
            var options=await fetchUpdates();
            if(owner!=overlay||!IsVisible||automatic&&(!Automation.AutoUpdates||monitoring==null))return;
            if(automatic)
            {
                if(options.Length>0&&Automation.AutoUpdates&&!Blocked)
                    await ApplyUpdates(options.Select(x=>x.Ref).ToArray(),revision);
                return;
            }
            if(options.Length==0){status.Text="Новых завершённых ответов нет.";return;}
            status.Text="Выберите ответы для добавления. Существующие узлы и правки сохранятся.";
            var rows=new List<(CheckBox Box,BoardRef Ref)>();
            foreach(var item in options)
            {
                var cell=new StackPanel();
                cell.Children.Add(Label(item.Title,"Ink",true));cell.Children.Add(Label(item.Detail));
                var check=new CheckBox{IsChecked=true,Content=cell,Margin=new Thickness(3),
                    HorizontalContentAlignment=HorizontalAlignment.Stretch};
                AutomationProperties.SetName(check,item.Title);panel!.Children.Add(check);rows.Add((check,item.Ref));
            }
            var error=Label("","Error");panel!.Children.Add(error);
            panel.Children.Add(Tool("Добавить выбранные","Добавить ответы в карту",()=>
                _=FileChange(()=>ApplyUpdates(rows.Where(r=>r.Box.IsChecked==true).Select(r=>r.Ref).ToArray(),revision),error),true));
        }
        catch(Exception ex)
        {
            if(automatic){Automation.AutoUpdates=false;NotifyAutomation(ex.Message.Short(170));}
            else status.Text=ex.Message.Short(180);
        }
        finally{updating=false;}
    }

    void ToggleAutoLinks()
    {
        if(Automation.AutoLinks!=null)
        {
            Automation.AutoLinks=null;autoAnalysis?.Cancel();pendingLinks=[];NotifyAutomation();return;
        }
        if(engineForMap==null||Analyze==null)return;
        var engine=EngineNow();
        var panel=Sheet("Автопоиск связей",440);
        panel.Children.Add(EngineChoice(chosen=>engine=chosen));
        panel.Children.Add(Label("Агент проверит карту сейчас и после изменений текста или структуры. Каждый поиск расходует токены и передаёт фрагменты видимых и свёрнутых тем этой модели."));
        panel.Children.Add(Label("Включается для открытой вкладки. Каждая предложенная связь требует вашего подтверждения."));
        panel.Children.Add(Tool("Включить","Включить автопоиск связей",()=>{
            Automation.AutoLinks=engine;Automation.LastAnalysis=null;CloseOverlay();StartWatch();NotifyAutomation();ScheduleSearch();
        },true));
    }

    void NotifyAutomation(string? message=null)
    {
        aiNotice.Children.Clear();
        if(top.Children.Contains(aiNotice))top.Children.Remove(aiNotice);
        if(Automation.AutoUpdates)aiNotice.Children.Add(Tool("Новые ответы  ×","Отключить обновление",ToggleAutoUpdates,true));
        if(Automation.AutoLinks!=null)aiNotice.Children.Add(Tool(autoAnalysis!=null?"Ищу связи…  ×":"Автопоиск  ×","Отключить автопоиск",ToggleAutoLinks,true));
        if(pendingLinks.Length>0)aiNotice.Children.Add(Tool("Связи · "+pendingLinks.Length,"Просмотреть найденные связи",()=>{
            if(Blocked)return;
            var results=pendingLinks;pendingLinks=[];NotifyAutomation();
            if(pendingSignature==Fingerprint())Review(results,0);
        },true));
        if(message!=null)
        {
            aiNotice.Children.Add(Label(message,"Muted"));aiNotice.Children.Add(Tool("×","Скрыть сообщение",()=>NotifyAutomation()));
        }
        if(aiNotice.Children.Count>0)top.Children.Add(aiNotice);
        if(Automation.AutoLinks==null&&!Automation.AutoUpdates)StopTimer();
    }

    string Fingerprint()
    {
        var sb=new System.Text.StringBuilder();
        foreach(var n in Scene.Map.Nodes.Where(n=>!n.Omitted))
            sb.Append(n.Id).Append('/').Append(n.Parent).Append('/').Append(n.Title.Length).Append('/').Append(n.Title);
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(sb.ToString())));
    }
    DateTime due;
    int seenRevision=-1;
    void ScheduleSearch()
    {
        if(Automation.AutoLinks==null)return;
        seenRevision=Scene.State.Revision;
        due=DateTime.UtcNow.AddSeconds(2);
    }
    void RevisionForSearch()
    {
        if(Automation.AutoLinks==null||seenRevision==Scene.State.Revision)return;
        if(pendingLinks.Length>0)
        {
            pendingLinks=pendingSignature==Fingerprint()?pendingLinks.Where(r=>!Scene.State.Links.Any(l=>
                l.From==r.From&&l.To==r.To||l.From==r.To&&l.To==r.From)).ToArray():[];
            NotifyAutomation();
        }
        ScheduleSearch();
    }

    internal async Task SearchAutomatically()
    {
        if(Automation.AutoLinks is not {} engine||Analyze==null||autoAnalysis!=null||Blocked||updating||Scene.Linking)return;
        if(engineForMap==null||EngineNow()!=engine)
        {
            Automation.AutoLinks=null;NotifyAutomation("Модель изменилась. Включите автопоиск заново.");return;
        }
        if(Scene.Map.Nodes.Count(n=>!n.Omitted)<3)return;
        string signature=Fingerprint();
        if(signature==Automation.LastAnalysis)return;
        using var cancel=autoAnalysis=new();
        NotifyAutomation();
        string? status=null;
        try
        {
            var result=await Analyze(engine,cancel.Token);
            if(cancel.IsCancellationRequested||Automation.AutoLinks!=engine||EngineNow()!=engine)return;
            if(signature!=Fingerprint()){ScheduleSearch();return;}
            Automation.LastAnalysis=pendingSignature=signature;
            pendingLinks=result.Where(r=>!Scene.State.Links.Any(l=>l.From==r.From&&l.To==r.To||l.From==r.To&&l.To==r.From)).ToArray();
            if(pendingLinks.Length==0)status="Новых связей нет.";
        }
        catch(Exception ex)
        {
            if(!cancel.IsCancellationRequested){Automation.AutoLinks=null;status=ex.Message.Short(160);}
        }
        finally{autoAnalysis=null;NotifyAutomation(status);}
    }
    async Task Watch(CancellationToken token)
    {
        var next=DateTime.UtcNow.AddSeconds(12);
        try
        {
            while(!token.IsCancellationRequested)
            {
                await Task.Delay(1000,token);
                if(!IsVisible||Blocked||editorBusy||updating||Scene.Linking)continue;
                if(Automation.AutoUpdates&&fetchUpdates!=null&&DateTime.UtcNow>=next)
                {
                    next=DateTime.UtcNow.AddSeconds(12);await CheckUpdates(true);
                }
                if(token.IsCancellationRequested)break;
                if(Automation.AutoLinks!=null&&DateTime.UtcNow>=due)
                {
                    due=DateTime.MaxValue;
                    await SearchAutomatically();
                }
            }
        }
        catch(OperationCanceledException) when(token.IsCancellationRequested){}
    }
    void StartWatch()
    {
        if(monitoring!=null||!Automation.AutoUpdates&&Automation.AutoLinks==null)return;
        monitoring=new();ScheduleSearch();NotifyAutomation();_=Watch(monitoring.Token);
    }
    void StopWatch()
    {
        activeQuestion?.Cancel();activeAnalysis?.Cancel();autoAnalysis?.Cancel();StopTimer();
    }
    void StopTimer()
    {
        monitoring?.Cancel();monitoring?.Dispose();monitoring=null;
    }
}
