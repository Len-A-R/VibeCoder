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

internal partial class GitPanel
{
    internal GitComparison? Comparison {get;private set;}
    int block;
    void Message(string text,bool clean=false)
    {
        Stop(ref preview);
        Comparison=null;block=-1;previewPath=null;
        OldLines.ItemsSource=NewLines.ItemsSource=null;
        EmptyIcon.Text=clean?"\uE73E":"\uE8A5";
        Hint.Text=text;FileTitle.Text="";
        Compare.Visibility=Visibility.Collapsed;Empty.Visibility=Visibility.Visible;
        Previous.IsEnabled=Next.IsEnabled=Agent.IsEnabled=Context.IsEnabled=false;
    }

    async void Display(GitChange file,bool preserve=false)
    {
        preserve=preserve&&Selection==file&&Comparison!=null;
        Selection=file;SelectionChanged?.Invoke();
        if(!preserve)Message("Чтение изменений…");
        previewPath=Path.GetFullPath(file.Path,root);
        var token=Begin(ref preview);
        FileTitle.Text=file.Path;FileTitle.ToolTip=file.From==null?file.Path:file.From+" → "+file.Path;
        try
        {
            var diff=await Task.Run(()=>GitComparison.Read(root,file,whole,token),token);
            if(token.IsCancellationRequested)return;
            if(preserve&&Comparison?.Patch==diff.Patch)return;
            var y=preserve?NewScroll?.VerticalOffset??0:0;
            var left=preserve?OldScroll?.HorizontalOffset??0:0;
            var right=preserve?NewScroll?.HorizontalOffset??0:0;
            block=-1;
            Comparison=diff;
            Agent.IsEnabled=diff.Patch.Length>0;
            if(diff.Notice!="")
            {
                Compare.Visibility=Visibility.Collapsed;Empty.Visibility=Visibility.Visible;
                Previous.IsEnabled=Next.IsEnabled=Context.IsEnabled=false;
                Hint.Text=diff.Notice;return;
            }
            Before.Text=file.Group switch
            {
                GitGroup.Staged=>status?.Head==""?"До первого коммита":"HEAD",
                GitGroup.Untracked=>"Новый файл",GitGroup.Conflict=>"Наша версия",_=>"Индекс"
            };
            After.Text=file.Group==GitGroup.Staged?"Индекс":"Рабочая папка";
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
            if(diff.Patch.Length>=1_000_000)Warn("Показан первый миллион символов. Сравнение неполное.");
        }
        catch(Exception ex){if(!token.IsCancellationRequested)Message(ex.Message.Trim());}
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
    void Jump(object sender,RoutedEventArgs e)
    {
        if(Comparison is not {} diff||diff.Blocks.Count==0)return;
        block=sender==Next?(block+1)%diff.Blocks.Count:block<=0?diff.Blocks.Count-1:block-1;
        var y=Math.Max(0,diff.Blocks[block]-3)*19;
        NewScroll?.ScrollToVerticalOffset(y);
        OldScroll?.ScrollToVerticalOffset(y);
        OldLines.SelectedIndex=NewLines.SelectedIndex=diff.Blocks[block];
    }
    void ContextClick(object sender,RoutedEventArgs e)
    {
        whole=!whole;
        Context.ToolTip=whole?"Показать только области изменений":"Показать весь файл";
        Context.Background=whole?Paint("Tint"):Brushes.Transparent;
        if(Selection!=null)Display(Selection);
    }
    static string SelectedCode(ListBox list)=>string.Join(Environment.NewLine,list.SelectedItems.Cast<DiffLine>()
        .Where(l=>l.Number!=null).OrderBy(l=>l.Number).Select(l=>l.Text));
    void CopyCode(object sender,KeyEventArgs e)
    {
        if(e.Key!=Key.C||Keyboard.Modifiers!=ModifierKeys.Control)return;
        e.Handled=true;
        var text=SelectedCode((ListBox)sender);
        if(text!="")try{Clipboard.SetText(text);}catch(System.Runtime.InteropServices.COMException ex){Warn(ex.Message);}
    }
    void SendClick(object sender,RoutedEventArgs e)
    {
        if(Comparison==null||Selection==null)return;
        var text=SelectedCode(NewLines);
        if(text=="")text=SelectedCode(OldLines);
        if(text=="")text=Comparison.Patch;
        var draft=Selection.Path+"\n\n"+text;
        Popup(Agent,Agents.Select(a=>("В "+a,(Action)(()=>host.Chat(a,draft)))));
    }
}
