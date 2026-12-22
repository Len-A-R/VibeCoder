using FluentFTP;

namespace VibeCoder;

// One worker per action. Never share an FTP command channel across two panels.
internal sealed partial class FileOperations(CancellationToken cancel,IProgress<string>? progress=null,IProgress<FileProgress>? measured=null):IAsyncDisposable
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
    internal Task Delete(FileRow row)=>DeleteMany([row],permanent:true);
    internal async Task DeleteMany(FileRow[] items,bool permanent)
    {
        if(items.Length==0)return;
        foreach(var file in items)Check(file);
        if(!permanent)
        {
            var meter=new FileMeter(measured,items.Length);
            meter.Update(items[0].Name);
            await RecycleFiles.Send(items,cancel,row=>meter.Finish(row.Name,1));
            return;
        }
        var entries=new List<FileRow>();
        foreach(var file in items)
            entries.AddRange((await Plan(file,null)).Select(p=>p.Row));
        var deletion=new FileMeter(measured,entries.Count);
        deletion.Update(entries[^1].Name);
        for(int i=entries.Count-1;i>=0;i--)
        {
            await Remove(entries[i]);
            deletion.Finish(entries[i].Name,1);
        }
    }

    internal Task Transfer(FileRow source,FileLocation target,bool move)=>TransferMany([source],target.Parent!,move,target.Name);
    internal async Task TransferMany(FileRow[] items,FileLocation folder,bool move,string? name=null)
    {
        if(items.Length==0)return;
        var jobs=new List<(FileRow Row,FileLocation Target,bool Rename)>();
        long total=0;
        foreach(var source in items)
        {
            var target=folder.Child(name??source.Name);
            Check(source);
            if(source.Location.Contains(target))throw new IOException("Нельзя перенести или скопировать папку в саму себя.");
            await Vacant(target);
            if(move&&source.Location.SameDrive(target))
            {
                jobs.Add((source,target,true));total++;
                continue;
            }
            foreach(var (row,dest) in await Plan(source,target))
            {
                jobs.Add((row,dest!,false));
                total=checked(total+FileMeter.Weight(row,dest!)+(move?1:0));
            }
        }
        var meter=new FileMeter(measured,total,jobs.Count(j=>!j.Row.Directory));
        meter.Update(items[0].Name);
        foreach(var (row,dest,rename) in jobs)
        {
            cancel.ThrowIfCancellationRequested();
            if(!row.Directory)meter.BeginFile(row.Name,rename?1:FileMeter.Weight(row,dest));
            if(rename)await Rename(row,dest);
            else if(row.Directory)await Create(dest,true);
            else await CopyFile(row,dest,meter);
            meter.Finish(row.Name,rename?1:FileMeter.Weight(row,dest));
        }
        if(!move)return;
        var plan=jobs.Where(j=>!j.Rename).Select(j=>(j.Row,j.Target)).ToList();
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
        for(int i=plan.Count-1;i>=0;i--)
        {
            await Remove(plan[i].Row);
            meter.Finish(plan[i].Row.Name,1);
        }
    }

    async Task TransferBytes(FileRow row,FileLocation target,FileMeter? meter=null,long offset=0)
    {
        var source=row.Location;
        if(source.Site==null&&target.Site==null)
        {
            await using var input=new FileStream(source.Path,FileMode.Open,FileAccess.Read,FileShare.Read,131072,true);
            await using var output=new FileStream(target.Path,FileMode.CreateNew,FileAccess.Write,FileShare.None,131072,true);
            var buffer=System.Buffers.ArrayPool<byte>.Shared.Rent(131072);
            try
            {
                int n;
                while((n=await input.ReadAsync(buffer.AsMemory(0,131072),cancel))!=0)
                {
                    await output.WriteAsync(buffer.AsMemory(0,n),cancel);
                    meter?.Update(row.Name,Math.Min(output.Position,Math.Max(0,row.Size)));
                }
            }
            finally{System.Buffers.ArrayPool<byte>.Shared.Return(buffer);}
            return;
        }
        if(target.Site==null)
        {
            var client=await Client(source.Site!);
            var status=await client.DownloadFile(target.Path,source.Path,FtpLocalExists.Skip,FtpVerify.None,meter==null?null:new FileMeter.FtpBytes(meter,row,offset),cancel);
            if(status!=FtpStatus.Success)throw new IOException("Ошибка загрузки с FTP.");
            return;
        }
        if(source.Site!=null)
        {
            var temp=new FileLocation(Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N")));
            try
            {
                await TransferBytes(row,temp,meter);
                await TransferBytes(row with{Location=temp},target,meter,Math.Max(0,row.Size));
            }
            finally{File.Delete(temp.Path);}
            return;
        }
        var ftp=await Client(target.Site);
        if(await ftp.UploadFile(source.Path,target.Path,FtpRemoteExists.Skip,false,FtpVerify.None,meter==null?null:new FileMeter.FtpBytes(meter,row,offset),cancel)!=FtpStatus.Success)
            throw new IOException("Ошибка передачи на FTP.");
    }
    async Task CopyFile(FileRow row,FileLocation target,FileMeter? meter=null)
    {
        Check(row);await Vacant(target);
        var part=target.Parent!.Child("vc-"+Guid.NewGuid().ToString("N")+".part");
        bool complete=false;
        try
        {
            await TransferBytes(row,part,meter);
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
