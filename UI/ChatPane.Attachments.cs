using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media.Imaging;

namespace VibeCoder;

internal sealed partial class ChatPane
{
    readonly ScrollViewer tray=new(){HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled};
    ResultFile[] visibleFiles=[];
    internal TextBox Input=>draft;
    void SetupAttachments(Panel composer)
    {
        tray.Content=Attached;tray.Visibility=Visibility.Collapsed;
        composer.Children.Add(tray);
        draft.PreviewKeyDown+=(_,e)=>{
            if(e.Key==Key.V&&Keyboard.Modifiers==ModifierKeys.Control||e.Key==Key.Insert&&Keyboard.Modifiers==ModifierKeys.Shift)
                e.Handled=PasteClipboard();
        };
        // TextBox disables its built-in Paste command for bitmap-only clipboard data.
        CommandManager.AddPreviewCanExecuteHandler(draft,(_,e)=>{
            if(e.Command!=ApplicationCommands.Paste)return;
            try
            {
                if(Clipboard.ContainsImage()||Clipboard.ContainsData("PNG")||Clipboard.ContainsData("image/png")||Clipboard.ContainsFileDropList())
                    e.CanExecute=e.Handled=true;
            }
            catch(System.Runtime.InteropServices.COMException){}
        });
        CommandManager.AddPreviewExecutedHandler(draft,(_,e)=>{
            if(e.Command==ApplicationCommands.Paste)e.Handled=PasteClipboard();
        });
    }

    bool PasteClipboard()
    {
        try{return Clipboard.GetDataObject() is {} data&&PasteImages(data);}
        catch(Exception ex){host.Info("Вставка изображения · "+ex.Message.Short());return true;}
    }

    internal bool PasteImages(IDataObject data)
    {
        if(data.GetDataPresent(DataFormats.FileDrop)&&data.GetData(DataFormats.FileDrop) is string[] files&&
            files.Length>0&&files.All(NoteImages.IsSupported))
        {
            AddFiles(files);
            return true;
        }
        foreach(string format in new[]{"PNG","image/png"})
        {
            if(!data.GetDataPresent(format,false))continue;
            var value=data.GetData(format,false);
            if(value is BitmapSource picture){AppendImages([Png(picture)]);return true;}
            if(value is MemoryStream stream)value=stream.ToArray();
            if(value is not byte[] bytes||bytes.Length==0)continue;
            using var memory=new MemoryStream(bytes,false);
            NoteImages.Decode(memory,120);
            AppendImages([StoreImage(bytes)]);
            return true;
        }
        if(!data.GetDataPresent(DataFormats.Bitmap)||data.GetData(DataFormats.Bitmap) is not BitmapSource bitmap)return false;
        AppendImages([Png(bitmap)]);
        return true;
    }

    static ResultFile Png(BitmapSource image)
    {
        var encoder=new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var buffer=new MemoryStream();encoder.Save(buffer);
        return StoreImage(buffer.ToArray());
    }
    static ResultFile StoreImage(byte[] bytes)
    {
        if(bytes.Length>20*1024*1024)throw new IOException("Изображение больше 20 МБ.");
        var file=Results.Binary("image/png",Convert.ToBase64String(bytes))??throw new IOException("Не удалось сохранить изображение.");
        return file with {Name="Снимок "+Path.GetFileName(file.Location)[..8]+".png"};
    }
    void AddFiles(string[] paths)
    {
        try
        {
            var files=new List<ResultFile>();
            foreach(string path in paths)
            {
                var file=Results.Local(path,d.Folder,true)??throw new IOException("Не удалось открыть изображение.");
                if(new FileInfo(path).Length>20*1024*1024)throw new IOException("Изображение больше 20 МБ.");
                if(file.CanAttach)files.Add(file);
                else
                {
                    using var input=File.OpenRead(path);
                    files.Add(Png(NoteImages.Decode(input,8192)));
                }
            }
            AppendImages(files);
        }
        catch(Exception ex){host.Info(ex.Message.Short());}
    }
    void AppendImages(IEnumerable<ResultFile> files)
    {
        d.SetImages([..d.DraftImages,..files]);
        tray.ScrollToRightEnd();
        draft.Focus();
    }

    void ShowAttachments()
    {
        var images=d.DraftImages;
        if(visibleFiles.SequenceEqual(images))return;
        visibleFiles=images;
        tray.Visibility=images.Length==0?Visibility.Collapsed:Visibility.Visible;
        Attached.Children.Clear();
        for(int i=0;i<images.Length;i++)
        {
            int index=i;
            var tile=new Grid{Margin=new Thickness(0,3,5,0)};
            tile.Children.Add(new ChatThumbnail(new(-i-1,images[i]),OpenImage,68));
            var remove=Btn("\uE711",()=>{
                d.SetImages(d.DraftImages.Where((_,j)=>j!=index).ToArray());
                draft.Focus();
            },"","Убрать вложение");
            remove.FontFamily=new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");remove.FontSize=10;
            remove.HorizontalAlignment=HorizontalAlignment.Right;remove.VerticalAlignment=VerticalAlignment.Top;
            remove.Width=remove.Height=22;remove.Padding=new Thickness(0);
            remove.Background=Paint("Paper");remove.BorderBrush=Paint("Edge");
            AutomationProperties.SetName(remove,"Убрать "+images[i].Name);
            tile.Children.Add(remove);Attached.Children.Add(tile);
        }
    }
}
