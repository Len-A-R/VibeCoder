using Avalonia;
using VibeCoder.Client;

namespace VibeCoder.Desktop;

static class Program
{
    static async Task Preview(string html)
    {
        var directory=Directory.CreateTempSubdirectory("vc-preview-").FullName;
        var path=Path.Combine(directory,"index.html");
        await File.WriteAllTextAsync(path,html);
        try
        {
            var open=new System.Diagnostics.ProcessStartInfo{UseShellExecute=false};
            if(OperatingSystem.IsMacOS())open.FileName="/usr/bin/open";
            else if(File.Exists("/usr/bin/xdg-open"))open.FileName="/usr/bin/xdg-open";
            else {open.FileName="/usr/bin/gio";open.ArgumentList.Add("open");}
            open.ArgumentList.Add(path);
            using var viewer=System.Diagnostics.Process.Start(open)??throw new IOException("Не удалось открыть браузер.");
            await viewer.WaitForExitAsync();
            if(viewer.ExitCode!=0)throw new IOException("Для просмотра нужен системный браузер.");
        }
        finally
        {
            _=Task.Run(async ()=>{
                await Task.Delay(TimeSpan.FromMinutes(2));
                try{File.Delete(path);Directory.Delete(directory);}
                catch(Exception e) when(e is IOException or UnauthorizedAccessException){}
            });
        }
    }
    [STAThread]
    public static int Main(string[] args)
    {
        PortableApp.Arguments=args;
        PortableApp.Preview=Preview;
        return AppBuilder.Configure<PortableApp>().UsePlatformDetect().WithInterFont()
            .StartWithClassicDesktopLifetime(args);
    }
}
