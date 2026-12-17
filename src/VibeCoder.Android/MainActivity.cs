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
    // A hardware/back key otherwise reaches Avalonia as Escape before Android's back callback.
    public override bool DispatchKeyEvent(KeyEvent? e)
    {
        if(e?.KeyCode!=Keycode.Back)return base.DispatchKeyEvent(e);
        if(e.Action==KeyEventActions.Up&&!e.IsCanceled)
        {
            if(OperatingSystem.IsAndroidVersionAtLeast(30)&&Window?.DecorView.RootWindowInsets?.IsVisible(WindowInsets.Type.Ime())==true)
                Window.InsetsController?.Hide(WindowInsets.Type.Ime());
            else if(!PortableApp.Back())MoveTaskToBack(true);
        }
        return true;
    }
    sealed class Navigation(MainActivity owner):AndroidX.Activity.OnBackPressedCallback(true)
    {
        public override void HandleOnBackPressed()
        {
            if(PortableApp.Back())return;
            Enabled=false;
            try{owner.OnBackPressedDispatcher.OnBackPressed();}
            finally{Enabled=true;}
        }
    }
    sealed class SystemBack(MainActivity owner):Java.Lang.Object,global::Android.Window.IOnBackInvokedCallback
    {
        public void OnBackInvoked()
        {
            if(!PortableApp.Back())owner.MoveTaskToBack(true);
        }
    }
    SystemBack? back;
    protected override void OnCreate(global::Android.OS.Bundle? savedInstanceState)
    {
        PortableApp.Portrait=()=>Resources?.Configuration?.Orientation!=global::Android.Content.Res.Orientation.Landscape;
        base.OnCreate(savedInstanceState);
        if(OperatingSystem.IsAndroidVersionAtLeast(33))
        {
            back=new SystemBack(this);
            OnBackInvokedDispatcher.RegisterOnBackInvokedCallback(1,back);
        }
        else OnBackPressedDispatcher.AddCallback(this,new Navigation(this));
    }
    protected override void OnDestroy()
    {
        if(OperatingSystem.IsAndroidVersionAtLeast(33)&&back!=null)
            OnBackInvokedDispatcher.UnregisterOnBackInvokedCallback(back);
        base.OnDestroy();
    }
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
