namespace VibeCoder;

internal static partial class SelfTest
{
    sealed class OperationTrace:IProgress<FileProgress>
    {
        public readonly List<FileProgress> Events=[];
        public void Report(FileProgress sample)=>Events.Add(sample);
    }
    static async Task CheckFileOperations(CancellationToken cancel)
    {
        var root=FileLocation.Local(Directory.CreateDirectory(Path.Combine(App.DataDir,"FileTests")).FullName);
        await using var io=new FileOperations(cancel);
        async Task<FileRow> Item(FileLocation folder,string name)=>(await io.List(folder)).Single(r=>r.Name==name);
        var source=root.Child("Папка 1");
        await io.Create(source,true);
        await io.Create(source.Child("Empty"),true);
        var file=source.Child("пример 1.txt");
        File.WriteAllText(file.Path,"Тестовая строка");
        var data=await Item(root,source.Name);
        var trace=new OperationTrace();
        await using(var measured=new FileOperations(cancel,measured:trace))
        {
            var batch=root.Child("Batch");
            await io.Create(batch,true);
            File.WriteAllBytes(root.Child("A.bin").Path,new byte[1024*1024]);
            File.WriteAllBytes(root.Child("B.bin").Path,new byte[2*1024*1024]);
            await measured.TransferMany([await Item(root,"A.bin"),await Item(root,"B.bin")],batch,false);
            var events=trace.Events;
            Check(events[0].Percent==0&&events[^1].Percent==100&&events[^1].CurrentPercent==100&&
                events.Select(p=>p.Completed).SequenceEqual(events.Select(p=>p.Completed).Order()),"monotonic aggregate transfer progress");
            Check(events.Any(p=>p.Multiple&&p.Index==2&&p.Name=="B.bin"&&p.CurrentPercent==0&&p.Percent is >32 and <34&&p.Remaining!=null),
                "second file starts at zero while total shows one third and ETA");
            events.Clear();
            await measured.DeleteMany([await Item(root,batch.Name)],true);
            Check(events.First().Total==3&&events.Last().Percent==100,"recursive deletion counts children and parent");
            events.Clear();
            await io.Create(batch,true);
            await measured.TransferMany([await Item(root,"A.bin"),await Item(root,"B.bin")],batch,true);
            Check(events.First().Total==2&&events.Last().Percent==100,"same-volume move counts completed renames");
            Check(!RecycleFiles.Supported(new(FileLocation.Local(@"\\localhost\share\a"),false,0,default)),"ordinary delete refuses network paths");
            if(Environment.GetEnvironmentVariable("VC_TEST_RECYCLE")=="1")
            {
                var recycle=root.Child("vc-recycle-"+Guid.NewGuid().ToString("N")+".txt");
                File.WriteAllText(recycle.Path,"VibeCoder recycle check");
                await measured.DeleteMany([await Item(root,recycle.Name)],false);
                Check(!File.Exists(recycle.Path),"recycled temporary file "+recycle.Path);
            }
        }
        var second=root.Child("Копия");
        await io.Transfer(data,second,false);
        Check(File.ReadAllText(second.Child(file.Name).Path)=="Тестовая строка"&&Directory.Exists(second.Child("Empty").Path),"recursive copy includes empty directories");
        var zip=root.Child("Поставка.zip");
        await io.Pack([data],zip);
        var packed=await Item(root,zip.Name);
        var extracted=root.Child("Из архива");
        await io.Extract(packed,extracted);
        var unpacked=extracted.Child(source.Name).Child(file.Name);
        Check(File.ReadAllText(unpacked.Path)==File.ReadAllText(file.Path)&&Directory.Exists(extracted.Child(source.Name).Child("Empty").Path),
            "ZIP preserves Cyrillic names, nested content and empty folders");
        var bad=root.Child("invalid.zip");
        using(var archive=System.IO.Compression.ZipFile.Open(bad.Path,System.IO.Compression.ZipArchiveMode.Create))
            archive.CreateEntry("../escape.txt");
        bool refused=false;
        try{await io.Extract(await Item(root,bad.Name),root.Child("Unsafe"));}catch(IOException){refused=true;}
        Check(refused&&!Directory.Exists(root.Child("Unsafe").Path),"reject traversal before creating destination");
        var pair=new FileComparison(file.Path,unpacked.Path);
        Check(pair.Patch(3,cancel).Contains("полностью совпадают"),"identical files");
        File.WriteAllText(unpacked.Path,"Новая строка\nДобавлено");
        var changes=GitComparison.Parse(pair.Patch(0,cancel));
        Check(changes.Deleted==1&&changes.Added==2&&changes.Blocks.Count==1,"two independent files in the standard comparison");
        File.WriteAllBytes(unpacked.Path,[0,1,2]);
        Check(pair.Patch(0,cancel).Contains("смещении"),"binary comparison reports first differing byte");
        File.WriteAllText(file.Path,"a\nb\nc\nd\ne\nf\ng");
        File.WriteAllText(unpacked.Path,"a\nB\nc\nd\ne\nF\ng");
        Check(GitComparison.Parse(pair.Patch(1,cancel)).Left.Count(r=>r.Kind=="hunk")==2&&
            GitComparison.Parse(pair.Patch(null,cancel)).Left.Count(r=>r.Kind=="hunk")==1,"context and whole file comparison");
        File.WriteAllText(file.Path,"Тестовая строка");
        bool blocked=false;
        try{await io.Transfer(data,source.Child("loop"),false);}catch(IOException){blocked=true;}
        Check(blocked,"refuse recursive destination");
        blocked=false;
        try{await io.Transfer(data,second,false);}catch(IOException){blocked=true;}
        Check(blocked&&File.Exists(file.Path),"copy cannot overwrite an existing destination");
        var name=second.Child("sample.sql");
        await io.Rename(await Item(second,file.Name),name);
        Check(File.Exists(name.Path),"rename file");
        await io.Transfer(await Item(second,name.Name),root.Child(name.Name),true);
        Check(!File.Exists(name.Path)&&File.Exists(root.Child(name.Name).Path),"move file");
        await io.Delete(await Item(root,second.Name));
        Check(!Directory.Exists(second.Path),"remove folder tree");
        foreach(var invalid in new[]{"..","a/b","a\\b","a:b","CON","trailing.","x\n"})
        {
            blocked=false;try{root.Child(invalid);}catch(IOException){blocked=true;}
            Check(blocked,"reject unsafe component");
        }
        using var stop=new CancellationTokenSource();
        stop.Cancel();
        await using var stopped=new FileOperations(stop.Token);
        bool cancelled=false;
        try{await stopped.Transfer(data,second,false);}catch(OperationCanceledException){cancelled=true;}
        Check(cancelled&&!Directory.Exists(second.Path)&&File.Exists(file.Path),"cancel leaves source intact");
        var server=FileLocation.Local(@"\\localhost");
        Check(server.IsServer&&server.Parent==null&&server.Child("share").Parent==server,"UNC server and share breadcrumbs");
        if(Environment.GetEnvironmentVariable("VC_TEST_SMB")=="1")
        {
            var unc=FileLocation.Local(@"\\localhost\"+root.Path[0]+"$"+root.Path[2..]);
            Check((await io.List(unc)).Any(r=>r.Name==source.Name),"list SMB folder");
            var remote=unc.Child("SMB");
            await io.Transfer(data,remote,false);
            Check(File.ReadAllText(remote.Child(file.Name).Path)=="Тестовая строка","copy to SMB");
            await io.Rename(await Item(unc,"SMB"),unc.Child("Renamed"));
            await io.Delete(await Item(unc,"Renamed"));
            Check(!Directory.Exists(unc.Child("Renamed").Path),"rename and remove SMB directory");
        }
        if(Environment.GetEnvironmentVariable("VC_TEST_FTP") is {} port&&int.TryParse(port,out int number))
        {
            var ftp=FileLocation.Connect("ftp://127.0.0.1:"+number+"/","test",Environment.GetEnvironmentVariable("VC_TEST_KEY")!);
            Check(ftp.Site!=null&&ftp.Parent==null&&ftp.Child("sub").Parent==ftp,"FTP root and navigation");
            await io.Pack([data],ftp.Child("transfer.zip"));
            var remoteArchive=await Item(ftp,"transfer.zip");
            await io.Extract(remoteArchive,ftp.Child("extracted"));
            var remoteFolder=await Item(ftp,"extracted");
            var remoteFile=await Item(remoteFolder.Location.Child(source.Name),file.Name);
            using(var scratch=new FileScratch())
                Check((await io.Compare(await Item(source,file.Name),remoteFile,scratch)).Patch(2,cancel).Contains("полностью совпадают"),
                    "ZIP and compare through FTP");
            await io.Delete(remoteArchive);await io.Delete(remoteFolder);
            await io.Transfer(data,ftp.Child(source.Name),false);
            Check((await io.List(ftp.Child(source.Name))).Any(r=>r.Name==file.Name&&r.Size==new FileInfo(file.Path).Length),"FTP upload and list Unicode names");
            await io.Rename(await Item(ftp,source.Name),ftp.Child("renamed"));
            var remote=await Item(ftp,"renamed");
            await io.Transfer(remote,ftp.Child("duplicate"),false);
            await io.Delete(await Item(ftp,"duplicate"));
            await io.Transfer(remote,root.Child("from-ftp"),true);
            Check(File.ReadAllText(root.Child("from-ftp").Child(file.Name).Path)=="Тестовая строка"&&(await io.List(ftp)).Count==0,
                "FTP rename, remote copy, delete and verified move to disk");
            await io.Create(ftp.Child("empty.txt"),false);
            Check((await Item(ftp,"empty.txt")).Size==0,"create empty FTP file");
            await io.Delete(await Item(ftp,"empty.txt"));
        }
    }
}
