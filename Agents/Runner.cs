namespace VibeCoder;

public partial class MainWindow
{
    static string CatalogKey(PageState d)=>d.Folder+"|"+d.Agent+(d.Agent=="Kimi"?d.Id:"");
    internal List<ModelInfo>? LastCatalog(PageState d)=>catalogs.GetValueOrDefault(CatalogKey(d));

    internal async Task<List<ModelInfo>> Models(PageState d)
    {
        var key=CatalogKey(d);
        // A running Kimi session must not be resumed concurrently just to read its options.
        if(d.Agent=="Kimi"&&d.Busy)return LastCatalog(d)??[];
        if(lookups.TryGetValue(key,out var pending))return await pending;
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(25));
        Task<List<ModelInfo>>? task=null;
        try
        {
            task=ReadModels(d,timeout.Token);
            lookups[key]=task;
            var models=await task;
            if(models.Count>0&&lookups.GetValueOrDefault(key)==task)catalogs[key]=models;
            return models;
        }
        finally{if(lookups.GetValueOrDefault(key)==task)lookups.Remove(key);}
    }

    async Task<List<ModelInfo>> ReadModels(PageState d,CancellationToken cancel)
    {
        // Resolving a newly installed executable runs --version. Keep that work off the UI thread.
        var settings=Pref.ForFolder(d.Folder);
        settings.Paths=new(Pref.Paths);
        if(d.Agent=="Codex")return await Task.Run(()=>Codex.Models(settings,cancel),cancel);
        if(d.Agent=="Claude")return await Task.Run(()=>Claude.Models(settings,cancel),cancel);
        // Keep the live page on the UI thread and reuse its ACP session on subsequent reads.
        var probe=new PageState{Agent=d.Agent,Folder=d.Folder,Session=d.Session};
        var models=await Task.Run(()=>Kimi.Models(probe,settings,cancel,id=>probe.Session=id),cancel);
        if(!stopping&&!d.Busy&&!d.Direct&&d.Session=="")d.Session=probe.Session;
        return models;
    }
    internal Task Send(PageState d,IAgent? testAgent=null,string? surveyReply=null,bool resumeQueue=false)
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
            ()=>session.For(d).ShowSettings(apiAgent:d.Agent),Runtime.AnalysisTools.Run);
        return AgentExecution.Run(d,Pref,hooks,session.AgentsLifetime.Token,testAgent,surveyReply,resumeQueue);
    }
}
