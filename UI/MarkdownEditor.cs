using System.Windows.Input;
using System.Windows.Threading;

namespace VibeCoder;

internal sealed partial class MarkdownEditor : DockPanel
{
    internal TextBox Source {get;}
    internal MarkdownView Preview {get;}=new();
    internal MarkdownView? Visual {get;}
    bool syncing;
    string? rendered;
    public string Mode {get;private set;}="edit";
    readonly Grid panes=new();
    readonly Dictionary<string,Button> modes=[];
    readonly Dictionary<string,Button> tools=[];
    readonly WrapPanel formatting=new();
    readonly DispatcherTimer debounce=new(){Interval=TimeSpan.FromMilliseconds(170)};
    readonly bool compact;
    readonly Action<string>? remember;
    readonly Button? expand;
    bool stacked;
    readonly GridSplitter splitter=new(){Width=5,HorizontalAlignment=HorizontalAlignment.Stretch,Background=Paint("Quiet")};
    readonly Border toolbar;
    readonly TextBlock placeholder;
    static readonly string Tick=((char)96).ToString();
    static readonly string Fence=new((char)96,3);

    internal MarkdownEditor(TextBox source,bool compact=false,string mode="edit",Action<string>? remember=null)
    {
        Source=source;this.compact=compact;this.remember=remember;
        Source.Tag=this;
        Source.FontFamily=new FontFamily("Cascadia Mono, Consolas");Source.FontSize=14;
        Source.VerticalContentAlignment=VerticalAlignment.Top;
        Source.Padding=compact?new Thickness(4,8,4,5):new Thickness(1,11,13,12);
        Source.BorderThickness=new Thickness(0);Source.AcceptsTab=!compact;
        Source.PreviewKeyDown+=(_,e)=>{
            if(Keyboard.Modifiers==ModifierKeys.Control&&e.Key is Key.B or Key.I)
            {Format(e.Key==Key.B?"bold":"italic");e.Handled=true;}
        };
        var bar=new DockPanel{LastChildFill=true};
        var picker=new StackPanel{Orientation=Orientation.Horizontal};
        foreach(var (id,name) in new[]{("visual","Редактор"),("edit",compact?"Текст":"Markdown"),("split","Рядом"),("preview","Просмотр")})
        {
            if(compact&&id is "split" or "visual")continue;
            var b=Btn(name,()=>SetMode(id));b.FontSize=12;b.Padding=new Thickness(9,5,9,5);b.Margin=new Thickness(1);
            picker.Children.Add(b);modes.Add(id,b);
        }
        var pickerBox=PanelBox(picker,"Quiet",2);pickerBox.BorderThickness=new Thickness(0);
        bar.Place(pickerBox,System.Windows.Controls.Dock.Right);
        void Add(string glyph,string id,string tip)
        {
            var b=Btn(glyph,()=>Format(id),"",tip);b.FontSize=14;b.Foreground=Paint("Muted");
            b.Focusable=false;
            tools[id]=b;
            b.FontFamily=new FontFamily("Segoe UI");b.Padding=new Thickness(6,4,6,4);b.MinWidth=30;
            if(id=="bold")b.FontWeight=FontWeights.Bold;
            if(id=="italic")b.FontStyle=FontStyles.Italic;
            if(id=="strike")b.Content=new TextBlock{Text="S",TextDecorations=TextDecorations.Strikethrough};
            if(id=="code")
            {
                var group=new StackPanel{Orientation=Orientation.Horizontal};
                b.FontFamily=new FontFamily("Cascadia Mono, Consolas");
                var dropdown=MenuButton("\uE70D",CodeMenu,iconOnly:true);
                dropdown.FontFamily=new FontFamily("Segoe Fluent Icons");dropdown.FontSize=10;
                dropdown.Foreground=Paint("Muted");dropdown.Padding=new Thickness(4,5,4,5);
                dropdown.ToolTip="Вставить блок кода с выбором языка";
                group.Children.Add(b);group.Children.Add(dropdown);
                formatting.Children.Add(group);
            }
            else formatting.Children.Add(b);
        }
        Add("H","heading","Заголовок");Add("B","bold","Полужирный · Ctrl+B");Add("I","italic","Курсив · Ctrl+I");
        Add("S","strike","Зачёркнутый");Add("• ≡","list","Маркированный список");Add("1.","ordered","Нумерованный список");
        Add("☑","check","Список задач");Add("❞","quote","Цитата");Add("<>","code","Код");
        Add("↗","link","Ссылка");if(!compact)Add("⊞","table","Таблица");
        formatting.VerticalAlignment=VerticalAlignment.Center;
        bar.Children.Add(formatting);
        toolbar=new Border{Child=bar,BorderThickness=new Thickness(0,0,0,1),BorderBrush=Paint("Edge"),Padding=new Thickness(0,3,0,8)};
        this.Place(toolbar);

        panes.ColumnDefinitions.Add(new ColumnDefinition());
        panes.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(5)});
        panes.ColumnDefinitions.Add(new ColumnDefinition());
        if(!compact)
        {
            for(int i=0;i<3;i++)panes.RowDefinitions.Add(new RowDefinition());
            SizeChanged+=(_,e)=>{
                var vertical=e.NewSize.Width<520;
                if(vertical==stacked)return;
                stacked=vertical;
                DockPanel.SetDock(pickerBox,stacked?System.Windows.Controls.Dock.Top:System.Windows.Controls.Dock.Right);
                pickerBox.HorizontalAlignment=stacked?HorizontalAlignment.Left:HorizontalAlignment.Stretch;
                pickerBox.Margin=stacked?new Thickness(0,0,0,6):new Thickness(0);
                LayoutPanes();
            };
        }
        var input=new Grid();
        input.Children.Add(Source);
        if(!compact)
        {
            Visual=new MarkdownView{Padding=new Thickness(4,12,8,16)};
            Visual.EnableEditing();
            Visual.TextChanged+=(_,_)=>SaveVisual();
            Visual.SelectionChanged+=(_,_)=>UpdateFormatting();
            input.Children.Add(Visual);
        }
        placeholder=Text(compact?"Сообщение…":"Начните писать в Markdown…",14,"Muted");
        placeholder.Visibility=Source.Text.Length==0?Visibility.Visible:Visibility.Collapsed;
        placeholder.Margin=compact?new Thickness(6,8,0,0):new Thickness(3,12,0,0);
        placeholder.IsHitTestVisible=false;placeholder.VerticalAlignment=VerticalAlignment.Top;
        input.Children.Add(placeholder);
        panes.Children.Add(input);panes.Children.Add(splitter);panes.Children.Add(Preview);
        Grid.SetColumn(splitter,1);Grid.SetColumn(Preview,2);
        Preview.Padding=compact?new Thickness(5,6,0,0):new Thickness(14,12,4,12);
        if(compact)
        {
            Source.FontFamily=new FontFamily("Segoe UI Variable Text, Segoe UI");Source.FontSize=15;
            Preview.MinHeight=72;Preview.MaxHeight=205;
            toolbar.Visibility=Visibility.Collapsed;
            expand=Btn("Aa",()=>{
                toolbar.Visibility=toolbar.IsVisible?Visibility.Collapsed:Visibility.Visible;
                if(toolbar.Visibility==Visibility.Collapsed)SetMode("edit");
                expand!.Foreground=Paint(toolbar.Visibility==Visibility.Visible?"Brand":"Muted");
            },"","Форматирование и просмотр Markdown");
            expand.FontWeight=FontWeights.SemiBold;expand.FontSize=13;
            expand.Padding=new Thickness(6,5,6,5);
        }
        Children.Add(panes);
        debounce.Tick+=(_,_)=>Refresh();
        Source.TextChanged+=(_,_)=>{
            placeholder.Visibility=Source.Text.Length==0?Visibility.Visible:Visibility.Collapsed;
            if(Mode=="edit"||syncing)return;
            if(Mode=="visual"){Refresh();return;}
            debounce.Stop();debounce.Start();
        };
        Source.IsVisibleChanged+=(_,_)=>placeholder.Visibility=Source.Text.Length==0?Visibility.Visible:Visibility.Collapsed;
        Unloaded+=(_,_)=>debounce.Stop();
        Loaded+=(_,_)=>{if(Mode!="edit")Refresh();};
        SetMode(modes.ContainsKey(mode)?mode:"edit",false);
    }
    public Button FormatButton=>expand!;
    void UpdateFormatting()
    {
        if(Visual==null||syncing)return;
        var selection=Visual.Selection;
        var paragraph=Visual.CaretPosition.Paragraph;
        foreach(var (id,button) in tools)
        {
            bool selected=Mode=="visual"&&(id switch
            {
                "bold"=>selection.GetPropertyValue(System.Windows.Documents.TextElement.FontWeightProperty) is FontWeight fw&&fw.ToOpenTypeWeight()>=700,
                "italic"=>selection.GetPropertyValue(System.Windows.Documents.TextElement.FontStyleProperty).Equals(FontStyles.Italic),
                "strike"=>selection.GetPropertyValue(System.Windows.Documents.Inline.TextDecorationsProperty) is TextDecorationCollection {Count:>0},
                "heading"=>paragraph?.Tag is int,
                "quote"=>paragraph?.Tag is "quote"||paragraph?.Parent is System.Windows.Documents.Section,
                "code"=>paragraph?.Tag is MarkdownView.CodeStyle,
                "ordered"=>paragraph?.Parent is System.Windows.Documents.ListItem {Parent:System.Windows.Documents.List {MarkerStyle:TextMarkerStyle.Decimal}},
                "list"=>paragraph?.Parent is System.Windows.Documents.ListItem {Parent:System.Windows.Documents.List {MarkerStyle:TextMarkerStyle.Disc}},
                _=>false
            });
            button.Background=selected?Paint("Tint"):Brushes.Transparent;
            button.Foreground=Paint(selected?"Brand":"Muted");
        }
    }

    void SaveVisual()
    {
        if(syncing||Mode!="visual"||Visual==null||!Visual.VisualEditing)return;
        syncing=true;
        try
        {
            var value=Visual.ToMarkdown();
            if(Source.Text!=value)Source.Text=value;
            rendered=Source.Text;
        }
        finally{syncing=false;}
    }

    void Refresh()
    {
        debounce.Stop();
        var markdown=compact?Source.Text:MarkdownView.NoteMarkdown(Source.Text);
        if(Mode=="visual"&&Visual!=null)
        {
            if(rendered==Source.Text)return;
            syncing=true;
            try{Visual.LoadEditable(markdown);rendered=Source.Text;}
            finally{syncing=false;}
        }
        else if(Mode!="edit")Preview.ShowMarkdown(markdown);
    }
    void LayoutPanes()
    {
        var fill=new GridLength(1,GridUnitType.Star);
        var none=new GridLength(0);
        var text=Mode=="preview"?none:fill;
        var gap=Mode=="split"?new GridLength(5):none;
        var result=Mode is "edit" or "visual"?none:fill;
        panes.ColumnDefinitions[0].Width=stacked?fill:text;
        panes.ColumnDefinitions[1].Width=stacked?none:gap;
        panes.ColumnDefinitions[2].Width=stacked?none:result;
        if(compact)return;
        panes.RowDefinitions[0].Height=stacked?text:fill;
        panes.RowDefinitions[1].Height=stacked?gap:none;
        panes.RowDefinitions[2].Height=stacked?result:none;
        Grid.SetRow(splitter,stacked?1:0);Grid.SetColumn(splitter,stacked?0:1);
        Grid.SetRow(Preview,stacked?2:0);Grid.SetColumn(Preview,stacked?0:2);
        splitter.Width=stacked?double.NaN:5;splitter.Height=stacked?5:double.NaN;
        splitter.ResizeDirection=stacked?GridResizeDirection.Rows:GridResizeDirection.Columns;
    }

    internal void SetMode(string mode,bool focus=true)
    {
        if(!modes.ContainsKey(mode))return;
        Mode=mode;
        LayoutPanes();
        panes.Children[0].Visibility=mode=="preview"?Visibility.Collapsed:Visibility.Visible;
        Source.Visibility=mode=="visual"?Visibility.Collapsed:Visibility.Visible;
        if(Visual!=null)Visual.Visibility=mode=="visual"?Visibility.Visible:Visibility.Collapsed;
        Preview.Visibility=mode is "edit" or "visual"?Visibility.Collapsed:Visibility.Visible;
        placeholder.Text=mode=="visual"?"Начните писать…":compact?"Сообщение…":"Начните писать в Markdown…";
        splitter.Visibility=mode=="split"?Visibility.Visible:Visibility.Collapsed;
        UpdateTools();
        foreach(var (id,b) in modes)
        {
            b.Background=id==mode?Paint("Paper"):Brushes.Transparent;
            b.Foreground=Paint(id==mode?"Brand":"Muted");
            b.FontWeight=id==mode?FontWeights.SemiBold:FontWeights.Normal;
        }
        Refresh();
        UpdateFormatting();
        if(focus){remember?.Invoke(mode);if(mode=="visual")Visual?.Focus();else if(mode!="preview")Source.Focus();}
    }

    IEnumerable<(string,Action)> CodeMenu()
    {
        foreach(var (label,tag) in new (string,string)[]{
            ("Авто",""),("Delphi / Pascal","delphi"),("C#","csharp"),("SQL","sql"),
            ("JSON","json"),("XML","xml"),("PowerShell","powershell"),("Python","python"),
            ("JavaScript","js"),("TypeScript","ts"),("HTML","html"),("CSS","css"),
            ("Bash","bash"),("C++","cpp"),("YAML","yaml"),("Без подсветки","text")})
            yield return (label,()=>InsertCode(tag));
    }

    internal void InsertCode(string tag)
    {
        if(Mode=="visual"){Visual!.Apply("code",tag);SaveVisual();return;}
        int offset=Source.SelectionStart;
        var body=Source.SelectedText;
        var end=offset+body.Length;
        string fence=Fence;
        while(body.Contains(fence,StringComparison.Ordinal))fence+=Tick;
        var before=(offset>0&&Source.Text[offset-1]!='\n'?"\r\n":"")+fence+tag+"\r\n";
        var after=(body.EndsWith('\n')?"":"\r\n")+fence+
            (end<Source.Text.Length&&Source.Text[end] is not ('\n' or '\r')?"\r\n":"");
        Source.SelectedText=before+body+after;
        Source.Focus();Source.Select(offset+before.Length,body.Length);
    }

    internal void Format(string op)
    {
        if(Mode=="visual"){Visual!.Apply(op);SaveVisual();UpdateFormatting();return;}
        var selected=Source.SelectedText;
        if(op=="code"&&selected.Contains('\n')){InsertCode("");return;}
        int offset=Source.SelectionStart;
        string Prefix(string marker)
        {
            var start=Source.Text.LastIndexOf('\n',Math.Max(0,offset-1));
            if(offset==0)start=-1;
            var end=Source.Text.IndexOf('\n',offset+Math.Max(0,selected.Length-1));
            if(end<0)end=Source.Text.Length;
            if(end>0&&Source.Text[end-1]=='\r')end--;
            offset=start+1;
            var lines=Source.Text[offset..Math.Max(offset,end)].ReplaceLineEndings("\n").Split('\n');
            Source.Select(offset,Math.Max(0,end-offset));
            return string.Join(Environment.NewLine,lines.Select((s,i)=>(op=="ordered"?(i+1)+". ":marker)+s));
        }
        var (left,right)=op switch
        {
            "bold"=>("**","**"),"italic"=>("*","*"),"strike"=>("~~","~~"),
            "link"=>("[","](https://)"),
            "code"=>(Tick,Tick),_=>("","")
        };
        string body=op switch
        {
            "heading"=>Prefix("## "),"list"=>Prefix("- "),"ordered"=>Prefix("1. "),
            "check"=>Prefix("- [ ] "),"quote"=>Prefix("> "),
            "table"=>"\r\n| Поле | Значение |\r\n| --- | --- |\r\n| "+selected+" |  |\r\n",
            _=>selected.Length>0?selected:op=="link"?"ссылка":"текст"
        };
        Source.SelectedText=left+body+right;
        Source.Focus();
        if(left!="")Source.Select(offset+left.Length,body.Length);
        else Source.Select(offset+body.Length,0);
    }
}
