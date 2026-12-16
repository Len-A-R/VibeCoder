using System.Diagnostics;
using System.Text;
using static VibeCoder.GitClient;

namespace VibeCoder;

// Keep the exact working bytes and index stages until the user explicitly accepts the result.
internal sealed class GitMerge
{
    const int Limit=8*1024*1024;
    internal string Root {get;}
    internal string FileName {get;}
    internal string FullPath {get;}
    internal bool OursDeleted=>ours==null;
    internal bool TheirsDeleted=>theirs==null;
    internal int MarkerSize {get;}
    readonly byte[]? ours,theirs;
    readonly byte[] work;
    readonly string stages;
    internal string Fingerprint=>Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
        [..Encoding.UTF8.GetBytes(stages),..work]));

    GitMerge(string root,string name,string path,string stages,byte[] work,byte[]? ours,byte[]? theirs,int size)
    {
        Root=root;FileName=name;FullPath=path;this.stages=stages;this.work=work;
        this.ours=ours;this.theirs=theirs;MarkerSize=size;
    }

    static Task<string> Index(string root,string path,CancellationToken cancel)=>
        GitRead(root,cancel,"--literal-pathspecs","ls-files","--unmerged","--full-name","-z","--",path);

    static async Task<byte[]> Blob(string root,string hash,CancellationToken cancel)
    {
        var size=await GitRead(root,cancel,"cat-file","-s",hash);
        if(!int.TryParse(size.Trim(),out int length)||length>Limit)
            throw new IOException("Для файлов больше 8 МБ используйте внешнюю программу слияния.");
        // Do not decode through the capped text console used by GitRead.
        using var git=Process.Start(GitStartInfo(root,"cat-file","blob",hash))!;
        using var registration=cancel.Register(()=>{try{if(!git.HasExited)git.Kill(true);}catch(InvalidOperationException){}});
        var error=git.StandardError.ReadToEndAsync(cancel);
        var bytes=new byte[length];
        await git.StandardOutput.BaseStream.ReadExactlyAsync(bytes,cancel);
        await git.WaitForExitAsync(cancel);
        if(git.ExitCode!=0)throw new IOException(await error);
        return bytes;
    }

    static async Task<byte[]> Working(string path,string root,CancellationToken cancel)
    {
        if(!Results.InDirectory(path,root)||!File.Exists(path))
            throw new IOException("Рабочий файл отсутствует или является ссылкой. Проверьте его во внешней программе.");
        await using var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(file.Length>Limit)throw new IOException("Для файлов больше 8 МБ используйте внешнюю программу слияния.");
        var bytes=new byte[(int)file.Length];
        await file.ReadExactlyAsync(bytes,cancel);
        return bytes;
    }

    internal static async Task<GitMerge> Open(string root,string name,CancellationToken cancel)
    {
        var path=Path.GetFullPath(name,root);
        var index=await Index(root,name,cancel);
        if(index=="")throw new IOException("Файл больше не содержит конфликта. Обновите список изменений.");
        string? left=null,right=null;
        foreach(var line in index.Split('\0',StringSplitOptions.RemoveEmptyEntries))
        {
            var fields=line.Split('\t',2);
            var info=fields[0].Split(' ');
            if(fields.Length!=2||fields[1]!=name||info.Length!=3||info[0] is not ("100644" or "100755"))
                throw new IOException("Встроенный редактор поддерживает только обычные файлы.");
            if(info[2]=="2")left=info[1];
            if(info[2]=="3")right=info[1];
        }
        if(left==null&&right==null)throw new IOException("Для этого конфликта нет доступных версий файла.");
        var attr=await GitRead(root,cancel,"check-attr","-z","conflict-marker-size","--",name);
        int size=int.TryParse(attr.Split('\0').ElementAtOrDefault(2),out var n)&&n>0?n:7;
        if(size>4096)throw new IOException("Слишком длинные маркеры конфликта.");
        var work=await Working(path,root,cancel);
        var ours=left==null?null:await Blob(root,left,cancel);
        var theirs=right==null?null:await Blob(root,right,cancel);
        if(work.Contains((byte)0)||ours?.Contains((byte)0)==true||theirs?.Contains((byte)0)==true)
            throw new IOException("Двоичные файлы и UTF-16 требуют внешней программы слияния.");
        return new(root,name,path,index,work,ours,theirs,size);
    }

    internal MergeDocument Decode(GitEncoding encoding)
    {
        var strict=Encoding.GetEncoding(encoding.CodePage,EncoderFallback.ExceptionFallback,DecoderFallback.ExceptionFallback);
        string Read(byte[] data)=>strict.GetString(data).TrimStart('\uFEFF');
        bool bom=work.AsSpan().StartsWith(Encoding.UTF8.Preamble)||
            work.Length>0&&work[0]=='<'&&(ours??theirs).AsSpan().StartsWith(Encoding.UTF8.Preamble);
        if(bom&&encoding.CodePage!=65001)throw new IOException("В файле есть метка UTF-8. Выберите UTF-8.");
        return new MergeDocument(ours==null?null:Read(ours),theirs==null?null:Read(theirs),
            Read(work),MarkerSize,strict,bom);
    }

    internal async Task Save(MergeDocument document,CancellationToken cancel)
    {
        var bytes=document.Encode();
        var temp=FullPath+"."+Guid.NewGuid().ToString("N")+".tmp";
        var backup=temp+".bak";
        try
        {
            if(bytes!=null)await File.WriteAllBytesAsync(temp,bytes,cancel);
            if(await Index(Root,FileName,cancel)!=stages)
                throw new IOException("Индекс изменился. Откройте конфликт заново. Рабочий файл не перезаписан.");
            var current=await Working(FullPath,Root,cancel);
            if(!current.AsSpan().SequenceEqual(work))
                throw new IOException("Файл изменился на диске. Скопируйте свой результат и откройте конфликт заново.");
            cancel.ThrowIfCancellationRequested();
            if(bytes==null)File.Move(FullPath,backup);
            else File.Replace(temp,FullPath,backup);
            bool Unchanged()=>bytes==null?!File.Exists(FullPath):File.Exists(FullPath)&&File.ReadAllBytes(FullPath).AsSpan().SequenceEqual(bytes);
            try
            {
                if(!File.ReadAllBytes(backup).AsSpan().SequenceEqual(work)||await Index(Root,FileName,cancel)!=stages||!Unchanged())
                    throw new IOException("Файл или индекс изменились во время сохранения.");
                await GitRead(Root,CancellationToken.None,"--literal-pathspecs","add","-A","--",FileName);
            }
            catch(Exception ex)
            {
                // Roll back our write only if no third party has touched the new file.
                if(Unchanged())File.Move(backup,FullPath,true);
                else throw new IOException($"Проверьте изменения на диске. Исходная копия сохранена в {backup}\n{ex.Message}",ex);
                throw;
            }
            File.Delete(backup);
        }
        finally{if(File.Exists(temp))File.Delete(temp);}
    }
}
