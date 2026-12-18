using SkiaSharp;
using System.IO;
#if WINDOWS
using System.Runtime.InteropServices;
using System.Windows.Media.Imaging;
#else
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Avalonia.Media;
using Avalonia.Media.Imaging;
#endif

namespace VibeCoder;

internal static class MapMedia
{
    internal static string Folder=>Path.Combine(Platform.DataDirectory,"Media","MindMap");
    internal static string FilePath(MapAsset asset)
    {
        if(!Guid.TryParseExact(asset.Id,"N",out _))throw new IOException("Некорректный файл.");
        string ext=Path.GetExtension(asset.Name).ToLowerInvariant();
        if(asset.Kind!="audio"||ext is not (".mp3" or ".wav" or ".aac" or ".ogg" or ".m4a" or ".flac"))ext=".bin";
        return Path.Combine(Folder,asset.Id+ext);
    }
    internal static async Task<MapAsset> Store(Stream input,string name,string kind)
    {
        var file=new MapAsset(Guid.NewGuid().ToString("N"),Path.GetFileName(name),kind);
        if(file.Name.Length>160)throw new IOException("Имя файла длиннее 160 символов.");
        if(kind=="audio"&&FilePath(file).EndsWith(".bin"))throw new IOException("Выберите аудиофайл WAV, MP3, AAC, M4A, FLAC или OGG.");
        using var buffer=new MemoryStream();
        var block=new byte[65536];
        while(await input.ReadAsync(block) is int n&&n>0)
        {
            if(buffer.Length+n>24*1024*1024)throw new IOException("Файл больше 24 МБ.");
            buffer.Write(block,0,n);
        }
        if(buffer.Length==0)throw new IOException("Пустой файл.");
        var bytes=buffer.ToArray();
        if(kind=="image")
        {
            using var codec=SKCodec.Create(new MemoryStream(bytes));
            if(codec==null||(long)codec.Info.Width*codec.Info.Height>20000000)
                throw new IOException("Выберите изображение до 20 мегапикселей.");
            using var original=SKBitmap.Decode(bytes);
            if(original==null)throw new IOException("Не удалось открыть изображение.");
            file=file with{Aspect=(double)original.Width/original.Height};
            float scale=Math.Min(1,Math.Min(640f/original.Width,640f/original.Height));
            using var thumbnail=original.Resize(new SKImageInfo(Math.Max(1,(int)(original.Width*scale)),Math.Max(1,(int)(original.Height*scale))),SKFilterQuality.Medium);
            using var png=thumbnail.Encode(SKEncodedImageFormat.Png,90);
            Directory.CreateDirectory(Folder);
            await File.WriteAllBytesAsync(FilePath(file)+".png",png.ToArray());
        }
        Directory.CreateDirectory(Folder);
        await File.WriteAllBytesAsync(FilePath(file),bytes);
        return file;
    }
}

internal sealed partial class AnswerMapScene
{
    readonly Dictionary<string,SKBitmap?> imageCache=[];
    internal void ReleaseImages()
    {
        foreach(var b in imageCache.Values)b?.Dispose();
        imageCache.Clear();
    }
    static bool VectorSticker(SKCanvas canvas,SKRect rect,string value,string color)
    {
        // Built-in stickers remain portable even without a symbol or emoji font.
        var (shape,fill,rim)=value switch
        {
            "★"=>("M16 2 L20.3 11 30 12 23 19 24.7 29 16 24 7.3 29 9 19 2 12 11.7 11Z","FFC84A","CB7219"),
            "♥"=>("M16 28 C14 27 2 19 2 11 C2 3 12 1 16 8 C20 1 30 3 30 11 C30 19 18 27 16 28Z","FF6885","AD355F"),
            "✓"=>("M2 16L7 11L13 17L25 4L30 9L13 28Z","45C1A2","177466"),
            "!"=>("M12 3H20L18 20H14Z M13 24H19V30H13Z","FF9260","BB5032"),
            "?"=>("M6 10C7 -2 27 -1 27 10C27 16 19 17 19 21H13C13 13 21 14 21 10C21 6 13 6 12 11Z M13 25H19V30H13Z","9F89EF","6145BD"),
            "☀"=>("M16 1L20 6L27 5L26 12L31 16L26 20L27 27L20 26L16 31L12 26L5 27L6 20L1 16L6 12L5 5L12 6Z","FFD755","E58933"),
            "⚑"=>("M5 3H8V4C16 1 18 10 28 5V20C18 25 16 16 8 19V30H5Z","FF735A","BE432B"),
            "◆"=>("M2 12L9 4H23L30 12L16 29Z","52C7FD","287BAA"),
            "→"=>("M2 13H17V5L30 16L17 27V19H2Z","64ACFF","2C63C5"),
            "✎"=>("M4 20L21 3L29 11L12 28L2 30Z","EFAD56","9C5C25"),
            _=>("","","")
        };
        if(shape=="")return false;
        using var path=SKPath.ParseSvgPathData(shape);
        using var paint=new SKPaint{IsAntialias=true,Color=SKColors.White,StrokeJoin=SKStrokeJoin.Round,StrokeWidth=4,Style=SKPaintStyle.Stroke};
        canvas.Save();canvas.Translate(rect.Left,rect.Top);canvas.Scale(rect.Width/32,rect.Height/32);
        canvas.DrawPath(path,paint);paint.Color=Resolve(color,SKColor.Parse("#"+fill));paint.Style=SKPaintStyle.Fill;canvas.DrawPath(path,paint);
        paint.Color=color==""?SKColor.Parse("#"+rim):Mix(paint.Color,SKColors.Black,.32f);paint.Style=SKPaintStyle.Stroke;paint.StrokeWidth=1.35f;
        canvas.DrawPath(path,paint);
        canvas.Restore();return true;
    }

    void DrawArt(SKCanvas canvas,MapDetails info,MapArt art,SKRect rect,SKColor tone)
    {
        if(art.Kind=="sticker")
        {
            if(VectorSticker(canvas,rect,art.Value,art.Color))return;
            tone=Resolve(art.Color,tone);
            using var sticker=new SKPaint{Color=tone,IsAntialias=true,Typeface=bold.Value,TextSize=rect.Height*.86f};
            var text=art.Value;
            var size=sticker.MeasureText(text);
            if(size>rect.Width*.95f)sticker.TextSize*=rect.Width*.95f/size;
            var bbox=new SKRect();sticker.MeasureText(text,ref bbox);
            canvas.DrawText(text,rect.MidX-bbox.MidX,rect.MidY-bbox.MidY,sticker);
            return;
        }
        if(art.Kind=="image"&&info.Media?.FirstOrDefault(a=>a.Id==art.Value) is {} file)
        {
            if(!imageCache.TryGetValue(file.Id,out var bmp))
            {
                if(imageCache.Count>=24)ReleaseImages();
                var path=MapMedia.FilePath(file)+".png";
                try{if(File.Exists(path))bmp=SKBitmap.Decode(path);}catch(IOException){}
                imageCache[file.Id]=bmp;
            }
            if(bmp!=null)
            {
                var fit=rect.AspectFit(new SKSize(bmp.Width,bmp.Height));
                canvas.DrawBitmap(bmp,fit);
                return;
            }
            using var missing=new SKPaint{IsAntialias=true,Color=tone,TextSize=Math.Min(13,rect.Width/12)};
            canvas.DrawText("Нет на устройстве",rect.Left+3,rect.MidY,missing);return;
        }
        using var paint=new SKPaint{IsAntialias=true,Color=tone,Style=SKPaintStyle.Stroke,StrokeWidth=1.8f,StrokeCap=SKStrokeCap.Round};
        canvas.Save();canvas.Translate(rect.Left,rect.Top);canvas.Scale(rect.Width/30,rect.Height/26);
        switch(art.Value)
        {
            case "График":
                canvas.DrawLine(2,2,2,24,paint);canvas.DrawLine(2,24,29,24,paint);
                canvas.DrawLine(5,18,13,9,paint);canvas.DrawLine(13,9,18,14,paint);canvas.DrawLine(18,14,28,4,paint);break;
            case "Цель":
                foreach(int r in new[]{3,7,11})canvas.DrawCircle(14,13,r,paint);
                canvas.DrawLine(14,13,27,1,paint);break;
            case "Схема":
                canvas.DrawRect(10,1,10,7,paint);canvas.DrawRect(1,18,10,7,paint);canvas.DrawRect(19,18,10,7,paint);
                canvas.DrawLine(15,8,15,13,paint);canvas.DrawLine(6,13,24,13,paint);
                canvas.DrawLine(6,13,6,18,paint);canvas.DrawLine(24,13,24,18,paint);break;
            default:
                paint.Style=SKPaintStyle.Fill;paint.Color=SKColor.Parse("#D9F0FF");
                canvas.DrawRoundRect(SKRect.Create(0,0,30,26),4,4,paint);
                paint.Color=SKColor.Parse("#FFBD56");canvas.DrawCircle(22,6,3.8f,paint);
                void Shape(string path,string color)
                {
                    using var part=SKPath.ParseSvgPathData(path);paint.Color=SKColor.Parse(color);canvas.DrawPath(part,paint);
                }
                Shape("M6 23L21 10L30 20V22Q30 26 26 26H6Z","#80A8E9");
                Shape("M0 21L11 5L26 26H4Q0 26 0 22Z","#4C77C3");
                Shape("M6 12L11 5L16 12L12 10L10 12L9 10Z","#FFFFFF");
                Shape("M0 20Q13 24 30 17V22Q30 26 26 26H4Q0 26 0 22Z","#31A794");break;
        }
        canvas.Restore();
    }
}

internal sealed partial class AnswerMapPane
{
    void MediaMenu(string title)
    {
        int id=Scene.Selected,revision=Scene.State.Revision;
        string kind=title switch{"Локальное изображение"=>"image","Аудиозаметка"=>"audio",_=>"file"};
        var form=Sheet(title);
        form.Children.Add(Label("До 24 МБ. Копия останется на этом устройстве. На других устройствах видно имя файла."));
        var message=Label("","Error");
        async Task Attach(Stream input,string name)
        {
            var data=Data(id);
            if((data.Media?.Length??0)>=12)throw new IOException("На узле уже 12 вложений.");
            var file=await MapMedia.Store(input,name,kind);
            if(revision!=Scene.State.Revision||overlay==null)throw new IOException("Карта изменилась. Выберите файл заново.");
            var next=data with{Media=[..data.Media??[],file]};
            int selection=kind=="image"?MapCard.Objects(next).Length:0;
            await CommitEdit(new("metadata",id,Style:new(Details:next),Item:selection),message);
            if(selection>0&&Scene.Error==""&&Scene.SelectedArt!=null)Properties();
        }
        async Task Pick()
        {
            try
            {
#if WINDOWS
                var choose=new Microsoft.Win32.OpenFileDialog{Title=title,Filter=kind switch{
                    "audio"=>"Аудио|*.wav;*.mp3;*.m4a;*.ogg;*.aac;*.flac",
                    "image"=>"Изображение|*.png;*.jpg;*.jpeg;*.gif;*.bmp;*.webp",_=>"Все файлы|*.*"}};
                if(choose.ShowDialog(Window.GetWindow(this))!=true)return;
                await using var stream=File.OpenRead(choose.FileName);
                await Attach(stream,Path.GetFileName(choose.FileName));
#else
                var storage=TopLevel.GetTopLevel(this)?.StorageProvider;
                if(storage==null)return;
                var list=await storage.OpenFilePickerAsync(new(){Title=title,AllowMultiple=false,
                    FileTypeFilter=kind=="image"?[FilePickerFileTypes.ImageAll]:[FilePickerFileTypes.All]});
                using var chosen=list.FirstOrDefault();
                if(chosen==null)return;
                await using var stream=await chosen.OpenReadAsync();
                await Attach(stream,chosen.Name);
#endif
            }
            catch(Exception ex){message.Text=ex.Message.Short();}
        }
        var pick=Tool("Выбрать файл…","Выбрать файл",()=>_=Pick(),true);
        form.Children.Add(pick);
#if WINDOWS
        if(kind=="audio")RecordingButtons(form,pick,Attach,message);
#endif
        form.Children.Add(message);
    }

    void MediaInfo(StackPanel form,int id,MapDetails data)
    {
        foreach(var asset in data.Media??[])
        {
            var row=new WrapPanel();
            bool present=File.Exists(MapMedia.FilePath(asset));
            var download=Tool(asset.Name.Short(35),"Сохранить копию · "+asset.Name,()=>_=OpenMedia(asset,false),true);
            download.IsEnabled=present;row.Children.Add(download);
            if(!present)row.Children.Add(Label("На другом устройстве"));
            else if(asset.Kind is "image" or "audio")row.Children.Add(Tool(asset.Kind=="audio"?"▶":"Открыть","Открыть материал",()=>{if(asset.Kind=="audio")PlayAudio(asset);else _=OpenMedia(asset,true);}));
            if(Scene.Writable)row.Children.Add(Tool("×","Открепить файл",()=>{CloseOverlay();_=Scene.Edit(new("metadata",id,
                Style:new(Details:MapCard.WithObjects(data with{Media=data.Media!.Where(a=>a.Id!=asset.Id).ToArray()},
                    MapCard.Objects(data).Where(o=>o.Kind!="image"||o.Value!=asset.Id))))); }));
            form.Children.Add(row);
        }
    }

    async Task OpenMedia(MapAsset asset,bool preview)
    {
        try
        {
            var path=MapMedia.FilePath(asset);
            if(preview&&asset.Kind=="image")
            {
                var form=Sheet(asset.Name);
#if WINDOWS
                var bmp=new BitmapImage();
                bmp.BeginInit();bmp.UriSource=new Uri(path);bmp.CacheOption=BitmapCacheOption.OnLoad;bmp.EndInit();
#else
                var bmp=new Bitmap(path);
                form.DetachedFromVisualTree+=(_,_)=>bmp.Dispose();
#endif
                form.Children.Add(new Image{Source=bmp,Stretch=Stretch.Uniform,MaxHeight=520});
                return;
            }
#if WINDOWS
            if(preview&&asset.Kind=="audio"){PlayAudio(asset);return;}
            var save=new Microsoft.Win32.SaveFileDialog{FileName=asset.Name};
            if(save.ShowDialog(Window.GetWindow(this))==true)File.Copy(path,save.FileName,true);
            await Task.CompletedTask;
#else
            if(TopLevel.GetTopLevel(this) is not {} top)return;
            if(preview&&asset.Kind=="audio"&&await top.StorageProvider.TryGetFileFromPathAsync(path) is {} audio&&
                await top.Launcher.LaunchFileAsync(audio))return;
            using var target=await top.StorageProvider.SaveFilePickerAsync(new(){SuggestedFileName=asset.Name});
            if(target==null)return;
            await using var output=await target.OpenWriteAsync();
            if(output.CanSeek)output.SetLength(0);
            await using var source=File.OpenRead(path);await source.CopyToAsync(output);
#endif
        }
        catch(Exception ex){contextItems.Children.Add(Label(ex.Message.Short(),"Error"));}
    }

#if WINDOWS
    [DllImport("winmm.dll",CharSet=CharSet.Unicode)]
    static extern int mciSendString(string command,IntPtr response,int length,IntPtr callback);
    static void Mci(string command)
    {
        if(mciSendString(command,IntPtr.Zero,0,IntPtr.Zero)!=0)
            throw new IOException("Не удалось записать звук. Проверьте микрофон и доступ Windows.");
    }

    void RecordingButtons(StackPanel form,Button pick,Func<Stream,string,Task> attach,TextBlock message)
    {
        string alias="vibe"+Guid.NewGuid().ToString("N");
        string path=Path.Combine(Path.GetTempPath(),alias+".wav");
        bool recording=false;
        var timer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMinutes(2)};
        Button record=null!;
        void Cancel()
        {
            timer.Stop();
            if(recording)mciSendString("close "+alias,IntPtr.Zero,0,IntPtr.Zero);
            recording=false;pick.IsEnabled=true;record.Content="Начать запись";
        }
        async Task Toggle()
        {
            try
            {
                if(!recording)
                {
                    Mci("open new type waveaudio alias "+alias);recording=true;
                    Mci("record "+alias);
                    pick.IsEnabled=false;record.Content="Идёт запись · остановить и сохранить";
                    timer.Start();return;
                }
                Mci("stop "+alias);
                Mci("save "+alias+" \""+path+"\"");Cancel();
                await using var stream=File.OpenRead(path);
                await attach(stream,"Запись "+DateTime.Now.ToString("yyyy-MM-dd HH-mm")+".wav");
            }
            catch(Exception ex){Cancel();message.Text=ex.Message.Short();}
            finally
            {
                if(!recording)try{File.Delete(path);}catch(IOException){}catch(UnauthorizedAccessException){}
            }
        }
        record=Tool("Начать запись","Записать с микрофона",()=>_=Toggle());
        form.Children.Add(record);form.Children.Add(Label("До двух минут. Закрытие формы отменит запись."));
        timer.Tick+=(_,_)=>{if(recording)_=Toggle();};
        form.Unloaded+=(_,_)=>Cancel();
    }
#endif
}
