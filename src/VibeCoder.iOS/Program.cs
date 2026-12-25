using Avalonia;
using Avalonia.iOS;
using Foundation;
using WebKit;
using UserNotifications;
using UIKit;
using VibeCoder.Client;

namespace VibeCoder.IPhone;

[Register("AppDelegate")]
public sealed class AppDelegate : AvaloniaAppDelegate<PortableApp>
{
    readonly Notifications notifications=new();
    sealed class Notifications:UNUserNotificationCenterDelegate
    {
        public override void WillPresentNotification(UNUserNotificationCenter center,UNNotification notification,
            Action<UNNotificationPresentationOptions> completionHandler)=>
            completionHandler(UNNotificationPresentationOptions.Banner|UNNotificationPresentationOptions.Sound);
        public override void DidReceiveNotificationResponse(UNUserNotificationCenter center,UNNotificationResponse response,Action completionHandler)
        {
            if(response.Notification.Request.Content.UserInfo["chat"]?.ToString() is {} chat)PortableApp.OpenAlert?.Invoke(chat);
            completionHandler();
        }
    }
    sealed class LocalNavigation:WKNavigationDelegate
    {
        public override void DecidePolicy(WKWebView webView,WKNavigationAction action,Action<WKNavigationActionPolicy> decisionHandler)
        {
            string? uri=action.Request.Url?.AbsoluteString;
            decisionHandler(uri is "about:blank" or "about:srcdoc"?WKNavigationActionPolicy.Allow:WKNavigationActionPolicy.Cancel);
        }
    }
    readonly LocalNavigation navigation=new();
    Task Preview(string html)
    {
        var root=UIApplication.SharedApplication.ConnectedScenes.OfType<UIWindowScene>()
            .SelectMany(scene=>scene.Windows).FirstOrDefault(w=>w.IsKeyWindow)?.RootViewController;
        if(root==null)throw new IOException("Окно приложения недоступно.");
        var sheet=new UIViewController{Title="Макет"};
        var web=new WKWebView(sheet.View!.Bounds,new WKWebViewConfiguration{WebsiteDataStore=WKWebsiteDataStore.NonPersistentDataStore})
            {NavigationDelegate=navigation,AutoresizingMask=UIViewAutoresizing.FlexibleWidth|UIViewAutoresizing.FlexibleHeight};
        sheet.View.AddSubview(web);
        sheet.NavigationItem.RightBarButtonItem=new UIBarButtonItem(UIBarButtonSystemItem.Done,(_,_)=>sheet.DismissViewController(true,null));
        web.LoadHtmlString(html,new NSUrl("about:blank"));
        root.PresentViewController(new UINavigationController(sheet),true,null);
        return Task.CompletedTask;
    }
    protected override AppBuilder CustomizeAppBuilder(AppBuilder builder)
    {
        PortableApp.MapAudio=(path,done)=>{
            var player=AVFoundation.AVAudioPlayer.FromUrl(NSUrl.FromFilename(path))??throw new System.IO.IOException("Запись недоступна.");
            player.FinishedPlaying+=(_,_)=>done();
            if(!player.Play()){player.Dispose();throw new System.IO.IOException("Не удалось воспроизвести запись.");}
            return ()=>{player.Stop();player.Dispose();};
        };
        PortableApp.MapAnimations=()=>!UIKit.UIAccessibility.IsReduceMotionEnabled;
        PortableApp.ScanInvitation=PairScanner.Scan;
        PortableApp.Preview=Preview;
        PortableApp.Notifications=async on=>{
            var center=UNUserNotificationCenter.Current;
            if(!on){center.RemoveAllDeliveredNotifications();return true;}
            center.Delegate=notifications;
            var permission=await center.RequestAuthorizationAsync(UNAuthorizationOptions.Alert|UNAuthorizationOptions.Sound);
            return permission.Item1;
        };
        PortableApp.Alert=item=>{
            var content=new UNMutableNotificationContent{Title="VibeCoder · "+item.Agent,Body=item.Question?"Нужен ваш ответ":"Работа завершена",
                Sound=UNNotificationSound.Default,UserInfo=NSDictionary.FromObjectAndKey(new NSString(item.Chat),new NSString("chat"))};
            UNUserNotificationCenter.Current.AddNotificationRequest(UNNotificationRequest.FromIdentifier(item.Chat,content,null),_=>{});
        };
        return base.CustomizeAppBuilder(builder).WithInterFont();
    }
}

static class Program
{
    static void Main(string[] args)=>UIApplication.Main(args,null,typeof(AppDelegate));
}
