namespace VibeCoder;

public partial class MainWindow
{
    readonly Dictionary<string,IAgent> runners=new(){{"Codex",new Codex()},{"Claude",new Claude()},{"Kimi",new Kimi()},{"API",new Api()}};

    internal async Task<List<ModelInfo>> Models(PageState d)
    {
        var key=d.Folder+"|"+d.Agent+(d.Agent=="Kimi"?d.Id:"");
        // A newly opened Codex tab should see CLI and model updates without restarting VibeCoder.
        if(d.Agent!="Codex"&&catalogs.TryGetValue(key,out var result))return result;
        if(lookups.TryGetValue(key,out var pending))return await pending;
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(25));
        try
        {
            var task=d.Agent switch
            {
                "Codex"=>Codex.Models(Pref,timeout.Token),
                "Claude"=>Claude.Models(Pref,timeout.Token),
                _=>Kimi.Models(d,Pref,timeout.Token,id=>{if(!stopping&&d.Session=="")d.Session=id;})
            };
            lookups[key]=task;
            var models=await task;
            if(d.Agent!="Codex")catalogs[key]=models;
            return models;
        }
        finally{lookups.Remove(key);}
    }
    internal async Task Send(PageState d,IAgent? testAgent=null)
    {
        if(d.Busy||string.IsNullOrWhiteSpace(d.Draft)&&d.Attachment==null)return;
        if(d.MainChat is {} parent)
        {
            if(parent.ReadOnlyHistory){Info("История открыта только для чтения.");return;}
            if(parent.Session!=""&&parent.Session==d.Session){Info("Сессии основного и бокового чата должны различаться.");return;}
            d.Direct=parent.Direct;d.Model=parent.Model;d.Effort=parent.Effort;d.Ticket=parent.Ticket;
        }
        if(d.ReadOnlyHistory){Info("История открыта только для чтения.");return;}
        if(d.Direct&&testAgent==null&&Credentials.Read(Api.Key(d.Agent))=="")
        {
            Info("Для прямого API требуется ключ.");ShowSettings(apiAgent:d.Agent);return;
        }
        var prompt=d.Draft.Trim();
        var context=d.MainChat!=null?SideContext.Capture(d):null;
        var input=context!=null&&!d.Direct?context.WithPrompt(prompt):prompt;
        if(d.Title=="Новый диалог")d.Title=prompt==""?d.Attachment!.Name:prompt.ReplaceLineEndings(" ").Short(64);
        d.Draft="";d.Live="";d.Busy=true;d.Activity="Подключение…";d.Status="Работает";
        var images=d.DraftImages;d.SetImages([]);
        var entry=new Entry("Вы",prompt,DateTime.Now,File:images.FirstOrDefault()){ExtraImages=images.Length>1?images[1..]:null};
        d.History.Add(entry);d.Refresh();Flush();QueueNav();
        using var cancel=CancellationTokenSource.CreateLinkedTokenSource(session.AgentsLifetime.Token);d.Stop=cancel;
        try
        {
            var handler=testAgent??runners[d.Direct?"API":d.Agent];
            var turn=new Turn(d,Pref.ForFolder(d.Folder),input,cancel.Token,question=>session.For(d).AwaitUser(d,()=>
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
                    return w.ShowDialog()==true;
                }),id=>{if(!session.AgentsLifetime.IsCancellationRequested){d.Session=id;Flush();}})
            {
                Image=entry.File,ExtraImages=entry.ExtraImages,Context=context,Ask=questions=>session.For(d).AwaitUser(d,()=>session.For(d).AskQuestions(d,questions))
            };
            await handler.Run(turn);
            cancel.Token.ThrowIfCancellationRequested();
            if(context!=null&&!d.Direct&&d.Session!="")d.SharedEntries=context.End;
            // Text-only clients can ask for input in the final reply instead of emitting a tool request.
            if(d.Live.TrimEnd().EndsWith('?'))turn.PendingQuestion=true;
            d.Status=turn.PendingQuestion?"Нужен ответ":"Ответ готов";
            if(!turn.PendingQuestion&&d.Live==""&&d.History.LastOrDefault()?.File==null)d.Add("Система","Завершено без текстового ответа.");
            if(!session.AgentsLifetime.IsCancellationRequested)session.For(d).Signal(turn.PendingQuestion?SignalEvent.Question:SignalEvent.Finished,d);
        }
        catch(Exception ex)
        {
            if(session.AgentsLifetime.IsCancellationRequested)return;
            d.Status=cancel.IsCancellationRequested?"Остановлен":"Ошибка";
            if(d.Direct&&d.Live==""&&d.History.LastOrDefault() is {Role:"Вы"} failed)
                d.History[^1]=failed with {ExcludeFromApi=true};
            if(d.Live!=""){d.Add(d.Agent,d.Live);d.Live="";}
            d.Add("Система",cancel.IsCancellationRequested?"Выполнение остановлено.":ex.Message.Short(1800));
            if(!cancel.IsCancellationRequested&&d.Draft==""&&d.Attachment==null){d.Draft=prompt;d.SetImages(images);}
        }
        finally
        {
            if(!session.AgentsLifetime.IsCancellationRequested)
            {
                if(d.Live!="")d.Add(d.Agent,d.Live);
                d.Live="";d.Busy=false;d.Activity="";d.Stop=null;Changed(d);Flush();QueueNav();
                session.For(d).Info(d.Agent+"  ·  "+d.Status+"  ·  "+d.Title);
            }
        }
    }
}
