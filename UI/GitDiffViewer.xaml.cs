using System.Windows.Documents;
using System.Windows.Input;
using static VibeCoder.MainWindow;

namespace VibeCoder;

internal sealed class DiffCode : TextBlock
{
    public DiffCode()=>DataContextChanged+=(_,e)=>{
        Inlines.Clear();
        if(e.NewValue is not DiffLine line)return;
        if(line.Tokens==null){Text=line.Text;return;}
        int start=0;
        foreach(var token in line.Tokens)
        {
            if(start<token.Start)Inlines.Add(new Run(line.Text[start..token.Start]));
            Inlines.Add(new Run(line.Text[token.Start..token.End]){Foreground=Paint(token.Style)});
            start=token.End;
        }
        if(start<line.Text.Length)Inlines.Add(new Run(line.Text[start..]));
    };
}

internal sealed record InlineDiff(MainWindow Host,DiffSource Source,CancellationToken Lifetime);

internal partial class GitDiffViewer : UserControl
{
    static readonly SemaphoreSlim readers=new(3);
    readonly System.Windows.Threading.DispatcherTimer debounce=new(){Interval=TimeSpan.FromMilliseconds(350)};
    MainWindow host=null!;
    CancellationToken lifetime;
    CancellationTokenSource? loading;
    DiffSource? source;
    DiffContext? displayedContext;
    int block=-1;
    bool updating,whole;
    internal GitComparison? Comparison {get;private set;}
    internal bool Inline {get;set;}
    internal bool Whole
    {
        get=>whole;
        set
        {
            whole=value;
            Context.ToolTip=whole?"Показать только области изменений":"Показать весь файл";
            Context.Background=whole?Paint("Tint"):Brushes.Transparent;
            BeforeLines.IsEnabled=AfterLines.IsEnabled=!whole;
        }
    }

    public GitDiffViewer()
    {
        InitializeComponent();
        DataContextChanged+=(_,e)=>{
            if(e.NewValue is not InlineDiff request)
            {
                if(Inline)Message("");
                return;
            }
            Inline=true;
            Whole=false;
            Initialize(request.Host,request.Lifetime);
            MinHeight=114;MaxHeight=560;
            FileTitle.Visibility=Visibility.Collapsed;
            Display(request.Source);
        };
        debounce.Tick+=(_,_)=>ApplyContext();
        Loaded+=(_,_)=>{
            if(host==null)return;
            host.DiffSettings.Changed-=ContextChanged;
            host.DiffSettings.Changed+=ContextChanged;
            SyncInputs();
            if(source!=null&&loading==null)Display(source,true);
        };
        IsVisibleChanged+=(_,_)=>{
            if(IsVisible&&IsLoaded&&source?.Commit!=null&&loading==null&&
                (Comparison==null||displayedContext!=CurrentContext))Display(source);
        };
        Unloaded+=(_,_)=>{
            if(host!=null)host.DiffSettings.Changed-=ContextChanged;
            debounce.Stop();Cancel();
        };
    }
    internal void Initialize(MainWindow owner,CancellationToken cancel)
    {
        if(host!=null)host.DiffSettings.Changed-=ContextChanged;
        host=owner;lifetime=cancel;
        if(IsLoaded)host.DiffSettings.Changed+=ContextChanged;
        SyncInputs();
    }
    void SyncInputs()
    {
        updating=true;
        var lines=host.DiffSettings.Lines;
        if(BeforeLines.Text!=lines.Before.ToString())BeforeLines.Text=lines.Before.ToString();
        if(AfterLines.Text!=lines.After.ToString())AfterLines.Text=lines.After.ToString();
        updating=false;
    }
    void ContextChanged()
    {
        debounce.Stop();
        SyncInputs();
        if(!whole&&source!=null)Display(source);
    }
    DiffContext? CurrentContext=>whole?null:host.DiffSettings.Lines;
    void LineEdited(object sender,TextChangedEventArgs e)
    {
        if(updating||!IsLoaded)return;
        debounce.Stop();debounce.Start();
    }
    void LineBlur(object sender,KeyboardFocusChangedEventArgs e)
    {
        if(!updating&&IsLoaded)ApplyContext();
    }
    void LineKey(object sender,KeyEventArgs e)
    {
        var box=(TextBox)sender;
        switch(e.Key)
        {
            case Key.Escape:debounce.Stop();SyncInputs();break;
            case Key.Enter:ApplyContext();box.SelectAll();break;
            case Key.Up:case Key.Down:
                if(int.TryParse(box.Text,out var count))
                    box.Text=Math.Clamp(count+(e.Key==Key.Up?1:-1),0,DiffContext.Limit).ToString();
                ApplyContext();box.SelectAll();break;
            default:return;
        }
        e.Handled=true;
    }
    internal void ApplyContext()
    {
        debounce.Stop();
        if(lifetime.IsCancellationRequested)return;
        if(int.TryParse(BeforeLines.Text,out var before)&&int.TryParse(AfterLines.Text,out var after))
            host.DiffSettings.Set(new(before,after));
        SyncInputs();
    }
    void ContextClick(object sender,RoutedEventArgs e)
    {
        Whole=!Whole;
        if(source!=null)Display(source);
    }
    internal void Cancel()
    {
        loading?.Cancel();loading?.Dispose();loading=null;
    }
    internal void Message(string text,bool clean=false)
    {
        Cancel();
        source=null;Comparison=null;block=-1;
        OldLines.ItemsSource=NewLines.ItemsSource=null;
        EmptyIcon.Text=clean?"\uE73E":"\uE8A5";
        Hint.Text=text;FileTitle.Text="";Warning.Text="";
        Compare.Visibility=Visibility.Collapsed;Empty.Visibility=Visibility.Visible;
        Previous.IsEnabled=Next.IsEnabled=Agent.IsEnabled=Context.IsEnabled=false;
    }

    internal async void Display(DiffSource file,bool preserve=false)
    {
        var context=CurrentContext;
        preserve=preserve&&source==file&&Comparison!=null&&displayedContext==context;
        if(!preserve)Message("Чтение изменений…");
        else Cancel();
        source=file;
        FileTitle.Text=file.Path;FileTitle.ToolTip=file.Path;
        if(!IsLoaded||lifetime.IsCancellationRequested||file.Commit!=null&&!IsVisible)return;
        loading=CancellationTokenSource.CreateLinkedTokenSource(lifetime);
        var token=loading.Token;
        try
        {
            await readers.WaitAsync(token);
            GitComparison diff;
            try{diff=await Task.Run(()=>GitComparison.Read(file,context,token),token);}
            finally{readers.Release();}
            if(token.IsCancellationRequested)return;
            if(preserve&&Comparison?.Patch==diff.Patch)return;
            var y=preserve?NewScroll?.VerticalOffset??0:0;
            var left=preserve?OldScroll?.HorizontalOffset??0:0;
            var right=preserve?NewScroll?.HorizontalOffset??0:0;
            block=-1;
            Comparison=diff;displayedContext=context;
            Agent.IsEnabled=diff.Patch.Length>0;
            if(diff.Notice!="")
            {
                Compare.Visibility=Visibility.Collapsed;Empty.Visibility=Visibility.Visible;
                Previous.IsEnabled=Next.IsEnabled=Context.IsEnabled=false;
                Hint.Text=diff.Notice;return;
            }
            Before.Text=file.Before;After.Text=file.After;
            Minus.Text="−"+diff.Deleted;Plus.Text="+"+diff.Added;
            Empty.Visibility=Visibility.Collapsed;Compare.Visibility=Visibility.Visible;
            OldLines.ItemsSource=diff.Left;NewLines.ItemsSource=diff.Right;
            // Replacing a virtualized ItemsSource resets its scroll extent during the next layout.
            if(preserve)
            {
                await Dispatcher.InvokeAsync(()=>{},System.Windows.Threading.DispatcherPriority.Loaded);
                if(token.IsCancellationRequested)return;
                OldScroll?.ScrollToVerticalOffset(y);NewScroll?.ScrollToVerticalOffset(y);
                OldScroll?.ScrollToHorizontalOffset(left);NewScroll?.ScrollToHorizontalOffset(right);
            }
            else {OldScroll?.ScrollToHome();NewScroll?.ScrollToHome();}
            Previous.IsEnabled=Next.IsEnabled=diff.Blocks.Count>0;
            Context.IsEnabled=true;
            if(diff.Patch.Length>=1_000_000)Warning.Text="Показан первый миллион символов. Сравнение неполное.";
        }
        catch(Exception ex){if(!token.IsCancellationRequested)Message(ex.Message.Trim());}
        finally
        {
            if(!token.IsCancellationRequested)
            {
                loading?.Dispose();loading=null;
            }
        }
    }

    static ScrollViewer? Scroller(ListBox list)
    {
        list.ApplyTemplate();
        return list.Template.FindName("PART_ScrollViewer",list) as ScrollViewer??
            (VisualTreeHelper.GetChildrenCount(list)>0?FindScroll(list):null);
    }
    static ScrollViewer? FindScroll(DependencyObject node)
    {
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(node);i++)
        {
            var child=VisualTreeHelper.GetChild(node,i);
            if(child is ScrollViewer scroll)return scroll;
            if(FindScroll(child) is {} next)return next;
        }
        return null;
    }
    ScrollViewer? OldScroll=>Scroller(OldLines);
    ScrollViewer? NewScroll=>Scroller(NewLines);
    void SyncScroll(object sender,ScrollChangedEventArgs e)
    {
        if(e.VerticalChange==0||Comparison==null)return;
        var other=sender==OldLines?NewScroll:OldScroll;
        if(other!=null&&Math.Abs(other.VerticalOffset-e.VerticalOffset)>.1)
            other.ScrollToVerticalOffset(e.VerticalOffset);
    }
    protected override void OnPreviewMouseWheel(MouseWheelEventArgs e)
    {
        base.OnPreviewMouseWheel(e);
        if(!Inline||NewScroll is not {} scroll)return;
        if(e.Delta>0?scroll.VerticalOffset>0:scroll.VerticalOffset<scroll.ScrollableHeight)return;
        // Keep scrolling down the commit when the inner comparison reaches its edge.
        if(VisualTreeHelper.GetParent(this) is UIElement parent)
        {
            e.Handled=true;
            parent.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice,e.Timestamp,e.Delta)
                {RoutedEvent=MouseWheelEvent,Source=parent});
        }
    }
    void Jump(object sender,RoutedEventArgs e)
    {
        if(Comparison is not {} diff||diff.Blocks.Count==0)return;
        block=sender==Next?(block+1)%diff.Blocks.Count:block<=0?diff.Blocks.Count-1:block-1;
        var y=Math.Max(0,diff.Blocks[block]-3)*19;
        NewScroll?.ScrollToVerticalOffset(y);
        OldScroll?.ScrollToVerticalOffset(y);
        OldLines.SelectedIndex=NewLines.SelectedIndex=diff.Blocks[block];
    }
    static string SelectedCode(ListBox list)=>string.Join(Environment.NewLine,list.SelectedItems.Cast<DiffLine>()
        .Where(l=>l.Number!=null).OrderBy(l=>l.Number).Select(l=>l.Text));
    void CopyCode(object sender,KeyEventArgs e)
    {
        if(e.Key!=Key.C||Keyboard.Modifiers!=ModifierKeys.Control)return;
        e.Handled=true;
        var text=SelectedCode((ListBox)sender);
        if(text!="")try{Clipboard.SetText(text);}catch(System.Runtime.InteropServices.COMException ex){host.Info(ex.Message);}
    }
    void SendClick(object sender,RoutedEventArgs e)
    {
        if(Comparison==null||source==null)return;
        var text=SelectedCode(NewLines);
        if(text=="")text=SelectedCode(OldLines);
        if(text=="")text=Comparison.Patch;
        var draft=source.Path+"\n\n"+text;
        Popup(Agent,Agents.Select(a=>("В "+a,(Action)(()=>host.Chat(a,draft)))));
    }
}
