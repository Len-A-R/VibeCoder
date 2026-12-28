using System.Windows.Automation;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows.Input;
using Microsoft.Win32;

namespace VibeCoder;

internal sealed partial class ChatPane : Grid
{
    readonly MainWindow host;
    readonly PageState d;
    internal PageState FocusedConversation=>SidePane is {IsKeyboardFocusWithin:true} side?side.d:d;
    readonly ComboBox model=new(){Width=139,ToolTip="Модель"};
    readonly ComboBox effort=new(){Width=88,ToolTip="Уровень рассуждения"};
    readonly ComboBox profile=new(){MinWidth=155,ToolTip="Профиль подключения"};
    readonly AccessPicker access;
    readonly StackPanel thread=new();
    readonly HashSet<Entry> expandedActions=new(ReferenceEqualityComparer.Instance);
    readonly HashSet<Entry> expandedImages=new(ReferenceEqualityComparer.Instance);
    readonly HashSet<Entry> expandedSteps=new(ReferenceEqualityComparer.Instance);
    readonly ScrollViewer scroll=new(){VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
    internal readonly QuestionRail Questions;
    internal ScrollViewer ConversationScroll=>scroll;
    internal readonly ChatActivity Working=new();
    readonly Dictionary<int,Border> prompts=[];
    int startIndex=-1,endIndex,selected=-1;
    bool loadingHistory;
    readonly LiveMarkdownBox draft=new();
    readonly Border surveyHost=new(){Visibility=Visibility.Collapsed};
    internal SurveyCard? SurveyView=>surveyHost.Child as SurveyCard;
    readonly TextBlock status=Text("",12,"Muted");
    readonly Button send;
    readonly StackPanel bottom=new(){Margin=new Thickness(17,5,17,14)};
    readonly DockPanel historyBar=new(){Margin=new Thickness(16,6,16,6)};
    bool browsing;
    int fromEnd;
    const int PageSize=40;
    internal ChatGallery? Gallery {get;private set;}
    readonly MarkdownView stream=new("",true);
    int liveStart;
    string LiveText()=>ChatText.Clean(AsyncQuestions.WithoutCard(liveStart>0?d.Live[Math.Min(liveStart,d.Live.Length)..].TrimStart():d.Live,d.PendingSurvey));
    readonly System.Windows.Threading.DispatcherTimer renderTimer=new(){Interval=TimeSpan.FromMilliseconds(150)};
    readonly StackPanel formatBar=new(){Orientation=Orientation.Horizontal,Visibility=Visibility.Collapsed,Margin=new Thickness(2,0,0,4)};
    readonly Button formatButton;
    bool syncingDraft;
    bool loading,started,setting;
    readonly System.Windows.Threading.DispatcherTimer modelTimer=new(){Interval=TimeSpan.FromMinutes(15)};
    bool refreshingModels;
    int modelProfile;

    public ChatPane(MainWindow window,PageState page)
    {
        host=window;d=page;Background=Paint("Paper");
        stream.OpenSource=OpenSource;
        var top=new WrapPanel{Margin=new Thickness(14,11,14,10)};
        var logo=ChatActivityRing.Wrap(Logo(d.Agent,18),d,24);logo.Margin=new Thickness(3,0,8,0);top.Children.Add(logo);
        var name=Text(d.Agent,16,"Ink",true);name.Margin=new Thickness(0,0,14,0);top.Children.Add(name);
        profile.ItemsSource=new[]{"Локальный агент",(d.Agent=="Codex"?"OpenAI":d.Agent=="Claude"?"Anthropic":"Moonshot")+" API · по ключу"};
        profile.SelectedIndex=d.Direct?1:0;profile.SelectionChanged+=ProfileChanged;top.Children.Add(profile);
        if(d.MainChat==null)top.Children.Add(host.TicketPicker(d));
        else
        {
            name.Text=d.Agent;name.FontSize=14;
            name.ToolTip=d.MainChat.Title;
            profile.Visibility=Visibility.Collapsed;
            model.Visibility=effort.Visibility=Visibility.Collapsed;
            bottom.Margin=new Thickness(10,4,10,12);
        }
        InitializeSide(top);
        main.Place(new Border{Height=1,Background=Paint("Edge")});

        browsing=d.Imported;
        if(browsing)
        {
            top.Visibility=Visibility.Collapsed;
            bottom.Visibility=Visibility.Collapsed;
            if(!d.ReadOnlyHistory)
            {
                var resume=Btn("Продолжить",async ()=>{
                    if(d.ReadOnlyHistory)return;
                    browsing=false;historyBar.Visibility=Visibility.Collapsed;
                    bottom.Visibility=Visibility.Visible;top.Visibility=Visibility.Visible;
                    started=true;await Populate();FocusInput();
                },"Tile","Продолжить исходную сессию. Не отправляйте сообщения в неё одновременно из двух клиентов.");
                historyBar.Place(resume,System.Windows.Controls.Dock.Right);
            }
            var mode=d.Archived?"Архив":d.ReadOnlyHistory?"Папка недоступна · только чтение":"История";
            historyBar.Children.Add(Text(mode+"  ·  "+d.Agent+"  ·  "+d.Folder,12,"Muted"));
        }
        status.Margin=new Thickness(4,4,0,7);bottom.Children.Add(status);
        var composer=new StackPanel();
        composer.Children.Add(attachedMap);SetupAttachments(composer);
        draft.Padding=new Thickness(3,7,3,8);draft.MinHeight=72;draft.MaxHeight=260;
        draft.ToolTip="Enter — отправить, Shift+Enter — новая строка. Markdown оформляется при вводе, Ctrl+V вставляет файлы и изображения";
        AutomationProperties.SetName(draft,"Сообщение");
        draft.PreviewKeyDown+=async (_,e)=>{
            if(e.Key==Key.Enter&&Keyboard.Modifiers==ModifierKeys.None){e.Handled=true;if(d.Busy)EnqueueDraft();else await Submit();}
        };
        draft.Load(d.Draft,d.DraftImages);
        draft.Changed+=()=>{
            if(syncingDraft)return;
            syncingDraft=true;
            try
            {
                var text=draft.Markdown;
                if(d.Draft!=text)d.Draft=text;
                var images=draft.Images;
                if(!images.SequenceEqual(d.DraftImages))d.SetImages(images);
            }
            finally{syncingDraft=false;}
            UpdateSubmit();
            placeholder.Visibility=draft.IsEmpty?Visibility.Visible:Visibility.Collapsed;
        };
        formatButton=FormatTools();
        composer.Children.Add(formatBar);
        var input=new Grid();
        input.Children.Add(draft);
        placeholder.Margin=new Thickness(7,7,0,0);placeholder.IsHitTestVisible=false;placeholder.VerticalAlignment=VerticalAlignment.Top;
        placeholder.Visibility=draft.IsEmpty?Visibility.Visible:Visibility.Collapsed;
        input.Children.Add(placeholder);
        composer.Children.Add(input);
        SetupFollowUps();
        var controls=new StackPanel{Orientation=Orientation.Horizontal};
        controls.Children.Add(formatButton);
        var attachMap=MenuButton("◇",MapChoices,iconOnly:true);
        attachMap.ToolTip="Подключить карту · запрос изменит выбранную карту";
        AutomationProperties.SetName(attachMap,"Подключить карту");
        controls.Children.Add(attachMap);
        var insert=MenuButton("＋",InsertMenu,iconOnly:true);insert.ToolTip="Вставить файл, заметку, задачу или инструкции";
        insert.Padding=new Thickness(5,5,5,5);controls.Children.Add(insert);
        model.Margin=effort.Margin=new Thickness(3,2,4,2);
        if(d.MainChat==null)
        {
            model.DropDownOpened+=async (_,_)=>await RefreshModels();
            modelTimer.Tick+=async (_,_)=>{
                if(IsVisible&&host.CurrentPage==d&&Window.GetWindow(this)?.IsActive==true)await RefreshModels();
            };
        }
        model.SelectionChanged+=(_,_)=>{
            if(setting)return;
            if(model.SelectedItem is ModelInfo info){d.Model=info.Id;FillEfforts(info);}
            if(model.SelectedItem is string id)d.Model=id;
        };
        model.LostKeyboardFocus+=(_,_)=>{if(model.IsEditable)d.Model=model.Text.Trim();};
        effort.SelectionChanged+=(_,_)=>{if(!setting&&effort.SelectedItem is string level)d.Effort=level=="Авто"?"":level;};
        access=new AccessPicker(d);
        InstallOptions(controls);InstallAnalysis(controls);
        controls.Children.Add(Tokens);
        send=Btn("↑",async ()=>{
            if(!d.Busy)await Submit();
            else if(HasDraft)EnqueueDraft();
            else d.Stop?.Cancel();
        },"Solid");
        send.ToolTip="Отправить · Enter";send.Width=36;send.Height=34;send.FontSize=17;send.Padding=new Thickness(0);send.Margin=new Thickness(4,0,0,0);send.VerticalAlignment=VerticalAlignment.Bottom;
        var commands=new DockPanel();
        commands.Place(send,System.Windows.Controls.Dock.Right);
        commands.Place(stop,System.Windows.Controls.Dock.Right);
        commands.Children.Add(controls);composer.Children.Add(commands);
        bottom.Children.Add(PanelBox(composer,"Paper",10));
        main.Place(bottom,System.Windows.Controls.Dock.Bottom);
        main.Place(surveyHost,System.Windows.Controls.Dock.Bottom);
        main.SizeChanged+=(_,_)=>surveyHost.MaxHeight=Math.Max(152,main.ActualHeight*.67);
        scroll.Content=thread;
        Questions=new QuestionRail(d,host.Db,host.Pref.Dark,JumpToQuestion);
        var blur=new System.Windows.Media.Effects.BlurEffect{Radius=3.2};
        blur.Freeze();
        Questions.Card.IsVisibleChanged+=(_,_)=>scroll.Effect=Questions.Card.IsVisible?blur:null;
        var conversation=new Grid();
        conversation.Children.Add(scroll);conversation.Children.Add(Questions);
        main.Children.Add(conversation);
        scroll.ScrollChanged+=TrackQuestion;
        scroll.PreviewMouseWheel+=(_,e)=>{
            if(scroll.ScrollableHeight<1&&e.Delta!=0)RequestHistory(e.Delta>0);
        };
        Questions.MouseWheel+=(_,e)=>{
            if(!e.Handled){scroll.ScrollToVerticalOffset(scroll.VerticalOffset-e.Delta);e.Handled=true;}
        };
        renderTimer.Tick+=(_,_)=>{
            renderTimer.Stop();
            if(!d.Busy||!IsLoaded)return;
            Questions.UpdateLive();
            if(fromEnd!=0)return;
            var nearEnd=selected<0&&scroll.VerticalOffset>=scroll.ScrollableHeight-70&&
                !thread.Children.OfType<Expander>().Any(x=>x.IsExpanded);
            stream.ShowMarkdown(LiveText());
            if(nearEnd)scroll.ScrollToEnd();
        };
        Loaded+=OnLoaded;Unloaded+=OnUnloaded;
    }
    public void FocusInput()=>Dispatcher.InvokeAsync(()=>{
        if(Gallery==null&&SurveyView==null&&!browsing&&main.IsVisible&&IsLoaded&&IsVisible&&host.CurrentPage==(d.MainChat??d)&&Window.GetWindow(this) is {IsActive:true} owner&&owner==host)draft.Focus();
    },System.Windows.Threading.DispatcherPriority.ContextIdle);
    async void OnLoaded(object s,RoutedEventArgs e)
    {
        host.ReadingWidthChanged-=ApplyWidth;host.ReadingWidthChanged+=ApplyWidth;ApplyWidth();
        d.PropertyChanged-=Changed;d.PropertyChanged+=Changed;ReloadDraft();
        d.History.CollectionChanged-=Append;d.History.CollectionChanged+=Append;
        Questions.Rebuild();
        if(fromEnd>0)fromEnd=Math.Max(0,d.History.Count-endIndex);
        Render();State();UpdateFollowUps();
        if(!checkedLog)AnswerRecovery=RestoreAnswerBoundaries();
        if(d.MainChat==null)
        {
            UpdateSide(false);
            modelTimer.Start();
            if(!started&&!browsing){started=true;await Populate();}
        }
    }
    // Recovered actions are display-only. Original indexes remain valid for maps and bookmarks.
    Dictionary<int,List<Entry>> snapshots=[];
    bool checkedLog;
    internal Task AnswerRecovery {get;private set;}=Task.CompletedTask;
    async Task RestoreAnswerBoundaries()
    {
        if(checkedLog||d.Agent!="Codex"||d.Direct||!Guid.TryParseExact(d.Session,"D",out _))return;
        var merged=d.History.Where(e=>e.Role=="Codex"&&!e.Commentary&&ChatText.Offset(e)==0&&e.Text.Contains("\n\n")).ToArray();
        if(d.History.Count==0)return;
        checkedLog=true;
        var session=d.Session;
        var root=Codex.HistoryRoot;
        var entries=d.History.ToArray();
        var (changed,actions)=await Task.Run(()=>
        {
            bool split=LocalHistory.RecoverAnswers(root,session,merged,CancellationToken.None);
            return (split,Codex.RecoverImages(root,session,entries,CancellationToken.None));
        });
        if(d.Session!=session||d.History.Count<entries.Length||!ReferenceEquals(entries[0],d.History[0]))return;
        if(!changed&&actions.Count==0)return;
        snapshots=actions;
        if(IsLoaded)Render(scroll.ScrollableHeight-scroll.VerticalOffset<30&&!thread.Children.OfType<Expander>().Any(x=>x.IsExpanded)?null:scroll.VerticalOffset);
    }

    void OnUnloaded(object s,RoutedEventArgs e)
    {
        host.ReadingWidthChanged-=ApplyWidth;
        Gallery?.Close();
        renderTimer.Stop();
        modelTimer.Stop();
        d.PropertyChanged-=Changed;d.History.CollectionChanged-=Append;
    }
    void Append(object? s,NotifyCollectionChangedEventArgs args)
    {
        if(MaterialsPopup.IsOpen)ReloadMaterials();
        if(args.Action==NotifyCollectionChangedAction.Replace&&args.OldItems?[0] is Entry prior&&
            args.NewItems?[0] is Entry updated)
        {
            if(expandedImages.Remove(prior))expandedImages.Add(updated);
            if(expandedSteps.Remove(prior))expandedSteps.Add(updated);
            if(expandedActions.Remove(prior))expandedActions.Add(updated);
        }
        bool follow=scroll.ScrollableHeight-scroll.VerticalOffset<70&&!thread.Children.OfType<Expander>().Any(x=>x.IsExpanded);
        bool own=args.Action==NotifyCollectionChangedAction.Add&&args.NewItems!.OfType<Entry>().Any(x=>x.Role=="Вы");
        Questions.Rebuild();
        if(args.Action==NotifyCollectionChangedAction.Reset)
        {
            selected=-1;fromEnd=0;startIndex=-1;snapshots=[];expandedImages.Clear();expandedSteps.Clear();expandedActions.Clear();
        }
        else if(own)
        {
            selected=-1;
            if(fromEnd>0)startIndex=-1;
            fromEnd=0;
        }
        else if(fromEnd>0&&args.Action==NotifyCollectionChangedAction.Add&&args.NewStartingIndex>=endIndex)
        {
            fromEnd=d.History.Count-endIndex;
            return;
        }
        Render(!own&&(fromEnd>0||!follow)?scroll.VerticalOffset:null);
    }

    void ShowRange(int index)
    {
        startIndex=Math.Max(0,Math.Min(index,d.History.Count-PageSize));
        fromEnd=Math.Max(0,d.History.Count-startIndex-PageSize);
        Render();
    }

    void RequestHistory(bool older)
    {
        if(loadingHistory||(older?startIndex<=0:fromEnd==0))return;
        loadingHistory=true;
        Dispatcher.InvokeAsync(()=>{
            try
            {
                if(!IsLoaded||(older?startIndex<=0:fromEnd==0))return;
                if(older?scroll.VerticalOffset>100:scroll.ScrollableHeight-scroll.VerticalOffset>100)return;
                double offset=scroll.VerticalOffset,height=scroll.ExtentHeight;
                if(older)startIndex=Math.Max(0,startIndex-PageSize);
                else fromEnd=Math.Max(0,fromEnd-PageSize);
                Render(offset);
                scroll.UpdateLayout();
                // Prepending content must not move the message under the pointer.
                if(older)scroll.ScrollToVerticalOffset(Math.Max(0,offset+scroll.ExtentHeight-height));
            }
            finally{loadingHistory=false;}
        },System.Windows.Threading.DispatcherPriority.Loaded);
    }

    void JumpToQuestion(int index)
    {
        if(index<0||index>=d.History.Count||d.History[index].Role!="Вы")return;
        if(prompts.TryGetValue(selected,out var old))old.BorderBrush=Paint("Edge");
        selected=index;
        if(!prompts.ContainsKey(index)||endIndex<d.History.Count&&prompts.Keys.Last()==index&&d.History[endIndex].Role!="Вы")
        {
            // Start the window at this question so its reply follows even across a page boundary.
            ShowRange(index);
        }
        else AlignQuestion();
    }

    double Offset(Border box)=>Math.Clamp(scroll.VerticalOffset+box.TranslatePoint(new Point(),scroll).Y-10,0,scroll.ScrollableHeight);
    void AlignQuestion()
    {
        if(!prompts.TryGetValue(selected,out var box))return;
        scroll.UpdateLayout();
        box.BorderBrush=Paint("Brand");
        scroll.ScrollToVerticalOffset(Offset(box));
        Questions.Track(selected);
    }

    void TrackQuestion(object sender,ScrollChangedEventArgs e)
    {
        if(e.OriginalSource!=scroll||!IsLoaded)return;
        if(!loadingHistory&&e.ExtentHeightChange==0&&e.ViewportHeightChange==0)
        {
            if(e.VerticalChange<0&&scroll.VerticalOffset<96)RequestHistory(true);
            if(e.VerticalChange>0&&scroll.ScrollableHeight-scroll.VerticalOffset<96)RequestHistory(false);
        }
        if(prompts.TryGetValue(selected,out var chosen))
        {
            if(e.ExtentHeightChange!=0||e.ViewportHeightChange!=0||Math.Abs(scroll.VerticalOffset-Offset(chosen))<1.5)return;
            chosen.BorderBrush=Paint("Edge");selected=-1;
        }
        int index=scroll.VerticalOffset<1?startIndex:startIndex-1;
        bool bottom=scroll.VerticalOffset>=scroll.ScrollableHeight-1;
        foreach(var (entry,box) in prompts)
        {
            if(!bottom&&box.TranslatePoint(new Point(),scroll).Y>32)break;
            index=entry;
        }
        Questions.Track(index);
    }
    // The draft may change while the pane is not loaded and not listening: show the model's draft before editing it.
    void ReloadDraft()
    {
        if(syncingDraft)return;
        syncingDraft=true;
        try{draft.Load(d.Draft,d.DraftImages);}finally{syncingDraft=false;}
        placeholder.Visibility=draft.IsEmpty?Visibility.Visible:Visibility.Collapsed;
    }
    void Changed(object? s,PropertyChangedEventArgs e)
    {
        if(e.PropertyName=="OpenResearch")ShowAnalysis();
        if(e.PropertyName==nameof(PageState.AnalysisMode))RefreshAnalysis();
        if(MaterialsPopup.IsOpen&&e.PropertyName is "Attachment" or "ExtraAttachments")ReloadMaterials();
        if(e.PropertyName is "Draft" or "Attachment" or "ExtraAttachments"){ReloadDraft();UpdateSubmit();}
        if(e.PropertyName==nameof(PageState.SideOpen)&&d.MainChat==null)UpdateSide(true);
        if(e.PropertyName==nameof(PageState.ActiveSide)&&d.MainChat==null&&d.SideOpen)Workspace?.RestoreSelection();
        if(e.PropertyName is "FollowUps" or "Busy" or "Waiting" or "ActiveSurvey" or "PendingSurveys")UpdateFollowUps();
        if(e.PropertyName is "Busy" or "Activity" or "BackgroundWork" or "Usage" or "Status" or "Waiting" or "ActiveSurvey" or "PendingSurveys" or "Attachment" or "ExtraAttachments")State();
        if(e.PropertyName is "Access" or "Direct")access.Update(loading);
        if(e.PropertyName is "Busy" or "PendingSurveys")Render(fromEnd>0||scroll.ScrollableHeight-scroll.VerticalOffset>70||thread.Children.OfType<Expander>().Any(x=>x.IsExpanded)?scroll.VerticalOffset:null);
        if(e.PropertyName is "Live"&&d.Busy&&!renderTimer.IsEnabled)renderTimer.Start();
    }
    static bool IsAction(Entry entry)=>entry.Role is "Команда" or "Файлы";
    void Render(double? keepOffset=null)
    {
        thread.Children.Clear();
        prompts.Clear();
        answerViews.Clear();
        thread.Margin=new Thickness(Questions.Count>0?39:22,14,22,10);
        if(d.History.Count==0&&d.MainChat!=null)
        {
            var hint=new StackPanel{Margin=new Thickness(0,20,0,8)};
            hint.Children.Add(Text("Уточните по ходу работы",16,"Ink",true));
            hint.Children.Add(Text("При каждом вопросе "+d.Agent+" получает контекст основного диалога. Боковая переписка остаётся здесь.",13,"Muted"));
            thread.Children.Add(hint);
        }
        else if(d.History.Count==0)
        {
            var empty=new StackPanel{Margin=new Thickness(8,38,8,24),MaxWidth=550};
            empty.Children.Add(Logo(d.Agent,44));
            var h=Text(d.Direct?"Новый диалог через API":"Новый диалог с "+d.Agent,22,"Ink",true);
            h.TextAlignment=TextAlignment.Center;h.Margin=new Thickness(0,16,0,8);empty.Children.Add(h);
            var p=Text(d.Direct?"Отдельная оплата по ключу. Отправляется история этой вкладки. Доступа к файлам и командам нет.":d.Folder,14,"Muted");
            p.TextAlignment=TextAlignment.Center;empty.Children.Add(p);
            var hints=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Center,Margin=new Thickness(0,23,0,0)};
            hints.Children.Add(Btn("Вставить заметку",()=>ChooseNote(),"Tile"));
            hints.Children.Add(Btn("Добавить файл",Attach,"Tile"));
            empty.Children.Add(hints);thread.Children.Add(empty);
        }
        var displayed=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int end=Math.Max(0,d.History.Count-fromEnd);
        int start=startIndex<0||startIndex>=end?Math.Max(0,end-PageSize):startIndex;
        // Never split an action group. Its first entry identifies the same spoiler as new tools arrive.
        while(start>0&&start<end&&IsAction(d.History[start])&&IsAction(d.History[start-1]))start--;
        while(end>0&&end<d.History.Count&&IsAction(d.History[end-1])&&IsAction(d.History[end]))end++;
        startIndex=start;endIndex=end;fromEnd=d.History.Count-end;
        WrapPanel? resultRow=null;
        StackPanel? steps=null;
        var timeline=ChatTimeline.Build(d.History,d.Agent,d.Live,start);
        liveStart=timeline.LiveStart;
        bool afterMessage=false;
        Expander? details=null,reviews=null;
        List<Expander> leading=[];
        Expander Group(Entry owner,HashSet<Entry> expanded,object tag)
        {
            var group=new Expander{FontSize=12,Tag=tag,IsExpanded=false};
            group.Expanded+=(_,e)=>{if(e.OriginalSource==group)expanded.Add(owner);};
            group.Collapsed+=(_,e)=>{if(e.OriginalSource==group)expanded.Remove(owner);};
            if(!afterMessage)leading.Add(group);
            thread.Children.Add(group);
            return group;
        }
        void PlaceAfterMessage()
        {
            foreach(var group in leading)
            {
                thread.Children.Remove(group);thread.Children.Add(group);
            }
            leading.Clear();
        }
        StackPanel Detail(Entry owner,string header)
        {
            if(steps!=null)return steps;
            steps=new StackPanel{Margin=new Thickness(22,5,0,0)};
            details=Group(owner,expandedSteps,owner);
            details.Header=header;details.Content=steps;details.IsExpanded=expandedSteps.Contains(owner);
            return steps;
        }
        StackPanel? Message(Entry entry,int index)
        {
            bool me=entry.Role=="Вы";
            var group=new StackPanel{Margin=new Thickness(me?30:0,5,me?0:14,13)};
            var line=new DockPanel();
            var caption=Text(entry.Role+"    ·    "+entry.At.ToString(d.Imported?"dd.MM.yyyy HH:mm":"HH:mm"),12,entry.Role=="Система"?"Error":"Muted",true);
            if(!me&&entry.Role==d.Agent)
            {
                var icon=Logo(d.Agent,18);icon.Margin=new Thickness(0,0,7,0);line.Place(icon,System.Windows.Controls.Dock.Left);
            }
            if(!IsAction(entry))group.Children.Add(line);
            var block=Box(entry.Text,true);block.IsReadOnly=true;block.BorderThickness=new Thickness(0);
            block.Padding=new Thickness(0,7,0,6);block.FontSize=14;block.Background=Brushes.Transparent;
            block.VerticalScrollBarVisibility=ScrollBarVisibility.Disabled;
            var previews=entry.Role==d.Agent?new ReplyPictures(index,OpenImage):null;
            var (display,files)=ChatPicture.Parts(entry,d.Agent,d.Folder,previews?.Offsets,previews?.References);
            if(previews!=null)previews.Files=files;
            if(entry.Role==d.Agent&&index==d.History.Count-1&&d.PendingSurvey!=null&&d.ActiveSurvey==null)
            {
                display=AsyncQuestions.WithoutCard(display,d.PendingSurvey);
                if(display==""&&files.Count==0)return null;
            }
            var markdown=entry.Role==d.Agent||me?new MarkdownView(display,true,OpenSource,previews){Margin=new Thickness(0,7,0,0)}:null;
            var content=new Grid();
            content.Children.Add(block);
            if(markdown!=null)
            {
                block.Visibility=Visibility.Collapsed;
                content.Children.Add(markdown);
            }
            if(IsAction(entry))
            {
                block.FontFamily=new FontFamily("Consolas");block.FontSize=13;
                block.MaxHeight=300;block.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;
                System.Windows.Documents.TextElement.SetFontWeight(group,FontWeights.Normal);
            }
            group.Children.Add(content);
            var outputs=new StackPanel();
            WrapPanel? strip=null;
            foreach(var file in files)
            {
                if(previews?.Placed.Contains(file.Location)==true){displayed.Add(file.Location);continue;}
                if(IsAction(entry)||file.Location==""||displayed.Add(file.Location))AddResult(outputs,file,index,ref strip);
            }
            if(outputs.Children.Count>0)
            {
                if(me)group.Children.Insert(1,outputs);
                else group.Children.Add(outputs);
            }
            string Selection()=>markdown?.IsVisible==true
                ?markdown.Selection.IsEmpty?ChatText.Answer(entry):markdown.Selection.Text
                :block.SelectionLength>0?block.SelectedText:entry.Text;
            var menu=MessageMenu(entry,Selection);
            group.ContextMenu=block.ContextMenu=menu.Menu;
            if(!IsAction(entry))
            {
                var more=Btn("⋯",()=>{},"","Меню сообщения");
                more.Focusable=false;
                more.Padding=new Thickness(7,0,7,0);more.FontSize=17;
                more.Foreground=Paint("Muted");
                AutomationProperties.SetName(more,"Меню сообщения");
                more.Click+=(_,_)=>{
                    menu.Menu.PlacementTarget=more;
                    menu.Menu.Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom;
                    menu.Menu.IsOpen=true;
                };
                menu.Menu.Closed+=(_,_)=>{
                    menu.Menu.ClearValue(ContextMenu.PlacementTargetProperty);
                    menu.Menu.ClearValue(ContextMenu.PlacementProperty);
                };
                line.Place(more,System.Windows.Controls.Dock.Right);
                if(markdown!=null&&entry.Role==d.Agent&&!entry.Commentary&&!string.IsNullOrWhiteSpace(display)&&
                    !(index==d.History.Count-1&&d.PendingSurvey!=null&&d.ActiveSurvey==null))
                {
                    answerViews[index]=markdown;
                    var map=MapButton(index,entry,display);
                    map.Padding=new Thickness(6,2,6,2);
                    line.Place(map,System.Windows.Controls.Dock.Right);
                }
                line.Children.Add(caption);
            }
            if(markdown!=null)
            {
                markdown.ContextMenu=menu.Menu;
                menu.Separate();
                MenuItem? source=null;
                source=menu.Add("Исходник","\uE943",()=>{
                    bool show=block.Visibility==Visibility.Collapsed;
                    block.Visibility=show?Visibility.Visible:Visibility.Collapsed;
                    markdown.Visibility=show?Visibility.Collapsed:Visibility.Visible;
                    outputs.Visibility=show?Visibility.Collapsed:Visibility.Visible;
                    source!.Header=show?"Просмотр":"Исходник";
                });
            }
            return group;
        }

        int actionCount=0;
        string time="";
        WrapPanel? tiles=null;
        HashSet<string>? viewed=null;
        void EndBatch()
        {
            steps=null;actionCount=0;reviews=null;tiles=null;viewed=null;
        }
        void ImageItem(Entry entry,int index)
        {
            if(reviews==null)
            {
                var owner=d.History[index];
                var pictures=tiles=new WrapPanel{Margin=new Thickness(22,5,0,4)};
                viewed=new(StringComparer.OrdinalIgnoreCase);
                var group=reviews=Group(owner,expandedImages,"ImageReviews");
                group.Expanded+=(_,_)=>group.Content??=pictures;
                group.IsExpanded=expandedImages.Contains(owner);
            }
            if(entry.ImportedPictures is {Length:>0} frames)
            {
                foreach(var file in frames)
                    if(viewed!.Add(file.Location))tiles!.Children.Add(new ChatThumbnail(new(index,file),OpenImage));
            }
            else
            {
                var status=Text(entry.Text.Short(350),12,entry.RunningTool?"Brand":"Muted");
                status.ContextMenu=MessageMenu(entry,()=>entry.Text).Menu;
                tiles!.Children.Add(status);
            }
            reviews.Header="Просмотр изображений  ·  "+tiles!.Children.Count;
        }
        void ActionItem(Entry entry,int index)
        {
            bool review=ChatText.ImageReview(entry.Text);
            if(review||entry.ImportedPictures is {Length:>0})ImageItem(entry,index);
            if(review)return;
            if(steps==null)time=entry.At.ToString("HH:mm");
            var list=Detail(d.History[index],"");
            actionCount++;
            var at=entry.At.ToString("HH:mm");
            var summary=$"Действия агента  ·  {actionCount}";
            details!.Header=summary+"     "+time+(at==time?"":"–"+at);
            string title=ChatText.ActionTitle(entry.Text);
            if(d.Busy&&index==end-1&&fromEnd==0&&entry.RunningTool)
                details.Header=ActionLabel(summary+"    ›    "+title,true);
            AddRow(list,entry,index,at+"   "+entry.Role+"   "+title,
                ()=>Message(entry.ImportedPictures==null?entry:entry with{ImportedPictures=null},index));
        }
        void AddRow(StackPanel list,Entry entry,int index,string name,Func<FrameworkElement?> build)
        {
            var row=new Expander{Margin=new Thickness(0,2,0,3),Tag=index,FontSize=12,
                Header=ActionLabel(name,entry.RunningTool),IsExpanded=false};
            if(IsAction(entry))row.ContextMenu=MessageMenu(entry,()=>entry.Text).Menu;
            row.Expanded+=(sender,e)=>{
                if(sender!=e.OriginalSource)return;
                expandedActions.Add(entry);
                row.Content??=build();
            };
            row.Collapsed+=(sender,e)=>{if(sender==e.OriginalSource)expandedActions.Remove(entry);};
            if(expandedActions.Contains(entry))row.IsExpanded=true;
            list.Children.Add(row);
        }
        static TextBlock ActionLabel(string text,bool running)
        {
            var label=Text(text,12,running?"Brand":"Ink",running);
            label.TextWrapping=TextWrapping.NoWrap;label.TextTrimming=TextTrimming.CharacterEllipsis;
            label.ToolTip=text;
            return label;
        }
        for(int index=start;index<end;index++)
        {
            var entry=d.History[index];
            if(timeline.BeforeAction.TryGetValue(index,out var update))
            {
                if(leading.Count==0)EndBatch();
                var text=Message(new Entry(d.Agent,update,entry.At){Commentary=true},index);
                if(text!=null)
                {
                    thread.Children.Add(text);
                    PlaceAfterMessage();afterMessage=true;
                }
            }
            if(snapshots.TryGetValue(index,out var recovered))
                foreach(var image in recovered)ActionItem(image,index);
            var progress=timeline.RemainingProgress.TryGetValue(index,out var remainder)?remainder:
                entry.Commentary?"":ChatText.Progress(entry);
            if(progress!="")
            {
                var previous=d.History.Take(index).LastOrDefault(e=>e.Role=="Вы");
                var elapsed=entry.At-(previous?.At??entry.At);
                var label=elapsed.TotalSeconds<1?"Ход работы":elapsed.TotalMinutes>=1?
                    $"Время работы · {(int)elapsed.TotalMinutes} мин {elapsed.Seconds} с":$"Время работы · {elapsed.Seconds} с";
                var list=Detail(entry,label);
                MarkdownView ProgressText()=>new(progress,true,OpenSource){Margin=new Thickness(0,7,0,4)};
                if(actionCount>0)AddRow(list,entry,index,"Ход работы   "+ChatText.ActionTitle(progress),ProgressText);
                else list.Children.Add(ProgressText());
                details!.Header=label+(actionCount>0?$"    Действия · {actionCount}":"");
            }
            if(!IsAction(entry))EndBatch();
            if(entry.Role=="Вы")displayed.Clear();
            if(entry.Role=="Результат"&&entry.File is {} result)
            {
                if(result.Location==""||displayed.Add(result.Location))AddResult(thread,result,index,ref resultRow);
                continue;
            }
            resultRow=null;
            if(IsAction(entry))
            {
                ActionItem(entry,index);
                continue;
            }
            var group=Message(entry,index);
            if(group==null)continue;
            bool me=entry.Role=="Вы";
            if(me)
            {
                var box=PanelBox(group,"Tint",12);box.Margin=new Thickness(26,5,0,16);
                group.Margin=new Thickness(0);prompts[index]=box;thread.Children.Add(box);
            }
            else thread.Children.Add(group);
            afterMessage=entry.Role==d.Agent&&leading.Count==0;
            if(entry.Role==d.Agent)PlaceAfterMessage();
            else leading.Clear();
        }
        if(d.Busy&&fromEnd==0)
        {
            stream.ShowMarkdown(LiveText());
            thread.Children.Add(stream);
            PlaceAfterMessage();
            Working.Update(d);
            thread.Children.Add(Working);
        }
        if(prompts.ContainsKey(selected)){AlignQuestion();return;}
        selected=-1;
        Questions.Track(fromEnd==0?end-1:start);
        if(keepOffset is double offset)scroll.ScrollToVerticalOffset(offset);
        else if(fromEnd==0)scroll.ScrollToEnd();else scroll.ScrollToHome();
    }

    internal Action<SourceLink>? ParentFile {get;init;}
    internal Action<Uri>? ParentPage {get;init;}
    internal void OpenWeb(Uri uri,ModifierKeys modifiers,Action<Uri> external)
    {
        if(modifiers.HasFlag(ModifierKeys.Control)){external(uri);return;}
        if(ParentPage!=null){ParentPage(uri);return;}
        d.SideOpen=true;
        Workspace?.ShowPage(uri);
    }

    async void OpenSource(SourceLink target)
    {
        if(ParentFile!=null){ParentFile(target);return;}
        try
        {
            var file=await ResolveSource(target);
            if(!IsLoaded)return;
            d.SideOpen=true;
            Workspace?.ShowSource(target with{Path=Path.GetRelativePath(d.Folder,file)});
        }
        catch(Exception ex){host.Info(ex.Message.Short());}
    }

    async Task<string> ResolveSource(SourceLink target)
    {
        var folder=d.Folder;
        var file=Path.GetFullPath(target.Path,folder);
        if(Results.InDirectory(file,folder)&&(target.IsFolder?Directory.Exists(file):File.Exists(file)))
            return Path.TrimEndingDirectorySeparator(file);
        if(target.Bare)
        {
            var found=await Task.Run(()=>SourceLink.Find(folder,target.Path));
            if(found.Count>1)throw new IOException("В проекте несколько файлов «"+target.Path+"». Укажите полный путь.");
            if(found.Count==1&&folder==d.Folder&&Results.InDirectory(found[0],folder))return found[0];
        }
        throw new IOException(target.IsFolder?"Папка недоступна в этом проекте.":"Файл недоступен в этом проекте.");
    }

    void OpenImage(ChatPicture picture)
    {
        if(!IsLoaded)return;
        Gallery?.Close();
        Grid? layer=null;
        for(DependencyObject? element=this;element!=null&&element is not Window;element=VisualTreeHelper.GetParent(element))
            if(element is Grid grid)layer=grid;
        if(layer==null)return;
        Gallery=new ChatGallery(host,d,layer);
        Gallery.Closed+=()=>Gallery=null;
        Gallery.Show(picture,snapshots);
    }

    void AddResult(Panel parent,ResultFile file,int index,ref WrapPanel? strip)
    {
        if(file.Picture)
        {
            if(strip==null)
            {
                strip=new WrapPanel{Margin=new Thickness(0,7,0,3)};
                parent.Children.Add(strip);
            }
            strip.Children.Add(new ChatThumbnail(new(index,file),OpenImage));
            return;
        }
        strip=null;
        var card=PanelBox(new ResultPane(host,d,file,true),"Paper",6);
        card.Margin=new Thickness(0,6,0,10);
        parent.Children.Add(card);
    }

    void UpdateSurvey()
    {
        var survey=d.ActiveSurvey??(!d.ReadOnlyHistory?d.PendingSurvey:null);
        if(ReferenceEquals(SurveyView?.Survey,survey))return;
        if(survey==null)
        {
            surveyHost.Child=null;surveyHost.Visibility=Visibility.Collapsed;
            bottom.Visibility=browsing?Visibility.Collapsed:Visibility.Visible;
            return;
        }
        bottom.Visibility=Visibility.Collapsed;
        surveyHost.Child=new SurveyCard(survey,answers=>{
            if(ReferenceEquals(d.ActiveSurvey,survey))survey.Respond(answers);
            else if(ReferenceEquals(d.PendingSurvey,survey))
            {
                if(answers==null)AsyncQuestions.Remove(d,survey);
                else if(d.Busy)survey.Respond(answers);
                else _=host.Send(d,surveyReply:survey.Format(answers));
            }
        });
        surveyHost.Visibility=Visibility.Visible;
        if(fromEnd==0&&selected<0)scroll.ScrollToEnd();
    }
    void State()
    {
        UpdateSurvey();
        Working.Update(d);
        model.IsEnabled=effort.IsEnabled=profile.IsEnabled=!loading&&!d.Busy;
        access.Update(loading);
        send.IsEnabled=!loading||d.Busy;
        UpdateSubmit();
        Tokens.ShowUsage(d.Usage);
        status.Text=loading?"Получение моделей…":d.Busy?(d.Waiting?"Требуется подтверждение":""):
            d.Direct?"API  ·  отдельная оплата":d.Status;
        status.Visibility=status.Text==""?Visibility.Collapsed:Visibility.Visible;
    }
    async void ProfileChanged(object sender,SelectionChangedEventArgs e)
    {
        if(setting)return;
        var direct=profile.SelectedIndex==1;
        if(d.History.Count>0||d.SideChats.Any(x=>x.Busy||x.History.Count>0)||d.Session!=""&&d.Agent!="Kimi")
        {
            setting=true;profile.SelectedIndex=d.Direct?1:0;setting=false;
            host.Chat(d.Agent,d.Draft,d.Ticket,direct).SetImages(d.DraftImages);
            host.Info("Другой профиль открыт в новой вкладке. История не передана.");return;
        }
        d.Direct=direct;d.Access=AgentAccess.ReadOnly;d.Model=d.Effort="";Render();await Populate();
    }
    async Task Populate()
    {
        modelProfile++;
        loading=true;setting=true;State();
        model.ItemsSource=null;model.IsEditable=false;
        try
        {
            if(d.Direct)
            {
                model.IsEditable=true;
                var list=Api.Suggestions(d.Agent);model.ItemsSource=list;
                if(d.Model=="")d.Model=list[0];model.Text=d.Model;
                FillEfforts(new(d.Model,d.Model,["low","medium","high"],""));
            }
            else
            {
                ApplyModels(await host.Models(d));
            }
        }
        catch(Exception ex)
        {
            if(!d.Direct&&host.LastCatalog(d) is {Count:>0} saved)
            {
                ApplyModels(saved);
                host.Info(d.Agent+" · Не удалось обновить модели. Показан последний список.");
            }
            else
            {
                model.IsEditable=true;model.Text=d.Model;effort.ItemsSource=new[]{"Авто"};effort.SelectedIndex=0;
                host.Info(d.Agent+" · "+ex.Message);
            }
        }
        finally{loading=false;setting=false;State();}
    }
    async Task RefreshModels()
    {
        if(refreshingModels||loading||!started||browsing||d.Direct||d.Busy||!IsLoaded)return;
        int profileAtStart=modelProfile;
        refreshingModels=true;
        try
        {
            var updated=await host.Models(d);
            if(!IsLoaded||profileAtStart!=modelProfile||d.Busy||d.Direct||updated.Count==0)return;
            if(model.IsEditable&&model.Text.Trim()!=d.Model)return;
            ApplyModels(updated);
        }
        catch(Exception)
        {
            if(IsLoaded&&profileAtStart==modelProfile&&model.IsDropDownOpen)
                host.Info(d.Agent+" · Не удалось обновить модели. Повторю при следующем открытии списка.");
        }
        finally{refreshingModels=false;}
    }

    void ApplyModels(List<ModelInfo> catalog)
    {
        if(catalog.Count==0)throw new InvalidOperationException("Список моделей пуст.");
        var old=setting;setting=true;
        try
        {
            bool restore=d.Model!="";
            var selected=catalog.FirstOrDefault(x=>x.Id==d.Model);
            if(selected==null&&restore)
            {
                // A temporary catalog change must not silently switch an existing conversation.
                selected=new(d.Model,d.Model+" · сохранена",d.Effort==""?[]:[d.Effort],d.Effort);
                catalog=[..catalog,selected];
            }
            selected??=catalog[0];
            if(model.ItemsSource is List<ModelInfo> shown&&shown.Count==catalog.Count&&
               shown.Zip(catalog).All(pair=>pair.First.Id==pair.Second.Id&&pair.First.Name==pair.Second.Name&&
                   pair.First.Default==pair.Second.Default&&pair.First.Efforts.SequenceEqual(pair.Second.Efforts)))return;
            model.IsEditable=false;
            model.ItemsSource=catalog;model.SelectedItem=selected;d.Model=selected.Id;
            FillEfforts(selected,restore);
        }
        finally{setting=old;}
    }

    void FillEfforts(ModelInfo info,bool preserveAuto=false)
    {
        var old=setting;setting=true;
        var list=new[]{"Авто"}.Concat(info.Efforts).ToArray();
        if(!(preserveAuto&&d.Effort=="")&&!info.Efforts.Contains(d.Effort))d.Effort=info.Default;
        effort.ItemsSource=list;effort.SelectedItem=d.Effort==""?"Авто":d.Effort;
        setting=old;
    }
    async Task Submit()
    {
        if(loading||d.Busy||d.Draft.Trim()==""&&d.Attachment==null)return;
        if(model.IsEditable)d.Model=model.Text.Trim();
        if(mapTarget!=null){await SendToMap();return;}
        await host.Send(d);FocusInput();
    }
    void Insert(string value){draft.AppendBlock(value);draft.Focus();}
    IEnumerable<(string,Action)> InsertMenu()
    {
        foreach(var x in host.Pages.Where(x=>x.Folder==d.Folder&&x.Kind is Kind.Note or Kind.Library or Kind.Issue))
        {
            yield return ((x.Kind==Kind.Issue?x.Ticket+"   ":"")+x.Title.Short(64),()=>Insert(x.Ticket+" "+x.Title+"\n"+x.Body));
        }
        yield return ("Прикрепить изображение…",()=>{
            var picker=new OpenFileDialog{Title="Изображения",InitialDirectory=d.Folder,Multiselect=true,Filter=NoteImages.Filter};
            if(picker.ShowDialog()==true)AddFiles(picker.FileNames);
        });
        yield return ("Вставить текстовый файл…",Attach);
    }
    void ChooseNote()
    {
        var notes=host.Pages.Where(x=>x.Kind==Kind.Note&&x.Folder==d.Folder).ToList();
        if(notes.Count==0){host.Info("В этом проекте пока нет заметок.");return;}
        Popup(send,notes.Select(x=>(x.Title,(Action)(()=>Insert(x.Body)))));
    }
    void Attach()
    {
        var file=new OpenFileDialog{Title="Вставить текстовый файл",InitialDirectory=d.Folder};
        if(file.ShowDialog()!=true)return;
        InsertFile(file.FileName);
    }
    void InsertFile(string path)
    {
        try
        {
            if(new FileInfo(path).Length>1024*1024)throw new IOException("Для вставки выберите текстовый файл до 1 МБ.");
            var text=MainWindow.ReadTextFile(path);
            RememberSources([path]);
            Insert(Path.GetFileName(path)+"\n"+text);
        }
        catch(Exception ex){host.Info(ex.Message);}
    }
}
