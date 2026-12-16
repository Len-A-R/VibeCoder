using Android.App;
using Android.Content.PM;
using Android.Views;
using Avalonia;
using Avalonia.Android;
using VibeCoder.Client;

namespace VibeCoder.Droid;

[Activity(Label="VibeCoder",Theme="@style/Theme.AppCompat.NoActionBar",MainLauncher=true,Exported=true,
    WindowSoftInputMode=SoftInput.AdjustResize,ConfigurationChanges=ConfigChanges.Orientation|ConfigChanges.ScreenSize|ConfigChanges.UiMode|ConfigChanges.KeyboardHidden)]
public sealed class MainActivity : AvaloniaMainActivity<PortableApp>
{
    protected override AppBuilder CustomizeAppBuilder(AppBuilder builder)=>base.CustomizeAppBuilder(builder).WithInterFont();
}
