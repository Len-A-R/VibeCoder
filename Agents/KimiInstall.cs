using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace VibeCoder;

// Kimi Code desktop and its VS Code extension run the agent inside their own process and offer no ACP command.
// VibeCoder installs the npm package of the CLI next to its tools and starts it with Node.js.
internal static class KimiInstall
{
    const string Registry="https://registry.npmjs.org/";
    const string Package="@moonshot-ai/kimi-code";
    internal static readonly Version MinimumNode=new(24,15,0);

    internal static string Root=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"VibeCoder","Tools","Kimi");
    internal static string Entry(string folder)=>Path.Combine(folder,"package","dist","main.mjs");

    // The registry and the tarball are public: no account data is sent.
    internal static async Task<string> Install(IProgress<string> progress,CancellationToken cancel,string registry=Registry,string? root=null)
    {
        root??=Root;
        string node=AgentProcess.NodePath();
        var found=await NodeVersion(node,cancel);
        if(found==null||found<MinimumNode)
            throw new InvalidOperationException("Для Kimi Code нужен Node.js "+MinimumNode+" или новее"+
                (found==null?". Node.js не найден.":", найден "+found+".")+" Установите Node.js и повторите.");
        using var http=new HttpClient{Timeout=TimeSpan.FromMinutes(10)};
        http.DefaultRequestHeaders.UserAgent.ParseAdd("VibeCoder");
        progress.Report("Поиск последней версии Kimi Code…");
        var meta=JsonNode.Parse(await http.GetStringAsync(registry+"@moonshot-ai%2Fkimi-code/latest",cancel));
        string version=meta.Str("version"),tarball=meta?["dist"].Str("tarball")??"",integrity=meta?["dist"].Str("integrity")??"";
        if(meta.Str("name")!=Package||!SafeVersion(version)||!tarball.StartsWith(registry,StringComparison.Ordinal)||!integrity.StartsWith("sha512-"))
            throw new InvalidOperationException("Реестр npm вернул неожиданное описание пакета Kimi Code.");
        string target=Path.Combine(root,version);
        if(File.Exists(Entry(target))&&await Check(node,Entry(target),version,cancel))return Entry(target);

        Directory.CreateDirectory(root);
        string archive=Path.Combine(root,version+".tgz.part"),staging=Path.Combine(root,version+".part");
        try
        {
            using(var response=await http.GetAsync(tarball,HttpCompletionOption.ResponseHeadersRead,cancel))
            {
                response.EnsureSuccessStatusCode();
                long? total=response.Content.Headers.ContentLength;
                await using var source=await response.Content.ReadAsStreamAsync(cancel);
                await using var file=File.Create(archive);
                var buffer=new byte[1<<16];
                long done=0;int read,last=-1;
                while((read=await source.ReadAsync(buffer,cancel))>0)
                {
                    await file.WriteAsync(buffer.AsMemory(0,read),cancel);
                    done+=read;
                    int percent=total>0?(int)(done*100/total.Value):-1;
                    if(percent!=last){last=percent;progress.Report("Загрузка Kimi Code "+version+(percent>=0?"… "+percent+"%":"…"));}
                }
            }
            progress.Report("Проверка контрольной суммы…");
            byte[] hash;
            await using(var file=File.OpenRead(archive))hash=await SHA512.HashDataAsync(file,cancel);
            if("sha512-"+Convert.ToBase64String(hash)!=integrity)
                throw new InvalidOperationException("Контрольная сумма Kimi Code не совпала с реестром npm. Установка отменена.");
            progress.Report("Распаковка…");
            if(Directory.Exists(staging))Directory.Delete(staging,true);
            Directory.CreateDirectory(staging);
            // TarFile refuses entries that point outside the destination folder.
            await using(var file=File.OpenRead(archive))
            await using(var gzip=new GZipStream(file,CompressionMode.Decompress))
                await TarFile.ExtractToDirectoryAsync(gzip,staging,true,cancel);
            if(!File.Exists(Entry(staging)))throw new InvalidOperationException("В пакете Kimi Code нет dist/main.mjs.");
            if(Directory.Exists(target))Directory.Delete(target,true);
            Directory.Move(staging,target);
        }
        finally
        {
            try{if(File.Exists(archive))File.Delete(archive);}catch(IOException){}
            try{if(Directory.Exists(staging))Directory.Delete(staging,true);}catch(IOException){}
        }
        progress.Report("Проверка запуска…");
        if(!await Check(node,Entry(target),version,cancel))
            throw new InvalidOperationException("Kimi Code "+version+" установлен, но не запускается через "+node+".");
        return Entry(target);
    }

    static bool SafeVersion(string version)=>version.Length is >0 and <64&&char.IsAsciiDigit(version[0])&&
        version.All(c=>char.IsAsciiLetterOrDigit(c)||c is '.' or '-' or '+');

    static async Task<bool> Check(string node,string entry,string version,CancellationToken cancel)
        =>(await Output(node,cancel,entry,"--version"))?.Contains(version)==true;

    internal static async Task<Version?> NodeVersion(string node,CancellationToken cancel)
    {
        var text=(await Output(node,cancel,"-v"))?.Trim().TrimStart('v');
        return Version.TryParse(text?.Split('-')[0],out var version)?version:null;
    }

    static async Task<string?> Output(string program,CancellationToken cancel,params string[] args)
    {
        var info=new ProcessStartInfo(program){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(var arg in args)info.ArgumentList.Add(arg);
        try
        {
            using var process=Process.Start(info);
            if(process==null)return null;
            using var limit=CancellationTokenSource.CreateLinkedTokenSource(cancel);
            limit.CancelAfter(TimeSpan.FromSeconds(30));
            var output=process.StandardOutput.ReadToEndAsync(limit.Token);
            var errors=process.StandardError.ReadToEndAsync(limit.Token);
            try{await process.WaitForExitAsync(limit.Token);}
            catch(OperationCanceledException){try{process.Kill(true);}catch(InvalidOperationException){}throw;}
            await errors;
            return process.ExitCode==0?await output:null;
        }
        catch(System.ComponentModel.Win32Exception){return null;}
    }
}
