using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace VibeCoder;

public partial class App : Application
{
    static Mutex? gate;
    internal static bool EndingSession {get;private set;}
    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        base.OnSessionEnding(e);
        EndingSession=!e.Cancel;
    }
    public static string DataDir {get=>Platform.DataDirectory;private set=>Platform.DataDirectory=value;}
    public static void Theme(bool dark,string? accentColor=null)
    {
        ThemeAccent.Create(ThemeAccent.Parse(accentColor),dark).Apply(Current.Resources);
        foreach(var (key,light,night) in new (string,string,string)[]
        {
            ("PaneEdge","#D9DFE4","#34393E"),
            ("Ink","#272C31","#E0E4E6"),("Muted","#666F79","#A4AFB5"),("Edge","#E4E7E9","#353B40"),
            ("Paper","#FFFFFF","#212529"),("Rail","#F8F9FA","#1C2023"),("Top","#F0F2F4","#181C1F"),
            ("Green","#277562","#8BD0C3"),("FileMarkFill","#FFF2CE","#423724"),
            ("Warning","#94612C","#E0B687"),("Error","#AB4240","#F0968E"),("Hover","#ECEFF1","#31383D"),
            ("Code","#F3F5F6","#191D20"),("Quiet","#F3F5F6","#272D32"),
            ("SyntaxKeyword","#7540A7","#CEABF6"),("SyntaxType","#09685D","#77D6C0"),
            ("SyntaxFunction","#225BA3","#89BFFF"),("SyntaxString","#276A39","#91D79A"),
            ("SyntaxNumber","#A34A14","#F4B581"),("SyntaxConstant","#A23662","#F7A1C1"),
            ("SyntaxProperty","#115F77","#85CBDC"),("SyntaxComment","#5B6972","#9AAAB5")
        })
        {
            var brush=new SolidColorBrush((Color)ColorConverter.ConvertFromString(dark?night:light));
            brush.Freeze();
            Current.Resources[key]=brush;
        }
    }
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        Platform.ReadSecret=Credentials.Read;
        EventManager.RegisterClassHandler(typeof(ContextMenu),ContextMenu.OpenedEvent,
            new RoutedEventHandler(StyleEditorMenu));
        if(e.Args.Length==2&&e.Args[0] is "--git-sequence-editor" or "--git-message-editor")
        {GitRebaseEditor.Start(this,e.Args);return;}
        bool testing=e.Args.Contains("--self-test");
        if(testing)DataDir=Path.Combine(Path.GetTempPath(),"VibeCoder-test-"+Guid.NewGuid().ToString("N"));
        if(!testing)
        {
            gate=new Mutex(true,@"Local\VibeCoder-"+Environment.UserName,out bool first);
            if(!first){ MessageBox.Show("VibeCoder уже открыт.","VibeCoder"); Shutdown();return; }
        }
        try
        {
#if VIBE_PORTABLE || VIBE_LIGHT
            if(!testing)DataDir=Path.Combine(Path.GetDirectoryName(Environment.ProcessPath!)!,"VibeCoder.Data");
#endif
#if VIBE_PORTABLE
            PreparePortable();
#endif
            Directory.CreateDirectory(DataDir);
            Theme(false);
            var window=new MainWindow(e.Args.FirstOrDefault(Directory.Exists),testing);
            MainWindow=window;
            if(!testing)ComponentSetup.Startup();
            else WindowsComponents.Prepare();
            if(testing)
            {
                window.ShowInTaskbar=false;
                window.Left=-12000;window.Top=-12000;
                window.WindowStartupLocation=WindowStartupLocation.Manual;
                window.Loaded+=async (_,_)=>{
                    try
                    {
                        if(e.Args.Contains("--components-only"))await SelfTest.ComponentChecks(window);
                        else await SelfTest.Check(window);
                        window.Close();Shutdown(0);
                    }
                    catch(Exception ex){ConsoleTest(ex);Shutdown(1);}
                };
            }
            window.Show();
        }
        catch(Exception ex)
        {
            if(testing)ConsoleTest(ex);
            else MessageBox.Show(ex.ToString(),"VibeCoder — ошибка запуска");
            Shutdown(1);
        }
    }
    // The built-in text editor uses derived menu types, outside WPF's exact-type implicit style lookup.
    static void StyleEditorMenu(object sender,RoutedEventArgs e)
    {
        var menu=(ContextMenu)sender;
        if(menu.GetType()==typeof(ContextMenu)||menu.GetType().Assembly!=typeof(ContextMenu).Assembly)return;
        menu.SetResourceReference(FrameworkElement.StyleProperty,typeof(ContextMenu));
        foreach(var item in menu.Items.OfType<MenuItem>())
            if(item.Style==null)item.SetResourceReference(FrameworkElement.StyleProperty,typeof(MenuItem));
    }

    static void ConsoleTest(Exception e)=>File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"test-error.txt"),e.ToString());
}
