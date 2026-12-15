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
    }
}
