using Avalonia;
using VibeCoder.Client;

namespace VibeCoder.Desktop;

static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        PortableApp.Arguments=args;
        return AppBuilder.Configure<PortableApp>().UsePlatformDetect().WithInterFont()
            .StartWithClassicDesktopLifetime(args);
    }
}
