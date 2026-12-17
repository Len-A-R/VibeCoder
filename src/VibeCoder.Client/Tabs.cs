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
    void CloseChooser(){showPicker=false;chooser.IsVisible=false;chooser.Child=null;}
    void Choose(string title,StackPanel choices)
    {
        var close=Click("×",CloseChooser);
        ToolTip.SetTip(close,"Закрыть");
        var heading=Columns("*,Auto",Text(title,18,Ink,true),close);
        var content=Box(Stack(heading,choices),Panel,16,16);
        content.MaxWidth=410;content.HorizontalAlignment=HorizontalAlignment.Stretch;
        content.VerticalAlignment=VerticalAlignment.Center;
        chooser.Child=Scroll(content);chooser.IsVisible=true;chooser.Focus();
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
        Option(0,"Диалоги","Открыть переписку",()=>NewTab(false));
        Option(1,"Заметки","Открыть список заметок",()=>NewTab(false,1));
        Option(2,"Git",state.Mobile?"Требуется подключение к компьютеру":"Изменения и история коммитов",()=>NewTab(false,2));
        Option(3,"Jira",state.Jira?"Задачи проекта":"Настройте Jira в разделе «Связь»",()=>NewTab(false,3));
        if(TerminalAvailable)Option(-1,"Терминал","Bash в папке проекта",()=>OpenTerminal(false));
        Choose("Новая вкладка",choices);
    }
    Control? primary,secondary;
    bool wide;
    double ratio=0.5;

    void InitTabs()
    {
        tabBar.BorderBrush=Divider;tabBar.BorderThickness=new Thickness(0,0,0,1);
        pages.Add(this);primary=this;
        var body=Rows("Auto,*",tabBar,workArea);body.RowSpacing=0;Content=body;
        Grid.SetRowSpan(chooser,2);body.Children.Add(chooser);
        chooser.KeyDown+=(_,e)=>{if(e.Key==Key.Escape){CloseChooser();e.Handled=true;}};
        SizeChanged+=(_,e)=>{
            var next=!compact&&e.NewSize.Width>=900;
            if(next!=wide){wide=next;Mount();}
        };
        Mount();
    }
    void ResetTabs()
    {
        CloseChooser();
        foreach(var page in pages.Skip(1).ToArray())(page as IDisposable)?.Dispose();
        pages.RemoveRange(1,pages.Count-1);primary=this;secondary=null;
        if(!disposed)Mount();
    }
    void ConnectionsTab(){Activate(this);Navigate(4);}
    WorkspaceView NewTab(bool split,int section=0,bool create=false)
    {
        var next=new WorkspaceView(compact,"",data,this);
        pages.Add(next);
        next.Navigate(section);
        if(create)next.Show("");
        Activate(next,split);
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
            if(!compact)
            {
                // In split view the six-pixel splitter already provides the inner gap.
                var inset=new Thickness(index==0?6:0,6,!pair||index==2?6:0,0);
                if(tab is WorkspaceView pane)pane.layout.Margin=inset;
                else control.Margin=new Thickness(inset.Left,inset.Top,inset.Right,6);
            }
            Grid.SetColumn(control,index);grid.Children.Add(control);
            if(tab is WorkspaceView workspace&&workspace.ready.Task.IsCompleted)_=workspace.Refresh();
        }
        Place(primary!,0);
        if(pair)
        {
            grid.ColumnDefinitions[0].Width=new GridLength(ratio,GridUnitType.Star);
            grid.ColumnDefinitions[2].Width=new GridLength(1-ratio,GridUnitType.Star);
            grid.ColumnDefinitions[0].MinWidth=grid.ColumnDefinitions[2].MinWidth=345;
            var divider=new GridSplitter{Background=Brushes.Transparent,ResizeDirection=GridResizeDirection.Columns,
                HorizontalAlignment=HorizontalAlignment.Stretch,VerticalAlignment=VerticalAlignment.Stretch};
            divider.DragCompleted+=(_,_)=>ratio=grid.ColumnDefinitions[0].ActualWidth/Math.Max(1,grid.Bounds.Width-6);
            Grid.SetColumn(divider,1);grid.Children.Add(divider);
            Place(secondary!,2);
        }
        workArea.Child=grid;DrawTabs();
    }
    string Caption()=>tab switch {
        0=>state?.Chats.FirstOrDefault(c=>c.Id==selected)?.Title??(showDetail?"Новый диалог":Labels[0]),
        1=>state?.Notes.FirstOrDefault(n=>n.Id==selected)?.Title??(showDetail?"Новая заметка":Labels[1]),
        2 or 3 when repositoryView!=null=>repositoryTitle,
        _=>Labels[tab]
    };
    void DrawTabs()
    {
        if(host!=this||disposed)return;
        tabBar.IsVisible=service!=null;
        if(!tabBar.IsVisible)return;
        var strip=Row();strip.Spacing=4;
        Button Small(object text,string tip,Action action)
        {
            var button=Click(text,action);
            button.Padding=new Thickness(10,6);button.MinHeight=33;ToolTip.SetTip(button,tip);
            return button;
        }
        Button? active=null;
        foreach(var page in pages)
        {
            bool shown=page==primary||wide&&page==secondary;
            string title=page is WorkspaceView view?view.Caption():"Терминал";
            var label=Single(title,13,shown?Accent:Ink,true);label.MaxWidth=compact?109:162;
            var button=Small(page is WorkspaceView w?Row(Symbol(w.tab,shown?Accent:Muted),label):Row(Text(">_",14,Accent,true),label),
                title,()=>Activate(page));
            button.Background=Brushes.Transparent;
            var row=Row(button);row.Spacing=0;
            if(page!=this)
            {
                var close=Small("×","Закрыть вкладку",()=>CloseTab(page));
                close.Background=Brushes.Transparent;row.Children.Add(close);
            }
            strip.Children.Add(Box(row,shown?Tint:Raised,0,9));
            if(page==primary)active=button;
        }
        var scroller=new ScrollViewer{Content=strip,HorizontalScrollBarVisibility=ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility=ScrollBarVisibility.Disabled};
        scroller.PointerWheelChanged+=(_,e)=>{
            if(e.Delta.Y!=0)scroller.Offset=new Vector(scroller.Offset.X-e.Delta.Y*95,0);
        };
        var actions=Row(addTab=Small("+","Новая вкладка",ChooseTab));actions.Spacing=5;
        if(wide)actions.Children.Add(Small(secondary==null?"◫  Разделить":"Одна панель","Открыть две вкладки рядом",()=>{
            if(secondary!=null){secondary=null;Mount();}
            else if(pages.LastOrDefault(x=>x!=primary) is {} next)Activate(next,true);
            else NewTab(true);
        }));
        if(TerminalAvailable)actions.Children.Add(Small(">_","Терминал проекта",()=>OpenTerminal(wide)));
        tabBar.Padding=new Thickness(9,6);
        if(service is Runtime.RemoteWorkspace{Projects:not null}||service==local&&!device&&folders.Count>1)
        {
            var name=Single(state?.Project??"Проекты",13,Accent,true);
            name.MaxWidth=compact||Bounds.Width<580?94:210;
            var arrow=new Avalonia.Controls.Shapes.Path{Width=10,Height=6,Stroke=Accent,StrokeThickness=1.6,
                StrokeLineCap=PenLineCap.Round,Data=Geometry.Parse("M1 1L5 5L9 1"),VerticalAlignment=VerticalAlignment.Center};
            var button=Small(Row(name,arrow),"Открытые проекты",ChooseProject);
            button.Background=Tint;
            tabBar.Child=Columns("Auto,*,Auto",button,scroller,actions);
        }
        else tabBar.Child=Columns("*,Auto",scroller,actions);
        if(active!=null)active.Loaded+=(_,_)=>active.BringIntoView();
    }
}
