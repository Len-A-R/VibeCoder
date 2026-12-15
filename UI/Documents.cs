using System.Diagnostics;
using System.Windows.Input;

namespace VibeCoder;

public partial class MainWindow
{
    FrameworkElement Welcome()
    {
        var content=new StackPanel{MaxWidth=775,Margin=new Thickness(36,36,36,32),VerticalAlignment=VerticalAlignment.Center};
        var intro=Text("Новый диалог",28,"Ink",true);
        intro.Margin=new Thickness(4,8,0,8);content.Children.Add(intro);
        var folder=new DockPanel{Margin=new Thickness(5,0,5,21)};
        var change=Btn("Сменить папку",PickProject);
        change.Foreground=Paint("Brand");
        folder.Place(change,System.Windows.Controls.Dock.Right);
        var dirIcon=Text("\uE838",16,"Muted");dirIcon.FontFamily=new FontFamily("Segoe Fluent Icons");dirIcon.Margin=new Thickness(0,0,8,0);
        folder.Place(dirIcon,System.Windows.Controls.Dock.Left);
        var path=Text(Pref.Folder,14,"Muted");path.TextTrimming=TextTrimming.CharacterEllipsis;path.TextWrapping=TextWrapping.NoWrap;
        folder.Children.Add(path);content.Children.Add(folder);
        var buttons=new System.Windows.Controls.Primitives.UniformGrid{Columns=3};
        int i=0;
        foreach(var agent in Agents)
        {
            var button=Btn("",()=>Chat(agent));button.Background=Paint("Quiet");button.Margin=new Thickness(5,0,5,0);
            button.Padding=new Thickness(16,18,16,18);button.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            var col=new StackPanel();
            var head=new DockPanel();
            head.Place(Text("Ctrl+"+(++i),12,"Muted"),System.Windows.Controls.Dock.Right);
            var logo=Logo(agent,27);
            head.Children.Add(new Border{Background=Brushes.White,CornerRadius=new CornerRadius(10),Padding=new Thickness(6),Child=logo,HorizontalAlignment=HorizontalAlignment.Left});col.Children.Add(head);
            var name=Text(agent,17,"Ink",true);name.Margin=new Thickness(0,13,0,5);col.Children.Add(name);
            col.Children.Add(Text(AgentProcess.Resolve(agent,Pref)!=""?"Локальный клиент":"Настроить подключение",12,"Muted"));
            button.Content=col;buttons.Children.Add(button);
        }
        content.Children.Add(buttons);
        var quick=new WrapPanel{Margin=new Thickness(1,14,0,25)};
        quick.Children.Add(Btn("＋   Новая заметка",()=>Note()));
        quick.Children.Add(Btn("Мои задачи Jira",()=>{SelectCategory("jira",false);if(!ProjectPages.Any(p=>p.Kind==Kind.Issue))SyncJira(JiraButton,new());}));
        quick.Children.Add(Btn("Подключения",()=>Configure(this,new())));
        foreach(Button b in quick.Children)b.Foreground=Paint("Brand");
        content.Children.Add(quick);
        var recent=ProjectPages.Where(x=>x.Kind is Kind.Chat or Kind.Note).OrderByDescending(x=>x.Updated).Take(4).ToList();
        if(recent.Count>0)
        {
            content.Children.Add(Text("Недавние",15,"Ink",true));
            foreach(var d in recent)
            {
                var b=Btn(d.Title.Short(48)+"   ·   "+d.Subtitle,()=>Open(d));
                b.HorizontalContentAlignment=HorizontalAlignment.Left;content.Children.Add(b);
            }
        }
        else
        {
            var hint=Text("Откройте две вкладки и выберите «Раскладка → Две колонки». Перетаскивайте вкладки за заголовок, чтобы менять их расположение.",14,"Muted");
            hint.Margin=new Thickness(7,7,30,0);hint.FontSize=13;hint.LineHeight=20;content.Children.Add(hint);
        }
        return new ScrollViewer{Content=content,Background=Paint("Paper"),VerticalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalContentAlignment=VerticalAlignment.Center};
    }

    internal Button TicketPicker(PageState page)
    {
        var b=new Button();
        void Label()=>b.Content=page.Ticket==""?"＋  Задача Jira":page.Ticket+"   ⌄";
        Label();
        b.Foreground=Paint("Brand");
        LinkMenu(b,()=>{
            var items=new List<(string,Action)>();
            var tickets=Pages.Where(x=>x.Kind==Kind.Issue&&x.Site==Pref.Jira&&x.Folder==page.Folder).ToList();
            if(tickets.Find(x=>x.Ticket==page.Ticket) is {} selected)
                items.Add(("Открыть "+page.Ticket,()=>Open(selected)));
            if(page.Ticket!="")items.Add(("Отвязать",()=>{page.Ticket="";Label();}));
            items.Add(("Ввести ключ…",()=>{
                if(Ask(this,"Ключ задачи Jira",page.Ticket) is {Length:>0} key)page.Ticket=key.ToUpperInvariant();
                Label();
            }));
            foreach(var d in tickets)items.Add((d.Ticket+"  "+d.Title.Short(50),()=>{page.Ticket=d.Ticket;Label();}));
            return items;
        });
        return b;
    }
    FrameworkElement Editor(PageState page)
    {
        var root=new DockPanel{Background=Paint("Paper"),LastChildFill=true};
        var bar=new DockPanel{Margin=new Thickness(20,18,20,6)};
        bool library=page.Kind==Kind.Library;
        if(!library)bar.Place(TicketPicker(page),System.Windows.Controls.Dock.Right);
        var title=Box(page.Title);title.IsReadOnly=library;
        title.FontWeight=FontWeights.SemiBold;title.FontSize=22;title.BorderThickness=new Thickness(0);
        Bind(title,TextBox.TextProperty,page,"Title",true);
        title.LostKeyboardFocus+=(_,_)=>{if(string.IsNullOrWhiteSpace(page.Title))page.Title="Без названия";};
        bar.Children.Add(title);root.Place(bar);
        var actions=new WrapPanel{Margin=new Thickness(21,8,21,10)};
        actions.Children.Add(MenuButton("Передать агенту  ⌄",()=>Agents.Select(a=>(a,(Action)(()=>Chat(a,page.Body,page.Ticket))))));
        actions.Children.Add(Btn("Копировать",()=>Clipboard.SetText(page.Body)));
        foreach(Button b in actions.Children)b.Foreground=Paint("Muted");
        actions.Children.Add(Btn("Экспорт…",()=>{
            var file=new Microsoft.Win32.SaveFileDialog{Filter="Markdown|*.md|Текст|*.txt",FileName=string.Concat(page.Title.Split(Path.GetInvalidFileNameChars()))};
            if(file.ShowDialog(this)!=true)return;
            try{File.WriteAllText(file.FileName,page.Body);Info("Сохранено в "+file.FileName);}
            catch(Exception ex){Info(ex.Message);}
        }));
        root.Place(actions,System.Windows.Controls.Dock.Bottom);

        var body=Box(page.Body,true);body.FontSize=16;body.Margin=new Thickness(20,0,20,10);body.AcceptsTab=true;
        body.BorderThickness=new Thickness(0);body.SpellCheck.IsEnabled=false;
        Bind(body,TextBox.TextProperty,page,"Body",true);
        body.Margin=new Thickness(0);
        var editor=new MarkdownEditor(body,false,page.Body==""?"edit":Pref.MarkdownMode,mode=>{Pref.MarkdownMode=mode;timer.Start();});
        editor.Margin=new Thickness(26,3,25,0);
        root.Children.Add(editor);
        // Loaded also fires when a floating window is being torn down. Never request focus there.
        if(!library)root.Tag=title;
        return root;
    }

    FrameworkElement Issue(PageState page)
    {
        var doc=new StackPanel{Margin=new Thickness(27)};
        var caption=Text("",14,"Brand",true);Bind(caption,TextBlock.TextProperty,page,"Subtitle");doc.Children.Add(caption);
        var title=Text("",23,"Ink",true);Bind(title,TextBlock.TextProperty,page,"Title");title.Margin=new Thickness(0,9,0,10);doc.Children.Add(title);
        var meta=Text("",13,"Muted");Bind(meta,TextBlock.TextProperty,page,"Usage");doc.Children.Add(meta);
        var actions=new WrapPanel{Margin=new Thickness(0,18,0,15)};
        foreach(var a in Agents)actions.Children.Add(Btn("В "+a,()=>Chat(a,page.Ticket+"  "+page.Title+"\n\n"+page.Body,page.Ticket),"Tile"));
        actions.Children.Add(Btn("＋ Заметка",()=>Note("",page.Ticket,page.Ticket+" · Заметка")));
        actions.Children.Add(Btn("Открыть Jira ↗",()=>Process.Start(new ProcessStartInfo(new Uri(Jira.Site(page.Site),"browse/"+Uri.EscapeDataString(page.Ticket)).AbsoluteUri){UseShellExecute=true})));
        doc.Children.Add(actions);
        var body=new MarkdownView(page.Body,true);
        doc.IsVisibleChanged+=(_,_)=>{if(doc.IsVisible)body.ShowMarkdown(page.Body);};
        doc.Children.Add(body);
        var links=new StackPanel();doc.Children.Add(links);
        void Related()
        {
            links.Children.Clear();Field(links,"Связанные диалоги и заметки",new Separator());
            foreach(var d in ProjectPages.Where(x=>x.Ticket==page.Ticket && x.Kind is Kind.Chat or Kind.Note))
            {
                var b=Btn(d.Title+"   ·   "+d.Subtitle,()=>Open(d));
                b.HorizontalContentAlignment=HorizontalAlignment.Left;links.Children.Add(b);
            }
        }
        doc.Loaded+=(_,_)=>Related();
        doc.IsVisibleChanged+=(_,_)=>{if(doc.IsVisible)Related();};
        return new ScrollViewer{Content=doc,Background=Paint("Paper"),VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
    }
    FrameworkElement MonitorView()
    {
        var p=new StackPanel{Margin=new Thickness(25)};
        PopulateMonitor(p);
        return new ScrollViewer{Tag=p,Content=p,Background=Paint("Paper"),VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
    }
    void PopulateMonitor(StackPanel p)
    {
        p.Children.Clear();p.Children.Add(Text("Диспетчер агентов",22,"Ink",true));
        var chats=Pages.Where(x=>x.Kind==Kind.Chat).OrderByDescending(x=>x.Busy).ThenByDescending(x=>x.Updated).ToList();
        if(chats.Count==0)p.Children.Add(Text("Здесь появятся диалоги всех проектов.",14,"Muted"));
        foreach(var d in chats)
        {
            var line=new DockPanel{Margin=new Thickness(0,14,0,0)};
            if(d.Busy)line.Place(Btn("Остановить",()=>d.Stop?.Cancel(),"Tile"),System.Windows.Controls.Dock.Right);
            line.Place(Btn("Открыть",()=>{Switch(d.Folder);Open(d);},"Tile"),System.Windows.Controls.Dock.Right);
            var details=new StackPanel();
            details.Children.Add(Text(d.Title+"    ·    "+d.Subtitle,14,d.Busy?"Brand":"Ink",true));
            details.Children.Add(Text(d.Folder+"    "+d.Model,12,"Muted"));
            line.Children.Add(details);p.Children.Add(line);
        }
    }
}
