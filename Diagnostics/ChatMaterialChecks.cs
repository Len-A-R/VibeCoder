namespace VibeCoder;

internal static partial class SelfTest
{
    static async Task ChatMaterialChecks(MainWindow w,CancellationToken cancel)
    {
        var dark=w.Pref.Dark;
        var folder=Directory.CreateDirectory(Path.Combine(App.DataDir,"Chat materials")).FullName;
        w.Switch(folder);w.Pref.Dark=true;w.ApplyTheme();
        var chat=w.Add(new PageState{Agent="Codex",Kind=Kind.Chat,Title="Варианты интерфейса",Direct=true});
        var other=w.Add(new PageState{Agent="Codex",Kind=Kind.Chat,Title="Отдельный диалог",Direct=true});
        var sideTab=new SideTab();
        chat.SideTabs.Add(sideTab);var side=w.CreateSideChat(chat,sideTab);
        ResultFile Picture(string title,string path)
        {
            var location=Path.Combine(folder,title+".png");
            File.Copy(Path.Combine(Out,File.Exists(Path.Combine(Out,path+".png"))?path+".png":"start.png"),location,true);
            return Results.Local(location,folder)!;
        }
        var a=Picture("Исходное окно","start");
        var b=Picture("Настройки","settings-GitTab");
        var c=Picture("Панель диалога","settings-git-1");
        var answer=Picture("Готовый макет","settings-git-3");
        var source=Path.Combine(folder,"Пояснения.txt");File.WriteAllText(source,"Требования к интерфейсу");
        var reference=ChatMaterials.Picked(source,folder)!;
        chat.History.Add(new Entry("Вы","Посмотри, как устроена панель.",DateTime.Now,File:a){ExtraImages=[b,c]});
        chat.Add("Codex","Первый вариант\n\n~~~html\n<h1>Проект</h1>\n~~~");
        for(int i=0;i<42;i++)chat.Add("Команда","Служебное сообщение");
        chat.History.Add(new Entry("Вы","Покажи обновлённый вариант.",DateTime.Now,File:a));
        Results.Record(chat,answer);
        chat.Add("Codex","Подготовил макет и описание изменений.\n\n![Макет](Готовый%20макет.png)");
        chat.ChatSources=[reference];
        side.Add("Вы","Предложи альтернативу.");
        side.Add("Codex","~~~html\n<h1>Боковой</h1>\n~~~");
        var sideResult=w.ResultTab(new ResultFile("Эскиз.md","markdown",Source:"Сбоку"),side);
        w.ResultTab(new ResultFile("Чужой.txt","text",Source:"Из другой ветки"),other);
        w.ResultTab(new ResultFile("Отдельный.txt","text",Source:"Проект"));
        var written=w.ResultTab(new ResultFile("Описание.md","markdown",Source:"Текст"),chat);
        written.Body="Отредактированная версия";
        var first=await ChatMaterials.Read(w,chat,cancel);
        Check(first.Outputs.Count==3&&first.Outputs.Any(x=>x.File.Format=="html")&&first.Outputs.Count(x=>x.File==answer)==1,
            "collect chat outputs across pages and deduplicate Markdown and result events");
        Check(first.Outputs.Any(x=>x.Document==written)&&first.Sources.Count==4&&first.Sources.Any(x=>x.File==reference),
            "keep edited results, attachments and explicit sources separate");
        var second=await ChatMaterials.Read(w,side,cancel);
        Check(second.Outputs.Count==2&&second.Outputs.Any(x=>x.Document==sideResult)&&sideResult.ParentChat==side.Id&&second.Sources.Count==0,
            "independent materials for a side conversation");
        w.ResultTab(reference,chat,fromSources:true);
        Check((await ChatMaterials.Read(w,chat,cancel)).Outputs.Count==3,"source preview does not become an output");
        w.Flush();
        Check(w.Db.Load().Single(p=>p.Id==chat.Id).ChatSources?.Single()==reference,"persist file references with conversation");
        static void Press(Button b)=>b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        w.Arrange([chat],false);
        await w.Dispatcher.InvokeAsync(()=>{},System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        var pane=(ChatPane)w.Dock.ActiveContent;
        Check(!w.Categories.Children.OfType<Button>().Any(b=>b.Tag as string=="results")&&pane.MaterialsButton.IsVisible,
            "materials in chat header and no project results category");
        async Task<FrameworkElement> OpenMenu(ChatPane chatPane)
        {
            await w.Dispatcher.InvokeAsync(()=>{},System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            w.UpdateLayout();
            Check(chatPane.MaterialsButton.IsLoaded&&chatPane.MaterialsButton.IsVisible,"visible materials button");
            Press(chatPane.MaterialsButton);
            for(int i=0;i<80&&chatPane.MaterialsPopup.IsOpen&&chatPane.Materials==null;i++)await Task.Delay(25,cancel);
            Check(chatPane.MaterialsPopup.IsOpen&&chatPane.Materials!=null,"open chat menu with populated sections");
            var frame=(FrameworkElement)chatPane.MaterialsPopup.Child;
            frame.UpdateLayout();
            return frame;
        }
        static List<Button> Items(FrameworkElement root)=>Descendants<Button>(root).Where(b=>b.Tag is ChatMaterial).ToList();
        var popup=await OpenMenu(pane);
        await WaitForRepo(()=>Descendants<ChatThumbnail>(popup).Count(x=>x.Decoded)>=3,"source and output thumbnails",cancel);
        Check(Items(popup).Count==6&&pane.Materials!.Sources.Count==4,"menu previews three rows per section");
        await w.Dispatcher.InvokeAsync(()=>{},System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        popup.UpdateLayout();
        CaptureElement(popup,"chat-materials-dark");
        await Capture(w,"chat-materials-header");
        Press(Descendants<Button>(popup).Single(b=>b.Tag as string=="all-sources"));
        popup.UpdateLayout();
        Check(Items(popup).Count==7,"show all sources opens remaining rows");
        Press(Items(popup).Single(button=>((ChatMaterial)button.Tag).File==b));
        await WaitForRepo(()=>pane.Gallery?.FileShown==b&&!pane.MaterialsPopup.IsOpen,"open source in conversation gallery",cancel);
        pane.Gallery!.Close();
        popup=await OpenMenu(pane);
        Press(Items(popup).Single(button=>((ChatMaterial)button.Tag).Document==written));
        Check(w.CurrentPage==written&&written.Body=="Отредактированная версия","menu focuses saved document without replacing edits");
        w.Open(chat);w.UpdateLayout();
        w.Open(side);
        await WaitForRepo(()=>pane.SidePane?.IsVisible==true,"open related side conversation",cancel);
        var sub=pane.SidePane!;
        popup=await OpenMenu(sub);
        Check(Items(popup).Count==2&&sub.Materials!.Sources.Count==0,"side chat menu is isolated");
        sub.MaterialsPopup.IsOpen=false;
        written.Pinned=true;w.SelectCategory("star",false);
        Check(w.Navigation.Children.OfType<Button>().Any(b=>b.Tag==written),"favorite results still accessible");
        w.SelectCategory("search",false);w.Search.Text="Описание";w.UpdateLayout();
        w.Flush();
        await WaitForRepo(()=>w.Navigation.Children.OfType<Button>().Any(b=>b.Tag==written),
            "chat results remain searchable",cancel);
        w.SelectCategory("chats",false);chat.SideOpen=false;w.Open(chat);w.UpdateLayout();
        const string savedDraft="Сравни оба варианта";
        chat.Draft=savedDraft;
        pane.RememberSources([source,source]);
        Check(chat.ChatSources!.Count==1&&chat.Draft==savedDraft,"adding a source is idempotent and keeps draft intact");
        popup=await OpenMenu(pane);
        var sourceItem=Items(popup).Single(button=>((ChatMaterial)button.Tag).File==reference);
        Press(Descendants<Button>((FrameworkElement)sourceItem.Parent).Single(b=>b.ToolTip as string=="Добавить в черновик"));
        Check(chat.Draft.StartsWith(savedDraft)&&chat.Draft.Contains("Требования к интерфейсу")&&!pane.MaterialsPopup.IsOpen,"insert source explicitly into draft");
        chat.Draft="";
        popup=await OpenMenu(pane);
        Press(Descendants<Button>(popup).Single(b=>b.ToolTip as string=="Убрать из источников, сохранив файл"));
        await WaitForRepo(()=>pane.Materials?.Sources.Count==3&&File.Exists(source),"unlink only the selected source",cancel);
        var accept=w.Dispatcher.InvokeAsync(()=>{
            var dialog=w.OwnedWindows.OfType<Window>().Single(x=>x.Title=="Создать результат");
            try
            {
                Descendants<TextBox>(dialog).Single(box=>box.Text=="Новый результат").Text="Новый документ";
                Press(Descendants<Button>(dialog).Single(b=>b.Content as string=="Создать"));
            }
            finally{if(dialog.IsVisible)dialog.Close();}
        },System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        Press(Descendants<Button>(popup).Single(b=>System.Windows.Automation.AutomationProperties.GetName(b)=="Создать результат"));
        await accept;
        var fresh=w.Pages.Single(p=>p.Title=="Новый документ");
        Check(w.CurrentPage==fresh&&fresh.ParentChat==chat.Id&&fresh.Result!.Editable,"create a new result in this chat");
        await WaitForRepo(()=>w.Dock.ActiveContent is ResultPane result&&Descendants<TextBox>(result).Any(t=>t.IsVisible&&!t.IsReadOnly),
            "created result opens in edit mode",cancel);
        w.Open(chat);w.UpdateLayout();
        popup=await OpenMenu(pane);
        Press(Descendants<Button>(popup).Single(x=>x.Tag as string=="all-results"));
        popup.UpdateLayout();
        Check(Items(popup).Any(button=>((ChatMaterial)button.Tag).Document==fresh),"show all results includes newly created document");
        pane.MaterialsPopup.IsOpen=false;
        w.Pref.Dark=false;w.ApplyTheme();
        w.Arrange([other],false);w.UpdateLayout();
        var empty=(ChatPane)w.Dock.ActiveContent;
        popup=await OpenMenu(empty);
        CaptureElement(popup,"chat-materials-light");
        empty.MaterialsPopup.IsOpen=false;
        w.Pref.Dark=dark;w.ApplyTheme();
    }
}
