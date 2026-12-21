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
    // Avalonia 11 does not expose a common reduced-motion flag. Query the
    // desktop preference once, asynchronously, without invoking a shell.
    static async Task ReadMotionPreference()
    {
        bool mac=OperatingSystem.IsMacOS();
        if(!mac&&!OperatingSystem.IsLinux())return;
        try
        {
            var start=new System.Diagnostics.ProcessStartInfo(mac?"/usr/bin/defaults":"/usr/bin/gsettings")
                {UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true,CreateNoWindow=true};
            start.ArgumentList.Add(mac?"read":"get");
            start.ArgumentList.Add(mac?"com.apple.universalaccess":"org.gnome.desktop.interface");
            start.ArgumentList.Add(mac?"reduceMotion":"enable-animations");
            using var tool=System.Diagnostics.Process.Start(start);
            if(tool==null)return;
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(3));
            try{await tool.WaitForExitAsync(timeout.Token);}
            catch(OperationCanceledException){if(!tool.HasExited)tool.Kill();return;}
            if(tool.ExitCode!=0)return;
            string value=(await tool.StandardOutput.ReadToEndAsync()).Trim();
            PortableApp.MapAnimations=()=>mac?value is not ("1" or "true"):value!="false";
        }
        catch(Exception ex) when(ex is IOException or InvalidOperationException or System.ComponentModel.Win32Exception){}
    }
    [STAThread]
    public static int Main(string[] args)
    {
        _=ReadMotionPreference();
        PortableApp.Arguments=args;
        PortableApp.Preview=Preview;
        return AppBuilder.Configure<PortableApp>().UsePlatformDetect().WithInterFont()
            .StartWithClassicDesktopLifetime(args);
    }
}
