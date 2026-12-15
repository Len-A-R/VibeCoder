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
        if(d.Busy||string.IsNullOrWhiteSpace(d.Draft))return;
        if(d.ReadOnlyHistory){Info("История открыта только для чтения.");return;}
        if(d.Direct&&testAgent==null&&Credentials.Read(Api.Key(d.Agent))=="")
        {
            Info("Для прямого API требуется ключ. Откройте настройки.");Configure(this,new());return;
        }
        var prompt=d.Draft.Trim();
        if(d.Title=="Новый диалог")d.Title=prompt.ReplaceLineEndings(" ").Short(64);
        d.Draft="";d.Live="";d.Busy=true;d.Activity="Подключение…";d.Status="Работает";
        var image=d.Attachment;d.Attachment=null;
        d.History.Add(new Entry("Вы",prompt,DateTime.Now,File:image));d.Refresh();Flush();QueueNav();
        using var cancel=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);d.Stop=cancel;
        try
        {
            var handler=testAgent??runners[d.Direct?"API":d.Agent];
            var turn=new Turn(d,Pref,prompt,cancel.Token,question=>AwaitUser(d,()=>
                {
                    var w=PromptWindow(d,"Требуется подтверждение",475);
                    var panel=new DockPanel{Margin=new Thickness(22)};
                    var actions=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,12,0,0)};
                    actions.Children.Add(Btn("Отклонить",w.Close,"Tile"));
                    actions.Children.Add(Btn("Разрешить один раз",()=>w.DialogResult=true,"Solid"));
                    panel.Place(actions,System.Windows.Controls.Dock.Bottom);
                    panel.Place(Text(d.Title+"\n"+d.Folder,15,"Brand",true));
                    var details=Box(question,true);details.IsReadOnly=true;details.Margin=new Thickness(0,14,0,0);
                    panel.Children.Add(details);w.Content=panel;
                    return w.ShowDialog()==true;
                }),id=>{if(!stopping){d.Session=id;Flush();}})
            {
                Image=image,Ask=questions=>AwaitUser(d,()=>AskQuestions(d,questions))
            };
            await handler.Run(turn);
            cancel.Token.ThrowIfCancellationRequested();
            // Text-only clients can ask for input in the final reply instead of emitting a tool request.
            if(d.Live.TrimEnd().EndsWith('?'))turn.PendingQuestion=true;
            d.Status=turn.PendingQuestion?"Нужен ответ":"Ответ готов";
            if(!turn.PendingQuestion&&d.Live==""&&d.History.LastOrDefault()?.File==null)d.Add("Система","Завершено без текстового ответа.");
            Signal(turn.PendingQuestion?SignalEvent.Question:SignalEvent.Finished,d);
        }
        catch(Exception ex)
        {
            if(stopping)return;
            d.Status=cancel.IsCancellationRequested?"Остановлен":"Ошибка";
            if(d.Direct&&d.Live==""&&d.History.LastOrDefault() is {Role:"Вы"} failed)
                d.History[^1]=failed with {ExcludeFromApi=true};
            if(d.Live!=""){d.Add(d.Agent,d.Live);d.Live="";}
            d.Add("Система",cancel.IsCancellationRequested?"Выполнение остановлено.":ex.Message.Short(1800));
            if(!cancel.IsCancellationRequested&&d.Draft==""){d.Draft=prompt;d.Attachment??=image;}
        }
        finally
        {
            if(!stopping)
            {
                if(d.Live!="")d.Add(d.Agent,d.Live);
                d.Live="";d.Busy=false;d.Activity="";d.Stop=null;Changed(d);Flush();QueueNav();
                Info(d.Agent+"  ·  "+d.Status+"  ·  "+d.Title);
            }
        }
    }
}
