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
        if(e.Action==KeyEventActions.Up&&!e.IsCanceled)HandleNavigation();
        return true;
    }
    void HandleNavigation()
    {
        if(OperatingSystem.IsAndroidVersionAtLeast(30)&&Window?.DecorView.RootWindowInsets?.IsVisible(WindowInsets.Type.Ime())==true)
        {
            PortableApp.EndInput();
            Window.InsetsController?.Hide(WindowInsets.Type.Ime());
        }
        else if(!PortableApp.Back())MoveTaskToBack(true);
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
            owner.HandleNavigation();
        }
    }
    SystemBack? back;
    protected override void OnCreate(global::Android.OS.Bundle? savedInstanceState)
    {
        PortableApp.MapAnimations=()=>!OperatingSystem.IsAndroidVersionAtLeast(26)||global::Android.Animation.ValueAnimator.AreAnimatorsEnabled();
        PortableApp.SystemBars=()=>{
            if(!OperatingSystem.IsAndroidVersionAtLeast(35)||Window?.DecorView.RootWindowInsets is not {} insets)return default;
            var bars=insets.GetInsets(WindowInsets.Type.SystemBars()|WindowInsets.Type.DisplayCutout());
            double scale=Resources?.DisplayMetrics?.Density??1;
            return new Thickness(bars.Left/scale,bars.Top/scale,bars.Right/scale,bars.Bottom/scale);
        };
        PortableApp.Portrait=()=>Resources?.Configuration?.Orientation!=global::Android.Content.Res.Orientation.Landscape;
        if(OperatingSystem.IsAndroidVersionAtLeast(30))PortableApp.KeyboardHeight=()=>{
            if(!OperatingSystem.IsAndroidVersionAtLeast(30)||Window?.DecorView.RootWindowInsets is not {} insets||
                !insets.IsVisible(WindowInsets.Type.Ime()))return 0;
            var height=insets.GetInsets(WindowInsets.Type.Ime()).Bottom-insets.GetInsets(WindowInsets.Type.NavigationBars()).Bottom;
            return Math.Max(0,height)/(Resources?.DisplayMetrics?.Density??1);
        };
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
        PortableApp.MapAudio=(path,done)=>{
            var player=new global::Android.Media.MediaPlayer();
            try
            {
                player.Completion+=(_,_)=>done();
                player.Error+=(_,ev)=>{ev.Handled=true;done();};
                player.SetDataSource(path);player.Prepare();player.Start();
                return ()=>{player.Release();player.Dispose();};
            }
            catch{player.Release();player.Dispose();throw;}
        };
        PortableApp.Preview=html=>{
            PreviewActivity.Page=html;
            StartActivity(new Intent(this,typeof(PreviewActivity)));
            return Task.CompletedTask;
        };
        PortableApp.ScanInvitation=()=>PairScanner.Scan(this);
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
