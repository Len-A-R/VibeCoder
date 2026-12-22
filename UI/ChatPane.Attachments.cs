using System.Diagnostics;
using System.Windows.Automation;
using System.Windows.Media.Imaging;

namespace VibeCoder;

// Files and pictures of the draft live inside the message editor.
internal sealed partial class ChatPane
{
    readonly TextBlock placeholder=Text("Сообщение…",15,"Muted");
    internal LiveMarkdownBox Input=>draft;

    void SetupAttachments(Panel composer)
    {
        draft.PasteObjects=PasteImages;
        draft.Icon=host.TabIcon;
        draft.OpenImage=file=>{
            int index=Array.IndexOf(d.DraftImages,file);
            if(index>=0)OpenImage(new ChatPicture(-index-1,file));
        };
        draft.OpenFile=path=>{
            try
            {
                if(File.Exists(path)&&Results.InDirectory(path,host.Pref.Folder))host.OpenFile(path);
                else if(Path.Exists(path))Process.Start(new ProcessStartInfo(path){UseShellExecute=true})?.Dispose();
                else host.Info("Файл не найден: "+path);
            }
            catch(Exception ex) when(ex is IOException or System.ComponentModel.Win32Exception or InvalidOperationException){host.Info(ex.Message.Short());}
        };
    }

    // Formatting buttons above the editor. Each one edits the Markdown text, as typing the markers would.
    Button FormatTools()
    {
        void Add(string glyph,string id,string tip)
        {
            var b=Btn(glyph,()=>draft.Format(id),"",tip);
            b.FontSize=14;b.Foreground=Paint("Muted");b.Focusable=false;
            b.FontFamily=new FontFamily("Segoe UI");b.Padding=new Thickness(6,3,6,3);b.MinWidth=28;
            if(id=="bold")b.FontWeight=FontWeights.Bold;
            if(id=="italic")b.FontStyle=FontStyles.Italic;
            if(id=="strike")b.Content=new TextBlock{Text="S",TextDecorations=TextDecorations.Strikethrough};
            if(id is "code" or "codeblock")b.FontFamily=new FontFamily("Cascadia Mono, Consolas");
            AutomationProperties.SetName(b,tip);
            formatBar.Children.Add(b);
        }
        Add("H","heading","Заголовок");Add("B","bold","Полужирный · Ctrl+B");Add("I","italic","Курсив · Ctrl+I");
        Add("S","strike","Зачёркнутый · Ctrl+Shift+X");Add("<>","code","Код · Ctrl+E");Add("{ }","codeblock","Блок кода");
        Add("• ≡","list","Маркированный список");Add("1.","ordered","Нумерованный список");Add("☑","check","Список задач");
        Add("❞","quote","Цитата");Add("↗","link","Ссылка · Ctrl+K");
        var buttons=formatBar.Children.OfType<Button>().ToArray();
        var overflow=MenuButton("…",()=>buttons.Where(b=>b.Visibility!=Visibility.Visible)
            .Select(b=>(b.ToolTip!.ToString()!, (Action)(()=>b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent))))),true);
        overflow.Padding=new Thickness(4,1,4,1);overflow.Width=28;overflow.ToolTip="Ещё форматы";
        formatBar.Children.Add(overflow);
        formatBar.SizeChanged+=(_,_)=>{
            double total=buttons.Sum(b=>Math.Max(b.MinWidth,b.DesiredSize.Width));
            bool more=formatBar.ActualWidth<total;
            double remaining=formatBar.ActualWidth-(more?30:0);
            foreach(var button in buttons)
            {
                remaining-=Math.Max(button.MinWidth,button.DesiredSize.Width);
                button.Visibility=remaining>=0?Visibility.Visible:Visibility.Collapsed;
            }
            overflow.Visibility=more?Visibility.Visible:Visibility.Collapsed;
        };
        Button toggle=null!;
        toggle=Btn("Aa",()=>{
            formatBar.Visibility=formatBar.IsVisible?Visibility.Collapsed:Visibility.Visible;
            toggle.Foreground=Paint(formatBar.Visibility==Visibility.Visible?"Brand":"Muted");
            draft.Focus();
        },"","Кнопки оформления Markdown");
        toggle.FontWeight=FontWeights.SemiBold;toggle.FontSize=13;toggle.Padding=new Thickness(6,5,6,5);toggle.Foreground=Paint("Muted");
        return toggle;
    }

    // Files from Explorer become chips at the caret: pictures as thumbnails, other files as typed icons.
    internal bool PasteImages(IDataObject data)
    {
        ReloadDraft();
        try
        {
            if(data.GetDataPresent(DataFormats.FileDrop)&&data.GetData(DataFormats.FileDrop) is string[] {Length:>0} files)
            {
                foreach(var path in files)
                {
                    if(File.Exists(path)&&NoteImages.IsSupported(path))draft.InsertImages([ImageFile(path)]);
                    else draft.InsertFile(path);
                }
                return true;
            }
            foreach(string format in new[]{"PNG","image/png"})
            {
                if(!data.GetDataPresent(format,false))continue;
                var value=data.GetData(format,false);
                if(value is BitmapSource picture){draft.InsertImages([Png(picture)]);return true;}
                if(value is MemoryStream stream)value=stream.ToArray();
                if(value is not byte[] bytes||bytes.Length==0)continue;
                using var memory=new MemoryStream(bytes,false);
                NoteImages.Decode(memory,120);
                draft.InsertImages([StoreImage(bytes)]);
                return true;
            }
            if(data.GetDataPresent(DataFormats.Bitmap)&&data.GetData(DataFormats.Bitmap) is BitmapSource bitmap)
            {
                draft.InsertImages([Png(bitmap)]);
                return true;
            }
            return false;
        }
        catch(Exception ex) when(ex is not OutOfMemoryException)
        {
            host.Info("Вставка · "+ex.Message.Short());
            return true;
        }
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
    // Formats models do not accept are converted to PNG.
    ResultFile ImageFile(string path)
    {
        if(new FileInfo(path).Length>20*1024*1024)throw new IOException("Изображение больше 20 МБ.");
        var file=Results.Local(path,d.Folder,true)??throw new IOException("Не удалось открыть изображение.");
        if(file.CanAttach)return file;
        using var input=File.OpenRead(path);
        return Png(NoteImages.Decode(input,8192));
    }
    void AddFiles(string[] paths)
    {
        try{draft.InsertImages(paths.Select(ImageFile).ToList());}
        catch(Exception ex){host.Info(ex.Message.Short());}
    }
}
