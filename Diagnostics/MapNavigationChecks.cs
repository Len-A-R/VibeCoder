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
        scene.Options.Motion=false;
        int apps=Id("Приложения"),desktop=Id("Рабочая станция"),phone=Id("Телефон"),linux=Id("Linux");
        scene.Select(apps);var home=scene.Viewport;
        scene.FocusBranch(apps);scene.FocusBranch(desktop);
        Check(scene.Visible(linux)&&!scene.Visible(phone)&&!scene.Visible(0),"isolation and nested focus");
        scene.FocusBranch(apps,true);Check(scene.Visible(0)&&scene.Dim,"spotlight keeps the map");
        scene.FocusBranch(apps,false);await Capture(host,"stage6b");
        scene.ExitFocus();
        Check(scene.Selected==apps&&scene.Visible(0)&&Math.Abs(scene.Viewport.X-home.X)<.001,"restore before focus");
        scene.Depth(0,1);Check(!scene.Visible(linux),"temporary depth limit");
        scene.StartStudy(apps);scene.StudyStep(2);scene.StopStudy();
        Check(!scene.Visible(linux)&&state.Revision==0,"study restores folds without saving");
        await scene.Reveal(linux);Check(scene.Visible(linux)&&state.Revision==0,"reveal hidden destination without edit");
        scene.Depth(0,99);scene.FocusBranch(desktop);
        await scene.Edit(new("link",linux,phone,"клиент"));
        Check(scene.ExternalTargets.Contains(phone),"external link in focus");
        scene.ExitFocus();Check(state.Links.Count==1,"focus edits land in document");
        scene.FocusBranch(desktop);scene.FindNode(linux);
        var mark=new MapBookmark("Локальная сборка",2,scene.Spot());
        scene.Marks.Add(mark);scene.FindNode(phone);
        scene.Browse(-1);Check(scene.Selected==linux&&scene.FocusRoot==desktop,"back to focused result");
        scene.Browse(1);Check(scene.Selected==phone&&scene.FocusRoot==0,"forward to other branch");
        scene.VisitBookmark(mark);
        Check(scene.FocusRoot==desktop&&scene.Selected==linux,"bookmark restores focus");
        scene.ToggleOverview();scene.SaveJournal();
        var reopened=new AnswerMapScene(original,state,false,_=>throw new InvalidOperationException());
        reopened.ConnectJournal(scene.Board);reopened.Resize(1100,650);reopened.LoadJournal();
        Check(reopened.Marks.Count==1&&reopened.Selected==linux&&reopened.Overview&&reopened.Trail.CanBack,"restart restores local map view and history");
        var changed=state.Copy();changed.Revision++;changed.Excluded.Add(linux);reopened.UpdateState(changed);
        Check(reopened.Target(mark)==-1&&!reopened.RestoreSpot(mark.Spot),"deleted bookmark target cannot select a replacement");
        var trail=new MapTrail();trail.Visit(new("A",View:scene.Spot()),new("B","node"));
        Check(trail.Step(-1)?.View?.View.Node==linux&&trail.Step(1)?.Board=="B","cross-map trail retains view");
        scene.ExitFocus();scene.Frame();scene.Select(apps);scene.Matches.Add(phone);
        var mini=scene.OverviewBox().Area;
        scene.Press(mini.Left+5,mini.Top+5);scene.Move(mini.Left-90,mini.Top-68);scene.Release(mini.Left-90,mini.Top-68);
        Check(scene.OverviewBox().Area.Width>mini.Width&&scene.MiniZoom(mini.MidX,mini.MidY,1),"resize and zoom on overview");
        scene.Frame();
        await Capture(host,"stage6c");pane.Bookmarks();await Capture(host,"stage6c-marks");pane.CloseOverlay();
        scene.Options.Motion=true;
        scene.Travel(end);host.Close();await Layout();
        Check(!scene.Animating,"closing map cancels frames");
    }
}
