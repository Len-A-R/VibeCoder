namespace VibeCoder;

public partial class MainWindow
{
    static string CatalogKey(PageState d)=>d.Folder+"|"+d.Agent+(d.Agent=="Kimi"?d.Id:"");
    internal List<ModelInfo>? LastCatalog(PageState d)=>catalogs.GetValueOrDefault(CatalogKey(d));

    internal async Task<List<ModelInfo>> Models(PageState d)
    {
        var key=CatalogKey(d);
        // Codex can be updated while a chat is open. Its cached result is only a fallback.
        if(d.Agent!="Codex"&&catalogs.TryGetValue(key,out var result))return result;
        if(lookups.TryGetValue(key,out var pending))return await pending;
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(25));
        Task<List<ModelInfo>>? task=null;
        try
        {
            task=d.Agent switch
            {
                "Codex"=>ReadCodexModels(d,timeout.Token),
                "Claude"=>Claude.Models(Pref,timeout.Token),
                _=>Kimi.Models(d,Pref,timeout.Token,id=>{if(!stopping&&d.Session=="")d.Session=id;})
            };
            lookups[key]=task;
            var models=await task;
            if(models.Count>0&&lookups.GetValueOrDefault(key)==task)catalogs[key]=models;
            return models;
        }
        finally{if(lookups.GetValueOrDefault(key)==task)lookups.Remove(key);}
    }

    Task<List<ModelInfo>> ReadCodexModels(PageState d,CancellationToken cancel)
    {
        // Resolving a newly installed executable runs --version. Keep that work off the UI thread.
        var settings=Pref.ForFolder(d.Folder);
        settings.Paths=new(Pref.Paths);
        return Task.Run(()=>Codex.Models(settings,cancel),cancel);
    }
    internal Task Send(PageState d,IAgent? testAgent=null,string? surveyReply=null)
    {
        var hooks=new AgentHooks(
            question=>session.For(d).AwaitUser(d,()=>
                {
                    var w=session.For(d).PromptWindow(d,"Требуется подтверждение",475);
                    var panel=new DockPanel{Margin=new Thickness(22)};
                    var actions=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,12,0,0)};
                    actions.Children.Add(Btn("Отклонить",w.Close,"Tile"));
                    actions.Children.Add(Btn("Разрешить один раз",()=>w.DialogResult=true,"Solid"));
                    panel.Place(actions,System.Windows.Controls.Dock.Bottom);
                    panel.Place(Text(d.Title+"\n"+d.Folder,15,"Brand",true));
                    var details=Box(question,true);details.IsReadOnly=true;details.Margin=new Thickness(0,14,0,0);
                    panel.Children.Add(details);w.Content=panel;
                    using var pending=session.For(d).RemoteQuestion(d,w,question,[],_=>{});
                    return w.ShowDialog()==true;
                }),
            questions=>session.For(d).AskQuestions(d,questions),
            ()=>{session.Changed(d);session.Flush();},
            question=>session.For(d).Signal(question?SignalEvent.Question:SignalEvent.Finished,d),
            message=>session.For(d).Info(message),
            ()=>session.For(d).ShowSettings(apiAgent:d.Agent));
        return AgentExecution.Run(d,Pref,hooks,session.AgentsLifetime.Token,testAgent,surveyReply);
    }
}
