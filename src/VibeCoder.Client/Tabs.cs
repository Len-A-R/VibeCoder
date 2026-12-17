using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Input;
using Avalonia.Media;

namespace VibeCoder.Client;

public sealed partial class WorkspaceView
{
    readonly WorkspaceView host;
    readonly Grid surface;
    readonly Border tabBar=new(),workArea=new();
    readonly List<Control> pages=[];
    readonly Border chooser=new(){IsVisible=false,Background=Color("#AA080D11"),Padding=new Thickness(15),Focusable=true};
    Button? addTab;
    void CloseChooser(){chooser.Tag=null;showPicker=false;chooser.IsVisible=false;chooser.Child=null;}
    void Choose(string title,StackPanel choices,bool bottom=false)
    {
        chooser.Tag=bottom?"categories":null;
        var close=ToolButton(Glyph(15),"Закрыть",CloseChooser);
        ToolTip.SetTip(close,"Закрыть");
        var heading=Columns("*,Auto",Text(title,18,Ink,true),close);
        var content=Box(Stack(heading,choices),Panel,16,16);
        content.MaxWidth=410;content.HorizontalAlignment=HorizontalAlignment.Stretch;
        var panel=Scroll(content);
        panel.VerticalAlignment=bottom?VerticalAlignment.Bottom:VerticalAlignment.Center;
        chooser.Child=panel;chooser.IsVisible=true;chooser.Focus();
    }
    void ChooseTab()
    {
        if(state==null)return;
        showPicker=false;
        var choices=new StackPanel{Spacing=5};
        void Option(int index,string title,string hint,Action run)
        {
            var glyph=index<0?(Control)Text(">_",15,Accent,true):Symbol(index,Accent);
            var text=Stack(Single(title,14,Ink,true),Text(hint,12,Muted));text.Spacing=3;
            var button=Click(Columns("27,*",glyph,text),()=>{CloseChooser();run();});
            button.HorizontalAlignment=button.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            button.Tag=title;button.Padding=new Thickness(13,10);choices.Children.Add(button);
        }
        if(!state.Observer)
        {
            Option(0,"Новый диалог","Codex, Claude или Kimi",()=>NewTab(false,0,true));
            Option(1,"Новая заметка","Редактор Markdown",()=>NewTab(false,1,true));
        }
        Option(0,"Диалоги","Открыть переписку",()=>OpenSidebar(0));
        Option(1,"Заметки","Открыть список заметок",()=>OpenSidebar(1));
        Option(MapGlyph,"Карты","Ответы, заметки, Jira и файлы",()=>OpenSidebar(Maps));
        Option(19,"Проводник","Дерево и поиск файлов проекта",()=>OpenSidebar(Files));
        Option(2,"Git",state.Mobile?"Требуется подключение к компьютеру":"Изменения и история коммитов",()=>ChooseSection(2));
        Option(3,"Jira",state.Jira?"Задачи проекта":"Настройте Jira в разделе «Связь»",()=>ChooseSection(3));
        if(TerminalAvailable)Option(-1,"Терминал","Bash в папке проекта",()=>OpenTerminal(false));
        Choose("Новая вкладка",choices);
    }
    Control? primary,secondary;
    bool wide;
    double ratio=0.5;

    void InitTabs()
    {
        pages.Add(this);primary=this;tab=HomePage;
        InitShell();
        Mount();
    }
    void ResetTabs()
    {
        CloseChooser();
        foreach(var page in pages.Skip(1).ToArray())(page as IDisposable)?.Dispose();
        pages.RemoveRange(1,pages.Count-1);primary=this;secondary=null;
        if(!disposed)Mount();
    }
    void ConnectionsTab()
    {
        Activate(this);
        Navigate(4);OpenSidebar(4);
    }
    WorkspaceView NewTab(bool split,int section=0,bool create=false,string? provider=null,string document="",string? groupId=null,BoardStart? board=null)
    {
        var next=new WorkspaceView(compact,"",data,this);
        if(provider!=null)next.agent=provider;
        next.boardStart=board;
        if(section==0&&document==""&&state?.Library!=null)
        {
            next.draftFolder=groupId??ChatViewState.Focus;
            ChatViewState.Section=ChatSection.Dialogs;
            if(ChatViewState.Hidden.Remove(next.draftFolder==""?ChatEdit.Loose:next.draftFolder))SaveChatView();
            libraryFilter="";
            if(provider!=null&&agentFilter!=provider)agentFilter="";
        }
        pages.Add(next);
        next.tab=section;
        next.selected=document;
        next.showDetail=create;
        next.Compose();
        Activate(next,split);
        if(!create)OpenSidebar(section);
        return next;
    }
    bool TerminalAvailable=>service!=null&&service==local&&(OperatingSystem.IsLinux()||OperatingSystem.IsMacOS());
    ShellView? OpenTerminal(bool split)
    {
        if(!TerminalAvailable)return null;
        try
        {
            var terminal=new ShellView(project);
            pages.Add(terminal);Activate(terminal,split);
            return terminal;
        }
        catch(Exception ex){Notice(ex.Message,true);return null;}
    }
    void Activate(Control page,bool split=false)
    {
        if(split&&wide&&page!=primary)secondary=page;
        else
        {
            if(page==secondary)secondary=primary;
            primary=page;
            if(!wide)secondary=null;
        }
        drawerOpen=false;
        Mount();
    }
    void CloseTab(Control page)
    {
        if(page==this||!pages.Remove(page))return;
        if(page==secondary)secondary=null;
        if(page==primary){primary=secondary??this;secondary=null;}
        (page as IDisposable)?.Dispose();Mount();
    }
    void Mount()
    {
        if(workArea.Child is Grid old)old.Children.Clear();
        var pair=wide&&secondary!=null;
        var grid=new Grid{ColumnDefinitions=new ColumnDefinitions(pair?"*,6,*":"*")};
        void Place(Control tab,int index)
        {
            var control=tab==this?surface:tab;
            Grid.SetColumn(control,index);grid.Children.Add(control);
            if(tab is WorkspaceView workspace&&workspace.ready.Task.IsCompleted)_=workspace.Refresh();
        }
        Place(primary!,0);
        if(pair)
        {
            grid.ColumnDefinitions[0].Width=new GridLength(ratio,GridUnitType.Star);
            grid.ColumnDefinitions[2].Width=new GridLength(1-ratio,GridUnitType.Star);
            grid.ColumnDefinitions[0].MinWidth=grid.ColumnDefinitions[2].MinWidth=345;
            var rule=new Border{Width=1,HorizontalAlignment=HorizontalAlignment.Center,Background=Divider,IsHitTestVisible=false};
            Grid.SetColumn(rule,1);grid.Children.Add(rule);
            var divider=new GridSplitter{Background=Brushes.Transparent,ResizeDirection=GridResizeDirection.Columns,
                HorizontalAlignment=HorizontalAlignment.Stretch,VerticalAlignment=VerticalAlignment.Stretch};
            divider.DragCompleted+=(_,_)=>ratio=grid.ColumnDefinitions[0].ActualWidth/Math.Max(1,grid.Bounds.Width-6);
            Grid.SetColumn(divider,1);grid.Children.Add(divider);
            Place(secondary!,2);
        }
        workArea.Child=grid;
        if(primary is WorkspaceView current&&current.tab!=HomePage)section=current.tab;
        if(section is 2 or 3&&(primary is not WorkspaceView currentPage||currentPage.tab!=section))section=0;
        DrawTabs();DrawList();DrawShell();
    }
    string Caption()=>tab switch {
        HomePage=>"Начало",
        Files=>Path.GetFileName(selected),
        Maps=>boardName??state?.Boards?.FirstOrDefault(b=>b.Id==selected)?.Title??"Новая карта",
        0=>state?.Chats.FirstOrDefault(c=>c.Id==selected)?.Title??(showDetail?"Новый диалог":Labels[0]),
        1=>state?.Notes.FirstOrDefault(n=>n.Id==selected)?.Title??(showDetail?"Новая заметка":Labels[1]),
        2 or 3 when repositoryView!=null=>repositoryTitle,
        _=>Labels[tab]
    };
    void DrawTabs()
    {
        if(host!=this||disposed)return;
        DrawDocumentBar();
    }
}
