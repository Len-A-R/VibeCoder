using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using VibeCoder.Runtime;

namespace VibeCoder.Client;

public sealed partial class WorkspaceView
{
    StackPanel? chatPanel;
    ScrollViewer? scroll;
    Border? compose,approval;
    string promptId="";
    bool wasBusy;
    string agent="Codex";
    bool direct;
    bool sending;
    TextBox? message;
    TextBlock? activity;
    Button? submit;
    Dictionary<string,(string Title,string Text,string Version)> edits=[];

    static Control Paragraph(string text)=>new SelectableTextBlock{Text=text,Foreground=Ink,
        FontSize=14,TextWrapping=TextWrapping.Wrap,LineHeight=21};
    void Chat()
    {
        if(state==null||state.Tools.Length==0)return;
        galleryItems=[];turns.Clear();mapBodies.Clear();message=null;activity=null;submit=null;
        var active=state.Chats.FirstOrDefault(x=>x.Id==selected);
        ResetResearch(active);
        if(active!=null){agent=active.Agent;direct=active.Direct;}
        else if(state.Mobile)direct=true;
        host.DrawTabs();
        var choices=new UniformGrid{Columns=3};
        var options=Stack();
        TextBox? model=null,effort=null;
        CheckBox? edit=null;
        if(active==null)
        {
            foreach(var tool in state.Tools)
            {
                var group=Stack(Logo(tool.Agent.ToLowerInvariant(),24),Single(tool.Agent,13,tool.Agent==agent?Accent:Ink,true));
                group.HorizontalAlignment=HorizontalAlignment.Center;group.Spacing=6;
                var pick=Click(group,()=>{agent=tool.Agent;direct=!tool.Cli&&tool.Api||state.Mobile;Chat();});
                pick.HorizontalAlignment=HorizontalAlignment.Stretch;pick.Background=agent==tool.Agent?Tint:Raised;
                pick.Margin=new Thickness(3);pick.Padding=new Thickness(4,13);choices.Children.Add(pick);
            }
            var current=state.Tools.First(t=>t.Agent==agent);
            if(!current.Cli&&current.Api)direct=true;
            var mode=Select(state.Mobile?["Прямой API"]:["Локальный CLI","Прямой API"],state.Mobile?0:direct?1:0);
            mode.SelectionChanged+=(_,_)=>{direct=mode.SelectedIndex==1||state.Mobile;Chat();};
            model=Field("Модель · автоматически",direct?Api.Suggestions(agent)[0]:"");
            effort=Field("Рассуждение");
            edit=new CheckBox{Content="Разрешить правки с подтверждением",IsVisible=!direct&&state.AllowChanges};
            options.MaxWidth=625;
            options.Children.Add(Text("Новый диалог",20,Ink,true));
            if(state.Library!=null)
            {
                Control Caption()
                {
                    var current=host.state?.Library?.Groups.FirstOrDefault(g=>g.Id==draftFolder);
                    var name=current?.Title??(draftFolder is "" or ChatEdit.Loose?"Без группы":"Группа удалена");
                    return Columns("Auto,*,Auto",FolderGlyph(current),Single(name,13,Accent,true),Glyph(14,Muted,11));
                }
                var pickGroup=ToolButton(Caption(),"Группа нового диалога",()=>{});
                pickGroup.Click+=(_,_)=>host.PickFolder("Группа нового диалога",draftFolder,id=>{
                    draftFolder=id;pickGroup.Content=Caption();
                });
                pickGroup.HorizontalAlignment=HorizontalAlignment.Stretch;
                if(state.Library.Groups.Length>0||draftFolder!="")options.Children.Add(pickGroup);
            }
            options.Children.Add(choices);
            options.Children.Add(mode);
            var catalog=Click("Модели",()=>{});
            catalog.IsEnabled=!state.Observer&&(direct||current.Cli);
            var available=new StackPanel{Spacing=8};
            catalog.Click+=async (_,_)=>{
                if(!catalog.IsEnabled)return;
                catalog.IsEnabled=false;catalog.Content="Чтение…";
                try
                {
                    var result=await Call(new("models",Agent:current.Agent,Direct:direct));
                    if(result?.Models is not {Length:>0} choices)return;
                    available.Children.Clear();
                    var models=new ComboBox{ItemsSource=choices,HorizontalAlignment=HorizontalAlignment.Stretch,MinHeight=38};
                    var levels=new ComboBox{HorizontalAlignment=HorizontalAlignment.Stretch,MinHeight=38};
                    models.SelectionChanged+=(_,_)=>{
                        if(models.SelectedItem is not ModelInfo item)return;
                        model.Text=item.Id;
                        levels.IsVisible=item.Efforts.Length>0;
                        levels.ItemsSource=new[]{"Авто"}.Concat(item.Efforts).ToArray();
                        levels.SelectedIndex=Array.IndexOf(item.Efforts,item.Default)+1;
                        effort.Text=levels.SelectedIndex>0?item.Default:"";
                    };
                    levels.SelectionChanged+=(_,_)=>effort.Text=levels.SelectedIndex>0?levels.SelectedItem as string:"";
                    available.Children.Add(Columns("3*,2*",models,levels));
                    models.SelectedItem=choices.FirstOrDefault(c=>c.Id==model.Text)??choices[0];
                }
                catch(Exception ex){Notice(ex.Message,true);}
                finally{catalog.Content="Модели";catalog.IsEnabled=true;}
            };
            options.Children.Add(Columns("3*,2*,Auto",model,effort,catalog));
            options.Children.Add(available);
            options.Children.Add(edit);
            if(direct?!current.Api:!current.Cli)
            {
                bool remote=service!=local;
                options.Children.Add(Text(direct?(remote?"Задайте ключ API на подключённом компьютере.":"Для выбранного API нужен ключ."):
                    "CLI не найден. Установите его на компьютере или выберите API.",13,Warn));
                options.Children.Add(Click(direct&&!remote?"Указать API-ключ":"Подключения",()=>{
                    if(direct&&!remote)host.OpenSettings("settings");else host.OpenSidebar(4);
                }));
            }
            else options.Children.Add(Text(direct?"Прямой API · оплачивается отдельно":"По умолчанию агент работает в режиме чтения.",13,Muted));
        }
        var body=chatPanel=new StackPanel{Spacing=15};
        if(active==null)body.Children.Add(options);
        scroll=Scroll(body);approval=new Border();promptId="";
        compose=new Border();
        if(!state.Observer)
        {
            string key=selected==""?"new":selected;
            var draftKey=(service!,key);
            if(!attachments.TryGetValue(draftKey,out var pictures))attachments[draftKey]=pictures=[];
            var box=message=Multiline("Сообщение…",drafts.GetValueOrDefault(key,""));
            box.MinHeight=67;box.MaxHeight=144;
            box.TextChanged+=(_,_)=>{
                drafts[key]=box.Text??"";
                if(wasBusy&&message==box)UpdateSendButton(pictures.Count!=0);
            };
            var status=activity=Single("",12,Muted);
            async Task Send()
            {
                if(sending)return;
                int view=revision;
                var id=selected;
                if(state.Chats.Any(c=>c.Id==id&&c.Busy))
                {
                    if(!string.IsNullOrWhiteSpace(box.Text)||pictures.Count!=0)await EditInput("enqueue");
                    else await Call(new("stop",Id:id));
                    return;
                }
                if(string.IsNullOrWhiteSpace(box.Text))return;
                sending=true;
                try
                {
                    if(chatMaps.TryGetValue(draftKey,out var map))
                    {
                        if(pictures.Count!=0){Notice("Для построения карты отправьте текст без вложений.",true);return;}
                        await BuildFromChat(draftKey,map,box.Text.Trim(),new(agent,active?.Model??model?.Text??"",direct),effort?.Text??"");
                        return;
                    }
                    var reply=await Call(new("send",Id:id,Analysis:active==null?researchMode:null,Agent:agent,Text:box.Text,Model:model?.Text??"",
                        Effort:effort?.Text??"",Direct:direct,Edit:edit?.IsChecked==true&&!direct,
                        Images:pictures.Count==0?null:pictures.ToArray(),ChatGroup:id==""?draftFolder:"",Ticket:id==""?draftTicket:""));
                    if(reply==null)return;
                    drafts.Remove(key);attachments.Remove(draftKey);box.Text="";
                    if(active==null)draftResearch=AnalysisMode.Off;
                    var update=await Call(new("list"));
                    if(update?.State==null)return;
                    state=update.State;version=state.Version;
                    if(view==revision){Show(reply.Id);opening=state.Chats.Any(c=>c.Id==reply.Id&&c.Analysis!=AnalysisMode.Off);}
                }
                finally{sending=false;}
            }
            submit=Click(Glyph(22,Brushes.White,17),()=>_=Run(Send),true);
            submit.Width=submit.Height=36;submit.Padding=new Thickness(4);
            ToolTip.SetTip(submit,"Отправить");
            box.KeyDown+=(_,e)=>{
                if(!compact&&e.Key==Key.Enter&&e.KeyModifiers==KeyModifiers.None)
                {e.Handled=true;if(wasBusy)_=Run(()=>EditInput("enqueue"));else _=Run(Send);}
            };
            inputPanel=new StackPanel{Spacing=3,IsVisible=false};
            displayedInputs=null;
            var report=Text(mapReports.GetValueOrDefault(draftKey,""),12,Muted);
            report.IsVisible=report.Text!="";
            var composer=Stack(report,MapRow(draftKey),inputPanel,Attach(pictures,box,status,submit));
            composer.Spacing=3;compose.Child=composer;
        }
        var chatLayout=Rows("Auto,Auto,*,Auto,Auto",ChatHeading(active),new Border{Height=1,Background=Divider},scroll,approval,compose);
        chatLayout.RowSpacing=compact?5:10;MountReading(chatLayout);
        wasBusy=false;
        if(active!=null)_=Run(UpdateChat);
        else if(activity!=null)
        {
            activity.Text=direct?"API":agent+" · CLI";
            submit!.IsEnabled=direct?state.Tools.First(t=>t.Agent==agent).Api:state.Tools.First(t=>t.Agent==agent).Cli;
        }
    }
    void UpdateSendButton(bool hasImages)
    {
        if(submit==null)return;
        bool queued=wasBusy&&(!string.IsNullOrWhiteSpace(message?.Text)||hasImages);
        submit.Content=Glyph(wasBusy&&!queued?23:22,Brushes.White,17);
        ToolTip.SetTip(submit,wasBusy?queued?"Добавить в очередь":"Остановить":"Отправить");
    }
    async Task UpdateChat()
    {
        var current=state?.Chats.FirstOrDefault(c=>c.Id==selected);
        if(current==null||chatPanel==null||scroll==null||approval==null)return;
        int view=revision;
        var panel=chatPanel;
        var reply=await Call(new("chat",Id:current.Id));
        if(reply==null||view!=revision||panel!=chatPanel)return;
        bool end=scroll.Extent.Height-scroll.Viewport.Height-scroll.Offset.Y<64&&!panel.Children.OfType<Expander>().Any(e=>e.IsExpanded);
        ReadResearch(current,reply);
        panel.Children.Clear();turns.Clear();mapBodies.Clear();
        var all=galleryItems=(reply.Messages??[]).SelectMany(m=>m.Files??[]).ToArray();
        answerPictures.Clear();
        foreach(var answer in reply.Messages??[])
            if(answer.Role==current.Agent&&answer.Files!=null)answerPictures[(answer.At,answer.Text)]=answer.Files;
        RenderChatEntries(panel,reply.Messages??[],current.Id,view,all,reply.Live);
        if(filePane?.Child is AnswerMapPane mapPane&&filePane.IsVisible)
        {
            var update=await Call(new("map",Id:current.Id,Text:mapPane.Scene.Map.Key,MapKeys:mapPane.Scene.Map.Keys));
            if(disposed||view!=revision||panel!=chatPanel)return;
            if(update?.Map is {} stateUpdate)mapPane.Scene.UpdateState(stateUpdate);
        }
        SetTokenUsage(reply.Usage);
        if(current.Busy&&current.Prompt==null)panel.Children.Add(Row(
            new ProgressBar{IsIndeterminate=true,Width=44,Height=3,Foreground=Accent},Text(string.IsNullOrEmpty(current.BackgroundWork)?current.Agent+" работает…":current.BackgroundWork,13,Muted)));
        if(pendingBoardJump!=null)ShowBoardFragment();
        else if(end)Dispatcher.UIThread.Post(()=>scroll?.ScrollToEnd(),DispatcherPriority.Background);
        wasBusy=current.Busy;
        UpdateSendButton(service!=null&&attachments.GetValueOrDefault((service,current.Id)) is {Count:>0});
        if(activity!=null)
        {
            activity.Text=current.Prompt!=null?"Ожидание ответа":current.Busy?"":current.Status==""?current.Agent:current.Agent+" · "+current.Status;
            activity.IsVisible=activity.Text!="";
        }
        if(message!=null)message.IsEnabled=!current.Busy||reply.Inputs!=null;
        ShowInputs(current,reply.Inputs);
        if(promptId==(current.Prompt?.Id??""))return;
        promptId=current.Prompt?.Id??"";
        approval.Child=null;
        if(compose!=null)compose.IsVisible=current.Prompt==null;
        if(current.Prompt is not {} pending)return;
        var prompts=Stack(Text("Нужен ответ",15,Warn,true));
        var responses=new Dictionary<string,Func<string[]>>();
        if(pending.Details!="")prompts.Children.Add(Paragraph(pending.Details));
        foreach(var q in pending.Questions)
        {
            if(q.Header!=""&&q.Header!=q.Title)prompts.Children.Add(Text(q.Header,12,Muted,true));
            prompts.Children.Add(Text(q.Title,14,Ink,true));
            var field=Field("Ответ",secret:q.Secret);
            if(q.Options.Length>0)
            {
                var options=q.Options.Select((o,i)=>{
                    var hint=q.Hints?.ElementAtOrDefault(i)??"";
                    var lines=Stack(Text(o,14,Ink,true));lines.Spacing=3;
                    if(hint!="")lines.Children.Add(Text(hint,12,Muted));
                    return new CheckBox{Content=lines,Tag=o,HorizontalAlignment=HorizontalAlignment.Stretch,
                        HorizontalContentAlignment=HorizontalAlignment.Stretch};
                }).ToArray();
                foreach(var option in options)
                {
                    if(!q.Multiple)option.IsCheckedChanged+=(_,_)=>{
                        if(option.IsChecked!=true)return;
                        field.Text="";
                        foreach(var other in options.Where(x=>x!=option))other.IsChecked=false;
                    };
                    prompts.Children.Add(option);
                }
                if(!q.Multiple)field.TextChanged+=(_,_)=>{
                    if(!string.IsNullOrWhiteSpace(field.Text))foreach(var option in options)option.IsChecked=false;
                };
                responses[q.Key]=()=>options.Where(x=>x.IsChecked==true).Select(x=>(string)x.Tag!).Concat(
                    string.IsNullOrWhiteSpace(field.Text)?Array.Empty<string>():[field.Text]).ToArray();
            }
            else responses[q.Key]=()=>[field.Text??""];
            prompts.Children.Add(field);
        }
        async Task Answer(bool ok)
        {
            if(promptId!=pending.Id)return;
            var input=responses.ToDictionary(x=>x.Key,x=>x.Value());
            if(ok&&input.Values.Any(a=>a.Length==0||a.All(string.IsNullOrWhiteSpace))){Notice("Заполните ответы.",true);return;}
            await Call(new("answer",Id:current.Id,QuestionId:pending.Id,Accept:ok,Answers:ok?input:null));
        }
        prompts.Children.Add(Row(Click("Отклонить",()=>_=Run(()=>Answer(false))),
            Click(responses.Count>0?"Ответить":"Разрешить",()=>_=Run(()=>Answer(true)),true)));
        var questions=Scroll(prompts);questions.MaxHeight=Math.Clamp(surface.Bounds.Height-110,70,430);
        approval.Child=Box(questions,Raised);
    }

    void NoteEditor()
    {
        if(state==null)return;
        var note=state.Notes.FirstOrDefault(n=>n.Id==selected);
        var key=selected==""?"note-new":selected;
        var dirty=edits.GetValueOrDefault(key,(note?.Title??"",note?.Body??"",note?.Version??""));
        var title=Field("Название заметки",dirty.Item1);
        var text=Multiline("Текст заметки · Markdown",dirty.Item2);
        title.IsReadOnly=text.IsReadOnly=state.Observer;
        void Remember()=>edits[key]=(title.Text??"",text.Text??"",dirty.Item3);
        title.TextChanged+=(_,_)=>Remember();text.TextChanged+=(_,_)=>Remember();
        var save=Click("Сохранить",()=>_=Run(async ()=>{
            var request=new Request("note",Id:note?.Id??"",Title:title.Text??"",Text:text.Text??"",Version:dirty.Item3);
            int view=revision;
            var reply=await Call(request);
            if(reply==null)return;
            edits.Remove(key);
            var update=await Call(new("list"));
            if(update?.State==null)return;
            state=update.State;version=state.Version;
            if(revision==view){Show(reply.Id);Notice("Заметка сохранена");}
        }),true);
        save.IsVisible=!state.Observer;
        detail.Child=Rows("Auto,Auto,*",DetailHeading(note==null?"Новая заметка":"Заметка",save),title,NoteBody(text));
    }
}
