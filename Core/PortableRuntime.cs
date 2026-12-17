#if VIBE_PORTABLE
using System.Security.AccessControl;
using System.Security.Principal;
#endif

namespace VibeCoder;

public partial class App
{
    internal static string? BrowserRuntime {get;private set;}
#if VIBE_PORTABLE
    static void PreparePortable()
    {
        // With IncludeAllContentForSelfExtract the base directory holds the unpacked
        // bundle. Environment.ProcessPath still points to the user's portable EXE.
        var root=AppContext.BaseDirectory;
        var browser=Path.Combine(root,"WebViewRuntime");
        var git=Path.Combine(root,"MinGit","cmd");
        foreach(var file in new[]{Path.Combine(browser,"msedgewebview2.exe"),Path.Combine(git,"git.exe"),
            Path.Combine(root,"Server","VibeCoder.Server.exe")})
            if(!File.Exists(file))throw new IOException("Не удалось распаковать компонент "+Path.GetFileName(file)+" в "+root);
        if(!OperatingSystem.IsWindowsVersionAtLeast(10,0,22000))
        {
            // Fixed WebView2 on Windows 10 needs read/execute for the renderer's
            // app container. Only the runtime directory receives these permissions.
            var folder=new DirectoryInfo(browser);
            var acl=folder.GetAccessControl();
            foreach(string sid in new[]{"S-1-15-2-1","S-1-15-2-2"})
                acl.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(sid),FileSystemRights.ReadAndExecute,
                    InheritanceFlags.ContainerInherit|InheritanceFlags.ObjectInherit,PropagationFlags.None,AccessControlType.Allow));
            folder.SetAccessControl(acl);
        }
        BrowserRuntime=browser;
        Environment.SetEnvironmentVariable("PATH",git+Path.PathSeparator+Environment.GetEnvironmentVariable("PATH"));
    }
#endif
}
