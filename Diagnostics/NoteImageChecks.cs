using System.Windows.Documents;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace VibeCoder;

internal static partial class SelfTest
{
    static async Task NoteImageChecks(MainWindow w)
    {
        async Task Layout()
        {
            await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
            w.UpdateLayout();
        }
        var dir=Path.Combine(App.DataDir,"notes-check");
        Directory.CreateDirectory(dir);
        w.Switch(dir);
        w.Pref.Dark=false;w.ApplyTheme();
        await VisualNoteChecks(w);
        var note=w.Note("## Рабочее место\r\n\r\nСнимок окна приложения.","","Снимки экрана");
        await Layout();
        var editor=Descendants<MarkdownEditor>(w).First(x=>x.IsVisible&&x.DataContext==note);
        Check(Descendants<Button>(editor).Any(x=>System.Windows.Automation.AutomationProperties.GetName(x)=="Вставить изображение"),
            "image insertion button visible in note toolbar");
        var path=Path.Combine(dir,"Снимок [панель].png");
        File.Copy(Path.Combine(Out,"start.png"),path);
        editor.SetMode("edit");
        await Layout();
        var initial=note.Body;
        editor.Source.Select(initial.Length,0);
        editor.ImportImages([path]);
        await Layout();
        var markup=note.Body;
        Check(markup.Contains("![Снимок (панель)](NoteImages/")&&!markup.Contains(dir),"relative Markdown link with escaped caption");
        var file=Directory.GetFiles(Path.Combine(App.DataDir,"NoteImages")).Single();
        Check(File.ReadAllBytes(path).SequenceEqual(File.ReadAllBytes(file)),"image stored losslessly");
        File.Delete(path);
        Check(editor.Mode=="split"&&Descendants<Image>(editor.Preview).Count()==1,"split preview renders image independently of original");
        await Capture(w,"note-split");
        editor.Width=330;
        await Capture(w,"note-narrow");
        Check(editor.Source.ActualWidth>300&&editor.Preview.ActualWidth>300&&editor.Preview.ActualHeight>90,
            "narrow note keeps text editable with preview below");
        editor.Width=double.NaN;
        await Layout();
        Check(editor.Source.CanUndo,"undo available after resize");
        editor.Source.Undo();await Layout();
        Check(note.Body==initial,"undo image insertion");
        editor.Source.Redo();await Layout();
        Check(note.Body==markup,"redo image insertion");
        editor.SetMode("preview");
        await Capture(w,"note-image");
        var picture=Descendants<Image>(editor.Preview).Single();
        Check(picture.ActualHeight>90&&picture.ActualWidth<=editor.Preview.ActualWidth,"image fits full preview");
        w.Flush();
        var reloaded=w.Db.Load().Single(x=>x.Id==note.Id);
        w.Arrange([reloaded],false);await Layout();
        editor=Descendants<MarkdownEditor>(w).First(x=>x.IsVisible&&x.DataContext==reloaded);
        editor.SetMode("preview");await Layout();
        Check(Descendants<Image>(editor.Preview).Any(),"stored note image renders after reload");
        var loadedImage=Descendants<Image>(editor.Preview).Single();
        loadedImage.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice,0,
            System.Windows.Input.MouseButton.Left){RoutedEvent=UIElement.MouseLeftButtonUpEvent});
        await Layout();
        Check(w.CurrentPage?.Kind==Kind.Result&&w.CurrentPage.Result?.Location==file,"open note image in a separate tab");
        w.Open(reloaded);await Layout();
        var export=Path.Combine(dir,"export","Результат.md");
        Directory.CreateDirectory(Path.GetDirectoryName(export)!);
        NoteImages.Export(export,reloaded.Body);NoteImages.Export(export,reloaded.Body);
        Check(File.ReadAllText(export)==markup&&File.Exists(Path.Combine(dir,"export","NoteImages",Path.GetFileName(file))),
            "Markdown export includes local image and supports repeat export");

        var text=new DataObject(DataFormats.UnicodeText,"текст");
        Check(!editor.PasteImages(text),"ordinary text paste preserved");
        var png=new DataObject();
        png.SetData("PNG",new MemoryStream(File.ReadAllBytes(file)),false);
        editor.SetMode("split");editor.Source.Select(0,0);
        Check(editor.PasteImages(png)&&reloaded.Body.StartsWith("![Снимок](NoteImages/")&&reloaded.Body.EndsWith(markup),
            "clipboard PNG inserted at caret");
        Check(Directory.GetFiles(Path.Combine(App.DataDir,"NoteImages")).Length==1,"same image stored once");
        var bitmap=new DataObject();bitmap.SetData(DataFormats.Bitmap,NoteImages.Read(file));
        Check(editor.PasteImages(bitmap),"clipboard bitmap converted to PNG");
        var files=new DataObject();files.SetData(DataFormats.FileDrop,new[]{file,file});
        Check(editor.PasteImages(files),"multiple image files from Explorer");
        await Layout();
        Check(Descendants<Image>(editor.Preview).Count()==5,"multiple pictures rendered together");
        Check(NoteImages.Resolve("NoteImages/../x.png")==null&&NoteImages.Resolve("https://example.com/image.jpg")==null,
            "note preview does not fetch unknown files or URLs");
        editor.Source.Text="![Потерянный файл](NoteImages/000000000000000000000000.png)";
        editor.SetMode("preview");await Layout();
        Check(new TextRange(editor.Preview.Document.ContentStart,editor.Preview.Document.ContentEnd).Text.Contains("Изображение недоступно"),
            "missing file shows a readable placeholder");
    }
}
