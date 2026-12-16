using System.ComponentModel;
using System.Text;
using System.Windows.Input;
using System.Windows.Threading;

namespace VibeCoder;

internal partial class GitMergeWindow : Window
{
    readonly MainWindow host;
    readonly GitMerge merge;
    readonly CancellationTokenSource lifetime=new();
    readonly string key;
    GitEncoding? encoding;
    internal MergeDocument? Document {get;private set;}
    internal int Current {get;private set;}
    bool updating,loading,saving,saved,syncing;
    int version;
    internal GitMergeWindow(MainWindow host,GitMerge merge)
    {
        this.host=host;this.merge=merge;
        Owner=host;Title="Разрешение конфликтов  ·  "+merge.FileName;
        key=GitEncoding.Key(merge.Root,merge.FileName);
        InitializeComponent();
        Width=Math.Min(1470,SystemParameters.WorkArea.Width*.96);
        Height=Math.Min(875,SystemParameters.WorkArea.Height*.94);
        NameLabel.Text=Path.GetFileName(merge.FileName);
        Location.Text=merge.FileName;Location.ToolTip=merge.FullPath;
        Guides.Editor=Editor;
        Both.IsEnabled=!merge.OursDeleted&&!merge.TheirsDeleted;
        Charset.ItemsSource=GitEncoding.All;
        Panes.IsEnabled=Save.IsEnabled=false;
        Loaded+=(_,_)=>LoadDocument(host.DiffSettings.EncodingFor(key));
        Closed+=(_,_)=>{lifetime.Cancel();lifetime.Dispose();};
    }

    static async Task<List<DiffLine>> Lines(MergeDocument doc,bool left,string syntax,CancellationToken cancel)
    {
        var source=(left?doc.Left:doc.Right).Split("\r\n");
        var lines=source.Select((text,i)=>new DiffLine(i+1,text,"context")).ToList();
        if(left?doc.LeftDeleted:doc.RightDeleted)return [new DiffLine(null,"Файл удалён","hunk")];
        foreach(var b in doc.Blocks)
        {
            int from=left?b.LeftLine:b.RightLine;
            int length=MergeBlock.Rows(left?b.Ours:b.Theirs);
            for(int i=from;i<from+length&&i<lines.Count;i++)lines[i]=lines[i] with {Kind=left?"mine":"incoming"};
        }
        if(syntax!="")await GitComparison.Colorize(lines,syntax,cancel);
        return lines;
    }

    async void LoadDocument(GitEncoding requested)
    {
        var token=lifetime.Token;
        loading=true;Panes.IsEnabled=Charset.IsEnabled=Save.IsEnabled=false;
        try
        {
            var syntax=MainWindow.Syntax(merge.FileName);
            var result=await Task.Run(async ()=>{
                bool fallback=false;
                MergeDocument doc;
                try{doc=merge.Decode(requested);}
                catch(DecoderFallbackException) when(encoding==null&&requested.CodePage==65001)
                {
                    requested=GitEncoding.All.First(e=>e.CodePage==1251);
                    doc=merge.Decode(requested);fallback=true;
                }
                var sides=await Task.WhenAll(Lines(doc,true,syntax,token),Lines(doc,false,syntax,token));
                return (doc,sides,fallback);
            },token);
            if(token.IsCancellationRequested)return;
            updating=true;
            Document=result.doc;
            LeftLines.ItemsSource=RightLines.ItemsSource=null;
            Editor.IsUndoEnabled=false;
            Editor.Text=Document.Result;
            Editor.IsUndoEnabled=true;
            Charset.SelectedItem=encoding=requested;
            Current=0;
            Editor.UpdateLayout();
            if(Editor.LineCount>1)
            {
                var a=Editor.GetRectFromCharacterIndex(0);
                var b=Editor.GetRectFromCharacterIndex(Editor.GetCharacterIndexFromLineIndex(1));
                if(b.Top-a.Top is >8 and <48)Guides.LineHeight=b.Top-a.Top;
            }
            else if(Editor.GetRectFromCharacterIndex(0).Height is >8 and <48)Guides.LineHeight=Editor.GetRectFromCharacterIndex(0).Height;
            Resources["GitRowHeight"]=Guides.LineHeight;
            LeftLines.ItemsSource=result.sides[0];RightLines.ItemsSource=result.sides[1];
            updating=false;
            Go(0);
            if(result.fallback)Hint.Text="Текст открыт в WIN-1251. Проверьте кодировку перед сохранением.";
        }
        catch(Exception ex)
        {
            if(token.IsCancellationRequested)return;
            Charset.SelectedItem=encoding;
            Error(ex.Message);
        }
        finally
        {
            updating=loading=false;
            Panes.IsEnabled=Document!=null;
            Charset.IsEnabled=true;
            Save.IsEnabled=Document?.Pending==0;
        }
    }

    void ChangeEncoding(object sender,SelectionChangedEventArgs e)
    {
        if(loading||updating||Charset.SelectedItem is not GitEncoding next||next==encoding)return;
        if(Document?.Dirty==true&&!Discard())
        {
            updating=true;Charset.SelectedItem=encoding;updating=false;return;
        }
        LoadDocument(next);
    }
    void Error(string message)
    {
        Status.Foreground=Paint("Error");Status.Text="Не удалось применить изменения";
        Hint.Text=message.Trim().Short(350);Hint.ToolTip=message;
    }

    static string Label(MergeChoice choice)=>choice switch
    {
        MergeChoice.Ours=>"слева",MergeChoice.Theirs=>"справа",MergeChoice.Both=>"обе версии",
        MergeChoice.Manual=>"вручную",_=>"не решён"
    };
    void UpdateState()
    {
        var doc=Document!;
        var block=doc.Blocks[Current];
        bool done=doc.Pending==0;
        LeftTitle.Text=merge.OursDeleted?"Удалён у нас":"Наша версия";
        RightTitle.Text=merge.TheirsDeleted?"Удалён у них":"Входящая версия";
        Ours.Content=merge.OursDeleted?"Удалить файл":block.Ours==""?"Пустой блок  →":"Взять слева  →";
        Theirs.Content=merge.TheirsDeleted?"Удалить файл":block.Theirs==""?"←  Пустой блок":"←  Взять справа";
        Progress.Text=done?"Все решены":$"Осталось {doc.Pending} из {doc.Blocks.Count}";
        Progress.Foreground=Paint(done?"Green":"Warning");
        updating=true;
        Conflicts.ItemsSource=doc.Blocks.Select((b,i)=>$"Блок {i+1}  ·  {Label(b.Choice)}").ToArray();
        Conflicts.SelectedIndex=Current;
        updating=false;
        Previous.IsEnabled=Next.IsEnabled=doc.Blocks.Count>1;
        foreach(var (button,choice) in new[]{(Ours,MergeChoice.Ours),(Theirs,MergeChoice.Theirs),(Both,MergeChoice.Both),(Manual,MergeChoice.Manual)})
            button.Background=block.Choice==choice?Paint("Tint"):Brushes.Transparent;
        Deletion.Visibility=doc.Delete?Visibility.Visible:Visibility.Collapsed;
        Editor.IsReadOnly=doc.Delete;
        Manual.IsEnabled=!doc.Delete;
        Save.Content=doc.Delete?"Удалить и отметить решённым":"Сохранить в индекс";
        Save.IsEnabled=done&&!saving;
        Status.Foreground=Paint(done?"Green":"Ink");
        Status.Text=doc.Delete?"Выбрано удаление файла":done?"Результат готов к сохранению":
            block.Choice==MergeChoice.Pending?"Выберите вариант для выделенного блока":"Блок решён  ·  "+Label(block.Choice);
        Hint.ToolTip=null;
        Hint.Text=done?"Изменится только этот файл. Коммит автоматически не создаётся.":
            block.Choice!=MergeChoice.Pending?"Перейдите к следующему конфликту клавишей F7.":
            doc.WholeFile?"В центре показан рабочий файл. Проверьте его и подтвердите решение.":
            block.Ours==""||block.Theirs==""?"Пустой блок означает удаление строк. Проверьте место вставки в центре.":
            "В центре черновик с нашей версией. После правок нажмите «Готово вручную».";
        Guides.Update(doc,Current);
    }

    internal void Go(int index)
    {
        if(Document==null||index<0||index>=Document.Blocks.Count)return;
        Current=index;
        updating=true;
        Editor.Select(Document.Blocks[index].Start,0);
        LeftLines.SelectedIndex=RightLines.SelectedIndex=-1;
        updating=false;
        UpdateState();
        int request=++version;
        Dispatcher.InvokeAsync(()=>{
            if(request!=version||Document==null||!IsLoaded)return;
            var (left,middle,right)=Positions();
            Synchronize(Math.Max(0,left-5),Math.Max(0,middle-5),Math.Max(0,right-5));
        },DispatcherPriority.Loaded);
    }

    (int Left,int Middle,int Right) Positions()
    {
        var b=Document!.Blocks[Current];
        return (b.LeftLine,Guides.CurrentLine,b.RightLine);
    }

    void Synchronize(double left,double middle,double right,object? except=null)
    {
        syncing=true;
        if(except!=LeftLines)GitDiffViewer.Scroller(LeftLines)?.ScrollToVerticalOffset(left*Guides.LineHeight);
        if(except!=RightLines)GitDiffViewer.Scroller(RightLines)?.ScrollToVerticalOffset(right*Guides.LineHeight);
        if(except!=Editor)Editor.ScrollToVerticalOffset(middle*Guides.LineHeight);
        Dispatcher.InvokeAsync(()=>syncing=false,DispatcherPriority.ContextIdle);
    }
    void SyncScroll(object sender,ScrollChangedEventArgs e)
    {
        if(sender==Editor)Guides.InvalidateVisual();
        if(Document==null||loading||updating||syncing||e.VerticalChange==0||Linked.IsChecked!=true)return;
        var (left,middle,right)=Positions();
        var delta=e.VerticalOffset/Guides.LineHeight-(sender==LeftLines?left:sender==RightLines?right:middle);
        Synchronize(Math.Max(0,left+delta),Math.Max(0,middle+delta),Math.Max(0,right+delta),sender);
    }
    void CopyCode(object sender,KeyEventArgs e)
    {
        if(e.Key!=Key.C||Keyboard.Modifiers!=ModifierKeys.Control)return;
        var selected=GitDiffViewer.SelectedCode((ListBox)sender);
        if(selected.Length!=0)try{Clipboard.SetText(selected);}catch(Exception ex){Error(ex.Message);}
        e.Handled=true;
    }
    void SourceSelected(object sender,SelectionChangedEventArgs e)
    {
        if(updating||loading||Document==null||((ListBox)sender).SelectedItem is not DiffLine {Number:int number})return;
        bool left=sender==LeftLines;
        int target=Document.Blocks.FindIndex(b=>{
            int start=left?b.LeftLine:b.RightLine;
            return number>start&&number<=start+MergeBlock.Rows(left?b.Ours:b.Theirs);
        });
        if(target>=0&&target!=Current)Go(target);
    }
    void ConflictSelected(object sender,SelectionChangedEventArgs e)
    {
        if(!updating&&!loading&&Conflicts.SelectedIndex>=0)Go(Conflicts.SelectedIndex);
    }
    void CaretChanged(object sender,RoutedEventArgs e)
    {
        if(updating||loading||Document==null||Editor.Text!=Document.Result)return;
        int target=Document.Blocks.FindIndex(b=>Editor.CaretIndex>=b.Start&&Editor.CaretIndex<Math.Max(b.Start+1,b.End));
        if(target>=0&&target!=Current){Current=target;UpdateState();}
    }
    void Edited(object sender,TextChangedEventArgs e)
    {
        if(updating||loading||Document==null||Editor.Text==Document.Result)return;
        var doc=Document;
        var text=Editor.Text;
        int start=0,tail=0;
        if(e.Changes.Count==1)
        {
            var change=e.Changes.First();
            start=change.Offset;
            tail=text.Length-start-change.AddedLength;
        }
        else
        {
            while(start<Math.Min(text.Length,doc.Result.Length)&&text[start]==doc.Result[start])start++;
            while(tail<Math.Min(text.Length,doc.Result.Length)-start&&text[text.Length-tail-1]==doc.Result[doc.Result.Length-tail-1])tail++;
        }
        try
        {
            doc.Edit(start,doc.Result.Length-tail-start,text.Substring(start,text.Length-tail-start),Current);
            UpdateState();
        }
        catch(InvalidOperationException ex)
        {
            updating=true;Editor.Text=doc.Result;Editor.Select(Math.Min(start,doc.Result.Length),0);updating=false;
            Error(ex.Message);
        }
    }

    void Move(int direction)
    {
        if(Document is not {} doc||loading||saving)return;
        Go((Current+direction+doc.Blocks.Count)%doc.Blocks.Count);
    }
    void MoveClick(object sender,RoutedEventArgs e)=>Move(sender==Next?1:-1);
    void ChooseClick(object sender,RoutedEventArgs e)
    {
        if(Document is not {} doc||loading||saving||sender is not Button {IsEnabled:true})return;
        var choice=sender==Ours?MergeChoice.Ours:sender==Theirs?MergeChoice.Theirs:
            sender==Both?MergeChoice.Both:MergeChoice.Manual;
        var block=doc.Blocks[Current];
        int length=block.Length;
        doc.Choose(Current,choice);
        if(choice!=MergeChoice.Manual)
        {
            updating=true;
            try
            {
                Editor.IsReadOnly=false;
                Editor.Select(block.Start,length);
                Editor.SelectedText=doc.Result.Substring(block.Start,block.Length);
                Editor.Select(block.Start,0);
            }
            finally{updating=false;}
        }
        UpdateState();
        Editor.Focus();
    }

    void KeyPressed(object sender,KeyEventArgs e)
    {
        if(Conflicts.IsDropDownOpen||Charset.IsDropDownOpen)return;
        var key=e.Key==Key.System?e.SystemKey:e.Key;
        if(key==Key.Escape)Close();
        else if(key==Key.F7)Move(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)?-1:1);
        else if(key==Key.S&&Keyboard.Modifiers==ModifierKeys.Control)SaveClick(Save,e);
        else if(Keyboard.Modifiers==ModifierKeys.Alt&&key is Key.D1 or Key.D2 or Key.D3 or Key.Enter)
            ChooseClick(key==Key.D1?Ours:key==Key.D2?Theirs:key==Key.D3?Both:Manual,e);
        else return;
        e.Handled=true;
    }

    async void SaveClick(object sender,RoutedEventArgs e)
    {
        if(Document is not {} doc||!Save.IsEnabled||saving||loading)return;
        if(Editor.Text!=doc.Result){Error("Текст изменился. Проверьте результат перед сохранением.");return;}
        if(doc.Delete&&MessageBox.Show(this,"Удалить файл и добавить удаление в индекс?\n\n"+merge.FullPath,
            "Разрешение конфликта",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        saving=true;Surface.IsEnabled=false;
        try
        {
            await merge.Save(doc,lifetime.Token);
            saved=true;
            if(encoding!=null)host.DiffSettings.SetEncoding(key,encoding);
        }
        catch(EncoderFallbackException){Error("В выбранной кодировке нельзя сохранить один из символов. Исправьте текст.");}
        catch(Exception ex){Error(ex.Message);}
        finally{saving=false;Surface.IsEnabled=true;}
        if(saved)DialogResult=true;
    }

    bool Discard()=>MessageBox.Show(this,"Отменить несохранённые правки и решения для этого файла?",
        "Разрешение конфликтов",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes;
    void CancelClick(object sender,RoutedEventArgs e)=>Close();
    void ClosingEditor(object? sender,CancelEventArgs e)
    {
        if(saving||!saved&&Document?.Dirty==true&&!Discard())e.Cancel=true;
    }
}
