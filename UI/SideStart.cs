using System.Windows.Automation;
using System.Windows.Input;

namespace VibeCoder;

internal sealed class SideStart : Grid
{
    internal readonly TextBox Query=Box();
    internal readonly Button Chat,Files,Terminal;
    readonly StackPanel results=new();
    readonly TextBlock hint=Text("",12,"Muted");
    readonly Action<SideKind,string> open;
    readonly string folder;
    CancellationTokenSource? search;
    List<FileSystemInfo> hits=[];
    internal SideStart(PageState page,Action<SideKind,string> open,Action<SideTab> restore)
    {
        this.open=open;folder=page.Folder;
        var body=new StackPanel{MaxWidth=610,Margin=new Thickness(22,0,22,18),VerticalAlignment=VerticalAlignment.Top};
        var scroller=new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Content=body};
        Children.Add(scroller);
        SizeChanged+=(_,_)=>body.Margin=new Thickness(ActualWidth<390?12:24,Math.Clamp((ActualHeight-214)*.32,15,168),ActualWidth<390?12:24,18);
        var field=new DockPanel();
        var glyph=Icon("\uE721",15);glyph.Margin=new Thickness(10,0,5,0);
        field.Place(glyph,Dock.Left);
        var go=Btn("\uE72A",Submit,"","Открыть  ·  Enter");
        go.FontFamily=glyph.FontFamily;go.Padding=new Thickness(8,6,8,6);go.Visibility=Visibility.Collapsed;
        field.Place(go,Dock.Right);
        var slot=new Grid();
        Query.Background=Brushes.Transparent;Query.BorderThickness=new Thickness(0);Query.FontSize=13;
        Query.Padding=new Thickness(6,7,5,7);
        AutomationProperties.SetName(Query,"Поиск файлов или ввод URL-адреса");
        var placeholder=Text("Поиск файлов или ввод URL-адреса",13,"Muted");placeholder.IsHitTestVisible=false;
        placeholder.Margin=new Thickness(8,0,0,0);placeholder.TextTrimming=TextTrimming.CharacterEllipsis;placeholder.TextWrapping=TextWrapping.NoWrap;
        slot.Children.Add(Query);slot.Children.Add(placeholder);field.Children.Add(slot);
        var border=PanelBox(field,"Paper",6);border.CornerRadius=new CornerRadius(22);body.Children.Add(border);
        Query.TextChanged+=(_,_)=>{
            bool any=Query.Text.Length>0;
            placeholder.Visibility=any?Visibility.Collapsed:Visibility.Visible;
            go.Visibility=any?Visibility.Visible:Visibility.Collapsed;
            Find();
        };
        Query.PreviewKeyDown+=(_,e)=>{
            if(e.Key==Key.Enter){e.Handled=true;Submit();}
            if(e.Key==Key.Escape){e.Handled=true;Query.Clear();}
        };
        Unloaded+=(_,_)=>Cancel();
        Loaded+=(_,_)=>{if(Query.Text!="")Find();};
        hint.Margin=new Thickness(7,4,0,0);hint.Visibility=Visibility.Collapsed;body.Children.Add(hint);body.Children.Add(results);
        var header=new DockPanel{Margin=new Thickness(2,23,2,9)};
        var more=Btn("\uE712",()=>{},"","Варианты открытия");more.FontFamily=glyph.FontFamily;
        more.Padding=new Thickness(6,3,6,3);header.Place(more,Dock.Right);
        header.Children.Add(Text("Открыть",13,"Muted",true));body.Children.Add(header);
        var tiles=new Grid{MaxWidth=435,HorizontalAlignment=HorizontalAlignment.Left};
        body.SizeChanged+=(_,_)=>tiles.Width=Math.Min(435,body.ActualWidth);
        body.Children.Add(tiles);
        Button Tile(int index,string title,string symbol,SideKind kind)
        {
            tiles.ColumnDefinitions.Add(new ColumnDefinition());
            var button=Btn("",()=>open(kind,""),"",title);
            button.Margin=new Thickness(0,0,index==2?0:8,0);
            button.Padding=new Thickness(12,13,9,13);
            button.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            button.Background=Paint("Paper");button.BorderBrush=Paint("Edge");
            var column=new StackPanel();
            var icon=Icon(symbol,17);icon.HorizontalAlignment=HorizontalAlignment.Left;
            column.Children.Add(icon);
            var label=Text(title,13,"Ink",true);label.Margin=new Thickness(0,14,0,0);
            label.TextTrimming=TextTrimming.CharacterEllipsis;label.TextWrapping=TextWrapping.NoWrap;
            column.Children.Add(label);button.Content=column;AutomationProperties.SetName(button,title);
            SetColumn(button,index);tiles.Children.Add(button);
            return button;
        }
        Chat=Tile(0,"Боковой чат","\uE8BD",SideKind.Chat);
        Chat.IsEnabled=!page.ReadOnlyHistory;
        Files=Tile(1,"Файлы","\uE8B7",SideKind.Files);
        Terminal=Tile(2,"Терминал","\uE756",SideKind.Terminal);
        Terminal.IsEnabled=!page.ReadOnlyHistory&&Directory.Exists(folder);
        LinkMenu(more,()=>new (string,Action)[]{
            ("Открыть страницу",()=>Query.Focus()),("Файлы",()=>open(SideKind.Files,""))
        }.Concat(page.ReadOnlyHistory?[]:new (string,Action)[]{
            ("Боковой чат",()=>open(SideKind.Chat,"")),("Терминал",()=>open(SideKind.Terminal,""))
        }));
        var previous=page.SideTabs.Where(t=>t.Closed&&t.Chat!=null).Reverse().ToList();
        if(previous.Count>0)
        {
            var title=Text("Закрытые чаты",12,"Muted",true);title.Margin=new Thickness(3,19,0,6);body.Children.Add(title);
            foreach(var tab in previous)
            {
                var reopen=Btn(tab.Chat!.History.FirstOrDefault(e=>e.Role=="Вы")?.Text.ReplaceLineEndings(" ").Short(48) is {Length:>0} question?
                    question:tab.Chat.Draft.Length>0?tab.Chat.Draft.Short(48):tab.Chat.Title.Short(48),()=>restore(tab));
                reopen.HorizontalAlignment=HorizontalAlignment.Left;body.Children.Add(reopen);
            }
        }
    }

    static TextBlock Icon(string glyph,double size)
    {
        var i=Text(glyph,size,"Muted");i.FontFamily=new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");return i;
    }
    void Cancel(){search?.Cancel();search?.Dispose();search=null;}
    void Submit()
    {
        var text=Query.Text.Trim();
        if(text==""){Query.Focus();return;}
        if(hits.FirstOrDefault(x=>x.Name.Equals(text,StringComparison.OrdinalIgnoreCase)) is {} exact&&!text.Contains("://"))
            OpenFile(exact);
        else if(SideBrowser.Parse(text) is {} url)open(SideKind.Browser,url.AbsoluteUri);
        else if(hits.Count>0)OpenFile(hits[0]);
        else if(!text.Contains("://"))Find(true);
    }
    void OpenFile(FileSystemInfo file)=>open(SideKind.Files,Path.GetRelativePath(folder,file.FullName));
    async void Find(bool enter=false)
    {
        Cancel();hits=[];results.Children.Clear();
        var query=Query.Text.Trim();
        hint.Visibility=Visibility.Collapsed;
        if(query=="")return;
        if(query.Contains("://"))
        {
            if(SideBrowser.Parse(query)==null){hint.Text="Укажите адрес HTTP или HTTPS.";hint.Visibility=Visibility.Visible;}
            return;
        }
        search=new();
        var token=search.Token;
        try
        {
            if(!enter)await Task.Delay(220,token);
            var found=await Task.Run(()=>MainWindow.FindProjectFiles(folder,query,token)
                .Where(x=>!x.Attributes.HasFlag(FileAttributes.ReparsePoint)).OrderByDescending(x=>x.Name.Equals(query,StringComparison.OrdinalIgnoreCase))
                .Take(6).ToList(),token);
            if(token.IsCancellationRequested)return;
            hits=found;
            if(enter&&hits.Count!=0){OpenFile(hits[0]);return;}
            if(hits.Count==0&&SideBrowser.Parse(query)==null){hint.Text="Совпадений в проекте нет.";hint.Visibility=Visibility.Visible;}
            foreach(var file in hits)
            {
                var label=Path.GetRelativePath(folder,file.FullName);
                var b=Btn(label.Short(64),()=>OpenFile(file),"",label);
                b.HorizontalContentAlignment=HorizontalAlignment.Left;
                results.Children.Add(b);
            }
        }
        catch(Exception ex){if(!token.IsCancellationRequested){hint.Text=ex.Message.Short();hint.Visibility=Visibility.Visible;}}
    }
}
