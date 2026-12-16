using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using System.Windows.Input;

namespace VibeCoder;

internal sealed class SideBrowser : DockPanel,IDisposable
{
    readonly SideTab tab;
    readonly WebView2CompositionControl view=new();
    readonly Button back,forward,reload;
    internal readonly TextBox Address=Box();
    readonly TextBlock notice=Text("",12,"Warning");
    bool started,disposed;
    internal event Action? TitleChanged;
    internal CoreWebView2? Web=>disposed?null:view.CoreWebView2;
    internal static Uri? Parse(string text)
    {
        text=text.Trim();
        if(text.Length==0||text.Any(char.IsControl)||text.Contains('\\'))return null;
        if(!text.Contains("://"))
        {
            var host=text.Split('/')[0].Split(':')[0];
            bool local=host.Equals("localhost",StringComparison.OrdinalIgnoreCase)||host=="127.0.0.1";
            if(!host.Contains('.')&&!local)return null;
            text=(local?"http://":"https://")+text;
        }
        return Uri.TryCreate(text,UriKind.Absolute,out var url)&&url.Scheme is "http" or "https"&&url.Host!=""&&url.UserInfo==""?url:null;
    }

    internal SideBrowser(SideTab tab)
    {
        this.tab=tab;Background=Paint("Paper");
        var toolbar=new DockPanel{Margin=new Thickness(5,6,6,6)};
        Button Tool(string icon,string tip,Action click)
        {
            var button=Btn(icon,click,"",tip);
            button.FontFamily=new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");button.Padding=new Thickness(6,5,6,5);
            toolbar.Place(button,Dock.Left);return button;
        }
        back=Tool("\uE72B","Назад",()=>{if(Web?.CanGoBack==true)Web.GoBack();});
        forward=Tool("\uE72A","Вперёд",()=>{if(Web?.CanGoForward==true)Web.GoForward();});
        reload=Tool("\uE72C","Обновить",()=>Web?.Reload());
        back.IsEnabled=forward.IsEnabled=reload.IsEnabled=false;
        Address.Text=tab.Address;Address.FontSize=12;Address.Padding=new Thickness(8,5,8,5);
        Address.GotKeyboardFocus+=(_,_)=>Address.SelectAll();
        Address.PreviewKeyDown+=(_,e)=>{
            if(e.Key==Key.Escape){Address.Text=tab.Address;view.Focus();e.Handled=true;}
            if(e.Key!=Key.Enter)return;
            e.Handled=true;Navigate(Address.Text);
        };
        toolbar.Children.Add(Address);this.Place(toolbar);
        notice.Margin=new Thickness(11,2,11,6);notice.Visibility=Visibility.Collapsed;this.Place(notice);
        Children.Add(view);
        Loaded+=Start;
    }

    void Warn(string message)
    {
        notice.Text=message;
        notice.Visibility=message==""?Visibility.Collapsed:Visibility.Visible;
    }

    internal void Navigate(string text)
    {
        if(Parse(text) is not {} uri){Warn("Введите адрес страницы HTTP или HTTPS.");return;}
        Warn("");
        tab.Address=Address.Text=uri.AbsoluteUri;
        Web?.Navigate(tab.Address);
    }
    async void Start(object sender,RoutedEventArgs e)
    {
        if(started||disposed)return;
        started=true;
        try
        {
            var env=await ResultBrowser.EnvironmentTask.Value;
            if(disposed)return;
            var options=env.CreateCoreWebView2ControllerOptions();
            options.ProfileName="VibeCoderPages";
            await view.EnsureCoreWebView2Async(env,options);
            if(disposed)return;
            var web=Web!;
            web.Settings.AreHostObjectsAllowed=false;web.Settings.IsWebMessageEnabled=false;
            web.Settings.IsPasswordAutosaveEnabled=false;web.Settings.IsGeneralAutofillEnabled=false;
            web.Settings.AreBrowserAcceleratorKeysEnabled=false;
            web.NavigationStarting+=(_,args)=>{
                args.Cancel=Parse(args.Uri)==null;
                Warn(args.Cancel?"Эта ссылка не является веб-страницей.":"");
            };
            web.SourceChanged+=(_,_)=>{
                if(!disposed&&Parse(web.Source)!=null)
                {
                    tab.Address=Address.Text=web.Source;
                    tab.Caption=new Uri(web.Source).Host;
                    TitleChanged?.Invoke();
                }
            };
            web.HistoryChanged+=(_,_)=>{back.IsEnabled=web.CanGoBack;forward.IsEnabled=web.CanGoForward;};
            web.NewWindowRequested+=(_,args)=>{args.Handled=true;if(args.IsUserInitiated)Navigate(args.Uri);};
            web.LaunchingExternalUriScheme+=(_,args)=>args.Cancel=true;
            web.PermissionRequested+=(_,args)=>args.State=CoreWebView2PermissionState.Deny;
            web.DownloadStarting+=(_,args)=>{args.Cancel=true;Warn("Загрузки файлов в боковой панели отключены.");};
            web.NavigationCompleted+=(_,args)=>{
                if(!args.IsSuccess&&args.WebErrorStatus!=CoreWebView2WebErrorStatus.OperationCanceled)
                    Warn("Страница недоступна · "+args.WebErrorStatus);
            };
            reload.IsEnabled=true;
            Navigate(tab.Address);
        }
        catch(Exception ex){if(!disposed)Warn(ex.Message.Short());}
    }
    public void Dispose()
    {
        if(disposed)return;
        disposed=true;view.Dispose();
    }
}
