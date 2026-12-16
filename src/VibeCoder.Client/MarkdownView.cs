using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace VibeCoder.Client;

public sealed partial class WorkspaceView
{
    static readonly MarkdownPipeline markdown=new MarkdownPipelineBuilder().DisableHtml().Build();
    static Control RichText(LeafBlock block,double size=14,bool heading=false)
    {
        var label=new SelectableTextBlock{Foreground=Ink,FontSize=size,LineHeight=size*1.52,TextWrapping=TextWrapping.Wrap};
        void Add(Markdig.Syntax.Inlines.Inline node,bool bold=false,bool italic=false,bool link=false)
        {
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
                    "SyntaxComment"=>Muted,"SyntaxKeyword"=>Color("#C4A5FF"),"SyntaxString"=>Color("#B0E5A0"),
                    "SyntaxNumber" or "SyntaxConstant"=>Warn,"SyntaxFunction"=>Color("#92CAFF"),_=>Accent
                };
                code.Inlines!.Add(new Avalonia.Controls.Documents.Run(source[token.Start..token.End]){Foreground=ink});
                start=token.End;
            }
            if(start<source.Length)code.Inlines!.Add(source[start..]);
        }
        _=Run(Highlight);
        return Box(Stack(Columns("*,Auto",Single(language??"Код",12,Muted,true),copy),code),BackgroundColor);
    }

    Control Formatted(string source)
    {
        if(source.Length>120_000)return Paragraph(source);
        try
        {
            Control Render(Block block)=>block switch {
                HeadingBlock h=>RichText(h,Math.Max(15,24-2*h.Level),true),
                CodeBlock b=>Snippet(b.Lines.ToString(),(b as FencedCodeBlock)?.Info),
                LeafBlock b when b.Inline!=null=>RichText(b),
                ThematicBreakBlock=>new Border{Height=1,Background=Divider},
                QuoteBlock q=>Box(Stack(q.Select(Render).ToArray()),Raised),
                ListBlock list=>Stack(list.Select((item,index)=>Columns("Auto,*",
                    new TextBlock{Text=list.IsOrdered?(index+1)+".":"•",Foreground=Accent,Margin=new Thickness(4,2)},Render(item))).ToArray()),
                ContainerBlock group=>Stack(group.Select(Render).ToArray()),
                _=>Paragraph(source[block.Span.Start..(block.Span.End+1)])
            };
            var doc=Markdown.Parse(source,markdown);
            return doc.Count>400?Paragraph(source):Render(doc);
        }
        catch(Exception ex) when(ex is not OutOfMemoryException){return Paragraph(source);}
    }

    Control NoteBody(TextBox text)
    {
        var content=new Grid();
        var preview=Scroll(new Border());
        var toolbar=new WrapPanel();
        var editor=Rows("Auto,*",toolbar,text);
        var mode=Select(text.IsReadOnly?["Просмотр"]:narrow?["Markdown","Просмотр"]:["Markdown","Просмотр","Рядом"],
            text.IsReadOnly?0:narrow?0:2);
        void Wrap(string left,string right="")
        {
            int from=Math.Min(text.SelectionStart,text.SelectionEnd);
            string selection=text.SelectedText??"";
            text.SelectedText=left+selection+right;
            text.Focus();text.SelectionStart=from+left.Length;text.SelectionEnd=from+left.Length+selection.Length;
        }
        foreach(var (label,left,right) in new[]{("H","# ",""),("B","**","**"),("I","*","*"),("•","- ",""),("</>","~~~\n","\n~~~")})
            toolbar.Children.Add(Mini(label,()=>Wrap(left,right)));
        bool pending=false;
        void Render()
        {
            pending=false;
            if(preview.IsVisible)preview.Content=Box(Formatted(text.Text??""),Panel,16);
        }
        void Layout()
        {
            int index=text.IsReadOnly?1:mode.SelectedIndex;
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
        mode.SelectionChanged+=(_,_)=>Layout();Layout();
        return Rows("Auto,*",mode,content);
    }
}
