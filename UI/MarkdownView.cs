using System.Diagnostics;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using Markdig;
using Markdig.Extensions.TaskLists;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using Md=Markdig.Syntax;
using Tables=Markdig.Extensions.Tables;
using W=System.Windows.Documents;
using Inline=System.Windows.Documents.Inline;
using Block=System.Windows.Documents.Block;

namespace VibeCoder;

// Render the syntax tree directly to WPF. Markdown is always stored as the original source.
internal sealed partial class MarkdownView : RichTextBox
{
    static readonly MarkdownPipeline Pipeline=new MarkdownPipelineBuilder().UsePipeTables().UseTaskLists()
        .UseEmphasisExtras().UseAutoLinks().UsePreciseSourceLocation().DisableHtml().Build();
    static readonly FontFamily Mono=new("Cascadia Mono, Consolas");
    CancellationTokenSource? colorWork;
    readonly List<Task> pending=[];
    internal Task Highlighted {get;private set;}=Task.CompletedTask;
    internal Action<ResultFile>? OpenNoteImage {get;set;}
    readonly Dictionary<string,BitmapSource> noteImages=[];
    readonly List<Image> visibleImages=[];
    readonly List<(int Start,int End,Block Element)> anchors=[];

    internal Action<SourceLink>? OpenSource {get;set;}
    ReplyPictures? previews;
    internal MarkdownView(string text="",bool embedded=false,Action<SourceLink>? openSource=null,ReplyPictures? pictures=null)
    {
        OpenSource=openSource;
        IsReadOnly=true;IsDocumentEnabled=true;IsUndoEnabled=false;
        BorderThickness=new Thickness(0);Padding=new Thickness(0);
        Background=Brushes.Transparent;Foreground=Paint("Ink");
        SelectionBrush=Paint("Brand");SelectionOpacity=.23;
        HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled;
        SizeChanged+=(_,e)=>{
            if(e.WidthChanged)foreach(var image in visibleImages)image.MaxWidth=ImageWidth;
        };
        VerticalScrollBarVisibility=embedded?ScrollBarVisibility.Disabled:ScrollBarVisibility.Auto;
        IsReadOnlyCaretVisible=false;
        if(embedded)
        {
            PreviewMouseWheel+=(_,e)=>{
                if(Parent is UIElement parent)
                {
                    e.Handled=true;
                    parent.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice,e.Timestamp,e.Delta)
                        {RoutedEvent=MouseWheelEvent,Source=parent});
                }
            };
        }
        previews=pictures;ShowMarkdown(text);previews=null;
    }
    internal void ShowMarkdown(string text)
    {
        colorWork?.Cancel();
        colorWork?.Dispose();
        colorWork=null;
        visibleImages.Clear();
        anchors.Clear();
        pending.Clear();
        citations=new();linkDepth=0;
        var offset=VerticalOffset;
        var document=new FlowDocument {FontFamily=new FontFamily("Segoe UI Variable Text, Segoe UI"),
            FontSize=15.5,PagePadding=new Thickness(0),LineHeight=23,TextAlignment=TextAlignment.Left,
            Foreground=Paint("Ink"),Background=Brushes.Transparent};
        try
        {
            if(text.Length>350000&&!VisualEditing)document.Blocks.Add(new Paragraph(new Run(text)));
            else
            {
                var parsed=Markdown.Parse(text,Pipeline);
                if(Citing)citations.Scan(parsed);
                previews?.Prepare(parsed,text.Length);
                previews?.Insert(document.Blocks,parsed,false);
                AddBlocks(document.Blocks,parsed);
            }
        }
        catch(Exception ex) when(ex is ArgumentException or InvalidOperationException or FormatException or IndexOutOfRangeException)
        {
            previews?.Placed.Clear();
            document.Blocks.Clear();document.Blocks.Add(new Paragraph(new Run(text)));
        }
        if(VisualEditing&&document.Blocks.Count==0)document.Blocks.Add(new Paragraph());
        Document=document;
        if(noteImages.Count>0)
        {
            var used=visibleImages.Select(image=>image.Source).ToHashSet();
            foreach(var key in noteImages.Keys.Where(key=>!used.Contains(noteImages[key])).ToList())noteImages.Remove(key);
        }
        Highlighted=Task.WhenAll(pending);
        if(offset>0)ScrollToVerticalOffset(offset);
    }
    void AddBlocks(BlockCollection output,ContainerBlock blocks,bool tight=false)
    {
        foreach(var b in blocks)
        {
            Block target;
            switch(b)
            {
                case HeadingBlock h:
                    citations.NextSection();
                    double size=h.Level switch {1=>26,2=>21,3=>18,_=>16};
                    var heading=new Paragraph{FontSize=size,LineHeight=size*1.35,FontWeight=FontWeights.SemiBold,
                        Margin=new Thickness(0,output.Count==0?0:12,0,9),Tag=h.Level};
                    Inlines(heading.Inlines,h.Inline);output.Add(heading);
                    previews?.Insert(output,h,tight);
                    if(OpenSource!=null)anchors.Add((h.Span.Start,h.Span.End,heading));
                    continue;
                case CodeBlock code:
                    var source=code.Lines.ToString().TrimEnd('\r','\n');
                    var para=new Paragraph(new Run(source))
                    {
                        FontFamily=Mono,FontSize=13.5,LineHeight=20,Padding=new Thickness(13,10,13,10),
                        Background=Paint("Code"),BorderThickness=new Thickness(2,0,0,0),BorderBrush=Paint("Edge")
                    };
                    var language=(code as FencedCodeBlock)?.Info??"";
                    para.Tag=new CodeStyle(language);
                    if(!VisualEditing)
                    {
                        colorWork??=new CancellationTokenSource();
                        pending.Add(CodeHighlight.Apply(para,source,language,colorWork.Token));
                    }
                    target=para;break;
                case QuoteBlock quote:
                    var section=new Section {BorderBrush=Paint("Brand"),BorderThickness=new Thickness(3,0,0,0),
                        Padding=new Thickness(13,7,10,4),Background=Paint("Quiet")};
                    AddBlocks(section.Blocks,quote,true);target=section;break;
                case ListBlock list:
                    var items=new W.List {MarkerStyle=list.IsOrdered?TextMarkerStyle.Decimal:TextMarkerStyle.Disc,
                        Padding=new Thickness(23,0,0,0),MarkerOffset=6};
                    if(list.IsOrdered&&int.TryParse(list.OrderedStart,out var start)&&start>0)items.StartIndex=start;
                    bool tasks=false;
                    foreach(var child in list.OfType<ListItemBlock>())
                    {
                        var item=new ListItem{Margin=new Thickness(0,0,0,2)};
                        if(child.FirstOrDefault() is ParagraphBlock line&&line.Inline?.FirstChild is TaskList)tasks=true;
                        AddBlocks(item.Blocks,child,true);
                        items.ListItems.Add(item);
                    }
                    if(tasks){items.MarkerStyle=TextMarkerStyle.None;items.Padding=new Thickness(0);}
                    target=items;break;
                case ThematicBreakBlock:
                    target=new Paragraph{Tag="rule",BorderBrush=Paint("Edge"),BorderThickness=new Thickness(0,1,0,0),LineHeight=2};break;
                case Tables.Table table:
                    var grid=new W.Table {CellSpacing=0,FontSize=14};
                    var rows=new TableRowGroup();grid.RowGroups.Add(rows);
                    foreach(var tr in table.OfType<Tables.TableRow>())
                    {
                        var row=new W.TableRow{Background=tr.IsHeader?Paint("Quiet"):Brushes.Transparent,
                            FontWeight=tr.IsHeader?FontWeights.SemiBold:FontWeights.Normal};
                        foreach(var tc in tr.OfType<Tables.TableCell>())
                        {
                            var cell=new W.TableCell {Padding=new Thickness(9,6,9,5),BorderBrush=Paint("Edge"),
                                BorderThickness=new Thickness(0,0,0,1),ColumnSpan=Math.Max(1,tc.ColumnSpan)};
                            AddBlocks(cell.Blocks,tc,true);row.Cells.Add(cell);
                        }
                        rows.Rows.Add(row);
                    }
                    if(rows.Rows.Count>0&&rows.Rows[0].Cells.Count>1)
                    {
                        var first=rows.Rows[0].Cells[0];
                        if(new TextRange(first.ContentStart,first.ContentEnd).Text.Trim() is "№" or "#")
                            grid.Columns.Add(new TableColumn{Width=new GridLength(46)});
                    }
                    target=grid;break;
                case LeafBlock leaf:
                    var p=new Paragraph();
                    if(leaf.Inline!=null)Inlines(p.Inlines,leaf.Inline);else p.Inlines.Add(leaf.Lines.ToString());
                    target=p;break;
                case ContainerBlock children:AddBlocks(output,children,tight);continue;
                default:continue;
            }
            target.Margin=new Thickness(0,0,0,tight?2:10);
            output.Add(target);
            if(b is LeafBlock paragraph)previews?.Insert(output,paragraph,tight);
            if(OpenSource!=null&&b is LeafBlock)anchors.Add((b.Span.Start,b.Span.End,target));
        }
    }

    internal void RevealNode(MapNode node,ScrollViewer viewport)
    {
        var target=anchors.FirstOrDefault(b=>b.Start>=node.Start&&b.Start<node.Start+node.Length).Element
            ??anchors.FirstOrDefault(b=>b.Start<=node.Start&&b.End>=node.Start).Element??Document.Blocks.FirstBlock;
        if(target==null)return;
        IsInactiveSelectionHighlightEnabled=true;
        Selection.Select(target.ContentStart,target.ContentEnd);
        var rect=target.ContentStart.GetCharacterRect(LogicalDirection.Forward);
        if(!rect.IsEmpty)viewport.ScrollToVerticalOffset(viewport.VerticalOffset+TranslatePoint(rect.TopLeft,viewport).Y-35);
    }

    double ImageWidth=>Math.Max(32,ActualWidth-Padding.Left-Padding.Right-25);
    internal void RevealImage(int offset)
    {
        if(IsVisible)visibleImages.FirstOrDefault(image=>System.Windows.Automation.AutomationProperties.GetAutomationId(image)=="note-image-"+offset)?.BringIntoView();
    }
    Image Picture(string title,string url,int offset,string path)
    {
            if(!noteImages.TryGetValue(path,out var source))noteImages[path]=source=NoteImages.Read(path);
            var picture=new Image{Source=source,Tag=url,MaxHeight=460,MaxWidth=ImageWidth,Stretch=Stretch.Uniform,
                StretchDirection=StretchDirection.DownOnly,Cursor=Cursors.Hand,ToolTip=title+"  ·  Открыть во вкладке"};
            RenderOptions.SetBitmapScalingMode(picture,BitmapScalingMode.HighQuality);
            System.Windows.Automation.AutomationProperties.SetName(picture,title);
            System.Windows.Automation.AutomationProperties.SetAutomationId(picture,"note-image-"+offset);
            picture.MouseLeftButtonUp+=(_,e)=>{
                e.Handled=true;
                var name=string.Concat(title.Split(Path.GetInvalidFileNameChars()));
                OpenNoteImage?.Invoke(new ResultFile(name+Path.GetExtension(path),Results.Format(path)!,path));
            };
            visibleImages.Add(picture);
            return picture;
    }

    Inline NotePicture(LinkInline link,string path)
    {
        var title=link.FirstChild is LiteralInline label?label.Content.ToString():"Изображение";
        try
        {
            var picture=Picture(title,link.Url!,link.Span.Start,path);
            var container=new InlineUIContainer(picture);
            container.Tag=new ImageReference(title,link.Url!,link.Span.Start);
            container.BaselineAlignment=BaselineAlignment.Center;return container;
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or NotSupportedException or
            FormatException or ArgumentException or System.Runtime.InteropServices.COMException)
        {
            return new Run("Изображение недоступно · "+title){Foreground=Paint("Warning"),ToolTip=ex.Message,Tag=new ImageReference(title,link.Url!)};
        }
    }

    void Inlines(InlineCollection result,ContainerInline? source)
    {
        for(var part=source?.FirstChild;part!=null;part=part.NextSibling)
        {
            Inline? inline=null;
            switch(part)
            {
                case LiteralInline literal when Citing:
                    var value=literal.Content.ToString();int from=0;
                    foreach(var (index,length,found) in SourceLink.InText(value))
                    {
                        if(index>from)result.Add(new Run(value[from..index]));
                        result.Add(SourceHyperlink(citations.Resolve(found),new Run(value.Substring(index,length))));
                        from=index+length;
                    }
                    if(from<value.Length)inline=new Run(value[from..]);
                    break;
                case LiteralInline literal:inline=new Run(literal.Content.ToString());break;
                case CodeInline code when Citing&&SourceLink.FromText(code.Content) is {} cited:
                    inline=SourceHyperlink(citations.Resolve(cited),new Run(code.Content){FontFamily=Mono,FontSize=14,Background=Paint("Code")});break;
                case LineBreakInline:inline=new LineBreak();break;
                case HtmlEntityInline entity:inline=new Run(entity.Transcoded.ToString());break;
                case TaskList task:inline=new Run(task.Checked?"☑ ":"☐ "){Foreground=Paint("Brand"),FontFamily=new FontFamily("Segoe UI Symbol")};break;
                case CodeInline code:
                    inline=new Run(code.Content){FontFamily=Mono,FontSize=14,Foreground=Paint("Brand"),Background=Paint("Code")};break;
                case EmphasisInline em:
                    var span=new Span();
                    if(em.DelimiterChar=='~')span.TextDecorations=TextDecorations.Strikethrough;
                    else if(em.DelimiterChar=='=')span.Background=Paint("Tint");
                    else
                    {
                        if(em.DelimiterCount>=2)span.FontWeight=FontWeights.Bold;
                        if(em.DelimiterCount%2==1)span.FontStyle=FontStyles.Italic;
                    }
                    Inlines(span.Inlines,em);inline=span;break;
                case LinkInline {IsImage:true} picture when OpenNoteImage!=null&&NoteImages.Resolve(picture.Url) is {} path:
                    inline=NotePicture(picture,path);break;
                case LinkInline link:
                    var name=new Span();
                    // Text inside a link label must not become a nested Hyperlink.
                    linkDepth++;
                    try{Inlines(name.Inlines,link);}finally{linkDepth--;}
                    var caption=new TextRange(name.ContentStart,name.ContentEnd).Text;
                    if(!link.IsImage&&OpenSource!=null&&SourceLink.Parse(link.Url,caption) is {} target)
                    {
                        target=citations.Resolve(target);
                        var local=new Hyperlink{ToolTip=target.Path+(target.First>0?"\n"+target.Location:""),
                            TextDecorations=null,Foreground=Paint("Brand"),FontWeight=FontWeights.SemiBold,Tag=target};
                        local.Inlines.Add(new Run(target.IsFolder?"\uE8B7 ":"\uE8A5 "){FontFamily=new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),FontSize=13});
                        local.Inlines.Add(name);
                        var full=target.Caption(caption);
                        if(full.Length>caption.Length)local.Inlines.Add(new Run(full[caption.Length..]));
                        BindChatLink(local,_=>OpenSource?.Invoke(target));
                        BindSourceMenu(local,target,caption);
                        inline=local;
                    }
                    else inline=Link(name,link.Url);
                    if(VisualEditing&&link.Url!=null)inline.Tag=new LinkReference(link.Url,link.IsImage);
                    break;
                case AutolinkInline auto:inline=Link(new Run(auto.Url),auto.IsEmail?"mailto:"+auto.Url:auto.Url);break;
                case ContainerInline nested:Inlines(result,nested);break;
                default:inline=new Run(part.ToString());break;
            }
            if(inline!=null)result.Add(inline);
        }
    }
    int linkDepth;
    SourceLinkContext citations=new();
    bool Citing=>OpenSource!=null&&!VisualEditing&&linkDepth==0;
    Hyperlink SourceHyperlink(SourceLink target,Run text)
    {
        var link=new Hyperlink{ToolTip=target.Path+(target.First>0?"\n"+target.Location:"")+(target.Bare?"\nФайл будет найден в проекте по имени":""),
            TextDecorations=null,Foreground=Paint("Brand"),Tag=target};
        // The icon tells a citation from an ordinary code span such as `OrderId`.
        link.Inlines.Add(new Run(target.IsFolder?"\uE8B7 ":"\uE8A5 "){FontFamily=new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),FontSize=12});
        link.Inlines.Add(text);
        link.MouseEnter+=(_,_)=>link.TextDecorations=TextDecorations.Underline;
        link.MouseLeave+=(_,_)=>link.TextDecorations=null;
        BindChatLink(link,_=>OpenSource?.Invoke(target));
        BindSourceMenu(link,target,text.Text);
        return link;
    }
    void BindChatLink(Hyperlink link,Action<ChatPane> navigate)
    {
        link.AddHandler(FrameworkElement.RequestBringIntoViewEvent,
            new RequestBringIntoViewEventHandler(BringLinkIntoView));
        link.Click+=(_,e)=>{
            e.Handled=true;
            NavigateChatLink(link,navigate);
        };
    }

    void BringLinkIntoView(object sender,RequestBringIntoViewEventArgs e)
    {
        if(sender is not Hyperlink link||e.TargetObject!=link||!e.TargetRect.IsEmpty)return;
        // On mouse-down the inner RichTextBox scroll viewer translates a focused
        // Hyperlink to (0,0). The outer chat then moves before mouse-up can click it.
        e.Handled=true;
        if(link.IsMouseOver||!IsLoaded)return;
        // Keyboard navigation still needs to reveal links outside the viewport.
        var rect=link.ContentStart.GetCharacterRect(LogicalDirection.Forward);
        if(!rect.IsEmpty)BringIntoView(rect);
    }

    void NavigateChatLink(Hyperlink link,Action<ChatPane> navigate)
    {
        // Opening the side pane can reflow thousands of lines above the link.
        // Anchor to the text itself, not the old pixel offset of the whole reply.
        if(ParentChat() is not {} chat)return;
        if(!IsVisible){navigate(chat);return;}
        var viewport=chat.ConversationScroll;
        var document=Document;
        double LinkTop()
        {
            var rect=link.ContentStart.GetCharacterRect(LogicalDirection.Forward);
            return rect.IsEmpty?double.NaN:TranslatePoint(rect.TopLeft,chat).Y;
        }
        double y=LinkTop(),width=ActualWidth;
        navigate(chat);
        if(!double.IsFinite(y))return;
        Dispatcher.InvokeAsync(()=>{
            if(!IsVisible||!IsLoaded||Document!=document||Math.Abs(width-ActualWidth)<.5||!chat.IsAncestorOf(this))return;
            double change=LinkTop()-y;
            if(double.IsFinite(change)&&Math.Abs(change)>.5)
                viewport.ScrollToVerticalOffset(viewport.VerticalOffset+change);
        },System.Windows.Threading.DispatcherPriority.Loaded);
    }

    static void OpenExternal(Uri uri)
    {
        try{Process.Start(new ProcessStartInfo(uri.AbsoluteUri){UseShellExecute=true});}
        catch(System.ComponentModel.Win32Exception ex){MessageBox.Show(ex.Message,"Ссылка");}
    }

    Inline Link(Inline label,string? url)
    {
        if(OpenSource!=null&&SourceLink.SheetAddress(url) is {} sheet)
        {
            var linked=new Hyperlink(label){Tag=url,ToolTip=url,Foreground=Paint("Brand")};
            void Open()=>NavigateChatLink(linked,chat=>chat.OpenSheetAddress(sheet));
            BindChatLink(linked,chat=>chat.OpenSheetAddress(sheet));
            BindMenu(linked,()=>{
                var menu=new LinkMenuItems(ParentChat());
                menu.Add(sheet.Anchor==""?"Открыть лист карты":"Перейти к узлу карты","\uE8F1",Open);
                menu.Copy("Ссылку",url!);
                menu.Copy("Текст ссылки",new TextRange(linked.ContentStart,linked.ContentEnd).Text);
                return menu.Menu;
            });
            return linked;
        }
        if(SourceLink.External(url) is not {} uri)return label;
        if(OpenSource!=null&&uri.Scheme!="mailto")
        {
            // A chat click has one destination. Do not also trigger WPF's NavigateUri handler.
            var web=new Hyperlink(label){Tag=uri,Foreground=Paint("Brand"),
                ToolTip=uri.AbsoluteUri+"\nОткрыть справа · Ctrl + щелчок — во внешнем браузере"};
            BindChatLink(web,chat=>chat.OpenWeb(uri,Keyboard.Modifiers,OpenExternal));
            BindUrlMenu(web,uri);
            return web;
        }
        var link=new Hyperlink(label){NavigateUri=uri,ToolTip=uri.AbsoluteUri,Foreground=Paint("Brand")};
        link.RequestNavigate+=(_,e)=>{e.Handled=true;OpenExternal(uri);};
        if(!VisualEditing)BindUrlMenu(link,uri);
        return link;
    }
}
