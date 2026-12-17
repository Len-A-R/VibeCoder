using Microsoft.Win32;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

namespace VibeCoder;

internal sealed class JiraCard : DockPanel
{
    readonly MainWindow host;
    readonly PageState page;
    readonly CancellationToken lifetime;
    readonly bool automatic;
    readonly StackPanel sections=new(){Margin=new Thickness(24,16,24,24)};
    readonly ScrollViewer scroll=new(){VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
    readonly WrapPanel nav=new();
    readonly Button refresh;
    readonly TextBlock notice=Text("",12,"Muted");
    readonly StackPanel links=new();
    CancellationTokenSource? loading;
    JiraDetails? details;
    string loadedVersion="";
    bool applying;
    int generation;
    internal Func<JiraAttachment,CancellationToken,Task<byte[]?>> LoadThumbnail {get;set;}

    internal JiraCard(MainWindow host,PageState page,CancellationToken lifetime,bool automatic)
    {
        this.host=host;this.page=page;this.lifetime=lifetime;this.automatic=automatic;
        LoadThumbnail=(file,cancel)=>SameSite&&automatic?Jira.Thumbnail(host.Pref,file,cancel):Task.FromResult<byte[]?>(null);
        Background=Paint("Paper");
        var top=new StackPanel{Margin=new Thickness(18,9,16,4)};
        var line=new DockPanel();
        refresh=Btn("\uE72C",async ()=>await Reload(),"","Обновить карточку Jira");
        refresh.FontFamily=new FontFamily("Segoe Fluent Icons");refresh.FontSize=14;
        line.Place(refresh,System.Windows.Controls.Dock.Right);
        line.Place(Btn("Открыть Jira ↗",()=>Browse(page.Ticket)),System.Windows.Controls.Dock.Right);
        var key=Text(page.Ticket,14,"Brand",true);key.Margin=new Thickness(6,0,10,0);
        line.Place(key,System.Windows.Controls.Dock.Left);
        var status=Text("",12.5,"Brand",true);Bind(status,TextBlock.TextProperty,page,nameof(PageState.Status));
        status.Margin=new Thickness(6,0,6,0);
        var badge=PanelBox(status,"Tint",4);badge.BorderThickness=new Thickness(0);
        badge.HorizontalAlignment=HorizontalAlignment.Left;badge.VerticalAlignment=VerticalAlignment.Center;
        line.Children.Add(badge);top.Children.Add(line);
        nav.Margin=new Thickness(0,4,0,0);top.Children.Add(nav);
        notice.Margin=new Thickness(6,5,0,4);notice.Visibility=Visibility.Collapsed;top.Children.Add(notice);
        this.Place(top);
        this.Place(new Border{Background=Paint("Edge"),Height=1});
        scroll.Content=sections;Children.Add(scroll);
        Draw();
        Loaded+=(_,_)=>{page.PropertyChanged-=Changed;page.PropertyChanged+=Changed;Activate();};
        IsVisibleChanged+=(_,_)=>{if(IsVisible)Activate();};
        Unloaded+=(_,_)=>{page.PropertyChanged-=Changed;loading?.Cancel();};
    }

    bool SameSite=>!string.IsNullOrEmpty(page.Site)&&page.Site==host.Pref.Jira;
    void Changed(object? sender,PropertyChangedEventArgs e)
    {
        if(applying||e.PropertyName!=nameof(PageState.JiraInfo))return;
        Dispatcher.InvokeAsync(Activate,DispatcherPriority.Background);
    }
    void Activate()
    {
        if(!IsLoaded||!IsVisible||lifetime.IsCancellationRequested)return;
        DrawLinks();
        if(!SameSite){Message("Выбран другой сервер Jira. Показаны сохранённые данные.",true);return;}
        if(automatic&&loading==null&&(details==null||page.JiraInfo?.Updated!=loadedVersion))_=Reload();
    }
    void Message(string text,bool error=false)
    {
        notice.Text=text;notice.Foreground=Paint(error?"Error":"Muted");
        notice.Visibility=text==""?Visibility.Collapsed:Visibility.Visible;
    }
    async Task Reload()
    {
        if(!SameSite||loading!=null)return;
        using var cts=CancellationTokenSource.CreateLinkedTokenSource(lifetime);
        loading=cts;refresh.IsEnabled=false;
        Message("Загрузка сведений, вложений и комментариев…");
        try
        {
            var result=await Jira.Details(host.Pref,page.Ticket,cts.Token);
            if(!cts.IsCancellationRequested&&SameSite)ShowDetails(result);
        }
        catch(OperationCanceledException) when(cts.IsCancellationRequested){}
        catch(Exception ex){Message("Не удалось обновить карточку. "+ex.Message.Short(),true);}
        finally
        {
            loading=null;refresh.IsEnabled=true;
            if(cts.IsCancellationRequested&&!lifetime.IsCancellationRequested&&IsVisible&&IsLoaded)
                _=Dispatcher.InvokeAsync(Activate,DispatcherPriority.Background);
        }
    }

    internal void ShowDetails(JiraDetails data)
    {
        applying=true;
        try
        {
            Jira.ApplyFields(page,data.Fields);
            details=data;loadedVersion=page.JiraInfo?.Updated??"";
            Message("");Draw();
        }
        finally{applying=false;}
    }

    void Browse(string key)
    {
        try{Process.Start(new ProcessStartInfo(new Uri(Jira.Site(page.Site),"browse/"+Uri.EscapeDataString(key)).AbsoluteUri){UseShellExecute=true});}
        catch(Exception ex){Message(ex.Message,true);}
    }

    internal void Jump(FrameworkElement section)
    {
        scroll.UpdateLayout();
        var pos=section.TranslatePoint(new Point(),sections);
        scroll.ScrollToVerticalOffset(Math.Max(0,pos.Y+sections.Margin.Top-10));
    }
    void Section(string title,FrameworkElement start,int? count=null)
    {
        var label=count==null?title:$"{title}  {count}";
        var jump=Btn(label,()=>Jump(start));
        jump.Padding=new Thickness(7,5,7,5);jump.FontSize=12.5;jump.Foreground=Paint("Muted");
        jump.Tag=start;nav.Children.Add(jump);
    }
    TextBlock Heading(string title,int? count=null)
    {
        var divider=new Border{Background=Paint("Edge"),Height=1,Margin=new Thickness(0,18,0,14)};
        sections.Children.Add(divider);
        var heading=Text(count==null?title:$"{title}   ·   {count}",15,"Ink",true);
        heading.Margin=new Thickness(0,0,0,11);sections.Children.Add(heading);
        Section(title,heading,count);
        return heading;
    }
    void Draw()
    {
        generation++;
        sections.Children.Clear();nav.Children.Clear();
        var title=Text(page.Title,21,"Ink",true);title.LineHeight=27;
        sections.Children.Add(title);Section("Описание",title);
        var summary=Text(page.Usage,13,"Muted");summary.Margin=new Thickness(0,9,0,12);
        sections.Children.Add(summary);
        var actions=new WrapPanel{Margin=new Thickness(-3,0,0,14)};
        foreach(var a in MainWindow.Agents)
            actions.Children.Add(Btn("В "+a,()=>host.Chat(a,page.Ticket+"  "+page.Title+"\n\n"+page.Body,page.Ticket),"Tile"));
        actions.Children.Add(Btn("＋ Заметка",()=>host.Note("",page.Ticket,page.Ticket+" · Заметка")));
        sections.Children.Add(actions);
        if(string.IsNullOrWhiteSpace(page.Body))sections.Children.Add(Text("Нет описания",13,"Muted"));
        else sections.Children.Add(new MarkdownView(page.Body,true));
        if(details!=null)
        {
            Heading("Сведения");
            var facts=new UniformGrid{Columns=2};
            facts.SizeChanged+=(_,_)=>{
                var n=facts.ActualWidth<375?1:facts.ActualWidth>=825?3:2;
                if(facts.Columns!=n)facts.Columns=n;
            };
            foreach(var (label,value) in details.Attributes)
            {
                if(label is "Исполнитель" or "Приоритет")continue;
                if(label=="Создатель"&&details.Attributes.GetValueOrDefault("Автор")==value)continue;
                var cell=new StackPanel{Margin=new Thickness(0,2,12,10)};
                cell.Children.Add(Text(label,12,"Muted"));
                var content=Text(value,14);content.Margin=new Thickness(0,2,0,0);
                cell.Children.Add(content);facts.Children.Add(cell);
            }
            sections.Children.Add(facts);
            Heading("Вложения",details.Attachments.Count);
            if(details.Attachments.Count==0)sections.Children.Add(Text("Нет доступных вложений.",13,"Muted"));
            foreach(var file in details.Attachments)sections.Children.Add(AttachmentRow(file));
            Heading("Комментарии",details.CommentError==""?details.Comments.Count:null);
            if(details.CommentError!="")sections.Children.Add(Text("Комментарии загружены не полностью. "+details.CommentError,13,"Error"));
            else if(details.Comments.Count==0)sections.Children.Add(Text("Комментариев пока нет.",13,"Muted"));
            foreach(var comment in details.Comments)
            {
                var block=new StackPanel{Margin=new Thickness(0,3,0,12)};
                var by=new WrapPanel();
                var author=Text(comment.Author,13,"Brand",true);author.Margin=new Thickness(0,0,10,0);by.Children.Add(author);
                var time=Jira.Date(comment.Created);
                if(comment.Updated!=""&&comment.Created!=comment.Updated)time+="  ·  изменён "+Jira.Date(comment.Updated);
                by.Children.Add(Text(time,12,"Muted"));block.Children.Add(by);
                var body=new MarkdownView(comment.Body,true){Margin=new Thickness(0,6,0,0)};
                block.Children.Add(body);sections.Children.Add(block);
            }
        }
        Heading("Связи");sections.Children.Add(links);DrawLinks();
    }
    void DrawLinks()
    {
        links.Children.Clear();
        if(details!=null)foreach(var link in details.Links)
        {
            var related=host.Pages.FirstOrDefault(x=>x.Kind==Kind.Issue&&x.Site==page.Site&&x.Folder==page.Folder&&x.Ticket==link.Key);
            var b=Btn("",()=>{if(related!=null)host.Open(related);else Browse(link.Key);});
            b.Content=Text(link.Relation+"  ·  "+link.Key+"   "+link.Title+"   "+link.Status,13,"Brand");
            b.HorizontalContentAlignment=HorizontalAlignment.Left;links.Children.Add(b);
        }
        foreach(var d in host.Pages.Where(x=>x.Folder==page.Folder&&x.Ticket==page.Ticket&&!host.Catalog.Trash.Contains(x.Id)&&x.Kind is Kind.Chat or Kind.Note or Kind.Result))
        {
            var b=Btn("",()=>host.Open(d));
            b.Content=Text(d.Title+"   ·   "+d.Subtitle,13);
            b.HorizontalContentAlignment=HorizontalAlignment.Left;links.Children.Add(b);
        }
        if(links.Children.Count==0)links.Children.Add(Text("Нет связанных задач, диалогов или заметок.",13,"Muted"));
    }

    internal static string? PreviewFormat(string name)=>Path.GetExtension(name).ToLowerInvariant() switch
    {
        ".md" or ".markdown"=>"markdown",
        ".txt" or ".log" or ".sql" or ".cs" or ".pas" or ".json" or ".xml" or ".csv"=>"text",
        _=>Results.Format(name)
    };

    FrameworkElement AttachmentRow(JiraAttachment file)
    {
        var format=PreviewFormat(file.Name);
        var panel=new Grid();
        panel.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        panel.ColumnDefinitions.Add(new ColumnDefinition());
        panel.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        panel.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        panel.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        var buttons=new WrapPanel{VerticalAlignment=VerticalAlignment.Center};
        panel.Children.Add(buttons);
        var meta=new StackPanel{VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,5,0)};
        var name=Text(file.Name,13.5,"Ink",true);name.ToolTip=file.Name;
        meta.Children.Add(name);
        string info=string.Join("  ·  ",new[]{SizeLabel(file.Size),file.Author,Jira.Date(file.Created)}.Where(x=>x!=""));
        var sub=Text(info,11.8,"Muted");sub.Margin=new Thickness(0,3,0,0);meta.Children.Add(sub);
        Grid.SetColumn(meta,1);panel.Children.Add(meta);
        var rowGeneration=generation;
        var visual=new JiraAttachmentPreview(file,format!=null,lifetime,LoadThumbnail,()=>Fetch(format!=null));
        Grid.SetRowSpan(visual,2);panel.Children.Add(visual);
        void Layout(bool narrow)
        {
            visual.Resize(narrow);
            Grid.SetRow(buttons,narrow?1:0);Grid.SetColumn(buttons,narrow?1:2);
            buttons.Margin=narrow?new Thickness(-6,3,0,0):new Thickness(0);
        }
        Layout(false);
        panel.SizeChanged+=(_,e)=>{if(e.WidthChanged)Layout(e.NewSize.Width<460);};
        async void Fetch(bool preview)
        {
            if(!SameSite||!buttons.IsEnabled)return;
            string? destination=null;
            if(!preview)
            {
                var dialog=new SaveFileDialog {FileName=string.Concat(Path.GetFileName(file.Name).Split(Path.GetInvalidFileNameChars())),
                    Title="Сохранить вложение Jira",OverwritePrompt=true,Filter="Все файлы|*.*"};
                if(dialog.ShowDialog(Window.GetWindow(this))!=true)return;
                destination=dialog.FileName;
            }
            panel.IsEnabled=false;sub.Foreground=Paint("Muted");sub.Text="Загрузка…";
            try
            {
                var path=await Jira.Download(host.Pref,file,lifetime);
                if(lifetime.IsCancellationRequested)return;
                if(destination!=null)
                {
                    if(!path.Equals(destination,StringComparison.OrdinalIgnoreCase))File.Copy(path,destination,true);
                    host.Info("Вложение сохранено в "+destination);
                }
                else if(rowGeneration==generation&&IsVisible&&SameSite)
                    host.ResultTab(new ResultFile(file.Name,format!,path),page);
                sub.Text=info;
            }
            catch(Exception ex){sub.Text=ex.Message.Short(170);sub.Foreground=Paint("Error");}
            finally{panel.IsEnabled=true;}
        }
        if(format!=null)
        {
            var open=Btn("Просмотр",()=>Fetch(true));open.Foreground=Paint("Brand");
            open.Padding=new Thickness(6,5,6,5);buttons.Children.Add(open);
        }
        var save=Btn("\uE896",()=>Fetch(false),"","Сохранить вложение…");save.FontFamily=new FontFamily("Segoe Fluent Icons");
        save.Padding=new Thickness(7);buttons.Children.Add(save);
        var container=PanelBox(panel,"Rail",10);container.Margin=new Thickness(0,0,0,6);
        return container;
    }
    static string SizeLabel(long bytes)=>bytes>=1048576?$"{bytes/1048576d:0.#} МБ":bytes>=1024?$"{bytes/1024d:0.#} КБ":$"{bytes} Б";
}
