using Microsoft.Web.WebView2.Core;
using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace VibeCoder;

internal enum ComponentKind { Browser, Git, Sharing }

internal static class WindowsComponents
{
    internal static bool Light
    {
        get
        {
#if VIBE_LIGHT
            return true;
#else
            return false;
#endif
        }
    }
    const string GitBuild="2.56.1.2";
    internal sealed record Package(string Name,string Purpose,string Address,string? Digest,long Limit);
    internal static Package Source(ComponentKind kind)=>kind switch
    {
        ComponentKind.Browser=>new("Microsoft Edge WebView2","Для просмотра макетов, PDF, видео, веб-страниц и работы с терминалом. Установщик Microsoft загрузит подходящую версию.",
            "https://go.microsoft.com/fwlink/p/?LinkId=2124703",null,12_000_000),
        ComponentKind.Git=>new("Git для Windows","Для работы с репозиториями. MinGit разместится в локальном кэше VibeCoder без изменения системного PATH.",
            "https://github.com/git-for-windows/git/releases/download/v2.56.1.windows.2/MinGit-2.56.1.2-64-bit.zip",
            "E9A9CAD9BE796C049D2BF709AADB728D85615011675B8E0C67548BDA66F30D28",70_000_000),
        _=>new("ASP.NET Core Runtime 10 x64","Для службы подключения устройств. Windows может запросить права администратора.",
            "https://builds.dotnet.microsoft.com/dotnet/aspnetcore/Runtime/10.0.16/aspnetcore-runtime-10.0.16-win-x64.exe",
            "168A5B85912E6C62AB53BFFE8B8E286205AFCA5B9C03A82E53C2E0395FA47C45B8892FEA3A9CEE1F4677B47751ACDE2CCACECD85FD977715C7352B430AB7E764",20_000_000)
    };

    static string Cache=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"VibeCoder.Cache");
#if VIBE_LIGHT
    [UnmanagedFunctionPointer(CallingConvention.Winapi,CharSet=CharSet.Unicode)]
    delegate bool ExtractHost(string folder);
#endif
    internal static string? DeviceHostDirectory()
    {
#if VIBE_LIGHT
        var root=Path.Combine(Cache,"DeviceHost");
        var folder=Path.Combine(root,"Server");
        Directory.CreateDirectory(folder);
        if(new DirectoryInfo(root).Attributes.HasFlag(FileAttributes.ReparsePoint)||
           new DirectoryInfo(folder).Attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("Недопустимый каталог службы устройств.");
        var extract=NativeLibrary.GetExport(NativeLibrary.GetMainProgramHandle(),"PrepareDeviceHost");
        if(!Marshal.GetDelegateForFunctionPointer<ExtractHost>(extract)(root))
            throw new IOException("Не удалось обновить службу устройств. Дождитесь завершения предыдущего запуска.");
        return folder;
#else
        return null;
#endif
    }

    static string LocalGit=>Path.Combine(Cache,"MinGit-"+GitBuild);
    internal static void Prepare()
    {
        if(Light&&File.Exists(Path.Combine(LocalGit,"cmd","git.exe")))UseMinGit();
    }
    static void UseMinGit()
    {
        var path=Path.Combine(LocalGit,"cmd");
        var old=Environment.GetEnvironmentVariable("PATH")??"";
        if(!old.Split(';').Contains(path,StringComparer.OrdinalIgnoreCase))Environment.SetEnvironmentVariable("PATH",old+";"+path);
        GitConfig.RefreshInstallations();
    }
    internal static string? VersionOf(ComponentKind kind)
    {
        try
        {
            switch(kind)
            {
                case ComponentKind.Browser:
                    var version=CoreWebView2Environment.GetAvailableBrowserVersionString(App.BrowserRuntime,
                        new CoreWebView2EnvironmentOptions{ReleaseChannels=CoreWebView2ReleaseChannels.Stable});
                    return Version.TryParse(version,out var v)&&v.Major>0?version:null;
                case ComponentKind.Git:
                    var git=GitConfig.Current.Executable;
                    if(!File.Exists(git))git=GitConfig.Installations().FirstOrDefault();
                    return git==null?null:FileVersionInfo.GetVersionInfo(git).ProductVersion??"Установлен";
                case ComponentKind.Sharing:
                    if(!Light)return "В комплекте";
                    var shared=Directory.GetParent(Path.TrimEndingDirectorySeparator(RuntimeEnvironment.GetRuntimeDirectory()))?.Parent;
                    if(shared==null)return null;
                    var asp=Path.Combine(shared.FullName,"Microsoft.AspNetCore.App");
                    if(!Directory.Exists(asp))return null;
                    return Directory.EnumerateDirectories(asp,"10.0.*")
                        .Where(p=>File.Exists(Path.Combine(p,"Microsoft.AspNetCore.Server.Kestrel.Core.dll"))&&
                            File.Exists(Path.Combine(p,"Microsoft.AspNetCore.App.deps.json")))
                        .Select(p=>Version.TryParse(Path.GetFileName(p),out var n)?n:null).Max()?.ToString();
                default:return null;
            }
        }
        catch(Exception ex) when(ex is WebView2RuntimeNotFoundException or DllNotFoundException or IOException
            or UnauthorizedAccessException or COMException or InvalidOperationException or System.ComponentModel.Win32Exception){return null;}
    }

    static readonly HttpClient client=new(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false})
        {Timeout=TimeSpan.FromSeconds(60)};

    internal static async Task Download(Package source,string target,IProgress<string> progress,CancellationToken cancel)
    {
        var uri=new Uri(source.Address);
        for(int hops=0;hops<=5;hops++)
        {
            if(uri.Scheme!="https"||uri.UserInfo!=""||!uri.IsDefaultPort||
               !(uri.Host.EndsWith(".microsoft.com",StringComparison.OrdinalIgnoreCase)||
                 uri.Host=="github.com"||uri.Host.EndsWith(".githubusercontent.com",StringComparison.OrdinalIgnoreCase)))
                throw new IOException("Недопустимый адрес сервера загрузки.");
            using var response=await client.GetAsync(uri,HttpCompletionOption.ResponseHeadersRead,cancel).ConfigureAwait(false);
            if((int)response.StatusCode is >=300 and <400&&response.Headers.Location is {} next)
            {
                uri=new Uri(uri,next);continue;
            }
            response.EnsureSuccessStatusCode();
            var size=response.Content.Headers.ContentLength;
            if(size>source.Limit)throw new IOException("Неожиданный размер загрузки.");
            await using var input=await response.Content.ReadAsStreamAsync(cancel).ConfigureAwait(false);
            await using var output=new FileStream(target,FileMode.CreateNew,FileAccess.Write,FileShare.None,81920,true);
            var buffer=new byte[81920];
            long total=0;
            int last=-1,read;
            while((read=await input.ReadAsync(buffer,cancel).ConfigureAwait(false))!=0)
            {
                total+=read;
                if(total>source.Limit)throw new IOException("Превышен допустимый размер загрузки.");
                await output.WriteAsync(buffer.AsMemory(0,read),cancel).ConfigureAwait(false);
                var part=(int)(total/524288);
                if(last!=part){last=part;progress.Report($"Загружено {total/1048576d:F1} МБ");}
            }
            if(total==0||size.HasValue&&total!=size.Value)throw new IOException("Файл загружен не полностью.");
            return;
        }
        throw new IOException("Слишком много перенаправлений при загрузке.");
    }

    internal static void Verify(Package source,FileStream input)
    {
        if(source.Digest is {} expected)
        {
            var hash=expected.Length==128?SHA512.HashData(input):SHA256.HashData(input);
            if(!Convert.ToHexString(hash).Equals(expected,StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Контрольная сумма файла не совпадает. Установка отменена.");
        }
        else VerifyMicrosoft(input.Name);
    }

    // Evergreen changes regularly. Check Authenticode and the publisher on every download.
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct TrustFile
    {
        public uint Size;
        [MarshalAs(UnmanagedType.LPWStr)] public string Path;
        public IntPtr Handle,Subject;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct TrustData
    {
        public uint Size;
        public IntPtr Callback,Client;
        public uint UI,Revocation,Choice;
        public IntPtr File;
        public uint Action;
        public IntPtr State,URL;
        public uint Flags,Context;
        public IntPtr SignatureSettings;
    }
    [DllImport("wintrust.dll",ExactSpelling=true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern int WinVerifyTrust(IntPtr window,ref Guid action,ref TrustData data);
    [DllImport("wintrust.dll",ExactSpelling=true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern IntPtr WTHelperProvDataFromStateData(IntPtr state);
    [DllImport("wintrust.dll",ExactSpelling=true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern IntPtr WTHelperGetProvSignerFromChain(IntPtr data,uint index,bool counter,uint counterIndex);
    [DllImport("wintrust.dll",ExactSpelling=true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern IntPtr WTHelperGetProvCertFromChain(IntPtr signer,uint index);
    [StructLayout(LayoutKind.Sequential)]
    struct ProviderCertificate {public uint Size;public IntPtr Certificate;}
    [StructLayout(LayoutKind.Sequential)]
    struct CertificateContext {public uint Encoding;public IntPtr Der;public uint Length;}
    static void VerifyMicrosoft(string path)
    {
        var file=new TrustFile{Size=(uint)Marshal.SizeOf<TrustFile>(),Path=path};
        var action=new Guid("00AAC56B-CD44-11D0-8CC2-00C04FC295EE");
        var trust=new TrustData{Size=(uint)Marshal.SizeOf<TrustData>(),UI=2,Choice=1,Action=1,Flags=0x80,
            File=Marshal.AllocHGlobal(Marshal.SizeOf<TrustFile>())};
        Marshal.StructureToPtr(file,trust.File,false);
        try
        {
            if(WinVerifyTrust(new IntPtr(-1),ref action,ref trust)!=0)
                throw new InvalidDataException("Windows не подтвердила цифровую подпись WebView2.");
            // Read the exact signer selected by WinVerifyTrust, including on dual-signed files.
            var provider=WTHelperProvDataFromStateData(trust.State);
            var chain=provider==IntPtr.Zero?IntPtr.Zero:WTHelperGetProvSignerFromChain(provider,0,false,0);
            var leaf=chain==IntPtr.Zero?IntPtr.Zero:WTHelperGetProvCertFromChain(chain,0);
            var pointer=leaf==IntPtr.Zero?IntPtr.Zero:Marshal.PtrToStructure<ProviderCertificate>(leaf).Certificate;
            if(pointer==IntPtr.Zero)throw new InvalidDataException("Нет сертификата подписавшего издателя.");
            var cert=Marshal.PtrToStructure<CertificateContext>(pointer);
            if(cert.Der==IntPtr.Zero||cert.Length is 0 or >1048576)throw new InvalidDataException("Повреждён сертификат издателя.");
            var encoded=new byte[cert.Length];
            Marshal.Copy(cert.Der,encoded,0,encoded.Length);
            using var signer=X509CertificateLoader.LoadCertificate(encoded);
            if(!signer.GetNameInfo(X509NameType.SimpleName,false).Equals("Microsoft Corporation",StringComparison.Ordinal))
                throw new InvalidDataException("Неизвестный издатель установщика WebView2.");
        }
        finally
        {
            trust.Action=2;WinVerifyTrust(new IntPtr(-1),ref action,ref trust);
            Marshal.DestroyStructure<TrustFile>(trust.File);Marshal.FreeHGlobal(trust.File);
        }
    }

    internal static async Task Install(ComponentKind kind,IProgress<string> status,CancellationToken cancel,Action installing)
    {
        var source=Source(kind);
        Directory.CreateDirectory(Cache);
        var stage=Directory.CreateTempSubdirectory("VibeCoder-component-");
        var path=Path.Combine(stage.FullName,kind switch
        {
            ComponentKind.Git=>"MinGit.zip",
            ComponentKind.Browser=>"MicrosoftEdgeWebview2Setup.exe",
            _=>"aspnetcore-runtime-10.0.16-win-x64.exe"
        });
        try
        {
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancel);
            timeout.CancelAfter(TimeSpan.FromMinutes(6));
            await Download(source,path,status,timeout.Token);
            status.Report("Проверка загрузки…");
            using var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
            await Task.Run(()=>Verify(source,input),cancel);
            cancel.ThrowIfCancellationRequested();
            installing();
            if(kind==ComponentKind.Git)
            {
                var staging=Path.Combine(Cache,"git-"+Guid.NewGuid().ToString("N"));
                try
                {
                    await Task.Run(()=>ZipFile.ExtractToDirectory(path,staging));
                    if(!File.Exists(Path.Combine(staging,"cmd","git.exe")))throw new IOException("В архиве отсутствует Git.");
                    if(!Directory.Exists(LocalGit))Directory.Move(staging,LocalGit);
                    UseMinGit();
                }
                finally{if(Directory.Exists(staging))Directory.Delete(staging,true);}
            }
            else
            {
                var info=new ProcessStartInfo(path){UseShellExecute=true,WorkingDirectory=stage.FullName,
                    Arguments=kind==ComponentKind.Browser?"/silent /install":"/install /norestart"};
                using var process=Process.Start(info)??throw new IOException("Не удалось запустить установщик.");
                await process.WaitForExitAsync().WaitAsync(TimeSpan.FromMinutes(15));
                if(process.ExitCode==3010)throw new IOException("Для завершения установки перезагрузите Windows.");
                if(process.ExitCode!=0&&VersionOf(kind)==null)throw new IOException($"Установщик завершился с кодом {process.ExitCode}.");
            }
            if(VersionOf(kind)==null)throw new IOException("Компонент пока недоступен. Повторите проверку после установки.");
        }
        finally
        {
            try{File.Delete(path);stage.Delete();}catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){}
        }
    }
}
