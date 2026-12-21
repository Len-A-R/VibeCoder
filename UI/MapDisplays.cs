#if WINDOWS
using System.Windows.Interop;
using Screen=System.Windows.Forms.Screen;
#else
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Avalonia.Threading;
#endif

namespace VibeCoder;

internal sealed partial class MapNavigationOptions
{
    public bool Presenter {get;set;}
    public string AudienceDisplay {get;set;}="";
}

internal sealed record MapDisplay(string Id,string Label,int X,int Y,int Width,int Height)
{
    internal static MapDisplay[] Available(Window? window=null)
    {
#if WINDOWS
        return Screen.AllScreens.Select((screen,i)=>new MapDisplay(screen.DeviceName,
            $"Экран {i+1} · {screen.Bounds.Width} × {screen.Bounds.Height}",screen.Bounds.X,screen.Bounds.Y,
            screen.Bounds.Width,screen.Bounds.Height)).ToArray();
#else
        window??=(Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow;
        return window?.Screens.All.Select((screen,i)=>new MapDisplay($"{i}/{screen.DisplayName}",
            $"Экран {i+1} · {screen.Bounds.Width} × {screen.Bounds.Height}",screen.Bounds.X,screen.Bounds.Y,
            screen.Bounds.Width,screen.Bounds.Height)).ToArray()??[];
#endif
    }

    internal static string Current(Window window)
    {
#if WINDOWS
        return Screen.FromHandle(new WindowInteropHelper(window).Handle).DeviceName;
#else
        var here=window.Screens.ScreenFromWindow(window);
        return Available(window).FirstOrDefault(d=>d.X==here?.Bounds.X&&d.Y==here.Bounds.Y)?.Id??"";
#endif
    }

    // Mirrored outputs that occupy the same desktop area are not separate screens.
    internal static (MapDisplay Audience,MapDisplay? Desk) Plan(MapDisplay[] screens,string current,string selected,bool presenter)
    {
        var home=screens.FirstOrDefault(d=>d.Id==current)??screens[0];
        var audience=screens.FirstOrDefault(d=>d.Id==selected)??
            (presenter?screens.FirstOrDefault(d=>d.X!=home.X||d.Y!=home.Y):null)??home;
        var desk=presenter?(new[]{home}).Concat(screens).FirstOrDefault(d=>d.X!=audience.X||d.Y!=audience.Y):null;
        return (audience,desk);
    }
}

internal sealed partial class AnswerMapPane
{
    MapAction[] DisplayMenu()
    {
        if(OperatingSystem.IsAndroid()||OperatingSystem.IsIOS())return [];
        var options=Scene.Options;
        var screens=MapDisplay.Available();
        void Choose(string key){options.AudienceDisplay=key;options.Save();}
        return [
            new("Режим докладчика",()=>{options.Presenter=!options.Presenter;options.Save();},Checked:options.Presenter),
            new("Экран зрителей",Children:[
                new("Авто",()=>Choose(""),Checked:!screens.Any(s=>s.Id==options.AudienceDisplay)),
                ..screens.Select(s=>new MapAction(s.Label,()=>Choose(s.Id),Checked:options.AudienceDisplay==s.Id))])];
    }

    SpeakerScreens? presentationScreens;
    internal void UpdateDisplays(MapDisplay[] screens)=>presentationScreens?.Recover(screens);
    sealed class SpeakerScreens
    {
        readonly Window audience;
        readonly MapPitch pitch;
        Window? desk;
        MapDisplay output=new("","",0,0,0,0);
        MapDisplay? console;
        bool disposed;
        internal SpeakerScreens(Window window,MapPitch pitch)
        {
            audience=window;this.pitch=pitch;
            var options=MapNavigationOptions.Current;
            string current=MapDisplay.Current(window);
            var screens=MapDisplay.Available(window);
            if(screens.Length==0)return;
            (output,console)=MapDisplay.Plan(screens,current,options.AudienceDisplay,options.Presenter);
            if(output.Id!=current)MoveWindow(audience,output);
#if WINDOWS
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged+=DisplaysChanged;
#else
            audience.Screens.Changed+=DisplaysChanged;
#endif
            if(console==null)return;
            var panel=pitch.SpeakerPanel(Swap);
            desk=new Window{Title="VibeCoder · Докладчик",Content=panel,ShowInTaskbar=false,Opacity=0,
#if WINDOWS
                Owner=window,WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,
                WindowStartupLocation=WindowStartupLocation.Manual
#else
                SystemDecorations=SystemDecorations.None,WindowStartupLocation=WindowStartupLocation.Manual
#endif
            };
            desk.Closed+=(_,_)=>{
                desk=null;console=null;pitch.EndSpeakerPanel();
                if(!disposed)audience.Activate();
            };
#if WINDOWS
            desk.SourceInitialized+=(_,_)=>MoveWindow(desk!,console!);
            desk.PreviewKeyDown+=(_,e)=>{if(!e.Handled)e.Handled=pitch.HandleKey(e.Key);};
            desk.Show();
#else
            desk.Position=new PixelPoint(console.X,console.Y);
            desk.AddHandler(Avalonia.Input.InputElement.KeyDownEvent,(_,e)=>{
                if(!e.Handled)e.Handled=pitch.HandleKey(e.Key);
            },Avalonia.Interactivity.RoutingStrategies.Tunnel);
            desk.Show(window);MoveWindow(desk,console);
#endif
            RevealDesk();panel.Focus();pitch.RefreshConsole();
        }
        static void MoveWindow(Window window,MapDisplay target)
        {
#if WINDOWS
            SetWindowPos(new WindowInteropHelper(window).Handle,IntPtr.Zero,target.X,target.Y,target.Width,target.Height,0x0014);
#else
            window.WindowState=WindowState.Normal;
            window.Position=new PixelPoint(target.X,target.Y);
            window.WindowState=WindowState.FullScreen;
#endif
        }
        void Swap()
        {
            if(console==null||desk==null||disposed)return;
            (output,console)=(console,output);
            // Do not display private notes on a screen while it is being moved.
            desk.Opacity=0;
            MoveWindow(audience,output);MoveWindow(desk,console);
            RevealDesk();
            pitch.RefreshConsole();
        }
        void RevealDesk()
        {
#if WINDOWS
            _=audience.Dispatcher.InvokeAsync(ConfirmDesk,System.Windows.Threading.DispatcherPriority.ApplicationIdle);
#else
            Dispatcher.UIThread.Post(ConfirmDesk,DispatcherPriority.Background);
#endif
        }
        void ConfirmDesk()
        {
            if(disposed||desk==null)return;
            if(MapDisplay.Current(desk)==MapDisplay.Current(audience)){desk.Close();return;}
            desk.Opacity=1;
        }
        void DisplaysChanged(object? sender,EventArgs e)
        {
#if WINDOWS
            _=audience.Dispatcher.InvokeAsync(Recover);
#else
            Dispatcher.UIThread.Post(Recover);
#endif
        }
        void Recover(){if(!disposed)Recover(MapDisplay.Available(audience));}
        internal void Recover(MapDisplay[] screens)
        {
            if(disposed)return;
            if(desk!=null)desk.Opacity=0;
            if(screens.Length==0)return;
            var live=screens.FirstOrDefault(d=>d.Id==output.Id);
            var other=screens.FirstOrDefault(d=>d.Id==console?.Id);
            if(live==null||other==null||live.X==other.X&&live.Y==other.Y)
            {
                desk?.Close();
                output=live??screens[0];
                MoveWindow(audience,output);
                return;
            }
            output=live;console=other;
            MoveWindow(audience,output);
            if(desk!=null){MoveWindow(desk,console);RevealDesk();}
        }
        internal void Close()
        {
            if(disposed)return;disposed=true;
#if WINDOWS
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged-=DisplaysChanged;
#else
            audience.Screens.Changed-=DisplaysChanged;
#endif
            desk?.Close();
        }
    }
}
