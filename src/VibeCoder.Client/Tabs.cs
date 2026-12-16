using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;

namespace VibeCoder.Client;

public sealed partial class WorkspaceView
{
    readonly WorkspaceView host;
    readonly Grid surface;
    readonly Border tabBar=new(),workArea=new();
    readonly List<Control> pages=[];
    Control? primary,secondary;
    bool wide;
    double ratio=0.5;

    void InitTabs()
    {
        pages.Add(this);primary=this;
        var body=Rows("Auto,*",tabBar,workArea);body.RowSpacing=0;Content=body;
        SizeChanged+=(_,e)=>{
            var next=!compact&&e.NewSize.Width>=900;
            if(next!=wide){wide=next;Mount();}
        };
        Mount();
    }
    void ResetTabs()
    {
        foreach(var page in pages.Skip(1).ToArray())(page as IDisposable)?.Dispose();
        pages.RemoveRange(1,pages.Count-1);primary=this;secondary=null;
        if(!disposed)Mount();
    }
    void ConnectionsTab(){Activate(this);Navigate(4);}
    WorkspaceView NewTab(bool split)
    {
        var next=new WorkspaceView(compact,"",data,this);
        pages.Add(next);
        next.Navigate(0);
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
            Grid.SetColumn(control,index);grid.Children.Add(control);
            if(tab is WorkspaceView workspace&&workspace.ready.Task.IsCompleted)_=workspace.Refresh();
        }
        Place(primary!,0);
        if(pair)
        {
            grid.ColumnDefinitions[0].Width=new GridLength(ratio,GridUnitType.Star);
            grid.ColumnDefinitions[2].Width=new GridLength(1-ratio,GridUnitType.Star);
            grid.ColumnDefinitions[0].MinWidth=grid.ColumnDefinitions[2].MinWidth=345;
            var divider=new GridSplitter{Background=Divider,ResizeDirection=GridResizeDirection.Columns,
                HorizontalAlignment=HorizontalAlignment.Stretch,VerticalAlignment=VerticalAlignment.Stretch};
            divider.DragCompleted+=(_,_)=>ratio=grid.ColumnDefinitions[0].ActualWidth/Math.Max(1,grid.Bounds.Width-6);
            Grid.SetColumn(divider,1);grid.Children.Add(divider);
            Place(secondary!,2);
        }
        workArea.Child=grid;DrawTabs();
    }
    string Caption()=>tab switch {
        0=>state?.Chats.FirstOrDefault(c=>c.Id==selected)?.Title??Labels[0],
        1=>state?.Notes.FirstOrDefault(n=>n.Id==selected)?.Title??Labels[1],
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
        var actions=Row(Small("+","Новая вкладка",()=>NewTab(false)));actions.Spacing=5;
        if(wide)actions.Children.Add(Small(secondary==null?"◫  Разделить":"Одна панель","Открыть две вкладки рядом",()=>{
            if(secondary!=null){secondary=null;Mount();}
            else if(pages.LastOrDefault(x=>x!=primary) is {} next)Activate(next,true);
            else NewTab(true);
        }));
        if(TerminalAvailable)actions.Children.Add(Small(">_","Терминал проекта",()=>OpenTerminal(wide)));
        tabBar.Padding=new Thickness(9,6);tabBar.Child=Columns("*,Auto",scroller,actions);
        if(active!=null)active.Loaded+=(_,_)=>active.BringIntoView();
    }
}
