using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Automation;
using System.Windows.Documents;
using System.Windows.Input;

namespace VibeCoder;

// The composer keeps Markdown source offsets even when punctuation is replaced by a single visual.
// Pictures and files sit inside the text as chips; each chip is one private-use character of the flat text.
internal sealed partial class LiveMarkdownBox : RichTextBox
{
    const char FirstObject='\uE000',LastObject='\uF8FF';
    static readonly FontFamily Mono=new("Cascadia Mono, Consolas");

    internal sealed class Chip
    {
        internal required char Key {get;init;}
        internal required InlineUIContainer Container {get;init;}
        internal ResultFile? Image {get;init;}
        internal string? Path {get;init;}
        internal string Name {get;init;}="";
    }
    sealed record SyntaxToken(string Source,bool Opens,bool Closes);
    sealed record State(string Flat,int Start,int End);

    readonly Dictionary<char,Chip> chips=[];
    char next=FirstObject;
    bool applying;
    readonly List<State> undo=[],redo=[];
    State last=new("",0,0);
    DateTime lastEdit=DateTime.MinValue;

    // Handles files and pictures from the clipboard or a drop. Returns false to paste the text.
    internal Func<IDataObject,bool>? PasteObjects;
    internal Action<ResultFile>? OpenImage;
    internal Action<string>? OpenFile;
    internal Func<string,ImageSource>? Icon;
    internal event Action? Changed;

    internal LiveMarkdownBox()
    {
        Document=new FlowDocument{PagePadding=new Thickness(2,0,2,0)};
        Document.Blocks.Add(new Paragraph{Margin=new Thickness(0)});
        AcceptsReturn=true;AcceptsTab=false;IsUndoEnabled=false;IsDocumentEnabled=true;AllowDrop=true;
        VerticalScrollBarVisibility=ScrollBarVisibility.Auto;
        BorderThickness=new Thickness(0);Background=Brushes.Transparent;
        SetResourceReference(ForegroundProperty,"Ink");SetResourceReference(CaretBrushProperty,"Ink");
        SetResourceReference(SelectionBrushProperty,"Brand");SelectionOpacity=.25;
        FontFamily=new FontFamily("Segoe UI Variable Text, Segoe UI");FontSize=15;
        TextChanged+=Edited;
        SelectionChanged+=(_,_)=>{
            if(!applying&&editingSyntax&&!refreshPending)
            {
                refreshPending=true;
                Dispatcher.InvokeAsync(()=>{refreshPending=false;if(editingSyntax&&!applying)Restyle();});
            }
        };
        PreviewKeyDown+=Keys;
        CommandManager.AddPreviewCanExecuteHandler(this,CanRun);
        CommandManager.AddPreviewExecutedHandler(this,RunCommand);
        PreviewDragOver+=(_,e)=>{
            e.Effects=e.Data.GetDataPresent(DataFormats.FileDrop)?DragDropEffects.Copy:DragDropEffects.None;
            e.Handled=true;
        };
        PreviewDrop+=(_,e)=>{
            e.Handled=true;
            if(!e.Data.GetDataPresent(DataFormats.FileDrop))return;
            var at=GetPositionFromPoint(e.GetPosition(this),true);
            if(at!=null)Selection.Select(at,at);
            PasteObjects?.Invoke(e.Data);
        };
    }

    // ---- Public model: Markdown for the agent and pictures in document order. ----

    internal string Markdown=>ToMarkdown(Flat());
    internal ResultFile[] Images=>Flat().Where(chips.ContainsKey).Select(c=>chips[c].Image).OfType<ResultFile>().ToArray();
    internal IReadOnlyList<Chip> Chips=>Flat().Where(chips.ContainsKey).Select(c=>chips[c]).ToList();
    internal bool IsEmpty=>Flat().Length==0;

    // Pictures are not part of the text: a line of only pictures disappears, file chips become file links.
    string ToMarkdown(string flat)
    {
        var lines=flat.Split('\n').Where(line=>line.Length==0||!line.All(c=>chips.TryGetValue(c,out var chip)&&chip.Image!=null)).ToList();
        var text=new StringBuilder();
        for(int i=0;i<lines.Count;i++)
        {
            if(i>0)text.Append('\n');
            foreach(char c in lines[i])
            {
                if(!chips.TryGetValue(c,out var chip)){if(c<FirstObject||c>LastObject)text.Append(c);continue;}
                // A plain absolute path the agent can open as is: no URI escaping.
                if(chip.Path!=null)text.Append('[').Append(chip.Name.Replace("]","\\]")).Append("](<").Append(chip.Path).Append(">)");
            }
        }
        return text.ToString();
    }

    static readonly Regex FileLink=new(@"\[((?:\\\]|[^\]\n])*)\]\(<((?:[A-Za-z]:\\|\\\\|/)[^<>\n]*)>\)",RegexOptions.Compiled);

    // Rebuilds the editor from the chat model unless it already shows the same draft.
    internal void Load(string markdown,ResultFile[] images)
    {
        if(Markdown==markdown&&Images.SequenceEqual(images))return;
        string flat;
        if(Markdown==markdown)
        {
            // Only pictures changed: keep the ones still attached in place and append the new ones.
            var keep=Flat().Where(c=>!chips.TryGetValue(c,out var chip)||chip.Image==null||images.Contains(chip.Image)).ToArray();
            var shown=keep.Where(chips.ContainsKey).Select(c=>chips[c].Image).ToHashSet();
            flat=new string(keep)+new string(images.Where(i=>!shown.Contains(i)).Select(ImageChip).ToArray());
        }
        else
        {
            flat=FileLink.Replace(Clean(markdown),m=>FileChip(m.Groups[2].Value,m.Groups[1].Value.Replace("\\]","]")).ToString());
            if(images.Length>0)flat+=(flat.Length>0?"\n":"")+new string(images.Select(ImageChip).ToArray());
        }
        undo.Clear();redo.Clear();
        Build(flat,flat.Length,flat.Length);
        last=Current();
    }

    internal void InsertImages(IEnumerable<ResultFile> files)=>Replace(new string(files.Select(ImageChip).ToArray()));
    internal void InsertFile(string path)=>Replace(FileChip(path,null).ToString());
    internal void InsertText(string text)=>Replace(Clean(text));
    internal void AppendBlock(string text)
    {
        Edit(()=>{
            var flat=Flat();
            flat+=(flat.Length==0?"":"\n\n")+Clean(text);
            Build(flat,flat.Length,flat.Length);
        });
    }
    internal void SelectAllText()=>Selection.Select(Document.ContentStart,Document.ContentEnd);

    static string Clean(string text)=>new(text.ReplaceLineEndings("\n").Where(c=>c<FirstObject||c>LastObject).ToArray());

    // ---- Chips ----

    char ImageChip(ResultFile file)
    {
        char key=NextKey();
        var thumbnail=new ChatThumbnail(new ChatPicture(0,file),_=>OpenImage?.Invoke(file),56){Margin=new Thickness(0),Focusable=false};
        var chip=Removable(thumbnail,key,"Убрать изображение "+file.Name);
        chips[key]=new Chip{Key=key,Image=file,Name=file.Name,Container=Contain(chip,key)};
        return key;
    }

    char FileChip(string path,string? name)
    {
        char key=NextKey();
        bool folder=Directory.Exists(path);
        name??=System.IO.Path.GetFileName(path.TrimEnd('\\','/'));
        if(name=="")name=path;
        string extension=folder?"":System.IO.Path.GetExtension(path).TrimStart('.').ToUpperInvariant();
        var row=new StackPanel{Orientation=Orientation.Horizontal};
        if(Icon!=null)row.Children.Add(new Image{Source=Icon(SymbolFor(path,folder)),Width=16,Height=16,Margin=new Thickness(0,0,6,0),VerticalAlignment=VerticalAlignment.Center});
        var label=Text(name,13);label.TextTrimming=TextTrimming.CharacterEllipsis;label.MaxWidth=260;label.VerticalAlignment=VerticalAlignment.Center;
        row.Children.Add(label);
        if(extension.Length is >0 and <=6)
        {
            var badge=new Border{CornerRadius=new CornerRadius(3),Padding=new Thickness(4,0,4,1),Margin=new Thickness(7,0,0,0),
                VerticalAlignment=VerticalAlignment.Center,Child=Text(extension,10.5,"Muted",true)};
            badge.SetResourceReference(Border.BackgroundProperty,"Tint");
            row.Children.Add(badge);
        }
        var tile=new Border{CornerRadius=new CornerRadius(7),BorderThickness=new Thickness(1),Padding=new Thickness(7,3,9,3),
            Child=row,Cursor=Cursors.Hand,ToolTip=path};
        tile.SetResourceReference(Border.BorderBrushProperty,"Edge");tile.SetResourceReference(Border.BackgroundProperty,"Rail");
        tile.MouseLeftButtonUp+=(_,e)=>{e.Handled=true;OpenFile?.Invoke(path);};
        AutomationProperties.SetName(tile,(folder?"Папка ":"Файл ")+name);
        var chip=Removable(tile,key,"Убрать "+name);
        chips[key]=new Chip{Key=key,Path=path,Name=name,Container=Contain(chip,key)};
        return key;
    }

    static string SymbolFor(string path,bool folder)
    {
        if(folder)return "folder";
        string extension=System.IO.Path.GetExtension(path).ToLowerInvariant();
        return extension switch
        {
            ".pdf"=>"pdf",
            ".png" or ".jpg" or ".jpeg" or ".gif" or ".bmp" or ".webp" or ".svg" or ".tif" or ".tiff"=>"image",
            ".mp3" or ".wav" or ".ogg" or ".flac"=>"audio",
            ".mp4" or ".webm" or ".mov" or ".avi" or ".mkv"=>"video",
            ".md" or ".txt" or ".log" or ".rtf" or ".doc" or ".docx" or ".odt"=>"document",
            _ when MainWindow.Syntax(path)!=""=>"code",
            _=>"file"
        };
    }

    char NextKey()
    {
        while(chips.ContainsKey(next))next=next==LastObject?FirstObject:(char)(next+1);
        return next;
    }

    // A small cross over the chip's corner removes it, like Delete next to it.
    Grid Removable(FrameworkElement content,char key,string title)
    {
        var grid=new Grid{Margin=new Thickness(1,2,4,2)};
        grid.Children.Add(content);
        var remove=Btn("\uE711",()=>RemoveChip(key),"",title);
        remove.FontFamily=new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");remove.FontSize=8;
        remove.Width=remove.Height=18;remove.Padding=new Thickness(0);remove.Focusable=false;
        remove.HorizontalAlignment=HorizontalAlignment.Right;remove.VerticalAlignment=VerticalAlignment.Top;
        remove.Margin=new Thickness(0,-6,-6,0);remove.Visibility=Visibility.Hidden;
        remove.SetResourceReference(BackgroundProperty,"Paper");remove.SetResourceReference(BorderBrushProperty,"Edge");
        AutomationProperties.SetName(remove,title);
        grid.Children.Add(remove);
        grid.MouseEnter+=(_,_)=>remove.Visibility=Visibility.Visible;
        grid.MouseLeave+=(_,_)=>remove.Visibility=Visibility.Hidden;
        return grid;
    }
    static InlineUIContainer Contain(UIElement child,char key)=>new(child){BaselineAlignment=BaselineAlignment.TextBottom,Tag=key};

    internal void RemoveChip(char key)
    {
        var state=Current();
        int at=state.Flat.IndexOf(key);
        if(at<0)return;
        Edit(()=>Build(state.Flat.Remove(at,1),at,at));
    }

    // ---- Flat text and positions ----

    static int Length(InlineCollection inlines)=>inlines.Sum(Length);
    static int Length(Inline inline)=>inline switch{Run r=>r.Text.Length,Span s=>Length(s.Inlines),
        InlineUIContainer {Tag:SyntaxToken t}=>t.Source.Length,InlineUIContainer or LineBreak=>1,_=>0};

    internal string Flat()
    {
        var text=new StringBuilder();
        bool first=true;
        foreach(var block in Document.Blocks)
        {
            if(!first)text.Append('\n');
            first=false;
            if(block is Paragraph p)Append(text,p.Inlines);
            else text.Append(new TextRange(block.ContentStart,block.ContentEnd).Text.ReplaceLineEndings("\n"));
        }
        return text.ToString();
    }
    void Append(StringBuilder text,InlineCollection inlines)
    {
        foreach(var inline in inlines)
            switch(inline)
            {
                case Run r:text.Append(r.Text);break;
                case Span s:Append(text,s.Inlines);break;
                case InlineUIContainer {Tag:SyntaxToken t}:text.Append(t.Source);break;
                case InlineUIContainer {Tag:char key}:text.Append(key);break;
                case InlineUIContainer:text.Append(' ');break;
                case LineBreak:text.Append('\n');break;
            }
    }

    int OffsetOf(TextPointer target)
    {
        int offset=0;bool first=true;
        foreach(var block in Document.Blocks)
        {
            if(!first)offset++;
            first=false;
            if(block is not Paragraph p){offset+=new TextRange(block.ContentStart,block.ContentEnd).Text.Length;continue;}
            if(target.CompareTo(p.ContentEnd)>0){offset+=Length(p.Inlines);continue;}
            return offset+Within(p.Inlines,target);
        }
        return offset;
    }
    static int Within(InlineCollection inlines,TextPointer target)
    {
        int offset=0;
        foreach(var inline in inlines)
        {
            if(target.CompareTo(inline.ElementStart)<=0)return offset;
            switch(inline)
            {
                case Run r when target.CompareTo(r.ContentEnd)<=0:return offset+Math.Clamp(r.ContentStart.GetOffsetToPosition(target),0,r.Text.Length);
                case Span s when target.CompareTo(s.ContentEnd)<=0:return offset+Within(s.Inlines,target);
            }
            offset+=Length(inline);
        }
        return offset;
    }

    TextPointer PointerAt(int offset)
    {
        var blocks=Document.Blocks.ToList();
        for(int i=0;i<blocks.Count;i++)
        {
            if(blocks[i] is not Paragraph p)continue;
            int length=Length(p.Inlines);
            if(offset<=length||i==blocks.Count-1)return Inside(p.Inlines,Math.Min(offset,length))??p.ContentStart;
            offset-=length+1;
        }
        return Document.ContentEnd;
    }
    static TextPointer? Inside(InlineCollection inlines,int offset)
    {
        TextPointer? end=null;
        foreach(var inline in inlines)
        {
            int length=Length(inline);
            if(inline is Run r&&offset<=length)return r.ContentStart.GetPositionAtOffset(offset);
            if(inline is Span s&&offset<=length)return Inside(s.Inlines,offset);
            if(inline is not (Run or Span)&&offset<length)return offset==0?inline.ElementStart:inline.ElementEnd;
            offset-=length;end=inline.ElementEnd;
        }
        return end;
    }

    State Current()=>new(Flat(),OffsetOf(Selection.Start),OffsetOf(Selection.End));

    // ---- Editing ----

    void Replace(string insert)
    {
        Edit(()=>{
            var s=Current();
            int from=Math.Min(s.Start,s.End),to=Math.Max(s.Start,s.End);
            var flat=s.Flat.Remove(from,to-from).Insert(from,insert);
            Build(flat,from+insert.Length,from+insert.Length);
        });
        Focus();
    }

    // Programmatic edits form their own undo step.
    void Edit(Action change)
    {
        var before=Current();
        undo.Add(before);if(undo.Count>300)undo.RemoveAt(0);
        redo.Clear();
        change();
        last=Current();lastEdit=DateTime.MinValue;
        Changed?.Invoke();
    }

    void Build(string flat,int start,int end)
    {
        applying=true;
        BeginChange();
        try
        {
            Document.Blocks.Clear();
            foreach(var line in flat.Split('\n'))Document.Blocks.Add(new Paragraph{Margin=new Thickness(0)});
            StyleLines(flat.Split('\n'),true,start);
            Selection.Select(PointerAt(start),PointerAt(end));
        }
        finally{EndChange();applying=false;}
    }

    void Edited(object sender,TextChangedEventArgs e)
    {
        if(applying)return;
        var now=DateTime.UtcNow;
        if(now-lastEdit>TimeSpan.FromMilliseconds(900)){undo.Add(last);if(undo.Count>300)undo.RemoveAt(0);redo.Clear();}
        lastEdit=now;
        Restyle();
        last=Current();
        Changed?.Invoke();
    }

    void Restyle()
    {
        // Typing never creates other blocks or line breaks; anything else is normalized from the flat text.
        if(Document.Blocks.Any(b=>b is not Paragraph)||Document.Blocks.OfType<Paragraph>().Any(p=>p.Inlines.Any(i=>i is LineBreak or Span)))
        {
            var s=Current();
            Build(s.Flat,s.Start,s.End);
            return;
        }
        int start=OffsetOf(Selection.Start),end=OffsetOf(Selection.End);
        applying=true;
        BeginChange();
        try
        {
            if(StyleLines(Document.Blocks.OfType<Paragraph>().Select(p=>{var t=new StringBuilder();Append(t,p.Inlines);return t.ToString();}).ToArray(),false,start))
                Selection.Select(PointerAt(start),PointerAt(end));
        }
        finally{EndChange();applying=false;}
    }

    void UndoEdit()
    {
        if(undo.Count==0)return;
        redo.Add(Current());
        var state=undo[^1];undo.RemoveAt(undo.Count-1);
        Build(state.Flat,state.Start,state.End);
        last=state;lastEdit=DateTime.MinValue;
        Changed?.Invoke();
    }
    void RedoEdit()
    {
        if(redo.Count==0)return;
        undo.Add(Current());
        var state=redo[^1];redo.RemoveAt(redo.Count-1);
        Build(state.Flat,state.Start,state.End);
        last=state;lastEdit=DateTime.MinValue;
        Changed?.Invoke();
    }

    void Keys(object sender,KeyEventArgs e)
    {
        if(e.Handled)return;
        var mods=Keyboard.Modifiers;
        var key=e.Key==Key.System?e.SystemKey:e.Key;
        if(mods==ModifierKeys.Control)
        {
            string? format=key switch{Key.B=>"bold",Key.I=>"italic",Key.E=>"code",Key.K=>"link",_=>null};
            if(format!=null){e.Handled=true;Format(format);return;}
            if(key==Key.Z){e.Handled=true;UndoEdit();return;}
            if(key==Key.Y){e.Handled=true;RedoEdit();return;}
        }
        if(mods==(ModifierKeys.Control|ModifierKeys.Shift)&&key==Key.Z){e.Handled=true;RedoEdit();return;}
        if(mods==(ModifierKeys.Control|ModifierKeys.Shift)&&key==Key.X){e.Handled=true;Format("strike");return;}
        if(key==Key.Enter&&mods==ModifierKeys.Shift){e.Handled=true;ContinueLine();}
    }

    static readonly HashSet<ICommand> blocked=[EditingCommands.ToggleBold,EditingCommands.ToggleItalic,EditingCommands.ToggleUnderline,
        EditingCommands.ToggleSubscript,EditingCommands.ToggleSuperscript,EditingCommands.IncreaseFontSize,EditingCommands.DecreaseFontSize,
        EditingCommands.AlignLeft,EditingCommands.AlignCenter,EditingCommands.AlignRight,EditingCommands.AlignJustify,
        EditingCommands.ToggleBullets,EditingCommands.ToggleNumbering,EditingCommands.IncreaseIndentation,EditingCommands.DecreaseIndentation,
        EditingCommands.ToggleInsert];

    void CanRun(object sender,CanExecuteRoutedEventArgs e)
    {
        if(e.Command==ApplicationCommands.Paste)
        {
            try{e.CanExecute=Clipboard.ContainsText()||Clipboard.ContainsFileDropList()||Clipboard.ContainsImage()||Clipboard.ContainsData("PNG");}
            catch(System.Runtime.InteropServices.COMException){e.CanExecute=false;}
            e.Handled=true;
        }
        else if(e.Command==ApplicationCommands.Undo){e.CanExecute=undo.Count>0;e.Handled=true;}
        else if(e.Command==ApplicationCommands.Redo){e.CanExecute=redo.Count>0;e.Handled=true;}
        else if(blocked.Contains(e.Command)){e.CanExecute=false;e.Handled=true;}
    }

    // A closing delimiter or link destination takes no screen space. Delete the
    // adjacent visible character, keeping both delimiters until the last one goes.
    bool DeleteAcrossMarker(bool back)
    {
        if(!Selection.IsEmpty||CaretPosition.Paragraph is not {} p)return false;
        int caret=Within(p.Inlines,CaretPosition),offset=0;
        foreach(var inline in p.Inlines)
        {
            int end=offset+Length(inline);
            if(inline is Run {Text.Length:>0} run)
            {
                var before=(run.PreviousInline as InlineUIContainer)?.Tag as SyntaxToken;
                var after=(run.NextInline as InlineUIContainer)?.Tag as SyntaxToken;
                bool adjacent=back?after is {Closes:true}&&caret==end+after.Source.Length:
                    before is {Opens:true}&&caret==offset-before.Source.Length;
                if(adjacent)
                {
                    var indices=System.Globalization.StringInfo.ParseCombiningCharacters(run.Text);
                    int start=offset+(back?indices[^1]:0);
                    int stop=back||indices.Length==1?end:offset+indices[1];
                    if(indices.Length==1&&before is {Opens:true}&&after is {Closes:true}&&
                        (before.Source==after.Source||before.Source=="["&&after.Source.StartsWith("](")))
                    {start-=before.Source.Length;stop+=after.Source.Length;}
                    int basis=OffsetOf(p.ContentStart);
                    Selection.Select(PointerAt(basis+start),PointerAt(basis+stop));
                    Replace("");
                    return true;
                }
            }
            offset=end;
        }
        return false;
    }

    void RunCommand(object sender,ExecutedRoutedEventArgs e)
    {
        if((e.Command==EditingCommands.Backspace||e.Command==EditingCommands.Delete)&&
            DeleteAcrossMarker(e.Command==EditingCommands.Backspace)){e.Handled=true;return;}
        if(e.Command==ApplicationCommands.Paste)
        {
            e.Handled=true;
            try{if(Clipboard.GetDataObject() is {} data)Paste(data);}
            catch(System.Runtime.InteropServices.COMException){}
        }
        else if(e.Command==ApplicationCommands.Copy||e.Command==ApplicationCommands.Cut)
        {
            e.Handled=true;
            var s=Current();
            int from=Math.Min(s.Start,s.End),to=Math.Max(s.Start,s.End);
            if(from==to)return;
            var text=ToMarkdown(s.Flat[from..to]);
            try{if(text.Length>0)Clipboard.SetText(text);}catch(System.Runtime.InteropServices.COMException){return;}
            if(e.Command==ApplicationCommands.Cut)Replace("");
        }
        else if(e.Command==ApplicationCommands.Undo){e.Handled=true;UndoEdit();}
        else if(e.Command==ApplicationCommands.Redo){e.Handled=true;RedoEdit();}
        else if(e.Command==EditingCommands.EnterLineBreak){e.Handled=true;ContinueLine();}
        else if(blocked.Contains(e.Command))e.Handled=true;
    }

    // Files and pictures go to the owner; formatted text from browsers and editors is pasted as plain text.
    internal void Paste(IDataObject data)
    {
        if(PasteObjects?.Invoke(data)==true)return;
        string? text=data.GetDataPresent(DataFormats.UnicodeText)?data.GetData(DataFormats.UnicodeText) as string:
            data.GetDataPresent(DataFormats.Text)?data.GetData(DataFormats.Text) as string:null;
        if(!string.IsNullOrEmpty(text))InsertText(text);
    }
}
