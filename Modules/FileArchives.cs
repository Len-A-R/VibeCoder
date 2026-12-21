using System.IO.Compression;
using System.Text;

namespace VibeCoder;

// Only paths created under this per-operation directory can be removed on disposal.
internal sealed class FileScratch:IDisposable
{
    readonly DirectoryInfo root=Directory.CreateTempSubdirectory("vc-manager-");
    internal FileLocation Folder=>new(root.FullName);
    public void Dispose()
    {
        if(root.Parent?.FullName!=Path.TrimEndingDirectorySeparator(Path.GetTempPath())||
           !root.Name.StartsWith("vc-manager-",StringComparison.Ordinal)||root.Attributes.HasFlag(FileAttributes.ReparsePoint))return;
        try{root.Delete(true);}
        catch(Exception e) when(e is IOException or UnauthorizedAccessException){System.Diagnostics.Debug.WriteLine(e.Message);}
    }
}

internal sealed partial class FileOperations
{
    internal static bool IsZip(FileRow item)=>!item.Directory&&item.Extension.Equals("zip",StringComparison.OrdinalIgnoreCase);
    internal static string ArchiveName(FileRow[] items)=>items.Length==1?
        (items[0].Directory?items[0].Name:Path.GetFileNameWithoutExtension(items[0].Name))+".zip":"Архив.zip";
    internal static string DestinationName(FileRow archive)=>Path.GetFileNameWithoutExtension(archive.Name) is {Length:>0} name?name:"Распаковано";

    internal async Task<string> LocalFile(FileRow row,FileScratch scratch)
    {
        cancel.ThrowIfCancellationRequested();
        if(row.Directory||row.Link)throw new IOException("Выберите обычный файл.");
        if(row.Location.Site==null)return row.Location.Path;
        var local=scratch.Folder.Child(Guid.NewGuid().ToString("N"));
        await TransferBytes(row,local);
        if(row.Size>=0&&new FileInfo(local.Path).Length!=row.Size)throw new IOException("Файл FTP получен не полностью.");
        return local.Path;
    }
    internal async Task<FileComparison> Compare(FileRow left,FileRow right,FileScratch scratch)=>
        new(await LocalFile(left,scratch),await LocalFile(right,scratch));

    internal async Task Pack(FileRow[] items,FileLocation destination)
    {
        if(items.Length==0)throw new IOException("Выберите файлы или папки.");
        await Vacant(destination);
        using var scratch=new FileScratch();
        var output=scratch.Folder.Child("result.zip");
        var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using(var archive=ZipFile.Open(output.Path,ZipArchiveMode.Create,Encoding.UTF8))
        {
            foreach(var item in items)
            {
                if(item.Directory&&item.Location.Contains(destination))
                    throw new IOException("Выберите папку для архива за пределами исходной папки.");
                var plan=await Plan(item,scratch.Folder.Child(item.Name));
                foreach(var (row,target) in plan)
                {
                    cancel.ThrowIfCancellationRequested();
                    string name=Path.GetRelativePath(scratch.Folder.Path,target!.Path).Replace(Path.DirectorySeparatorChar,'/');
                    if(!names.Add(name))throw new IOException("Повторяющееся имя в архиве: "+name);
                    progress?.Report("Архивация · "+name);
                    var entry=archive.CreateEntry(row.Directory?name+"/":name,CompressionLevel.Optimal);
                    if(row.Modified.Year is >=1980 and <=2107)entry.LastWriteTime=row.Modified;
                    if(row.Directory)continue;
                    var path=await LocalFile(row,scratch);
                    await using(var input=File.OpenRead(path))
                    await using(var sink=entry.Open())await input.CopyToAsync(sink,131072,cancel);
                    if(row.Location.Site!=null)File.Delete(path);
                }
            }
        }
        await CopyFile(FromLocal(new FileInfo(output.Path)),destination);
    }

    internal async Task Extract(FileRow source,FileLocation destination)
    {
        if(!IsZip(source))throw new IOException("Выберите ZIP-архив.");
        await Vacant(destination);
        using var scratch=new FileScratch();
        var path=await LocalFile(source,scratch);
        var folder=scratch.Folder.Child("contents");
        Directory.CreateDirectory(folder.Path);
        // Keep the destination untouched until the entire archive has been checked and read.
        using(var archive=ZipFile.OpenRead(path))
        {
            if(archive.Entries.Count>100000)throw new IOException("В архиве больше 100 000 записей.");
            long remaining=8L*1024*1024*1024;
            var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var entry in archive.Entries)
            {
                cancel.ThrowIfCancellationRequested();
                string name=entry.FullName.Replace('\\','/');
                bool directory=name.EndsWith('/');
                if(directory)name=name[..^1];
                var parts=name.Split('/');
                if(parts.Length>128||parts.Any(s=>s is "" or "." or ".."||s.Contains(':'))||
                    !names.Add(name)||(entry.ExternalAttributes&0xF0000000)==0xA0000000||
                    (entry.ExternalAttributes&(int)FileAttributes.ReparsePoint)!=0)
                    throw new IOException("Недопустимый путь, ссылка или повтор имени в архиве.");
                var target=folder;
                foreach(var part in parts)target=target.Child(part);
                if(!folder.Contains(target)||target==folder)throw new IOException("Путь выходит за пределы папки.");
                if(entry.Length>remaining)throw new IOException("Распакованные файлы превышают 8 ГБ.");
                remaining-=entry.Length;
                progress?.Report("Распаковка · "+name);
                if(directory){Directory.CreateDirectory(target.Path);continue;}
                Directory.CreateDirectory(target.Parent!.Path);
                await using(var input=entry.Open())
                await using(var output=new FileStream(target.Path,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                {
                    await input.CopyToAsync(output,131072,cancel);
                    if(output.Length!=entry.Length)throw new IOException("Повреждённая запись в архиве.");
                }
                File.SetLastWriteTime(target.Path,entry.LastWriteTime.LocalDateTime);
            }
        }
        var unpacked=FromLocal(new DirectoryInfo(folder.Path));
        if(OperatingSystem.IsWindows()&&folder.SameDrive(destination))await Rename(unpacked,destination);
        else await Transfer(unpacked,destination,false);
    }
}
