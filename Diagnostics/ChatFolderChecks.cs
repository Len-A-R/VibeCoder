using AvalonDock.Layout;
using System.Windows.Threading;

namespace VibeCoder;

internal static partial class SelfTest
{
    static async Task ChatFolderChecks(MainWindow w)
    {
        async Task Layout()
        {
            await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
            w.UpdateLayout();
            await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
        }
        static void Click(Button b)=>b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Button RowFor(PageState chat)=>w.Navigation.Children.OfType<Button>().Single(b=>b.Tag==chat);
        static void Menu(ItemsControl parent,string name)=>parent.Items.OfType<MenuItem>().Single(m=>m.Header as string==name)
            .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        PageState[] Visible()=>w.Navigation.Children.OfType<Button>().Select(b=>b.Tag).OfType<PageState>().ToArray();
        var project=Directory.CreateDirectory(Path.Combine(App.DataDir,"Folders","Product")).FullName;
        var other=Directory.CreateDirectory(Path.Combine(App.DataDir,"Folders","Tools")).FullName;
        w.Switch(project);w.Pref.Dark=false;w.ApplyTheme();
        w.SelectCategory("chats",false);
        var catalog=w.Catalog;
        var create=w.Dispatcher.InvokeAsync(async ()=>{
            var form=w.OwnedWindows.Cast<Window>().Single(x=>x.Title=="Новая группа диалогов");
            try
            {
                Descendants<TextBox>(form).First().Text="Реализация ИГК";
                Descendants<ComboBox>(form).Single().Text="demo-17";
                await Capture(form,"create-chat-folder");
                Click(Descendants<Button>(form).Single(x=>x.IsDefault));
            }
            finally{if(form.IsVisible)form.Close();}
        },DispatcherPriority.ApplicationIdle).Task.Unwrap();
        Click(w.NewChatFolder);await create;await Layout();
        var group=catalog.In(project).Single();
        Check(group.Title=="Реализация ИГК"&&group.Ticket=="DEMO-17"&&catalog.Current(project)==group.Id,"new folder editor creates and selects the group");
        var more=catalog.Create(project,"Доработка редактора");
        more.Color="#2966D3";more.Glyph="\uE943";
        var foreign=catalog.Create(other,"Реализация ИГК");
        var one=w.Chat("Codex",direct:true);one.Title="Структура базы данных";
        one.Add("Вы","Проверь связи в базе данных");
        for(int i=0;i<6;i++)one.Add("Команда","Команда "+i+"\nКод завершения 0");
        one.Add("Файлы","Список изменений");
        one.Add("Codex","Проверил ограничения и связи. Список изменений доступен выше.");
        var two=w.Chat("Claude",direct:true);two.Title="Проверка ограничений";
        var three=w.Chat("Kimi",direct:true);three.Title="Подготовка тестов";
        await Layout();
        Check(Visible().Length==3&&Visible().All(p=>catalog.GroupOf(p)==group.Id&&p.Ticket==group.Ticket),"all toolbar agents inherit the selected group and ticket");
        w.EnterFolder("");
        var loose=w.Chat("Codex",direct:true);loose.Title="Второстепенная задача";
        var editor=w.Chat("Kimi",direct:true,groupId:more.Id);editor.Title="Навигация по коду";
        w.Open(one);await Layout();
        Check(catalog.GroupOf(loose)==ChatFolder.Loose&&loose.Ticket==""&&catalog.GroupOf(editor)==more.Id,"explicit group and ungrouped chat creation");
        var pane=(ChatPane)w.Dock.ActiveContent;
        Expander Steps()=>Descendants<Expander>(pane.ConversationScroll).Single(x=>x.Tag is Entry);
        Check(!Steps().IsExpanded&&Steps().Header.ToString()!.Contains("7")&&one.History.Count==9,"six commands and files share one collapsed spoiler");
        await Capture(w,"chat-folders");
        Steps().IsExpanded=true;await Layout();
        var rows=Descendants<Expander>(Steps()).Where(e=>e.Tag is int).ToArray();
        Check(rows.Length==7&&rows.All(e=>!e.IsExpanded),"every action has its own collapsed row");
        foreach(var row in rows)row.IsExpanded=true;
        await Layout();
        Check(Descendants<TextBox>(Steps()).Count(t=>t.Text.StartsWith("Команда "))==6,"opening individual actions exposes all commands");
        one.Add("Команда","Отдельная проверка");await Layout();
        var parts=Descendants<Expander>(pane.ConversationScroll).Where(x=>x.Tag is Entry).ToArray();
        Check(parts.Length==2&&parts[0].IsExpanded&&!parts[1].IsExpanded,"normal messages split batches and expansion survives rendering");
        parts[0].IsExpanded=false;
        Check(!catalog.Move(one,foreign.Id)&&catalog.GroupOf(one)==group.Id,"cross-project move refused");
        var destination=RowFor(two).ContextMenu.Items.OfType<MenuItem>().Single(m=>m.Header as string=="Переместить в группу");
        Menu(destination,more.Title);await Layout();
        Check(catalog.GroupOf(two)==more.Id,"context menu moves the dialog");
        Click(Descendants<Button>(w.Navigation).Single(x=>System.Windows.Automation.AutomationProperties.GetName(x)==group.Title));await Layout();
        Check(Visible().Length==2&&Visible().All(x=>catalog.GroupOf(x)==group.Id),"group scope only shows its dialogs");
        await Capture(w,"chat-folder-focus");
        Menu(RowFor(one).ContextMenu,"Закрепить");await Layout();
        Check(Visible().First()==one&&!one.Pinned,"group pinning independent of favorites");
        Menu(RowFor(three).ContextMenu,"Открыть в новом контейнере");await Layout();
        Check(w.Dock.Layout.Descendents().OfType<LayoutDocumentPane>().Count()==2,"chat can open in another container");
        var side=new SideTab();
        three.SideTabs.Add(side);
        var child=w.CreateSideChat(three,side);child.Busy=true;
        Check(!w.SetChatSection(three,ChatSection.Trash),"running side chat prevents removal");
        child.Busy=false;
        w.SaveLayout("before-trash");
        three.Session="existing-test-session";three.Add("Вы","Сохранить историю");
        Menu(RowFor(three).ContextMenu,"Удалить диалог");await Layout();
        Check(!Visible().Contains(three)&&w.Lookup(three.Id)==null&&!w.Conversations.Contains(child),"trash hides parent and side chat");
        Check(w.MergeHistory([new PageState{Agent=three.Agent,Session=three.Session,Kind=Kind.Chat,Imported=true,
            History={new Entry("Вы","Сохранить историю",DateTime.Now)}}])==0,"trashed session cannot be reimported");
        w.Restore("before-trash");await Layout();
        Check(w.Dock.Layout.Descendents().OfType<LayoutDocument>().All(x=>x.ContentId!=three.Id),"saved layout cannot reopen trashed chat");
        Click(w.DeletedChats);await Layout();
        Check(Visible().SequenceEqual([three])&&ChatCatalog.Load(w.Db).Trash.Contains(three.Id),"trash list persists");
        Menu(RowFor(three).ContextMenu,"Восстановить");await Layout();Click(w.DeletedChats);await Layout();
        Check(Visible().Contains(three)&&three.History.Last().Text=="Сохранить историю"&&catalog.GroupOf(three)==group.Id,"restore keeps history and group");
        Menu(RowFor(three).ContextMenu,"Архивировать");await Layout();
        Click(w.ArchivedChats);await Layout();
        Check(Visible().SequenceEqual([three])&&!three.Archived,"archive is independent of original session status");
        Menu(RowFor(three).ContextMenu,"Восстановить");await Layout();Click(w.ArchivedChats);
        w.Switch(other);w.SelectCategory("chats",false);await Layout();
        Check(Visible().Length==0&&catalog.Current(other)=="","project scopes are independent");
        w.Switch(project);w.SelectCategory("chats",false);await Layout();
        var restored=ChatCatalog.Load(w.Db);
        Check(restored.Current(project)==group.Id&&restored.GroupOf(two)==more.Id&&restored.Pinned.Contains(one.Id),"group, pin and scope survive a reload");
        w.EnterFolder("");catalog.Collapse(project,more,true);w.SelectCategory("chats",false);await Layout();
        Check(!Visible().Contains(two),"collapsing a group hides the rows");
        w.Search.Text=two.Title;await Layout();
        Check(Visible().SequenceEqual([two]),"search finds dialogs in collapsed groups");
        w.Search.Clear();await Layout();
        Check(!Visible().Contains(two),"clearing search restores collapsed groups");
        w.Pref.Jira="https://jira.example.test";
        var note=w.Add(new PageState{Kind=Kind.Note,Title="Решения по проекту"});
        var issue=w.Add(new PageState{Kind=Kind.Issue,Site=w.Pref.Jira,Ticket="DEMO-17",Title="Проверить договоры"});
        foreach(var material in new[]{note,issue,note})catalog.Link(project,group.Id,material,w.Pref.Jira,true);
        catalog.Save(w.Db);w.Flush();w.EnterFolder("");await Layout();
        Check(ChatCatalog.Load(w.Db).Find(project,group.Id)!.Documents.SequenceEqual([note.Id,issue.Id])&&
            w.Navigation.Children.OfType<DockPanel>().Count(b=>b.Tag==note||b.Tag==issue)==2,"group links are unique, visible and persistent");
        Check(!ChatCatalog.CanLink(note,other,w.Pref.Jira)&&!ChatCatalog.CanLink(issue,project,"other"),"group links scoped by folder and Jira site");
        await Capture(w,"folder-materials");
        w.Open(one);await Layout();
        var ring=Descendants<ChatActivityRing>((ChatPane)w.Dock.ActiveContent).First(x=>x.DataContext==one);
        one.Busy=true;await Layout();
        Check(ring.Working&&Descendants<ChatActivityRing>(RowFor(one)).Any(x=>x.Working),"chat and sidebar icons animate while busy");
        one.Waiting=true;await Layout();
        Check(!ring.Working&&ring.Waiting,"question replaces the moving icon");
        one.Waiting=false;one.Busy=false;await Layout();
        Check(!ring.Working&&!ring.Waiting,"chat icon returns to idle");
        w.Search.Text=issue.Ticket;await Layout();
        var linkRow=w.Navigation.Children.OfType<DockPanel>().Single(b=>b.Tag==issue);
        Click(linkRow.Children.OfType<Button>().Last());await Layout();
        Check(w.CurrentPage==issue,"group search opens the linked Jira card");
        w.Search.Clear();w.Open(one);await Layout();
        catalog.Link(project,group.Id,note,w.Pref.Jira,false);
        Check(w.Pages.Contains(note)&&!group.Documents.Contains(note.Id),"detach keeps original note");
        w.SetChatSection(three,ChatSection.Trash);
        w.SetChatSection(loose,ChatSection.Trash);
        Click(w.DeletedChats);await Layout();await Capture(w,"folder-trash");
        bool rejected=false;
        try{w.PurgeChats(other,[three.Id]);}catch(IOException){rejected=true;}
        Check(rejected&&w.Pages.Contains(three),"another project cannot empty this trash");
        w.PurgeChats(project,[three.Id]);w.Flush();
        Check(!w.Pages.Contains(three)&&!w.Db.Load().Any(p=>p.Id==three.Id)&&!w.Db.Search("Сохранить историю").Contains(three.Id)&&
            !catalog.Membership.ContainsKey(three.Id)&&!catalog.Trash.Contains(three.Id)&&catalog.Trash.Contains(loose.Id),"purge removes only confirmed chats and search data");
        Check(ChatCatalog.Load(w.Db).WasRemoved(three)&&w.MergeHistory([new PageState{Agent=three.Agent,Session=three.Session,Kind=Kind.Chat,
            Imported=true,History={new Entry("Вы","Сохранить историю",DateTime.Now)}}])==0,"history scan skips purged sessions");
        w.SetChatSection(loose,ChatSection.Dialogs);Click(w.DeletedChats);await Layout();
        w.Pref.Dark=true;w.ApplyTheme();w.Arrange([one],false);await Layout();
        await Capture(w,"chat-folders-dark");
        catalog.Dissolve(more);
        Check(catalog.GroupOf(two)==ChatFolder.Loose&&two.History!=null,"deleting a group keeps its chats");
    }
}
