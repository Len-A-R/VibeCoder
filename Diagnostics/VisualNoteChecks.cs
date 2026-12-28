using System.Windows.Documents;
using System.Windows.Threading;
using System.Windows.Input;

namespace VibeCoder;

internal static partial class SelfTest
{
    static async Task VisualNoteChecks(MainWindow w)
    {
        async Task Layout()
        {
            await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
            w.UpdateLayout();
        }
        var original="Задачи на сегодня\r\n\r\nПроверить фильтры Jira\r\n\r\nПодготовить описание\r\n\r\nКартинка ниже";
        var note=w.Note(original,"","Рабочая заметка");
        await Layout();
        var editor=Descendants<MarkdownEditor>(w).First(x=>x.IsVisible&&x.DataContext==note);
        var visual=editor.Visual!;
        Check(editor.Mode=="visual"&&visual.IsVisible&&!editor.Source.IsVisible&&!editor.Preview.IsVisible&&!visual.IsReadOnly,"single visual editor selected by default");
        Check(note.Body==original,"opening visual note leaves Markdown unchanged");
        Paragraph At(int i)=>visual.Document.Blocks.OfType<Paragraph>().ElementAt(i);
        void Select(int i,int length)
        {
            var start=At(i).ContentStart.GetInsertionPosition(LogicalDirection.Forward)!;
            visual.Selection.Select(start,start.GetPositionAtOffset(length)!);
        }
        visual.Focus();
        Select(0,0);editor.Format("heading");
        Check(note.Body.StartsWith("## Задачи на сегодня")&&At(0).FontSize>18,"visual heading");
        Select(1,9);editor.Format("bold");await Layout();
        Check(note.Body.Contains("**Проверить**")&&visual.Selection.GetPropertyValue(TextElement.FontWeightProperty).Equals(FontWeights.Bold),"bold directly on selection");
        Select(2,11);editor.Format("italic");await Layout();
        Check(note.Body.Contains("*Подготовить*"),"visual italic");
        visual.CaretPosition=At(3).ContentEnd.GetInsertionPosition(LogicalDirection.Backward)!;
        editor.ImportImages([Path.Combine(Out,"start.png")]);
        await Layout();
        Check(note.Body.Contains("![start](")&&Descendants<Image>(visual).Count()==1,"visual picture inserted at caret");
        visual.Undo();await Layout();
        Check(!note.Body.Contains("![start]"),"visual undo image");
        visual.Redo();await Layout();
        Check(note.Body.Contains("![start]")&&Descendants<Image>(visual).Any(),"visual redo image");
        Select(2,0);editor.Format("check");await Layout();
        Check(note.Body.Contains("- [ ] "),"visual checkbox");
        visual.ScrollToHome();
        await Capture(w,"note-visual");
        var markdown=note.Body;
        editor.SetMode("edit");await Layout();
        Check(editor.Source.Text==markdown&&editor.Source.IsVisible,"visual to Markdown");
        editor.Source.AppendText("\r\n\r\n- Один\r\n- Два\r\n\r\n> Цитата\r\n\r\n~~~sql\r\nSELECT 42\r\n~~~");
        await Layout();
        var updated=note.Body;
        editor.SetMode("visual");await Layout();
        Check(visual.Document.Blocks.OfType<System.Windows.Documents.List>().Any()&&visual.Document.Blocks.OfType<Section>().Any(),"Markdown to visual with list and quote");
        Check(updated==note.Body,"switching back does not rewrite note");
        visual.CaretPosition=At(1).ContentEnd.GetInsertionPosition(LogicalDirection.Backward)!;
        visual.Selection.Text=" сегодня";
        await Layout();
        Check(note.Body.Contains("Jira сегодня")&&note.Body.Contains("SELECT 42")&&note.Body.Contains("![start]("),"editing preserves existing code and images");
        var prior=note.Body;
        w.Flush();
        Check(w.Db.Load().Single(x=>x.Id==note.Id).Body==prior,"visual edits saved to database");
        var blank=w.Note();
        await Layout();
        var fresh=Descendants<MarkdownEditor>(w).First(x=>x.IsVisible&&x.DataContext==blank);
        var photo=new DataObject();photo.SetData(DataFormats.Bitmap,NoteImages.Read(Path.Combine(Out,"start.png")));
        Check(fresh.PasteImages(photo)&&blank.Body.Contains("![Снимок]("),"paste screenshot directly into empty visual note");
        await Layout();
        Check(Descendants<Image>(fresh.Visual!).Any(),"pasted image visible in edit mode");
        fresh.SetMode("edit");fresh.Source.Text="Пример текста";
        fresh.SetMode("visual");await Layout();
        fresh.Visual!.SelectAll();fresh.Format("strike");await Layout();
        Check(blank.Body.Contains("~~Пример текста~~"),"visual strikethrough");
        fresh.Format("list");await Layout();
        Check(blank.Body.StartsWith("- "),"visual bulleted list");
        fresh.Format("ordered");await Layout();
        Check(blank.Body.StartsWith("1. "),"visual numbered list");
        void Typed(string prefix,string last)
        {
            fresh.SetMode("edit");fresh.Source.Text="";fresh.SetMode("visual");
            var target=fresh.Visual!;
            target.Focus();target.Selection.Text=prefix;
            target.CaretPosition=target.Document.ContentEnd.GetInsertionPosition(LogicalDirection.Backward)!;
            var input=new TextCompositionEventArgs(Keyboard.PrimaryDevice,new TextComposition(InputManager.Current,target,last))
                {RoutedEvent=TextCompositionManager.PreviewTextInputEvent};
            target.RaiseEvent(input);
        }
        Typed("##"," ");await Layout();
        Check(((Paragraph)fresh.Visual.Document.Blocks.FirstBlock).FontSize>18,"typing ## and space creates heading");
        Typed("**Привет*","*");await Layout();
        Check(blank.Body.Contains("**Привет**")&&new TextRange(fresh.Visual.Document.ContentStart,fresh.Visual.Document.ContentEnd).Text.Trim()=="Привет","typing Markdown bold");
        fresh.SetMode("edit");fresh.Source.Text="Данные";
        fresh.SetMode("visual");await Layout();
        fresh.Visual!.CaretPosition=fresh.Visual.Document.ContentEnd.GetInsertionPosition(LogicalDirection.Backward)!;
        fresh.Format("table");await Layout();
        Check(blank.Body.Contains("| Поле | Значение |")&&blank.Body.Contains("| --- | --- |"),"visual table");

        const string answer="""
            ## Контрольные ответы

            | № | Правильный результат |
            |---|---|
            | 1 | 2250 рублей, снижение на 150 рублей или 6,25% |
            | 2 | Синяя коробка |
            | 3 | Борис. Правду говорят Андрей и Виктор |
            | 4 | 110 кг, реальной недостачи нет |
            | 5 | Заменить `>` на `>=` |
            | 6 | A–B–C–D–E — 22 км. После закрытия дороги A–C–D–E — 24 км |
            | 7 | Наиболее вероятна неисправность блока питания |
            | 8 | Минимум 2,5 детали в час. При производительности 3 — успеют, за смену изготовят до 104 деталей |

            **Я бы начал с задач № 7, 4 и 8.** Они наиболее показательны для проверки временной шкалы.
            """;
        void Paste(string text)
        {
            var data=new DataObject(DataFormats.UnicodeText,text);
            var paste=new DataObjectPastingEventArgs(data,false,DataFormats.UnicodeText);
            fresh.Visual.RaiseEvent(paste);
            Check(paste.CommandCancelled,"Markdown paste replaces plain text insertion");
        }
        bool Rows(MarkdownView view)=>view.Document.Blocks.OfType<Table>().SingleOrDefault()?.RowGroups[0].Rows.Count==9;
        fresh.SetMode("edit");fresh.Source.Text="";fresh.SetMode("visual");await Layout();
        Paste(answer.ReplaceLineEndings("\r\n"));await Layout();
        Check(Rows(fresh.Visual)&&fresh.Visual.Document.Blocks.Count==3,"paste renders an eight-row table as one block");
        Check(blank.Body.ReplaceLineEndings("\n")==answer.ReplaceLineEndings("\n"),"Markdown table, heading, bold and inline code preserved without extra lines");
        await Capture(w,"note-pasted-table");
        fresh.Visual.Undo();await Layout();
        Check(string.IsNullOrWhiteSpace(blank.Body),"undo entire Markdown paste");
        fresh.Visual.Redo();await Layout();
        Check(Rows(fresh.Visual)&&blank.Body.Replace("| --- | --- |","|---|---|").ReplaceLineEndings("\n")==answer.ReplaceLineEndings("\n"),"redo Markdown paste");
        fresh.SetMode("split");await Layout();
        Check(Rows(fresh.Preview)&&fresh.Preview.Document.Blocks.OfType<Table>().Single().Columns[0].Width.Value<60,"split preview shows the pasted table with narrow numbering");
        await Capture(w,"note-pasted-split");
        var legacy=answer.ReplaceLineEndings("\r\n\r\n").Replace("*",@"\*").Replace("`",@"\`");
        fresh.Source.Text=legacy;fresh.SetMode("visual");await Layout();
        Check(Rows(fresh.Visual)&&blank.Body==legacy,"legacy doubled lines repaired for display only");
        fresh.SetMode("edit");fresh.Source.Text="ДоПосле";fresh.SetMode("visual");await Layout();
        var cursor=fresh.Visual.Document.Blocks.FirstBlock!.ContentStart.GetInsertionPosition(LogicalDirection.Forward)!.GetPositionAtOffset(2)!;
        fresh.Visual.CaretPosition=cursor;
        Paste("**вставка**");await Layout();
        Check(blank.Body=="До**вставка**После","inline Markdown inserted at caret without extra paragraphs");
        fresh.SetMode("edit");fresh.Source.Text="";fresh.SetMode("visual");await Layout();
        Paste("начало\nстрока\n\n```text\n| A | B |\n\n|---|---|\n\n| 1 | 2 |\n```\n\nконец");await Layout();
        Check(!fresh.Visual.Document.Blocks.OfType<Table>().Any()&&fresh.Visual.Document.Blocks.Count==3&&
            blank.Body.Contains("начало\r\nстрока")&&blank.Body.Contains("| A | B |\r\n\r\n|---|---|"),"single line breaks preserved, fenced code untouched");
    }
}
