using FluentFTP;

namespace VibeCoder;

// One worker per action. Never share an FTP command channel across two panels.
internal sealed partial class FileOperations(CancellationToken cancel,IProgress<string>? progress=null):IAsyncDisposable
{
    readonly Dictionary<FtpSite,AsyncFtpClient> clients=[];
    async Task<AsyncFtpClient> Client(FtpSite site)
    {
        if(clients.TryGetValue(site,out var existing))return existing;
        var ftp=site.Client();clients.Add(site,ftp);
        await ftp.Connect(cancel);
        return ftp;
    }
    public async ValueTask DisposeAsync()
    {
        foreach(var ftp in clients.Values)await ftp.DisposeAsync();
    }
    static FileRow FromLocal(FileSystemInfo f)=>new(new(f.FullName),f is DirectoryInfo,
        f is FileInfo info?info.Length:0,f.LastWriteTime,f.Attributes.HasFlag(FileAttributes.ReparsePoint));

    internal async Task<List<FileRow>> List(FileLocation folder)
    {
        cancel.ThrowIfCancellationRequested();
        if(folder.Site!=null)
        {
            var ftp=await Client(folder.Site);
            if(!await ftp.DirectoryExists(folder.Path,cancel))throw new IOException("Каталог FTP не найден.");
            var files=await ftp.GetListing(folder.Path,cancel);
            return files.Where(f=>f.Name is not ("." or "..")).Select(f=>new FileRow(folder.Child(f.Name),
                f.Type==FtpObjectType.Directory,f.Size,f.Modified,f.Type==FtpObjectType.Link)).ToList();
        }
        if(folder.IsServer)return WindowsShare.Shares(folder);
        var rows=new List<FileRow>();
        foreach(var f in new DirectoryInfo(folder.Path).EnumerateFileSystemInfos())
        {
            cancel.ThrowIfCancellationRequested();
            try{rows.Add(FromLocal(f));}catch(FileNotFoundException){/* changed during enumeration */}
        }
        return rows;
    }
    internal async Task<bool> Exists(FileLocation item)
    {
        if(item.Site==null)return Path.Exists(item.Path);
        var ftp=await Client(item.Site);
        return await ftp.FileExists(item.Path,cancel)||await ftp.DirectoryExists(item.Path,cancel);
    }
    async Task Vacant(FileLocation item)
    {
        cancel.ThrowIfCancellationRequested();
        if(item.IsServer||item.Parent is not {IsServer:false})throw new IOException("Выберите папку назначения.");
        if(await Exists(item))throw new IOException("Уже существует «"+item.Name+"». Укажите другое имя.");
    }
    internal async Task Create(FileLocation item,bool directory)
    {
        await Vacant(item);
        if(item.Site==null)
        {
            if(directory)Directory.CreateDirectory(item.Path);
            else using(File.Open(item.Path,FileMode.CreateNew,FileAccess.Write,FileShare.None)){}
        }
        else
        {
            var ftp=await Client(item.Site);
            if(directory)
            {
                if(!await ftp.CreateDirectory(item.Path,false,cancel))throw new IOException("Не удалось создать каталог FTP.");
            }
            else
            {
                using var empty=new MemoryStream();
                if(await ftp.UploadStream(empty,item.Path,FtpRemoteExists.Skip,false,null,cancel)!=FtpStatus.Success)
                    throw new IOException("Не удалось создать файл FTP.");
            }
        }
    }

    static void Check(FileRow row)
    {
        if(!row.CanChange)throw new IOException("Нельзя изменять корни, общие ресурсы и символические ссылки.");
        if(row.Location.Site==null&&File.GetAttributes(row.Location.Path).HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("Ссылка пропущена. Операция остановлена.");
    }
    internal async Task Rename(FileRow row,FileLocation target)
    {
        Check(row);
        if(!row.Location.SameDrive(target))throw new IOException("Для другого диска используйте перенос.");
        await Vacant(target);
        if(target.Site!=null)await (await Client(target.Site)).Rename(row.Location.Path,target.Path,cancel);
        else if(row.Directory)Directory.Move(row.Location.Path,target.Path);
        else File.Move(row.Location.Path,target.Path);
    }

    async Task Remove(FileRow row)
    {
        cancel.ThrowIfCancellationRequested();Check(row);
        var item=row.Location;
        if(item.Site!=null)
        {
            var ftp=await Client(item.Site);
            if(!row.Directory)await ftp.DeleteFile(item.Path,cancel);
            else
            {
                var response=await ftp.Execute("RMD "+item.Path,cancel);
                if(!response.Success)throw new IOException("Не удалось удалить пустую папку FTP. "+response.Message);
            }
        }
        else if(row.Directory)Directory.Delete(item.Path,false);
        else File.Delete(item.Path);
    }

    // Snapshot the source tree before creating a destination. New files are never
    // swept up by a recursive delete, even during a cross-server move.
    async Task<List<(FileRow Row,FileLocation? Target)>> Plan(FileRow source,FileLocation? target)
    {
        var plan=new List<(FileRow Row,FileLocation? Target)>{(source,target)};
        for(int i=0;i<plan.Count;i++)
        {
            var (row,dest)=plan[i];
            cancel.ThrowIfCancellationRequested();Check(row);
            if(row.Directory)
                foreach(var child in await List(row.Location))plan.Add((child,dest?.Child(child.Name)));
        }
        return plan;
    }
    internal async Task Delete(FileRow row)
    {
        var plan=await Plan(row,null);
        for(int i=plan.Count-1;i>=0;i--)
        {
            progress?.Report("Удаление · "+plan[i].Row.Name);
            await Remove(plan[i].Row);
        }
    }
    internal async Task Transfer(FileRow source,FileLocation target,bool move)
    {
        Check(source);
        if(source.Location.Contains(target))throw new IOException("Нельзя перенести или скопировать папку в саму себя.");
        if(move&&source.Location.SameDrive(target)){await Rename(source,target);return;}
        await Vacant(target);
        var plan=await Plan(source,target);
        int i=0;
        foreach(var (row,dest) in plan)
        {
            cancel.ThrowIfCancellationRequested();
            progress?.Report($"{++i} / {plan.Count} · {row.Name}");
            if(row.Directory)await Create(dest!,true);
            else await CopyFile(row,dest!);
        }
        if(!move)return;
        // Never delete a source that changed while the transfer was in flight.
        foreach(var (row,_) in plan)
        {
            if(row.Directory)continue;
            if(row.Size<0)throw new IOException("Размер источника неизвестен. Исходные файлы оставлены на месте.");
            if(row.Location.Site is {} site)
            {
                var file=await (await Client(site)).GetObjectInfo(row.Location.Path,true,cancel);
                if(file==null||file.Size!=row.Size||file.Modified!=row.Modified)
                    throw new IOException("Исходный файл FTP изменился. Оригиналы оставлены на месте.");
            }
            else
            {
                var f=new FileInfo(row.Location.Path);
                if(f.Length!=row.Size||f.LastWriteTime!=row.Modified)
                    throw new IOException("Исходный файл изменился. Оригиналы оставлены на месте.");
            }
        }
        for(i=plan.Count-1;i>=0;i--)await Remove(plan[i].Row);
    }

    async Task TransferBytes(FileRow row,FileLocation target)
    {
        var source=row.Location;
        if(source.Site==null&&target.Site==null)
        {
            await using var input=new FileStream(source.Path,FileMode.Open,FileAccess.Read,FileShare.Read,131072,true);
            await using var output=new FileStream(target.Path,FileMode.CreateNew,FileAccess.Write,FileShare.None,131072,true);
            await input.CopyToAsync(output,131072,cancel);
            return;
        }
        if(target.Site==null)
        {
            var client=await Client(source.Site!);
            var status=await client.DownloadFile(target.Path,source.Path,FtpLocalExists.Skip,FtpVerify.None,null,cancel);
            if(status!=FtpStatus.Success)throw new IOException("Ошибка загрузки с FTP.");
            return;
        }
        if(source.Site!=null)
        {
            var temp=new FileLocation(Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N")));
            try
            {
                await TransferBytes(row,temp);
                await TransferBytes(row with{Location=temp},target);
            }
            finally{File.Delete(temp.Path);}
            return;
        }
        var ftp=await Client(target.Site);
        if(await ftp.UploadFile(source.Path,target.Path,FtpRemoteExists.Skip,false,FtpVerify.None,null,cancel)!=FtpStatus.Success)
            throw new IOException("Ошибка передачи на FTP.");
    }
    async Task CopyFile(FileRow row,FileLocation target)
    {
        Check(row);await Vacant(target);
        var part=target.Parent!.Child("vc-"+Guid.NewGuid().ToString("N")+".part");
        bool complete=false;
        try
        {
            await TransferBytes(row,part);
            long size=part.Site==null?new FileInfo(part.Path).Length:await (await Client(part.Site)).GetFileSize(part.Path,-1,cancel);
            if(row.Size>=0&&size!=row.Size)throw new IOException("Размер копии не совпадает. Источник сохранён.");
            if(part.Site==null&&row.Modified!=DateTime.MinValue)File.SetLastWriteTime(part.Path,row.Modified);
            await Rename(new(part,false,size,row.Modified),target);
            complete=true;
        }
        finally
        {
            if(!complete)
            {
                try
                {
                    if(part.Site==null)File.Delete(part.Path);
                    else if(clients.TryGetValue(part.Site,out var ftp)&&ftp.IsConnected)
                        await ftp.DeleteFile(part.Path,CancellationToken.None);
                }
                catch(Exception){/* Leave only the uniquely named partial file if cleanup is impossible. */}
            }
        }
    }
}
