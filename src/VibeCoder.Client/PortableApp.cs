using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Avalonia.Media.Imaging;
using Avalonia.Input;
using System.Diagnostics;

namespace VibeCoder.Client;

public sealed class PortableApp : Application
{
    internal static Grid? MapLayer;
    internal static Func<bool>? MapBack;
    public static Func<bool>? MapAnimations {get;set;}
    public static string[] Arguments {get;set;}=[];
    public static Func<bool,Task<bool>>? Notifications {get;set;}
    public static Action<Runtime.AgentEvent>? Alert {get;set;}
    public static Func<Thickness>? SystemBars {get;set;}
    public static Func<double>? KeyboardHeight {get;set;}
    public static void EndInput()
    {
        if(mobileView!=null&&mobileView.TryGetTarget(out var view))TopLevel.GetTopLevel(view)?.FocusManager?.ClearFocus();
    }
    public static Func<Task<string?>>? ScanInvitation {get;set;}
    public static Func<bool>? Portrait {get;set;}
    static WeakReference<WorkspaceView>? mobileView;
    public static bool Back()=>MapBack?.Invoke()??(mobileView!=null&&mobileView.TryGetTarget(out var view)&&view.GoBack());
    public static Action<string>? OpenAlert {get;set;}
    public static Func<string,Task>? Preview {get;set;}
    public static Func<string,Action,Action>? MapAudio {get;set;}
    public override void Initialize()
    {
        Styles.Add(new FluentTheme());
        RequestedThemeVariant=ThemeVariant.Dark;
    }
    public override void OnFrameworkInitializationCompleted()
    {
        if(ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var args=Arguments;
            string Arg(string key)=>Array.IndexOf(args,key) is var i&&i>=0&&i+1<args.Length?args[i+1]:"";
            var capture=Arg("--capture");
            bool compact=args.Contains("--compact");
            var view=new WorkspaceView(compact,Arg("--project"),Arg("--data"));
            var window=desktop.MainWindow=new Window{Title="VibeCoder",Width=compact?406:1200,Height=compact?815:780,
                MinWidth=340,MinHeight=450,Content=view,Icon=new WindowIcon(WorkspaceView.Asset("vibe"))};
            window.Closed+=(_,_)=>view.Dispose();
            if(capture=="")DesktopTray(window,desktop);
            if(capture!="")window.Opened+=async (_,_)=>{
                try
                {
                    await view.Ready.WaitAsync(TimeSpan.FromSeconds(15));
                    await view.PreviewSection(Arg("--section"));
                    await Task.Delay(450);
                    using var image=new RenderTargetBitmap(new PixelSize((int)view.Bounds.Width,(int)view.Bounds.Height));
                    image.Render(view);image.Save(capture);
                    desktop.Shutdown(0);
                }
                catch(Exception ex){Console.Error.WriteLine(ex);desktop.Shutdown(1);}
            };
        }
        else if(ApplicationLifetime is ISingleViewApplicationLifetime single)
        {
            var view=new WorkspaceView(true,"","");
            mobileView=new(view);MapLayer=new Grid();MapLayer.Children.Add(view);single.MainView=MapLayer;
        }
        base.OnFrameworkInitializationCompleted();
    }

    static void DesktopTray(Window window,IClassicDesktopStyleApplicationLifetime desktop)
    {
        if(!OperatingSystem.IsMacOS()&&!OperatingSystem.IsLinux())return;
        var show=new NativeMenuItem("Открыть VibeCoder");
        var exit=new NativeMenuItem("Выход");
        var menu=new NativeMenu();menu.Items.Add(show);menu.Items.Add(new NativeMenuItemSeparator());menu.Items.Add(exit);
        var tray=new TrayIcon{Icon=window.Icon,ToolTipText="VibeCoder",Menu=menu,IsVisible=true};
        bool shift=false;
        var previous=WindowState.Normal;
        void Restore()
        {
            window.ShowInTaskbar=true;
            if(!window.IsVisible)window.Show();
            if(window.WindowState==WindowState.Minimized)window.WindowState=previous;
            window.Activate();
        }
        tray.Clicked+=(_,_)=>Restore();
        show.Click+=(_,_)=>Restore();
        exit.Click+=(_,_)=>desktop.Shutdown();
        window.KeyDown+=(_,e)=>shift=e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        window.KeyUp+=(_,e)=>shift=e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        window.Deactivated+=(_,_)=>shift=false;
        window.Closing+=(_,e)=>{
            if(e.IsProgrammatic||shift||e.CloseReason is WindowCloseReason.OSShutdown or WindowCloseReason.ApplicationShutdown)return;
            // Some Linux desktops have no tray host. Never hide the only window without a way back.
            if(OperatingSystem.IsLinux()&&!LinuxTrayAvailable())return;
            e.Cancel=true;
            if(window.WindowState!=WindowState.Minimized)previous=window.WindowState;
            window.Hide();window.ShowInTaskbar=false;
        };
        window.Closed+=(_,_)=>tray.Dispose();
    }

    static bool LinuxTrayAvailable()
    {
        try
        {
            using var check=Process.Start(new ProcessStartInfo("/usr/bin/gdbus",
                "call --session --dest org.freedesktop.DBus --object-path /org/freedesktop/DBus --method org.freedesktop.DBus.NameHasOwner org.kde.StatusNotifierWatcher")
                {UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true});
            return check!=null&&check.WaitForExit(750)&&check.ExitCode==0&&check.StandardOutput.ReadToEnd().Contains("true");
        }
        catch(Exception ex) when(ex is IOException or System.ComponentModel.Win32Exception or InvalidOperationException){return false;}
    }
}
