using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media.Imaging;

namespace VibeCoder;

internal sealed record ChatPicture(int Index,ResultFile File)
{
    internal static (string Text,List<ResultFile> Files) Parts(Entry entry,string agent,string folder,Dictionary<string,int>? offsets=null,Dictionary<string,int>? references=null)
    {
        if(entry.Role=="Результат"&&entry.File is {} result)return ("",[result]);
        bool user=entry.Role=="Вы";
        var text=ChatText.Answer(entry);
        List<ResultFile> files=[];
        if(entry.Role==agent||user&&text.Contains("!["))
            (text,files)=Results.Extract(text,folder,user,offsets,references);
        if(entry.ExtraImages!=null)files.InsertRange(0,entry.ExtraImages);
        if(entry.File is {} file)files.Insert(0,file);
        if(entry.ImportedPictures is {Length:>0} pictures)
        {
            files.InsertRange(0,pictures);
            if(text=="[Изображение]")text="";
        }
        return (text,files);
    }

    internal static List<ChatPicture> Collect(Entry[] history,string agent,string folder,CancellationToken cancel,IReadOnlyDictionary<int,List<Entry>>? snapshots=null,ChatPicture? selected=null)
    {
        var images=new List<ChatPicture>();
        var displayed=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var captures=new Dictionary<string,ChatPicture>(StringComparer.OrdinalIgnoreCase);
        void Add(int index,ResultFile file,bool action,bool answer)
        {
            if(!file.Picture||!displayed.Add(file.Location))return;
            var picture=new ChatPicture(index,file);
            if(action)
            {
                var key=Path.GetFileNameWithoutExtension(file.Location);
                if(key.Length==64&&key.All(char.IsAsciiHexDigit))captures[key]=picture;
            }
            else if(answer&&captures.Count!=0)
            {
                // Tool images are named by SHA-256. Prefer the actual result in answer
                // order, but keep the exact clicked capture when opening from the log.
                try
                {
                    using var stream=new FileStream(file.Location,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
                    if(stream.Length<=24*1024*1024&&captures.Remove(Convert.ToHexString(
                        System.Security.Cryptography.SHA256.HashData(stream)),out var capture))
                    {
                        images.Remove(capture);
                        if(selected==capture)picture=capture;
                    }
                }
                catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){}
            }
            images.Add(picture);
        }
        for(int i=0;i<history.Length;i++)
        {
            cancel.ThrowIfCancellationRequested();
            var entry=history[i];
            if(entry.Role=="Вы"){displayed.Clear();captures.Clear();}
            if(snapshots!=null&&snapshots.TryGetValue(i,out var actions))
                foreach(var action in actions)
                    foreach(var picture in action.ImportedPictures??[])Add(i,picture,true,false);
            if(entry.File==null&&entry.ImportedPictures==null&&!entry.Text.Contains('.')&&!entry.Text.Contains("data:image/"))continue;
            foreach(var file in Parts(entry,agent,folder).Files)
                Add(i,file,entry.Role is "Команда" or "Файлы",entry.Role==agent);
        }
        return images;
    }

    static readonly SemaphoreSlim readers=new(3);
    internal static async Task<BitmapSource> Read(ResultFile file,bool small,CancellationToken token,int edge=280)
    {
        await readers.WaitAsync(token);
        try
        {
            return await Task.Run(()=>{
                token.ThrowIfCancellationRequested();
                using var input=new FileStream(file.Location,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
                if(small)return NoteImages.Decode(input,edge);
                var frame=BitmapFrame.Create(input,BitmapCreateOptions.IgnoreColorProfile,BitmapCacheOption.None);
                if((long)frame.PixelWidth*frame.PixelHeight>80_000_000)
                    return NoteImages.Decode(input,8192);
                return NoteImages.Decode(input,Math.Max(frame.PixelWidth,frame.PixelHeight));
            },token);
        }
        finally{readers.Release();}
    }
}

internal sealed class ReplyPictures(int index,Action<ChatPicture> open)
{
    internal readonly Dictionary<string,int> Offsets=new(StringComparer.OrdinalIgnoreCase);
    internal readonly Dictionary<string,int> References=new(StringComparer.OrdinalIgnoreCase);
    internal readonly HashSet<string> Placed=new(StringComparer.OrdinalIgnoreCase);
    internal List<ResultFile> Files=[];
    Dictionary<Markdig.Syntax.Block,List<ResultFile>> blocks=[];

    internal void Prepare(Markdig.Syntax.MarkdownDocument document,int length)
    {
        blocks=ChatText.PictureBlocks(document,Files.Where(f=>f.Picture)
            .Select(f=>(f,References.GetValueOrDefault(f.Location,-1),Offsets.GetValueOrDefault(f.Location,-1))),length);
    }

    internal void Insert(System.Windows.Documents.BlockCollection target,Markdig.Syntax.Block leaf,bool tight)
    {
        if(!blocks.TryGetValue(leaf,out var files))return;
        foreach(var file in files)
        {
            if(!Placed.Add(file.Location))continue;
            var button=new ChatThumbnail(new(index,file),open,previewHeight:tight?176:380);
            target.Add(new System.Windows.Documents.BlockUIContainer(button){Margin=new Thickness(0,0,0,tight?5:12)});
        }
    }
}

internal sealed class ChatThumbnail : Button
{
    readonly Border tile;
    CancellationTokenSource? loading;
    internal ChatPicture Picture {get;}
    internal bool Decoded=>tile.Background is ImageBrush||tile.Child is Image;
    internal bool InlinePreview {get;}
    internal ChatThumbnail(ChatPicture picture,Action<ChatPicture> open,int size=96,bool selected=false,int previewHeight=0)
    {
        Picture=picture;
        SetResourceReference(StyleProperty,typeof(Button));
        BorderThickness=new Thickness(0);
        ToolTip=picture.File.Name;
        AutomationProperties.SetName(this,"Открыть изображение "+picture.File.Name);
        Padding=new Thickness(0);Margin=new Thickness(0,0,6,6);Cursor=Cursors.Hand;
        tile=new Border{Width=size,Height=size,CornerRadius=new CornerRadius(size>60?10:7),Background=Paint("Rail"),
            Child=Text(picture.File.Format.ToUpperInvariant(),11,"Muted",true)};
        InlinePreview=previewHeight>0;
        if(InlinePreview)
        {
            HorizontalContentAlignment=HorizontalAlignment.Stretch;
            VerticalContentAlignment=VerticalAlignment.Stretch;
            Margin=new Thickness(0);
            tile.Width=tile.Height=double.NaN;
            tile.MaxHeight=previewHeight;
            tile.MinHeight=42;
            tile.CornerRadius=new CornerRadius(6);
        }
        tile.Child.SetValue(HorizontalAlignmentProperty,HorizontalAlignment.Center);
        Content=new Border{Child=tile,CornerRadius=new CornerRadius(size>60?12:9),
            BorderBrush=selected?Paint("Brand"):Brushes.Transparent,BorderThickness=new Thickness(2),Padding=new Thickness(1)};
        RenderOptions.SetBitmapScalingMode(tile,BitmapScalingMode.HighQuality);
        Click+=(_,_)=>open(Picture);
        ContextMenuOpening+=(_,e)=>{
            if(size!=96||Picture.File.Location=="")return;
            for(DependencyObject? p=this;p!=null;p=VisualTreeHelper.GetParent(p))
                if(p is ChatPane chat)
                {
                    e.Handled=true;
                    var menu=chat.SourceMenu(new(Picture.File.Location),"",()=>open(Picture),Picture);
                    menu.PlacementTarget=this;menu.IsOpen=true;
                    return;
                }
        };
        Loaded+=Load;
        Unloaded+=(_,_)=>{loading?.Cancel();loading?.Dispose();loading=null;};
    }

    async void Load(object sender,RoutedEventArgs e)
    {
        if(Decoded||loading!=null)return;
        loading=new();
        var token=loading.Token;
        try
        {
            BitmapSource bitmap;
            try{bitmap=await ChatPicture.Read(Picture.File,true,token,InlinePreview?1280:280);}
            catch(Exception) when(Picture.File.Format=="webp"&&!token.IsCancellationRequested&&File.Exists(Picture.File.Location))
            {
                bitmap=await WebThumbnail(token);
            }
            if(token.IsCancellationRequested)return;
            if(InlinePreview)
            {
                tile.Child=new Image{Source=bitmap,Stretch=Stretch.Uniform,StretchDirection=StretchDirection.DownOnly,
                    MaxHeight=tile.MaxHeight,HorizontalAlignment=HorizontalAlignment.Left};
                tile.Background=Brushes.Transparent;
            }
            else
            {
                tile.Child=null;
                tile.Background=new ImageBrush(bitmap){Stretch=Stretch.UniformToFill};
            }
        }
        catch(Exception ex)
        {
            if(!token.IsCancellationRequested)
            {
                ToolTip=Picture.File.Name+"\n"+ex.Message.Short();
                if(!File.Exists(Picture.File.Location)&&tile.Child is TextBlock label)
                    label.Text=InlinePreview||tile.Width>60?"Нет файла":"—";
            }
        }
    }

    // On systems without a WIC WebP codec, use the same local-only media viewer as the gallery.
    static readonly SemaphoreSlim webReaders=new(2);
    async Task<BitmapSource> WebThumbnail(CancellationToken token)
    {
        await webReaders.WaitAsync(token);
        var placeholder=tile.Child;
        try
        {
            token.ThrowIfCancellationRequested();
            using var web=new ResultBrowser(Picture.File,"",true){IsHitTestVisible=false,Opacity=0};
            tile.Child=web;
            if(!await web.LoadedPage.WaitAsync(token)||web.Core is not {} core)throw new IOException("Не удалось открыть WebP.");
            var result=await core.ExecuteScriptAsync($$"""
                (()=>{const img=document.images[0], canvas=document.createElement('canvas');
                const k=Math.min(1,{{(InlinePreview?1280:280)}}/Math.max(img.naturalWidth,img.naturalHeight));
                canvas.width=Math.max(1,img.naturalWidth*k);canvas.height=Math.max(1,img.naturalHeight*k);
                canvas.getContext('2d').drawImage(img,0,0,canvas.width,canvas.height);
                return canvas.toDataURL('image/png').split(',')[1]})()
                """).WaitAsync(token);
            using var memory=new MemoryStream(Convert.FromBase64String(System.Text.Json.JsonSerializer.Deserialize<string>(result)!));
            return NoteImages.Decode(memory,InlinePreview?1280:280);
        }
        finally
        {
            tile.Child=placeholder;
            webReaders.Release();
        }
    }
}
