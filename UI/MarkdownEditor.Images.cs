using Microsoft.Win32;
using System.Windows.Input;

namespace VibeCoder;

internal sealed partial class MarkdownEditor
{
    Button? addImage;
    Action<string>? notify;

    void UpdateTools()
    {
        if(addImage==null)
        {
            formatting.Visibility=Mode=="preview"?Visibility.Hidden:Visibility.Visible;
            return;
        }
        formatting.Visibility=Visibility.Visible;
        foreach(UIElement item in formatting.Children)
            item.Visibility=Mode=="preview"&&item!=addImage?Visibility.Collapsed:Visibility.Visible;
    }

    internal void EnableImages(FrameworkElement note,Action<ResultFile> open,Action<string> info)
    {
        notify=info;
        Preview.OpenNoteImage=open;
        if(Visual!=null){Visual.OpenNoteImage=open;rendered=null;Refresh();}
        addImage=Btn("",ChooseImages,"","Вставить изображение из файла. Для вставки из буфера нажмите Ctrl+V.");
        addImage.Padding=new Thickness(7,5,7,5);
        addImage.Background=Paint("Tint");
        addImage.Margin=new Thickness(0,0,5,0);
        var label=new StackPanel{Orientation=Orientation.Horizontal};
        label.Children.Add(new System.Windows.Shapes.Path{
            Data=Geometry.Parse("M4,4 H20 Q22,4 22,6 V18 Q22,20 20,20 H4 Q2,20 2,18 V6 Q2,4 4,4 Z M3,17 L9,10 L14,15 L17,12 L22,17 M15,8 H17"),
            Stroke=Paint("Brand"),StrokeThickness=1.35,Stretch=Stretch.Uniform,StrokeLineJoin=PenLineJoin.Round,
            Height=15,Width=16,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,6,0)
        });
        label.Children.Add(Text("Изображение",12,"Brand",true));
        addImage.Content=label;
        System.Windows.Automation.AutomationProperties.SetName(addImage,"Вставить изображение");
        formatting.Children.Insert(0,addImage);
        UpdateTools();

        // Handle paste before TextBox checks for a text-only clipboard. This also covers a new note's title.
        note.PreviewKeyDown+=(_,e)=>{
            if(!(e.Key==Key.V&&Keyboard.Modifiers==ModifierKeys.Control||
                e.Key==Key.Insert&&Keyboard.Modifiers==ModifierKeys.Shift))return;
            try
            {
                var data=Clipboard.GetDataObject();
                if(data==null)return;
                e.Handled=PasteImages(data);
                if(!e.Handled&&Clipboard.ContainsImage()&&Clipboard.GetImage() is {} bitmap)
                {
                    InsertImages(NoteImages.FromBitmap(bitmap));e.Handled=true;
                }
            }
            catch(Exception ex) when(ex is not OutOfMemoryException){Report(ex);e.Handled=true;}
        };
        note.AllowDrop=true;
        note.PreviewDragOver+=(sender,e)=>{
            if(!ImageFiles(e.Data,out _))return;
            e.Effects=DragDropEffects.Copy;e.Handled=true;
        };
        note.PreviewDrop+=(_,e)=>{
            if(!ImageFiles(e.Data,out var paths))return;
            e.Handled=true;e.Effects=DragDropEffects.Copy;
            if(Mode=="visual"&&Visual!.IsMouseOver&&Visual.GetPositionFromPoint(e.GetPosition(Visual),true) is {} pointer)
                Visual.CaretPosition=pointer;
            var at=Source.IsVisible&&Source.IsMouseOver?Source.GetCharacterIndexFromPoint(e.GetPosition(Source),true):-1;
            ImportImages(paths,at);
        };
    }

    static bool ImageFiles(IDataObject data,out string[] paths)
    {
        paths=data.GetDataPresent(DataFormats.FileDrop)?data.GetData(DataFormats.FileDrop) as string[]??[]:[];
        return paths.Length>0&&paths.All(NoteImages.IsSupported);
    }

    internal bool PasteImages(IDataObject data)
    {
        var markup=NoteImages.FromClipboard(data);
        if(markup==null)return false;
        InsertImages(markup);return true;
    }

    void ChooseImages()
    {
        var dialog=new OpenFileDialog{Title="Вставить изображение в заметку",Multiselect=true,Filter=NoteImages.Filter};
        if(dialog.ShowDialog(Window.GetWindow(this))==true)ImportImages(dialog.FileNames);
    }

    internal void ImportImages(string[] files,int at=-1)
    {
        if(files.Length==0)return;
        try
        {
            var markup=string.Join("\r\n\r\n",files.Select(NoteImages.FromFile));
            if(at>=0)Source.Select(at,0);
            InsertImages(markup);
        }
        catch(Exception ex) when(ex is not OutOfMemoryException){Report(ex);}
    }

    void Report(Exception ex)=>notify?.Invoke("Не удалось вставить изображение. "+ex.Message.Short());

    void InsertImages(string markup)
    {
        if(Mode=="visual"&&Visual!=null)
        {
            Visual.InsertPictures(markup);
            SaveVisual();
            notify?.Invoke("Изображение вставлено в заметку");
            return;
        }
        var pos=Source.SelectionStart;
        var end=pos+Source.SelectionLength;
        var before=pos>0&&Source.Text[pos-1]!='\n'?"\r\n\r\n":"";
        var after=end<Source.Text.Length&&Source.Text[end] is '\n' or '\r'?"":"\r\n\r\n";
        var insertion=before+markup+after;
        using(Source.DeclareChangeBlock())
        {
            Source.SelectedText=insertion;
            Source.Select(pos+insertion.Length,0);
        }
        debounce.Stop();
        if(Mode=="edit")SetMode("split",false);
        else Refresh();
        if(Source.IsVisible)
        {
            Source.Focus();
            int line=Source.GetLineIndexFromCharacterIndex(Source.CaretIndex);
            if(line>=0)Source.ScrollToLine(line);
        }
        var anchor=pos+before.Length;
        Dispatcher.InvokeAsync(()=>Preview.RevealImage(anchor),System.Windows.Threading.DispatcherPriority.Loaded);
        notify?.Invoke("Изображение вставлено в заметку");
    }
}
