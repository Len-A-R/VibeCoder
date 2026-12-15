using System.Windows.Input;
using System.Windows.Threading;

namespace VibeCoder;

internal sealed class MarkdownEditor : DockPanel
{
    internal TextBox Source {get;}
    internal MarkdownView Preview {get;}=new();
    public string Mode {get;private set;}="edit";
    readonly Grid panes=new();
    readonly Dictionary<string,Button> modes=[];
    readonly WrapPanel formatting=new();
    readonly DispatcherTimer debounce=new(){Interval=TimeSpan.FromMilliseconds(170)};
    readonly bool compact;
    readonly Action<string>? remember;
    readonly Button? expand;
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
        foreach(var (id,name) in new[]{("edit","Текст"),("split","Рядом"),("preview","Просмотр")})
        {
            if(compact&&id=="split")continue;
            var b=Btn(name,()=>SetMode(id));b.FontSize=12;b.Padding=new Thickness(9,5,9,5);b.Margin=new Thickness(1);
            picker.Children.Add(b);modes.Add(id,b);
        }
        var pickerBox=PanelBox(picker,"Quiet",2);pickerBox.BorderThickness=new Thickness(0);
        bar.Place(pickerBox,System.Windows.Controls.Dock.Right);
        void Add(string glyph,string id,string tip)
        {
            var b=Btn(glyph,()=>Format(id),"",tip);b.FontSize=14;b.Foreground=Paint("Muted");
            b.FontFamily=new FontFamily("Segoe UI");b.Padding=new Thickness(6,4,6,4);b.MinWidth=30;
            if(id=="bold")b.FontWeight=FontWeights.Bold;
            if(id=="italic")b.FontStyle=FontStyles.Italic;
            if(id=="strike")b.Content=new TextBlock{Text="S",TextDecorations=TextDecorations.Strikethrough};
            if(id=="code")
            {
                var group=new StackPanel{Orientation=Orientation.Horizontal};
                b.FontFamily=new FontFamily("Cascadia Mono, Consolas");
                var dropdown=MenuButton("\uE70D",CodeMenu);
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
        var input=new Grid();
        input.Children.Add(Source);
        placeholder=Text(compact?"Сообщение…":"Начните писать в Markdown…",14,"Muted");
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
            if(Mode=="edit")return;
            debounce.Stop();debounce.Start();
        };
        Source.IsVisibleChanged+=(_,_)=>placeholder.Visibility=Source.Text.Length==0?Visibility.Visible:Visibility.Collapsed;
        Unloaded+=(_,_)=>debounce.Stop();
        Loaded+=(_,_)=>{if(Mode!="edit")Refresh();};
        SetMode(modes.ContainsKey(mode)?mode:"edit",false);
    }
    public Button FormatButton=>expand!;
    void Refresh()
    {
        debounce.Stop();
        if(Mode!="edit")Preview.ShowMarkdown(Source.Text);
    }
    internal void SetMode(string mode,bool focus=true)
    {
        Mode=mode;
        panes.ColumnDefinitions[0].Width=mode=="preview"?new GridLength(0):new GridLength(1,GridUnitType.Star);
        panes.ColumnDefinitions[1].Width=new GridLength(mode=="split"?5:0);
        panes.ColumnDefinitions[2].Width=mode=="edit"?new GridLength(0):new GridLength(1,GridUnitType.Star);
        panes.Children[0].Visibility=mode=="preview"?Visibility.Collapsed:Visibility.Visible;
        Preview.Visibility=mode=="edit"?Visibility.Collapsed:Visibility.Visible;
        splitter.Visibility=mode=="split"?Visibility.Visible:Visibility.Collapsed;
        formatting.Visibility=mode=="preview"?Visibility.Hidden:Visibility.Visible;
        foreach(var (id,b) in modes)
        {
            b.Background=id==mode?Paint("Paper"):Brushes.Transparent;
            b.Foreground=Paint(id==mode?"Brand":"Muted");
            b.FontWeight=id==mode?FontWeights.SemiBold:FontWeights.Normal;
        }
        Refresh();
        if(focus){remember?.Invoke(mode);if(mode!="preview")Source.Focus();}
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
