using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Markdig;
using VibeCoder.Runtime;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace VibeCoder.Client;

public sealed partial class WorkspaceView
{
    static readonly MarkdownPipeline markdown=new MarkdownPipelineBuilder().UsePreciseSourceLocation().UseAutoLinks().DisableHtml().Build();
    Control RichText(LeafBlock block,double size=14,bool heading=false,Action<SourceLink>? jump=null,SourceLinkContext? citations=null)
    {
        if(heading)citations?.NextSection();
        var label=new SelectableTextBlock{Foreground=Ink,FontSize=size,LineHeight=size*1.52,TextWrapping=TextWrapping.Wrap};
        void Add(Markdig.Syntax.Inlines.Inline node,bool bold=false,bool italic=false,bool link=false)
        {
            void Insert(Button button)
            {
                button.MinHeight=0;button.Padding=new Thickness(0);button.MaxWidth=compact?290:460;
                label.Inlines!.Add(new InlineUIContainer{Child=button});
            }
            if(node is LinkInline {IsImage:false} reference)
            {
                var name=string.Concat(reference.Descendants().Select(x=>x switch{LiteralInline l=>l.Content.ToString(),CodeInline c=>c.Content,_=>""}));
                if(jump!=null&&SourceLink.Parse(reference.Url,name) is {} target)
                {
                    target=citations?.Resolve(target)??target;
                    Insert(FileLinkButton(target,target.Caption(name),size,jump));return;
                }
                if(ExternalButton(reference.Url,name,size) is {} external){Insert(external);return;}
            }
            if(node is AutolinkInline auto&&ExternalButton(auto.IsEmail?"mailto:"+auto.Url:auto.Url,auto.Url,size) is {} button)
            {Insert(button);return;}
            if(jump!=null&&!link&&node is CodeInline code&&SourceLink.FromText(code.Content) is {} cited)
            {
                Insert(FileLinkButton(citations?.Resolve(cited)??cited,code.Content,size,jump));return;
            }
            if(jump!=null&&!link&&node is LiteralInline literal)
            {
                string text=literal.Content.ToString();
                int start=0;
                foreach(var (index,length,found) in SourceLink.InText(text))
                {
                    if(index>start)label.Inlines!.Add(new Avalonia.Controls.Documents.Run(text[start..index]){
                        FontWeight=bold||heading?FontWeight.SemiBold:FontWeight.Normal,FontStyle=italic?FontStyle.Italic:FontStyle.Normal});
                    Insert(FileLinkButton(citations?.Resolve(found)??found,text.Substring(index,length),size,jump));
                    start=index+length;
                }
                if(start>0)
                {
                    if(start<text.Length)label.Inlines!.Add(new Avalonia.Controls.Documents.Run(text[start..]){
                        FontWeight=bold||heading?FontWeight.SemiBold:FontWeight.Normal,FontStyle=italic?FontStyle.Italic:FontStyle.Normal});
                    return;
                }
            }
            if(node is ContainerInline group)
            {
                foreach(var child in group)Add(child,bold||node is EmphasisInline{DelimiterCount:2},
                    italic||node is EmphasisInline{DelimiterCount:1},link||node is LinkInline);
                return;
            }
            var value=node switch {
                LiteralInline l=>l.Content.ToString(),CodeInline c=>c.Content,
                LineBreakInline b=>b.IsHard?"\n":" ",HtmlEntityInline e=>e.Transcoded.ToString(),_=>node.ToString()
            };
            var span=new Avalonia.Controls.Documents.Run(value??""){FontWeight=bold||heading?FontWeight.SemiBold:FontWeight.Normal,
                FontStyle=italic?FontStyle.Italic:FontStyle.Normal,Foreground=link||node is CodeInline?Accent:Ink};
            if(node is CodeInline)span.FontFamily=new FontFamily("Menlo, DejaVu Sans Mono, monospace");
            label.Inlines!.Add(span);
        }
        if(block.Inline!=null)Add(block.Inline);
        return label;
    }

    Control Snippet(string source,string? language)
    {
        var code=(SelectableTextBlock)Code(source,Ink);
        var copy=Mini("Копировать",()=>_=Run(async ()=>{
            if(TopLevel.GetTopLevel(this)?.Clipboard is {} clipboard)
            {
                await clipboard.SetTextAsync(source);Notice("Код скопирован");
            }
        }));
        async Task Highlight()
        {
            var tokens=await CodeHighlight.Tokens(source,language,default);
            if(tokens.Count==0||disposed)return;
            code.Text=null;
            int start=0;
            foreach(var token in tokens)
            {
                if(token.Start>start)code.Inlines!.Add(source[start..token.Start]);
                var ink=token.Style switch {
                    "SyntaxComment"=>Muted,"SyntaxKeyword"=>Keyword,"SyntaxString"=>Quoted,
                    "SyntaxNumber" or "SyntaxConstant"=>Warn,"SyntaxFunction"=>Function,_=>Accent
                };
                code.Inlines!.Add(new Avalonia.Controls.Documents.Run(source[token.Start..token.End]){Foreground=ink});
                start=token.End;
            }
            if(start<source.Length)code.Inlines!.Add(source[start..]);
        }
        _=Run(Highlight);
        return Box(Stack(Columns("*,Auto",Single(language??"Код",12,Muted,true),copy),code),CodePaper);
    }

    Control Formatted(string source,Action<SourceLink>? jump=null,MapNode? highlight=null,
        Material[]? pictures=null,Func<Material,Control>? preview=null)
    {
        Control Fallback()
        {
            if(highlight==null)return Paragraph(source);
            var part=Box(Paragraph(source.Substring(highlight.Start,highlight.Length)),Tint,6);
            var lines=Stack(Paragraph(source[..highlight.Start]),part,Paragraph(source[(highlight.Start+highlight.Length)..]));
            Dispatcher.UIThread.Post(()=>part.BringIntoView(),DispatcherPriority.Background);
            return lines;
        }
        if(source.Length>120_000)return Fallback();
        try
        {
            var citations=new SourceLinkContext();
            var doc=Markdown.Parse(source,markdown);
            if(doc.Count>400)return Fallback();
            if(jump!=null)citations.Scan(doc);
            var positions=pictures==null?null:ChatText.PictureBlocks(doc,
                pictures.Where(Picture).Select(p=>(p,p.PreviewOffset,p.Offset)),source.Length);
            Control? anchor=null;
            Control Render(Block block)
            {
                var content=Make(block);
                if(preview!=null&&positions?.TryGetValue(block,out var items)==true)
                    content=block==doc?Stack([..items.Select(preview),content]):Stack([content,..items.Select(preview)]);
                if(anchor==null&&highlight!=null&&block is LeafBlock&&block.Span.Start>=highlight.Start&&
                    block.Span.Start<highlight.Start+highlight.Length)return anchor=Box(content,Tint,6);
                return content;
            }
            Control Make(Block block)=>block switch {
                HeadingBlock h=>RichText(h,Math.Max(15,24-2*h.Level),true,jump,citations),
                CodeBlock b=>Snippet(b.Lines.ToString(),(b as FencedCodeBlock)?.Info),
                LeafBlock b when b.Inline!=null=>RichText(b,jump:jump,citations:citations),
                ThematicBreakBlock=>new Border{Height=1,Background=Divider},
                QuoteBlock q=>Box(Stack(q.Select(Render).ToArray()),Raised),
                ListBlock list=>Stack(list.Select((item,index)=>Columns("Auto,*",
                    new TextBlock{Text=list.IsOrdered?(index+1)+".":"•",Foreground=Accent,Margin=new Thickness(4,2)},Render(item))).ToArray()),
                ContainerBlock group=>Stack(group.Select(Render).ToArray()),
                _=>Paragraph(source[block.Span.Start..(block.Span.End+1)])
            };
            var view=Render(doc);
            if(highlight!=null)
            {
                if(anchor==null)return Fallback();
                Dispatcher.UIThread.Post(()=>anchor.BringIntoView(),DispatcherPriority.Background);
            }
            return view;
        }
        catch(Exception ex) when(ex is not OutOfMemoryException){return Fallback();}
    }

    Control NoteBody(TextBox text)
    {
        var content=new Grid();
        var preview=Scroll(new Border());
        var toolbar=Formatting(text);
        var editor=Rows("Auto,*",toolbar,text);
        var mode=Row();mode.Spacing=2;
        int choice=text.IsReadOnly?1:narrow?0:2;
        bool pending=false;
        void Render()
        {
            pending=false;
            if(preview.IsVisible)preview.Content=Box(Formatted(text.Text??""),Panel,16);
        }
        void Layout()
        {
            int index=choice;
            foreach(Button button in mode.Children)
            {
                bool active=(int)button.Tag! == choice;
                button.Background=active?Paper:Brushes.Transparent;
                button.Foreground=active?Accent:Muted;
            }
            preview.IsVisible=index!=0;editor.IsVisible=index!=1;
            content.ColumnDefinitions=new ColumnDefinitions(index==2?"*,*":"*");
            content.ColumnSpacing=10;Grid.SetColumn(preview,index==2?1:0);
            Render();
        }
        text.TextChanged+=(_,_)=>{
            if(!pending&&preview.IsVisible)
            {
                pending=true;
                DispatcherTimer.RunOnce(()=>{if(!disposed&&content.Parent!=null)Render();},TimeSpan.FromMilliseconds(210));
            }
        };
        content.Children.Add(editor);content.Children.Add(preview);
        string[] labels=["Markdown","Просмотр","Рядом"];
        foreach(int i in text.IsReadOnly?new[]{1}:narrow?[0,1]:[0,1,2])
        {
            var button=ToolButton(labels[i],labels[i],()=>{choice=i;Layout();});
            button.Tag=i;button.MinHeight=31;mode.Children.Add(button);
        }
        var segmented=Box(mode,Raised,3,9);segmented.HorizontalAlignment=HorizontalAlignment.Left;
        Layout();return Rows("Auto,*",segmented,content);
    }
}
