#if WINDOWS
using System.Windows.Input;
using System.Windows.Interop;
using System.Runtime.InteropServices;
using Screen=System.Windows.Forms.Screen;
#else
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
#endif

namespace VibeCoder;

// Keep the owner's position, window state, active document and docking tree intact.
// Only the editor itself moves, for F11. The projection uses a separate read-only canvas.
internal sealed partial class AnswerMapPane
{
    Action? leaveEditor;
    internal bool FullEditor=>leaveEditor!=null;
    internal Window? ScreenWindow {get;private set;}
    internal MapPitch? Pitch {get;private set;}
    Button screenButton=null!,pitchButton=null!;
    Func<bool> isDark=null!;
#if WINDOWS
    [DllImport("user32.dll")]
    static extern bool SetWindowPos(IntPtr hwnd,IntPtr after,int x,int y,int w,int h,uint flags);
#endif
    Action OpenScreen(Grid body,Action done)
    {
        bool closed=false;
        var previous=ScreenWindow;
        void Finish()
        {
            if(closed)return;
            closed=true;ScreenWindow=previous;done();
        }
#if WINDOWS
        var owner=Window.GetWindow(this);
        var bounds=Screen.FromHandle(new WindowInteropHelper(owner).Handle).Bounds;
        var screen=ScreenWindow=new Window{Owner=owner,Title="VibeCoder · MindMap",ShowInTaskbar=false,
            WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,WindowStartupLocation=WindowStartupLocation.Manual,
            Background=color("Paper"),Content=body};
        screen.SourceInitialized+=(_,_)=>SetWindowPos(new WindowInteropHelper(screen).Handle,IntPtr.Zero,
            bounds.X,bounds.Y,bounds.Width,bounds.Height,0x0004);
        screen.Closed+=(_,_)=>{screen.Content=null;Finish();};
        screen.Show();
        return ()=>{if(!closed)screen.Close();};
#else
        if(TopLevel.GetTopLevel(this) is Window owner)
        {
            var screen=ScreenWindow=new Window{Title="VibeCoder · MindMap",ShowInTaskbar=false,Content=body,
                Background=color("Paper"),SystemDecorations=SystemDecorations.None,
                WindowStartupLocation=WindowStartupLocation.CenterOwner,Width=owner.Bounds.Width,Height=owner.Bounds.Height};
            screen.Closed+=(_,_)=>{screen.Content=null;Finish();};
            screen.Show(owner);screen.WindowState=WindowState.FullScreen;
            return ()=>{if(!closed)screen.Close();};
        }
        var root=Client.PortableApp.MapLayer??throw new InvalidOperationException("Нет поверхности для показа.");
        var back=Client.PortableApp.MapBack;
        root.Children.Add(body);
        void Close()
        {
            if(closed)return;
            Client.PortableApp.MapBack=back;root.Children.Remove(body);Finish();
        }
        Client.PortableApp.MapBack=()=>{if(Pitch!=null)Pitch.Exit();else if(!Dismiss())Close();return true;};
        return Close;
#endif
    }

    internal void ToggleFullEditor()
    {
        if(Blocked||Pitch!=null)return;
        if(leaveEditor!=null){leaveEditor();return;}
        if(Parent is not Border host||host.Child!=this)return;
        var saved=Scene.Spot();
        var body=new Grid{Background=color("Paper")};
        var close=OpenScreen(body,()=>{
            Pitch?.Exit();leaveEditor=null;
            body.Children.Remove(this);
            if(host.Child!=null)return; // A reload superseded this editor.
            host.Child=this;
            if(!Scene.RestoreSpot(saved,false,true))Scene.Travel(saved.View.Camera,animate:false);
            screenButton.Background=Brushes.Transparent;
            CanvasView.Focus();
        });
        leaveEditor=close;
        screenButton.Background=color("Tint");
        host.Child=null;body.Children.Add(this);
        CanvasView.Focus();
    }
    void ScreenTools()
    {
        CanvasView.EscapeEditor=()=>FullEditor&&Dismiss();
        screenButton=IconButton("M3 9V3H9 M15 3H21V9 M21 15V21H15 M9 21H3V15","На весь экран · F11",ToggleFullEditor);
        pitchButton=IconButton("M2 4H22V17H2Z M12 17V21 M7 21H17 M10 7V14L16 10Z","Презентация · F5",PitchMenu);
        utilities.Children.Add(screenButton);utilities.Children.Add(pitchButton);
    }
    void PitchMenu()
    {
        if(Blocked)return;
        ShowActions([new("Начать с начала  ·  F5",()=>Present()),
            new("Начать с выбранного узла  ·  Shift+F5",()=>Present(from:Scene.Selected),Scene.HasTopic),
            new("Начать с выбранной ветви",()=>Present(Scene.Selected),Scene.HasTopic),
            new("Продолжить презентацию",()=>Present(Scene.LastStart,resume:true),Scene.LastStep>0),
            SeparatorAction,
            new("Режим показа",Children:[..MapPitch.Modes.Select((name,i)=>new MapAction(name,()=>{
                Scene.Options.Mode=i;Scene.Options.Save();
            },Checked:Scene.Options.Mode==i))]),
            new("Раскрытие ветвей",Children:[..MapPitch.Reveals.Select((name,i)=>new MapAction(name,()=>{
                Scene.Options.Reveal=i;Scene.Options.Save();
            },Checked:Scene.Options.Reveal==i))]),
            new("Настройки презентации…",NavigationSettings)],pitchButton,"Презентация");
    }
    internal void Present(int root=0,int from=-1,bool resume=false)
    {
        if(Blocked||Pitch!=null)return;
        if(!Scene.Valid(root))root=0;
        var pitch=Pitch=new MapPitch(this,isDark,root,from,resume);
        pitch.CloseScreen=OpenScreen(pitch,()=>{
            pitch.Finish();Pitch=null;CanvasView.Focus();
        });
        pitch.Begin();
    }
}
