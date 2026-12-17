using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Avalonia.Media.Imaging;

namespace VibeCoder.Client;

public sealed class PortableApp : Application
{
    public static string[] Arguments {get;set;}=[];
    public static Func<bool,Task<bool>>? Notifications {get;set;}
    public static Action<Runtime.AgentEvent>? Alert {get;set;}
    public static Func<double>? KeyboardHeight {get;set;}
    public static void EndInput()
    {
        if(mobileView!=null&&mobileView.TryGetTarget(out var view))TopLevel.GetTopLevel(view)?.FocusManager?.ClearFocus();
    }
    public static Func<bool>? Portrait {get;set;}
    static WeakReference<WorkspaceView>? mobileView;
    public static bool Back()=>mobileView!=null&&mobileView.TryGetTarget(out var view)&&view.GoBack();
    public static Action<string>? OpenAlert {get;set;}
    public static Func<string,Task>? Preview {get;set;}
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
            mobileView=new(view);single.MainView=view;
        }
        base.OnFrameworkInitializationCompleted();
    }
}
