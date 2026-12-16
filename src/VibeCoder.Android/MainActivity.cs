using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Views;
using Avalonia;
using Avalonia.Android;
using VibeCoder.Client;

namespace VibeCoder.Droid;

[Activity(Label="VibeCoder",Theme="@style/Theme.AppCompat.NoActionBar",MainLauncher=true,Exported=true,LaunchMode=LaunchMode.SingleTop,
    WindowSoftInputMode=SoftInput.AdjustResize,ConfigurationChanges=ConfigChanges.Orientation|ConfigChanges.ScreenSize|ConfigChanges.UiMode|ConfigChanges.KeyboardHidden)]
public sealed class MainActivity : AvaloniaMainActivity<PortableApp>
{
    TaskCompletionSource<bool>? permission;
    protected override AppBuilder CustomizeAppBuilder(AppBuilder builder)
    {
        PortableApp.Preview=html=>{
            PreviewActivity.Page=html;
            StartActivity(new Intent(this,typeof(PreviewActivity)));
            return Task.CompletedTask;
        };
        PortableApp.Notifications=Notifications;
        PortableApp.Alert=Droid.NotificationService.Alert;
        return base.CustomizeAppBuilder(builder).WithInterFont();
    }

    async Task<bool> Notifications(bool enable)
    {
        var intent=new Intent(this,typeof(NotificationService));
        if(!enable){StopService(intent);return true;}
        if(OperatingSystem.IsAndroidVersionAtLeast(33)&&CheckSelfPermission(global::Android.Manifest.Permission.PostNotifications)!=Permission.Granted)
        {
            if(permission!=null)return false;
            permission=new(TaskCreationOptions.RunContinuationsAsynchronously);
            RequestPermissions([global::Android.Manifest.Permission.PostNotifications],902);
            var allowed=await permission.Task;
            permission=null;
            if(!allowed)return false;
        }
        StartForegroundService(intent);
        return true;
    }
    public override void OnRequestPermissionsResult(int code,string[] permissions,Permission[] grants)
    {
        base.OnRequestPermissionsResult(code,permissions,grants);
        if(code==902)permission?.TrySetResult(grants.Length!=0&&grants[0]==Permission.Granted);
    }
    protected override void OnNewIntent(Intent? intent)
    {
        base.OnNewIntent(intent);
        if(intent?.GetStringExtra("conversation") is {} id)PortableApp.OpenAlert?.Invoke(id);
    }
}
