using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media.Imaging;

namespace VibeCoder;

internal sealed record ChatPicture(int Index,ResultFile File)
{
    internal static (string Text,List<ResultFile> Files) Parts(Entry entry,string agent,string folder)
    {
        if(entry.Role=="Результат"&&entry.File is {} result)return ("",[result]);
        bool user=entry.Role=="Вы";
        var text=entry.Text;
        List<ResultFile> files=[];
        if(entry.Role==agent||user&&text.Contains("!["))
            (text,files)=Results.Extract(text,folder,user);
        if(entry.File is {} file)files.Insert(0,file);
        if(entry.ImportedPictures is {Length:>0} pictures)
        {
            files.InsertRange(0,pictures);
            if(text=="[Изображение]")text="";
        }
        return (text,files);
    }

    internal static List<ChatPicture> Collect(Entry[] history,string agent,string folder,CancellationToken cancel)
    {
        var images=new List<ChatPicture>();
        var displayed=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for(int i=0;i<history.Length;i++)
        {
            cancel.ThrowIfCancellationRequested();
            var entry=history[i];
            if(entry.Role=="Вы")displayed.Clear();
            if(entry.File==null&&entry.ImportedPictures==null&&!entry.Text.Contains('.')&&!entry.Text.Contains("data:image/"))continue;
            foreach(var file in Parts(entry,agent,folder).Files)
                if(file.Picture&&displayed.Add(file.Location))images.Add(new(i,file));
        }
        return images;
    }

    static readonly SemaphoreSlim readers=new(3);
    internal static async Task<BitmapSource> Read(ResultFile file,bool small,CancellationToken token)
    {
        await readers.WaitAsync(token);
        try
        {
            return await Task.Run(()=>{
                token.ThrowIfCancellationRequested();
                using var input=new FileStream(file.Location,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
                if(small)return NoteImages.Decode(input,280);
                var frame=BitmapFrame.Create(input,BitmapCreateOptions.IgnoreColorProfile,BitmapCacheOption.None);
                if((long)frame.PixelWidth*frame.PixelHeight>80_000_000)
                    return NoteImages.Decode(input,8192);
                return NoteImages.Decode(input,Math.Max(frame.PixelWidth,frame.PixelHeight));
            },token);
        }
        finally{readers.Release();}
    }
}

internal sealed class ChatThumbnail : Button
{
    readonly Border tile;
    CancellationTokenSource? loading;
    internal ChatPicture Picture {get;}
    internal bool Decoded=>tile.Background is ImageBrush;
    internal ChatThumbnail(ChatPicture picture,Action<ChatPicture> open,int size=96,bool selected=false)
    {
        Picture=picture;
        SetResourceReference(StyleProperty,typeof(Button));
        BorderThickness=new Thickness(0);
        ToolTip=picture.File.Name;
        AutomationProperties.SetName(this,"Открыть изображение "+picture.File.Name);
        Padding=new Thickness(0);Margin=new Thickness(0,0,6,6);Cursor=Cursors.Hand;
        tile=new Border{Width=size,Height=size,CornerRadius=new CornerRadius(size>60?10:7),Background=Paint("Rail"),
            Child=Text(picture.File.Format.ToUpperInvariant(),11,"Muted",true)};
        tile.Child.SetValue(HorizontalAlignmentProperty,HorizontalAlignment.Center);
        Content=new Border{Child=tile,CornerRadius=new CornerRadius(size>60?12:9),
            BorderBrush=selected?Paint("Brand"):Brushes.Transparent,BorderThickness=new Thickness(2),Padding=new Thickness(1)};
        RenderOptions.SetBitmapScalingMode(tile,BitmapScalingMode.HighQuality);
        Click+=(_,_)=>open(Picture);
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
            var bitmap=await ChatPicture.Read(Picture.File,true,token);
            if(token.IsCancellationRequested)return;
            tile.Child=null;
            tile.Background=new ImageBrush(bitmap){Stretch=Stretch.UniformToFill};
        }
        catch(Exception ex)
        {
            if(!token.IsCancellationRequested)
            {
                ToolTip=Picture.File.Name+"\n"+ex.Message.Short();
                if(!File.Exists(Picture.File.Location)&&tile.Child is TextBlock label)
                    label.Text=tile.Width>60?"Нет файла":"—";
            }
        }
    }
}
