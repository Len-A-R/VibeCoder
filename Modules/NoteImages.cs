using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Windows.Media.Imaging;
using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace VibeCoder;

internal static partial class NoteImages
{
    internal const string Filter="Изображения|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff;*.webp";
    const string Folder="NoteImages";
    static string DirectoryPath=>Path.Combine(App.DataDir,Folder);

    [GeneratedRegex(@"\ANoteImages/[a-f0-9]{24}\.(png|jpg|gif|bmp|tiff|webp)\z",RegexOptions.CultureInvariant)]
    private static partial Regex ImageUri();

    // Only resolve VibeCoder's own image references. Never dereference a path supplied in arbitrary Markdown.
    internal static string? Resolve(string? url)=>url!=null&&ImageUri().IsMatch(url)?
        Path.Combine(DirectoryPath,Path.GetFileName(url)):null;

    internal static bool IsSupported(string path)=>Results.Format(path) is "png" or "jpg" or "gif" or "bmp" or "tiff" or "webp";
    internal static string FromFile(string path)
    {
        if(!IsSupported(path))throw new InvalidDataException("Выберите изображение PNG, JPEG, GIF, BMP, TIFF или WebP.");
        using var stream=File.OpenRead(path);
        return Store(stream,Path.GetFileNameWithoutExtension(path),Results.Format(path)!);
    }

    internal static string FromBitmap(BitmapSource bitmap)
    {
        var encoder=new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var memory=new MemoryStream();
        encoder.Save(memory);
        return Store(memory,"Снимок","png");
    }

    internal static string? FromClipboard(IDataObject data)
    {
        if(data.GetDataPresent(DataFormats.FileDrop)&&data.GetData(DataFormats.FileDrop) is string[] files&&
            files.Length>0&&files.All(IsSupported))
            return string.Join("\r\n\r\n",files.Select(FromFile));
        foreach(var type in new[]{"PNG","image/png"})
        {
            if(!data.GetDataPresent(type,false))continue;
            var content=data.GetData(type,false);
            if(content is BitmapSource png)return FromBitmap(png);
            if(content is MemoryStream memory)content=memory.ToArray();
            if(content is byte[] bytes&&bytes.Length>0)
            {
                using var buffer=new MemoryStream(bytes,false);
                return Store(buffer,"Снимок","png");
            }
        }
        if(data.GetDataPresent(DataFormats.Bitmap)&&data.GetData(DataFormats.Bitmap) is BitmapSource bitmap)
            return FromBitmap(bitmap);
        return null;
    }

    static string Store(Stream stream,string label,string extension)
    {
        // Decode before committing any link or writing a file with an image extension.
        _=Decode(stream,128);
        stream.Position=0;
        var name=Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant()[..24]+"."+extension;
        Directory.CreateDirectory(DirectoryPath);
        var target=Path.Combine(DirectoryPath,name);
        if(!File.Exists(target))
        {
            stream.Position=0;
            var temp=target+"."+Guid.NewGuid().ToString("N")+".part";
            try
            {
                using(var writer=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                    stream.CopyTo(writer);
                File.Move(temp,target);
            }
            finally{if(File.Exists(temp))File.Delete(temp);}
        }
        var alt=label.Replace("[","(").Replace("]",")").ReplaceLineEndings(" ").Trim();
        if(alt.Length==0)alt="Изображение";
        return $"![{alt}]({Folder}/{name})";
    }

    internal static BitmapSource Read(string path)
    {
        using var stream=File.OpenRead(path);
        return Decode(stream,1600);
    }
    internal static BitmapSource Decode(Stream stream,int edge)
    {
        stream.Position=0;
        var header=BitmapFrame.Create(stream,BitmapCreateOptions.IgnoreColorProfile,BitmapCacheOption.None);
        var width=header.PixelWidth;var height=header.PixelHeight;
        if(width<=0||height<=0)throw new InvalidDataException("Неверный размер изображения.");
        stream.Position=0;
        var image=new BitmapImage();
        image.BeginInit();
        image.StreamSource=stream;
        image.CacheOption=BitmapCacheOption.OnLoad;
        image.CreateOptions=BitmapCreateOptions.IgnoreColorProfile;
        if(width>=height)image.DecodePixelWidth=Math.Min(width,edge);
        else image.DecodePixelHeight=Math.Min(height,edge);
        image.EndInit();image.Freeze();
        return image;
    }

    internal static void Export(string path,string body)
    {
        if(Path.GetExtension(path).Equals(".md",StringComparison.OrdinalIgnoreCase))
        {
            var images=Markdown.Parse(body).Descendants<LinkInline>().Where(link=>link.IsImage)
                .Select(link=>Resolve(link.Url)).OfType<string>().Distinct().ToList();
            var folder=Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!,Folder);
            foreach(var source in images)
            {
                Directory.CreateDirectory(folder);
                var target=Path.Combine(folder,Path.GetFileName(source));
                if(!File.Exists(target))File.Copy(source,target);
                else
                {
                    using var original=File.OpenRead(source);
                    using var existing=File.OpenRead(target);
                    if(!SHA256.HashData(original).SequenceEqual(SHA256.HashData(existing)))
                        throw new IOException("Рядом с заметкой уже есть другое изображение с именем "+Path.GetFileName(target));
                }
            }
        }
        File.WriteAllText(path,body);
    }
}
