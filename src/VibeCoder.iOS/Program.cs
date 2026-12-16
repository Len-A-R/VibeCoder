using Avalonia;
using Avalonia.iOS;
using Foundation;
using UIKit;
using VibeCoder.Client;

namespace VibeCoder.IPhone;

[Register("AppDelegate")]
public sealed class AppDelegate : AvaloniaAppDelegate<PortableApp>
{
    protected override AppBuilder CustomizeAppBuilder(AppBuilder builder)=>base.CustomizeAppBuilder(builder).WithInterFont();
}

static class Program
{
    static void Main(string[] args)=>UIApplication.Main(args,null,typeof(AppDelegate));
}
