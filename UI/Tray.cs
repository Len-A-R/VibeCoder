using Forms = System.Windows.Forms;
using Drawing = System.Drawing;
using System.Runtime.InteropServices;

namespace VibeCoder;

internal sealed class Tray : IDisposable
{
    readonly Window host;
    readonly Drawing.Icon icon;
    readonly Forms.NotifyIcon notify;
    readonly Forms.ContextMenuStrip popup = new();
    WindowState last=WindowState.Normal;
    bool closed;
    Action? onNotice;

    public Tray(Window host)
    {
        this.host=host;
        icon=Drawing.Icon.ExtractIcon(Environment.ProcessPath!,0,smallIcon:true)??(Drawing.Icon)Drawing.SystemIcons.Application.Clone();
        popup.Items.Add("Открыть VibeCoder",null,(_,_)=>Show());
        popup.Items.Add("Скрыть в трей",null,(_,_)=>Hide());
        popup.Items.Add(new Forms.ToolStripSeparator());
        popup.Items.Add("Выход",null,(_,_)=>{Show();host.Close();});
        notify=new Forms.NotifyIcon{Icon=icon,Text="VibeCoder",ContextMenuStrip=popup,Visible=true};
        notify.MouseClick+=(_,e)=>{if(e.Button==Forms.MouseButtons.Left)Show();};
        notify.BalloonTipClicked+=(_,_)=>{
            Show();
            if(host.IsEnabled)onNotice?.Invoke();
            else host.OwnedWindows.OfType<Window>().LastOrDefault(w=>w.IsVisible)?.Activate();
        };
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
        host.Hide();
    }
    public void Show()
    {
        if(closed)return;
        host.Show();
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
        notify.Visible=false;notify.Dispose();popup.Dispose();icon.Dispose();
    }
}
