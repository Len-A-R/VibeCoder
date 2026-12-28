using System.Windows.Interop;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace VibeCoder;

public partial class MainWindow
{
    // Windows can use a dark taskbar while the editor itself is light.
    bool? lightTaskbar;
    internal bool LightShell=>lightTaskbar==true;
    internal static Uri RibbonResource(bool light)=>new(light?
        "pack://application:,,,/Assets/vibe-black.ico":"pack://application:,,,/Assets/vibe.ico");

    static bool LightTaskbar()
    {
        if(SystemParameters.HighContrast)
        {
            var c=SystemColors.WindowColor;
            return c.R*299+c.G*587+c.B*114>=128000;
        }
        try
        {
            return Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "SystemUsesLightTheme",0) is 1;
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or System.Security.SecurityException){return false;}
    }

    internal void UpdateRibbonIcon(bool light)
    {
        if(lightTaskbar==light)return;
        // Keep the ICO decoder: WPF selects small and large frames for WM_SETICON.
        Icon=BitmapFrame.Create(RibbonResource(light),BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);
        lightTaskbar=light;
        TrayIcon?.SetRibbon(light);
    }

    void InitializeRibbonIcon()
    {
        UpdateRibbonIcon(LightTaskbar());
        SourceInitialized+=(_,_)=>{
            if(PresentationSource.FromVisual(this) is HwndSource source)source.AddHook(ShellThemeChanged);
        };
    }

    nint ShellThemeChanged(nint hwnd,int message,nint wParam,nint lParam,ref bool handled)
    {
        const int WM_SETTINGCHANGE=0x001A,WM_THEMECHANGED=0x031A;
        if(message is WM_SETTINGCHANGE or WM_THEMECHANGED)
            Dispatcher.InvokeAsync(()=>{if(!stopping)UpdateRibbonIcon(LightTaskbar());});
        return 0;
    }
}
