using System.Windows.Threading;

namespace VibeCoder;

internal static partial class SelfTest
{
    static async Task MapNavigationChecks(MainWindow w)
    {
        w.Pref.Dark=false;w.ApplyTheme();
        var original=AnswerMap.Create([new("""
            # Архитектура VibeCoder
            ## Приложения
            ### Рабочая станция
            - Windows
            - Linux
            - macOS
            ### Телефон
            - Android
            - iOS
            ## Служба устройств
            - Подключение
            - Права доступа
            - Уведомления
            ## Данные
            - История версий
            - Локальные файлы
            - Синхронизация
            """,DateTime.UnixEpoch)],"Codex");
        var state=new MapState{Arrangement="mind"};
        var scene=new AnswerMapScene(original,state,true,edit=>Task.FromResult(state=original.Apply(state,edit)));
        var pane=new AnswerMapPane(scene,()=>w.Pref.Dark,k=>(Brush)w.FindResource(k),n=>new TextBlock{Text=n.Text},_=>{},null);
        var host=new Window{Content=pane,Width=1230,Height=746,ShowInTaskbar=false,Owner=w};
        host.Show();
        async Task Layout(){await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);host.UpdateLayout();}
        await Layout();
        int Id(string name)=>scene.Map.Nodes.Single(n=>n.Title==name).Id;
        var start=scene.Viewport;
        var end=new MapViewport(4200,2500,1.7f);
        Check(start.Towards(end,.5f,true).Zoom<start.Zoom,"far transitions zoom out before arriving");
        scene.Travel(end);await Task.Delay(60);
        var partial=scene.Viewport;
        scene.Pan(25,0);
        Check(!scene.Animating&&Math.Abs(scene.Viewport.X-partial.X+25/partial.Zoom)<.01,"drag interrupts from actual frame");
        scene.Travel(end);scene.FindNode(Id("Windows"));scene.FindNode(Id("Android"));await Task.Delay(830);
        Check(!scene.Animating&&Math.Abs(scene.Position(Id("Android")).X-scene.ViewWidth/2)<.05,"latest destination wins");
        scene.Choose([Id("Windows"),Id("Linux")]);scene.FitSelection();await Task.Delay(720);
        Check(scene.Selection.All(id=>scene.Position(id).X>0&&scene.Position(id).X<scene.ViewWidth),"fit selection");
        scene.Frame();pane.ScaleInput();await Capture(host,"stage6a");pane.CloseOverlay();
        Check(state.Revision==0&&!scene.CanUndo,"camera leaves document intact");
        scene.Travel(end);host.Close();await Layout();
        Check(!scene.Animating,"closing map cancels frames");
    }
}
