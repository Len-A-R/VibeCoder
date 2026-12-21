using System.Windows.Documents;
using System.Windows.Input;
using static VibeCoder.MainWindow;

namespace VibeCoder;

internal sealed class DiffCode : TextBlock
{
    // Stronger than the row colour, so the changed words stand out inside a changed line.
    internal static readonly Brush Removed=Frozen(0x6E,0xF3,0x54,0x62),Added=Frozen(0x66,0x2A,0xCA,0x6F);
    static Brush Frozen(byte a,byte r,byte g,byte b){var brush=new SolidColorBrush(Color.FromArgb(a,r,g,b));brush.Freeze();return brush;}

    public DiffCode()=>DataContextChanged+=(_,e)=>{
        Inlines.Clear();
        if(e.NewValue is not DiffLine line)return;
        if(line.Tokens==null&&line.Changes==null){Text=line.Text;return;}
        var text=line.Text;
        var changed=line.Kind=="old"?Removed:Added;
        // Cut the line wherever a syntax token or a changed range starts or ends.
        var cuts=new SortedSet<int>{0,text.Length};
        foreach(var t in line.Tokens??[]){cuts.Add(Math.Clamp(t.Start,0,text.Length));cuts.Add(Math.Clamp(t.End,0,text.Length));}
        foreach(var c in line.Changes??[]){cuts.Add(c.Start);cuts.Add(c.End);}
        int token=0,change=0,from=0;
        foreach(int to in cuts)
        {
            if(to<=from)continue;
            while(line.Tokens!=null&&token<line.Tokens.Count&&line.Tokens[token].End<=from)token++;
            while(line.Changes!=null&&change<line.Changes.Count&&line.Changes[change].End<=from)change++;
            var run=new Run(text[from..to]);
            if(line.Tokens is {} tokens&&token<tokens.Count&&tokens[token].Start<=from)run.Foreground=Paint(tokens[token].Style);
            if(line.Changes is {} changes&&change<changes.Count&&changes[change].Start<=from)run.Background=changed;
            Inlines.Add(run);
            from=to;
        }
    };
}

internal sealed record InlineDiff(MainWindow Host,DiffSource Source,CancellationToken Lifetime);

internal partial class GitDiffViewer : UserControl
{
    static readonly SemaphoreSlim readers=new(3);
    MainWindow host=null!;
    CancellationToken lifetime;
    CancellationTokenSource? loading;
    DiffSource? source;
    int? displayedContext;
    GitEncoding? displayedEncoding;
    bool selectingEncoding;
    int block=-1;
    bool whole;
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
            if(host!=null)SyncInputs();
        }
    }

    public GitDiffViewer()
    {
        InitializeComponent();
        Charset.ItemsSource=GitEncoding.All;
        Charset.IsEnabled=false;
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
        Loaded+=(_,_)=>{
            if(host==null)return;
            host.DiffSettings.Changed-=ContextChanged;
            host.DiffSettings.Changed+=ContextChanged;
            SyncInputs();
            if(source!=null&&loading==null)Display(source,true);
        };
        IsVisibleChanged+=(_,_)=>{
            if(IsVisible&&IsLoaded&&source?.Commit!=null&&loading==null&&
                (Comparison==null||displayedContext!=CurrentContext||displayedEncoding!=Charset.SelectedItem as GitEncoding))Display(source);
        };
        Unloaded+=(_,_)=>{
            if(host!=null)host.DiffSettings.Changed-=ContextChanged;
            Cancel();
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
        int lines=host.DiffSettings.Lines;
        LineCount.Text=whole?"Все":lines.ToString();
        Less.IsEnabled=!whole&&lines>0;
        More.IsEnabled=!whole&&lines<GitDiffSettings.Limit;
    }
    void EncodingSelected(object sender,SelectionChangedEventArgs e)
    {
        if(!selectingEncoding&&!lifetime.IsCancellationRequested&&source!=null&&Charset.SelectedItem is GitEncoding encoding)
            host.DiffSettings.SetEncoding(source.EncodingKey,encoding);
    }
    void ContextChanged(string? encodingKey)
    {
        if(encodingKey!=null)
        {
            if(source!=null&&source.EncodingKey==encodingKey)Display(source,true);
            return;
        }
        SyncInputs();
        if(!whole&&source!=null)Display(source);
    }
    int? CurrentContext=>whole?null:host.DiffSettings.Lines;
    void AdjustContext(object sender,RoutedEventArgs e)
    {
        if(!whole&&!lifetime.IsCancellationRequested)
            host.DiffSettings.Set(host.DiffSettings.Lines+(sender==More?1:-1));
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
    void ExternalClick(object sender,RoutedEventArgs e)
    {
        if(source!=null)host.ExternalComparison(source);
    }
    void ResolveClick(object sender,RoutedEventArgs e)
    {
        if(source?.Local?.Group==GitGroup.Conflict)host.ResolveConflict(source.Root,source.Path);
    }
    internal void Message(string text,bool clean=false)
    {
        Cancel();
        source=null;Comparison=null;block=-1;
        External.Visibility=Resolve.Visibility=Visibility.Collapsed;
        Charset.IsEnabled=false;
        OldLines.ItemsSource=NewLines.ItemsSource=null;
        EmptyIcon.Text=clean?"\uE73E":"\uE8A5";
        Hint.Text=text;FileTitle.Text="";Warning.Text="";
        Compare.Visibility=Visibility.Collapsed;Empty.Visibility=Visibility.Visible;
        Previous.IsEnabled=Next.IsEnabled=Agent.IsEnabled=Context.IsEnabled=false;
    }

    internal async void Display(DiffSource file,bool preserve=false)
    {
        var context=CurrentContext;
        var encoding=host.DiffSettings.EncodingFor(file.EncodingKey);
        if(file.Pair!=null)
        {
            var auto=new GitEncoding("Авто",0);
            selectingEncoding=true;
            Charset.ItemsSource=new[]{auto}.Concat(GitEncoding.All).ToArray();
            selectingEncoding=false;
            if(host.Db.Get(file.EncodingKey) is null or "Авто")encoding=auto;
        }
        preserve=preserve&&source==file&&Comparison!=null&&displayedContext==context;
        if(!preserve)Message("Чтение изменений…");
        else Cancel();
        source=file;
        External.Visibility=file.Pair==null&&GitConfig.Current.Diff.Path!=""?Visibility.Visible:Visibility.Collapsed;
        Resolve.Visibility=file.Local?.Group==GitGroup.Conflict?Visibility.Visible:Visibility.Collapsed;
        selectingEncoding=true;
        Charset.SelectedItem=encoding;
        Charset.IsEnabled=true;
        selectingEncoding=false;
        FileTitle.Text=file.Path;FileTitle.ToolTip=file.Path;
        if(!IsLoaded||lifetime.IsCancellationRequested||file.Commit!=null&&!IsVisible)return;
        loading=CancellationTokenSource.CreateLinkedTokenSource(lifetime);
        var token=loading.Token;
        try
        {
            await readers.WaitAsync(token);
            GitComparison diff;
            try{diff=await Task.Run(()=>GitComparison.Read(file,context,encoding,token),token);}
            finally{readers.Release();}
            if(token.IsCancellationRequested)return;
            if(preserve&&displayedEncoding==encoding&&Comparison?.Patch==diff.Patch)return;
            var y=preserve?NewScroll?.VerticalOffset??0:0;
            var left=preserve?OldScroll?.HorizontalOffset??0:0;
            var right=preserve?NewScroll?.HorizontalOffset??0:0;
            block=-1;
            Comparison=diff;displayedContext=context;displayedEncoding=encoding;
            Agent.IsEnabled=diff.Patch.Length>0&&diff.Notice=="";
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
            if(file.Pair==null&&diff.Patch.Length>=1_000_000)Warning.Text="Показан первый миллион символов. Сравнение неполное.";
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

    internal static ScrollViewer? Scroller(ListBox list)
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
    internal static string SelectedCode(ListBox list)=>string.Join(Environment.NewLine,list.SelectedItems.Cast<DiffLine>()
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
