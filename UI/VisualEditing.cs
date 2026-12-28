using System.Windows.Documents;
using System.Windows.Input;
using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using W=System.Windows.Documents;
using Block=System.Windows.Documents.Block;
using Inline=System.Windows.Documents.Inline;

namespace VibeCoder;

internal sealed partial class MarkdownView
{
    internal void EnableEditing()
    {
        TextChanged+=(_,e)=>{
            if(e.UndoAction is UndoAction.Redo or UndoAction.Undo)RestorePictures();
        };
        PreviewTextInput+=RecognizeMarkup;
        PreviewKeyDown+=(_,e)=>{
            if(e.Key==Key.Enter&&Keyboard.Modifiers==ModifierKeys.None&&
                CaretPosition.Paragraph is {} p&&p.Tag is int or "quote" or CodeStyle)
            {
                e.Handled=true;
                using(DeclareChangeBlock())
                {
                    if(p.Tag is CodeStyle){CaretPosition=CaretPosition.InsertLineBreak();return;}
                    if(p.Tag is "quote"&&p.ContentStart.GetOffsetToPosition(p.ContentEnd)>2)
                    {CaretPosition=CaretPosition.InsertParagraphBreak();return;}
                    if(!Selection.IsEmpty)Selection.Text="";
                    if(new TextRange(p.ContentStart,p.ContentEnd).Text!="")CaretPosition=CaretPosition.InsertParagraphBreak();
                    if(CaretPosition.Paragraph is {} next)SetStyle(next,null);
                }
            }
        };
        DataObject.AddPastingHandler(this,(_,e)=>{
            var data=e.DataObject;
            var format=data.GetDataPresent(DataFormats.UnicodeText)?DataFormats.UnicodeText:DataFormats.Text;
            var markdown=data.GetDataPresent("text/markdown",false)?data.GetData("text/markdown",false) as string:null;
            if(data.GetDataPresent(format))e.FormatToApply=format;
            else if(markdown==null){e.CancelCommand();return;}
            var text=string.IsNullOrEmpty(markdown)?data.GetData(format) as string:markdown;
            if(text!=null&&PasteMarkdown(text))e.CancelCommand();
        });
    }

    void RestorePictures()
    {
        // WPF can substitute an empty Grid for a stream-backed Image during undo/redo.
        // Keep the link on the text element and restore just its display, outside the undo stack.
        var direction=LogicalDirection.Forward;
        for(var p=Document.ContentStart;p!=null;p=p.GetNextContextPosition(direction))
        {
            if(p.GetPointerContext(direction)!=TextPointerContext.ElementStart||
               p.GetAdjacentElement(direction) is not InlineUIContainer {Tag:ImageReference reference,Child:Grid grid}
               ||grid.Children.Count!=0||NoteImages.Resolve(reference.Url) is not {} path)continue;
            try{grid.Children.Add(Picture(reference.Title,reference.Url,reference.Offset,path));}
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or NotSupportedException)
            {grid.Children.Add(Text("Изображение недоступно",13,"Warning"));}
        }
    }

    static void SetStyle(Paragraph p,object? style)
    {
        p.Tag=style;
        var level=style as int?;
        var size=level switch{1=>26,2=>21,3=>18,>3=>16,_=>15.5};
        p.FontSize=style is CodeStyle?13.5:size;
        p.FontFamily=style is CodeStyle?Mono:new FontFamily("Segoe UI Variable Text, Segoe UI");
        p.LineHeight=level!=null?size*1.35:style is CodeStyle?20:23;
        p.FontWeight=level!=null?FontWeights.SemiBold:FontWeights.Normal;
        p.Margin=new Thickness(0,0,0,10);
        var inset=style is "quote" or CodeStyle;
        p.Padding=inset?new Thickness(12,7,10,7):new Thickness(0);
        p.Background=inset?Paint("Code"):Brushes.Transparent;
        p.BorderThickness=inset?new Thickness(3,0,0,0):new Thickness(0);
        p.BorderBrush=style is "quote"?Paint("Brand"):Paint("Edge");
    }
    void RecognizeMarkup(object sender,TextCompositionEventArgs e)
    {
        if(!Selection.IsEmpty||CaretPosition.Paragraph is not {} p||p.Tag is CodeStyle)return;
        if(e.Text==" "&&p.Parent is FlowDocument)
        {
            var prefix=new TextRange(p.ContentStart,CaretPosition).Text;
            if(prefix.Length is <1 or >6)return;
            var heading=prefix.All(c=>c=='#');
            if(!heading&&prefix is not ("-" or "*" or "1." or ">" or "[]" or "[ ]" or "[x]"))return;
            e.Handled=true;
            using(DeclareChangeBlock())
            {
                new TextRange(p.ContentStart,CaretPosition).Text="";
                if(heading)SetStyle(p,prefix.Length);
                else if(prefix==">")SetStyle(p,"quote");
                else if(prefix is "[]" or "[ ]" or "[x]")InsertText(prefix=="[x]"?"☑ ":"☐ ");
                else Apply(prefix=="1."?"ordered":"list");
            }
            return;
        }
        if(e.Text is not ("*" or "~")&&e.Text!=Backtick)return;
        var before=CaretPosition.GetTextInRun(LogicalDirection.Backward);
        if(before.Length<2)return;
        var marker=e.Text=="~"?"~~":e.Text==Backtick?Backtick:before.Contains("**")?"**":"*";
        string text=before+e.Text;
        if(!text.EndsWith(marker,StringComparison.Ordinal))return;
        int pos=text[..^marker.Length].LastIndexOf(marker,StringComparison.Ordinal);
        if(pos<0||pos+marker.Length>=text.Length-marker.Length)return;
        var body=text[(pos+marker.Length)..^marker.Length];
        if(body!=body.Trim()||body.Contains(marker[0]))return;
        var start=CaretPosition.GetPositionAtOffset(pos-before.Length);
        if(start==null)return;
        e.Handled=true;
        using(DeclareChangeBlock())
        {
            Selection.Select(start,CaretPosition);
            Selection.Text=body;
            var after=Selection.End;
            Selection.Select(after.GetPositionAtOffset(-body.Length)!,after);
            Apply(marker switch {"**"=>"bold","*"=>"italic","~~"=>"strike",_=>"code"});
            CaretPosition=Selection.End;
            Selection.ApplyPropertyValue(TextElement.FontWeightProperty,p.FontWeight);
            Selection.ApplyPropertyValue(TextElement.FontStyleProperty,FontStyles.Normal);
            Selection.ApplyPropertyValue(Inline.TextDecorationsProperty,new TextDecorationCollection());
            Selection.ApplyPropertyValue(TextElement.FontFamilyProperty,p.FontFamily);
        }
    }

    void InsertText(string text)
    {
        Selection.Text=text;CaretPosition=Selection.End;
    }

    void InsertParagraph(Block newBlock)
    {
        var current=CaretPosition.Paragraph;
        if(current==null){Document.Blocks.Add(newBlock);}
        else
        {
            var rest=CaretPosition.InsertParagraphBreak().Paragraph!;
            rest.SiblingBlocks!.InsertBefore(rest,newBlock);
            if(current.Parent==rest.Parent&&!current.Inlines.OfType<InlineUIContainer>().Any()&&new TextRange(current.ContentStart,current.ContentEnd).IsEmpty)
                current.SiblingBlocks!.Remove(current);
            CaretPosition=rest.ContentStart.GetInsertionPosition(LogicalDirection.Forward)!;
        }
    }

    internal void InsertPictures(string markup)
    {
        Focus();
        using(DeclareChangeBlock())
        {
            if(!Selection.IsEmpty)Selection.Text="";
            foreach(var link in Markdown.Parse(markup).Descendants<LinkInline>())
            {
                if(!link.IsImage||NoteImages.Resolve(link.Url) is not {} path)continue;
                var paragraph=new Paragraph(NotePicture(link,path)){Margin=new Thickness(0,5,0,10)};
                InsertParagraph(paragraph);
            }
        }
        CaretPosition.Paragraph?.BringIntoView();
    }

    internal void Apply(string op,string? language=null)
    {
        Focus();
        if(op=="bold"){EditingCommands.ToggleBold.Execute(null,this);return;}
        if(op=="italic"){EditingCommands.ToggleItalic.Execute(null,this);return;}
        if(op=="list"){EditingCommands.ToggleBullets.Execute(null,this);return;}
        if(op=="ordered"){EditingCommands.ToggleNumbering.Execute(null,this);return;}
        var p=CaretPosition.Paragraph??Selection.Start.GetInsertionPosition(LogicalDirection.Forward)?.Paragraph;
        if(p==null)return;
        using(DeclareChangeBlock())
        {
            switch(op)
            {
                case "heading":SetStyle(p,p.Tag is int?null:2);break;
                case "quote":
                    if(p.Parent is Section section&&section.Parent==Document)
                    {
                        foreach(var child in section.Blocks.Cast<Block>().ToArray())
                        {section.Blocks.Remove(child);Document.Blocks.InsertBefore(section,child);}
                        Document.Blocks.Remove(section);
                    }
                    else SetStyle(p,p.Tag is "quote"?null:"quote");
                    break;
                case "check":
                    var first=p.Inlines.FirstInline as Run;
                    if(first!=null&&first.Text.StartsWith('☐'))first.Text="☑"+first.Text[1..];
                    else if(first!=null&&first.Text.StartsWith('☑'))first.Text="☐"+first.Text[1..];
                    else {var tick=new Run("☐ ",p.ContentStart);CaretPosition=tick.ContentEnd;}
                    break;
                case "strike":
                    var old=Selection.GetPropertyValue(Inline.TextDecorationsProperty) as TextDecorationCollection;
                    Selection.ApplyPropertyValue(Inline.TextDecorationsProperty,old?.Count>0?new TextDecorationCollection():TextDecorations.Strikethrough);
                    break;
                case "code" when language==null&&!Selection.Text.Contains('\n'):
                    bool remove=Selection.GetPropertyValue(TextElement.FontFamilyProperty) is FontFamily font&&font.Source==Mono.Source;
                    Selection.ApplyPropertyValue(TextElement.FontFamilyProperty,remove?p.FontFamily:Mono);
                    Selection.ApplyPropertyValue(TextElement.BackgroundProperty,remove?Brushes.Transparent:Paint("Code"));
                    break;
                case "code":
                    var code=new Paragraph(new Run(Selection.Text==""?"":Selection.Text.TrimEnd('\r','\n')));
                    SetStyle(code,new CodeStyle(language??""));
                    if(!Selection.IsEmpty)Selection.Text="";
                    InsertParagraph(code);CaretPosition=code.ContentEnd.GetInsertionPosition(LogicalDirection.Backward)!;
                    break;
                case "link":
                    var url=Ask(Window.GetWindow(this),"Адрес ссылки","https://");
                    if(url==null)break;
                    if(!Uri.TryCreate(url,UriKind.Absolute,out var uri)||uri.Scheme is not ("https" or "http"))
                    {MessageBox.Show("Укажите ссылку, начинающуюся с https:// или http://.","VibeCoder");return;}
                    var name=Selection.Text.Length==0?url:Selection.Text;
                    Selection.Text="";
                    var link=new Hyperlink(new Run(name),CaretPosition){NavigateUri=uri,Foreground=Paint("Brand")};
                    CaretPosition=link.ElementEnd.GetInsertionPosition(LogicalDirection.Forward)!;
                    break;
                case "table":
                    var table=new W.Table {CellSpacing=0,FontSize=14};
                    var rows=new TableRowGroup();table.RowGroups.Add(rows);
                    for(int i=0;i<3;i++)
                    {
                        var row=new TableRow{Background=i==0?Paint("Quiet"):Brushes.Transparent,FontWeight=i==0?FontWeights.SemiBold:FontWeights.Normal};
                        foreach(var label in new[]{"Поле","Значение"})
                        {
                            var cell=new TableCell(new Paragraph(new Run(i==0?label:"")){Margin=new Thickness(0)})
                                {Padding=new Thickness(9,6,9,5),BorderBrush=Paint("Edge"),BorderThickness=new Thickness(0,0,0,1)};
                            row.Cells.Add(cell);
                        }
                        rows.Rows.Add(row);
                    }
                    InsertParagraph(table);
                    CaretPosition=rows.Rows[1].Cells[0].ContentStart.GetInsertionPosition(LogicalDirection.Forward)!;
                    break;
            }
        }
    }
}
