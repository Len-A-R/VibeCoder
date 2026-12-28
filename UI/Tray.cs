using Forms = System.Windows.Forms;
using Drawing = System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;

namespace VibeCoder;

internal sealed class Tray : IDisposable
{
    readonly MainWindow host;
    Drawing.Icon icon;
    readonly Forms.NotifyIcon notify;
    internal ContextMenu Menu {get;}=new(){Placement=PlacementMode.MousePoint};
    [DllImport("user32.dll")]
    static extern bool SetForegroundWindow(nint hwnd);
    WindowState last=WindowState.Normal;
    bool closed;
    readonly HashSet<MainWindow> taskbar=[];
    Action? onNotice;

    public Tray(MainWindow host)
    {
        this.host=host;
        icon=Ribbon(host.LightShell);
        void Item(string label,string symbol,Action click)
        {
            var glyph=Text(symbol,14,"Muted");
            glyph.FontFamily=new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
            var item=new MenuItem{Header=label,Icon=glyph};
            item.Click+=(_,_)=>click();
            Menu.Items.Add(item);
        }
        Item("Открыть VibeCoder","\uE8A7",Show);
        Item("Диспетчер устройств","\uE8CC",()=>{Show();if(host.IsEnabled)host.DeviceDialog();});
        Item("Скрыть в трей","\uE74B",Hide);
        Menu.Items.Add(new Separator());
        Item("Выход","\uE8BB",()=>{Show();host.ExitSession();});
        Menu.Opened+=(_,_)=>{
            // The main window may be hidden. Give the popup focus for Escape and outside clicks.
            if(PresentationSource.FromVisual(Menu) is HwndSource source)SetForegroundWindow(source.Handle);
        };
        notify=new Forms.NotifyIcon{Icon=icon,Text="VibeCoder",Visible=true};
        notify.MouseClick+=(_,e)=>{
            if(e.Button==Forms.MouseButtons.Left)Show();
            else if(!closed&&e.Button==Forms.MouseButtons.Right)Menu.IsOpen=true;
        };
        notify.BalloonTipClicked+=(_,_)=>{
            Show();
            if(host.IsEnabled)onNotice?.Invoke();
            else host.OwnedWindows.OfType<Window>().LastOrDefault(w=>w.IsVisible)?.Activate();
        };
    }
    static Drawing.Icon Ribbon(bool light)
    {
        using var stream=Application.GetResourceStream(MainWindow.RibbonResource(light))!.Stream;
        return new Drawing.Icon(stream,Forms.SystemInformation.SmallIconSize);
    }

    internal void SetRibbon(bool light)
    {
        if(closed)return;
        var previous=icon;
        notify.Icon=icon=Ribbon(light);
        previous.Dispose();
    }

    public void Notify(string title,string text,Action? click)
    {
        if(closed)return;
        onNotice=click;
        notify.ShowBalloonTip(7000,title,text,Forms.ToolTipIcon.Info);
    }
    public void Update(int working,int waiting)
    {
        if(!closed)notify.Text=working>0?$"VibeCoder · В работе {working} · Ожидают {waiting}":"VibeCoder";
    }
    public void Hide()
    {
        if(closed||!host.IsVisible||!host.IsEnabled)return;
        if(host.WindowState!=WindowState.Minimized)last=host.WindowState;
        host.Flush();
        foreach(var window in host.ProjectWindows.ToArray())
        {
            window.Hide();
            if(window.ShowInTaskbar){taskbar.Add(window);window.ShowInTaskbar=false;}
        }
    }
    public void Show()
    {
        if(closed)return;
        foreach(var window in host.ProjectWindows.ToArray())
        {
            if(taskbar.Remove(window))window.ShowInTaskbar=true;
            if(!window.IsVisible)window.Show();
        }
        taskbar.Clear();
        if(host.WindowState==WindowState.Minimized)host.WindowState=last;
        host.Activate();
        host.Focus();
    }
    public void RememberState()
    {
        if(host.WindowState!=WindowState.Minimized)last=host.WindowState;
    }
    public void Dispose()
    {
        if(closed)return;
        closed=true;
        Menu.IsOpen=false;
        notify.Visible=false;notify.Dispose();icon.Dispose();
    }
}
