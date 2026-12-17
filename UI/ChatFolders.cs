using System.Windows.Automation;
using System.Windows.Input;

namespace VibeCoder;

public partial class MainWindow
{
    internal ChatCatalog Catalog=>session.Catalog;
    ChatSection chatSection;
    static readonly FontFamily ChatSymbols=new("Segoe Fluent Icons, Segoe MDL2 Assets");
    const string MoveChatFormat="VibeCoder.ChatFolderItem";
    void SaveCatalog()
    {
        Catalog.Save(Db);session.DeviceRevision++;
        foreach(var window in session.Windows)window.QueueNav();
    }
    void NewChatFolderClick(object sender,RoutedEventArgs e)=>EditFolder(Pref.Folder);
    void SelectArchivedChats(object sender,RoutedEventArgs e)=>BrowseSection(ChatSection.Archive);
    void SelectDeletedChats(object sender,RoutedEventArgs e)=>BrowseSection(ChatSection.Trash);
    void BrowseSection(ChatSection section)
    {
        chatSection=chatSection==section?ChatSection.Dialogs:section;
        Search.Clear();ChatAgent.SelectedIndex=0;
        ListScroll.ScrollToHome();UpdateNav();
    }
    internal void EnterFolder(string id)
    {
        Catalog.Select(Pref.Folder,id);
        chatSection=ChatSection.Dialogs;allHistory=false;
        Search.Clear();ChatAgent.SelectedIndex=0;
        ListScroll.ScrollToHome();SaveCatalog();UpdateNav();
    }
    IEnumerable<PageState> FilterCatalog(IEnumerable<PageState> all)
    {
        var current=Catalog.Current(Pref.Folder);
        return all.Where(d=>Catalog.Section(d)==chatSection&&
            (allHistory||chatSection!=ChatSection.Dialogs||current==""||Catalog.GroupOf(d)==current));
    }
    void ShowCatalog(List<PageState> items,string term)
    {
        var source=(allHistory?Pages:ProjectPages).Where(d=>d.Kind==Kind.Chat).ToList();
        void CountBin(Button button,string title,ChatSection bin)
        {
            int count=source.Count(d=>Catalog.Section(d)==bin);
            button.Content=count==0?title:title+" · "+count;
            button.Background=chatSection==bin?Paint("Tint"):Brushes.Transparent;
            button.Foreground=Paint(chatSection==bin?"Brand":"Muted");
        }
        CountBin(ArchivedChats,"Архив",ChatSection.Archive);
        CountBin(DeletedChats,"Корзина",ChatSection.Trash);
        items=items.OrderByDescending(d=>Catalog.Pinned.Contains(d.Id)).ToList();
        var title=chatSection switch{ChatSection.Trash=>"Корзина",ChatSection.Archive=>"Архив",_=>"Диалоги"};
        if(allHistory)
        {
            ShowChatGroups(items,term);
            if(chatSection!=ChatSection.Dialogs)ListTitle.Text=title+"  ·  "+items.Count;
            return;
        }
        ListTitle.Text=title+"  ·  "+items.Count;
        var current=Catalog.Current(Pref.Folder);
        var groups=Catalog.In(Pref.Folder).ToList();
        var active=groups.Find(g=>g.Id==current);
        var documents=ProjectPages.Where(p=>ChatCatalog.CanLink(p,Pref.Folder,Pref.Jira)).ToDictionary(p=>p.Id);
        PageState[] Materials(ChatFolder? folder)=>folder==null?[]:folder.Documents.Where(documents.ContainsKey)
            .Select(id=>documents[id]).Where(p=>term==""||(p.Ticket+" "+p.Title).Contains(term,StringComparison.OrdinalIgnoreCase)).ToArray();
        ChatLocation.Children.Clear();
        if(chatSection!=ChatSection.Dialogs||current!="")
        {
            ChatLocation.Visibility=Visibility.Visible;
            var back=Btn("‹  Все диалоги",()=>EnterFolder(""));
            back.Foreground=Paint("Brand");back.HorizontalAlignment=HorizontalAlignment.Left;
            if(chatSection==ChatSection.Trash)
            {
                var location=new DockPanel();
                if(source.Any(c=>Catalog.Trash.Contains(c.Id)))location.Place(EmptyTrashButton(Pref.Folder),System.Windows.Controls.Dock.Right);
                location.Children.Add(back);
                ChatLocation.Place(location);
            }
            else ChatLocation.Place(back);
            if(chatSection==ChatSection.Dialogs)
                ChatLocation.Children.Add(FolderRow(active,items,true));
        }
        void AddChats(IEnumerable<PageState> chats,bool indent=false)
        {
            foreach(var chat in chats)
            {
                var item=DocumentRow(chat);
                if(indent){item.Margin=new Thickness(16,1,0,1);item.Padding=new Thickness(8,6,6,6);}
                Navigation.Children.Add(item);
            }
        }
        if(chatSection!=ChatSection.Dialogs||current!=""||groups.Count==0)
        {
            AddChats(items);
            if(chatSection==ChatSection.Dialogs&&active!=null)ShowFolderLinks(active,Materials(active),false);
            return;
        }
        var grouped=items.ToLookup(Catalog.GroupOf);
        foreach(var group in groups.Cast<ChatFolder?>().Append(null))
        {
            var members=grouped[group?.Id??ChatFolder.Loose].ToList();
            bool filtering=term!=""||ChatAgent.SelectedIndex>0;
            var links=Materials(group);
            if(filtering&&members.Count==0&&(links.Length==0||term==""))continue;
            Navigation.Children.Add(FolderRow(group,members,false,term!=""));
            if(term!=""||!Catalog.Collapsed(Pref.Folder,group))
            {
                AddChats(members,true);
                if(group!=null)ShowFolderLinks(group,links,true);
            }
        }
    }

    DockPanel FolderRow(ChatFolder? folder,List<PageState> chats,bool focused,bool searching=false)
    {
        var groupId=folder?.Id??ChatFolder.Loose;
        var name=folder?.Title??"Без группы";
        var project=Pref.Folder;
        bool collapsed=Catalog.Collapsed(project,folder);
        var row=new DockPanel{Tag=groupId,Background=Brushes.Transparent,Margin=new Thickness(0,3,0,2)};
        Button Tool(string glyph,string tip,Action action)
        {
            var b=Btn(glyph,action,"",tip);
            b.Width=26;b.Height=31;b.Padding=new Thickness(0);
            b.FontFamily=ChatSymbols;b.FontSize=12;b.Foreground=Paint("Muted");
            AutomationProperties.SetName(b,tip);return b;
        }
        if(!focused)
        {
            var arrow=Tool(collapsed&&!searching?"\uE76C":"\uE70D",collapsed?"Развернуть группу":"Свернуть группу",()=>{
                Catalog.Collapse(project,folder,!collapsed);SaveCatalog();
            });
            arrow.IsEnabled=!searching;
            row.Place(arrow,System.Windows.Controls.Dock.Left);
            var add=Tool("\uE710","Добавить в группу «"+name+"»",()=>{});
            LinkMenu(add,()=>{
                var actions=Agents.Select(a=>(a,(Action)(()=>Chat(a,ticket:folder?.Ticket??"",groupId:groupId)))).ToList();
                if(folder!=null)
                {
                    actions.Add(("-",()=>{}));
                    actions.Add(("Карта группы…",()=>NewBoard(folder)));
                    actions.Add(("Прикрепить заметку…",()=>PickGroupLinks(folder,Kind.Note)));
                    actions.Add(("Прикрепить задачу Jira…",()=>PickGroupLinks(folder,Kind.Issue)));
                }
                return actions;
            });
            row.Place(add,System.Windows.Controls.Dock.Right);
        }
        if(folder!=null)
        {
            ContextMenu Menu()
            {
                var menu=new ContextMenu();
                void ActionItem(string text,Action act)
                {
                    var item=new MenuItem{Header=text};item.Click+=(_,_)=>act();menu.Items.Add(item);
                }
                if(!focused)ActionItem("Открыть группу",()=>EnterFolder(groupId));
                foreach(var board in VibeCoder.Runtime.ProjectMaps.List(Db,project,true).Where(b=>b.Group==folder.Id))
                    ActionItem("Открыть карту · "+board.Title,()=>Open(BoardPage(board)));
                ActionItem("Карта группы…",()=>NewBoard(folder));
                ActionItem("Прикрепить заметку…",()=>PickGroupLinks(folder,Kind.Note));
                ActionItem("Прикрепить задачу Jira…",()=>PickGroupLinks(folder,Kind.Issue));
                menu.Items.Add(new Separator());
                ActionItem("Изменить группу…",()=>EditFolder(project,folder));
                if(folder.Ticket!=""&&ProjectPages.FirstOrDefault(x=>x.Kind==Kind.Issue&&x.Ticket==folder.Ticket&&x.Site==Pref.Jira) is {} issue)
                    ActionItem("Открыть "+folder.Ticket,()=>Open(issue));
                ActionItem("Удалить группу…",()=>{
                    if(MessageBox.Show(this,"Удалить группу «"+folder.Title+"»? Диалоги сохранятся в разделе «Без группы».",
                        "Удаление группы",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
                    Catalog.Dissolve(folder);SaveCatalog();
                });
                return menu;
            }
            row.ContextMenu=Menu();
            if(focused)
            {
                var options=Tool("\uE712","Меню группы",()=>{});
                options.Click+=(_,_)=>{var menu=Menu();menu.PlacementTarget=options;menu.IsOpen=true;};
                row.Place(options,System.Windows.Controls.Dock.Right);
            }
        }
        var count=Text(chats.Count.ToString(),12,"Muted",true);
        count.VerticalAlignment=VerticalAlignment.Center;count.Margin=new Thickness(4,0,4,0);
        row.Place(count,System.Windows.Controls.Dock.Right);
        var agents=chats.SelectMany(x=>x.SideChats.Prepend(x));
        bool waiting=agents.Any(x=>x.Waiting||x.Status=="Нужен ответ");
        if(waiting||agents.Any(x=>x.Busy))
        {
            var badge=Text(waiting?"?":"●",12,waiting?"Warning":"Green",true);
            badge.ToolTip=waiting?"Нужен ответ":"Агент работает";badge.VerticalAlignment=VerticalAlignment.Center;
            row.Place(badge,System.Windows.Controls.Dock.Right);
        }
        var label=new DockPanel();
        var icon=Text(folder?.Glyph??"\uE8B7",16,"Muted");icon.FontFamily=ChatSymbols;
        if(folder!=null)icon.Foreground=ThemeAccent.Create(ThemeAccent.Parse(folder.Color),Pref.Dark).Brand;
        icon.Margin=new Thickness(0,0,7,0);icon.VerticalAlignment=VerticalAlignment.Center;
        label.Place(icon,System.Windows.Controls.Dock.Left);
        var names=new StackPanel();
        var caption=Text(name,13.5,"Ink",true);caption.TextWrapping=TextWrapping.NoWrap;caption.TextTrimming=TextTrimming.CharacterEllipsis;
        names.Children.Add(caption);
        if(folder?.Ticket is {Length:>0} key)names.Children.Add(Text(key,11.5,"Muted"));
        label.Children.Add(names);
        var openFolder=Btn("",()=>{if(!focused)EnterFolder(groupId);},"",name+(focused?"":" · Открыть группу"));
        openFolder.Content=label;openFolder.HorizontalContentAlignment=HorizontalAlignment.Stretch;openFolder.Padding=new Thickness(4,6,2,6);
        AutomationProperties.SetName(openFolder,name);
        row.Children.Add(openFolder);
        if(!focused)
        {
            row.AllowDrop=true;
            PageState? Dragged(DragEventArgs e)=>e.Data.GetData(MoveChatFormat,false) is string id?
                Pages.Find(p=>p.Id==id&&p.Kind==Kind.Chat&&SameFolder(project,p.Folder)):null;
            row.DragOver+=(_,e)=>{
                bool valid=Dragged(e)!=null;
                row.Background=valid?Paint("Tint"):Brushes.Transparent;
                e.Effects=valid?DragDropEffects.Move:DragDropEffects.None;e.Handled=true;
            };
            row.DragLeave+=(_,_)=>row.Background=Brushes.Transparent;
            row.Drop+=(_,e)=>{
                row.Background=Brushes.Transparent;e.Handled=true;
                if(Dragged(e) is {} chat&&Catalog.Move(chat,groupId))
                {SaveCatalog();e.Effects=DragDropEffects.Move;}
                else e.Effects=DragDropEffects.None;
            };
        }
        return row;
    }
}
