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
        var slot=new Border{Child=pane};
        var host=new Window{Content=slot,Width=1230,Height=746,ShowInTaskbar=false,Owner=w};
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
        scene.ToggleOverview();scene.Select(apps);scene.Frame();
        var originalState=System.Text.Json.JsonSerializer.Serialize(state);
        var saved=scene.Viewport;
        var size=host.RenderSize;
        pane.ToggleFullEditor();await Layout();
        Check(pane.FullEditor&&pane.ScreenWindow!=null&&slot.Child==null,"F11 moves only the editor to full screen");
        await Capture(pane.ScreenWindow!,"stage6d-editor");
        await scene.Edit(new("link",phone,desktop,"данные"));
        Check(state.Links.Count==2,"full-screen editor saves actual edits");
        originalState=System.Text.Json.JsonSerializer.Serialize(state);
        pane.ToggleFullEditor();await Layout();
        Check(slot.Child==pane&&host.RenderSize==size&&!pane.FullEditor&&Math.Abs(scene.Scale-saved.Zoom)<.01,"F11 restores the slot and viewport");
        foreach(int mode in new[]{0,1,2})
        {
            scene.Options.Mode=mode;scene.Options.Theme=mode==2?2:1;
            pane.Present();await Layout();
            var pitch=pane.Pitch!;
            Check(pitch.Running&&pitch.Steps.Count==scene.Map.Nodes.Count+2,"automatic title, overview, topics and summary");
            pitch.Go(2);await Layout();
            Check(pitch.Steps[pitch.Index].Node==apps,"ordered topic traversal");
            await Capture(pane.ScreenWindow!,"stage6d-mode"+mode);
            pitch.Move(1);pitch.Move(-1);
            Check(pitch.Index==2,"previous step restores the scene");
            if(mode==2)
            {
                pitch.Overview();await Capture(pane.ScreenWindow!,"stage6d-overview");
                pitch.Go(4);pitch.HandleKey(System.Windows.Input.Key.P);
                pitch.HandleKey(System.Windows.Input.Key.B);pitch.HandleKey(System.Windows.Input.Key.B);
            }
            pitch.Exit();await Layout();
            Check(pane.Pitch==null&&!pitch.Running&&slot.Child==pane,"presentation timer and screen close");
        }
        pane.Present(resume:true);await Layout();
        Check(pane.Pitch!.Index==4,"resume from saved step");pane.Pitch.Exit();
        scene.Options.Reveal=1;pane.Present(desktop);await Layout();
        Check(pane.Pitch!.Steps.All(s=>scene.Branch(desktop).Contains(s.Node)),"branch presentation is scoped");
        pane.Pitch.Exit();
        scene.Options.Mode=1;
        foreach(int reveal in new[]{1,2,3})
        {
            scene.Options.Reveal=reveal;
            var projection=new AnswerMapScene(original,state,false,_=>throw new NotSupportedException()){Transient=true};
            projection.Resize(640,420);
            var steps=projection.Sequence(0);
            foreach(var step in steps)
            {
                projection.Project(step,steps.IndexOf(step),false);
                if(step.Kind==PitchKind.Topic&&!projection.Visible(step.Node))throw new InvalidOperationException("Hidden step");
            }
            Check(steps.Count>=scene.Map.Nodes.Count+2,"progressive branch display "+reveal);
            projection.ReleaseImages();
        }
        scene.Options.Reveal=0;
        Check(originalState==System.Text.Json.JsonSerializer.Serialize(state)&&scene.Selected==apps,"presentation preserves editor and document");
        scene.Select(apps);
        var bounds=scene.Box(desktop);
        foreach(var (percent,detail) in new[]{(100,MapDetail.Full),(82,MapDetail.Compact),(52,MapDetail.Titles),(30,MapDetail.Branches),(12,MapDetail.Silhouette)})
        {
            scene.SetZoom(percent/100d);await Layout();
            Check(scene.Detail(desktop)==detail&&scene.Box(desktop)==bounds,"semantic level without relayout "+percent);
            if(percent==52)
            {
                var point=scene.Position(desktop);
                scene.Hover(point.X,point.Y);
                Check(scene.PreviewTopic==desktop,"preview of a simplified card");
                await Capture(host,"stage6f-preview");scene.PointerGone();
            }
        }
        scene.Options.SemanticZoom=false;
        Check(scene.Detail(desktop)==MapDetail.Full,"semantic zoom can be disabled");
        scene.Options.SemanticZoom=true;scene.Frame();
        pane.OpenScenarios();await Layout();
        var draft=pane.Draft!;
        draft.Update(draft.Scenario! with{Name="Архитектура клиента"});
        draft.Add([apps,phone,desktop]);
        scene.Travel(scene.Fitted(scene.Subtree(apps),1.1f));
        draft.Edit(draft.Step! with{Title="Клиентские приложения",Mode=MapDelivery.Branch,Notes="Пояснить архитектуру",Seconds=6,
            Camera=scene.Framing(apps),Transition=MapTransition.Smooth});
        draft.Duplicate();draft.Edit(draft.Step! with{Enabled=false});
        draft.Move(3,1);Check(draft.Resolve(draft.Step!)==desktop,"manual step reordering");
        draft.Edit(draft.Step! with{Mode=MapDelivery.Slide,Title="Настольный клиент"});
        draft.Index=3;draft.Duplicate();draft.Delete();
        draft.Index=0;
        pane.OpenScenarios();await Layout();await Capture(host,"stage6e-editor");
        int revision=state.Revision;
        Check(await draft.Save()&&state.Revision==revision+1,"single document change for entire scenario");
        pane.Dismiss();await Layout();
        var show=state.Scenarios.Items.Single();
        await CheckPresenter(pane,show);
        pane.PlayScenario(show,state.Scenarios);await Layout();
        var manual=pane.Pitch!;
        Check(manual.Steps.Count==3&&manual.StepSeconds==6&&manual.Steps[1].Node==desktop,"play enabled steps and use specified timing");
        await CheckPitchInk(pane,manual,phone);
        manual.Move(1);await Capture(pane.ScreenWindow!,"stage6e-custom");
        manual.Exit();await Layout();
        pane.Present(resume:true);await Layout();
        Check(pane.Pitch!.Index==1&&pane.Pitch.Steps[1].Cue?.Title=="Настольный клиент","resume from stable cue id");
        pane.Pitch.Exit();await Layout();
        Check(state.Revision==revision+1,"preview does not save to history");
        await scene.Undo();Check(state.Scenarios.Items.IsEmpty,"undo whole scenario");
        await scene.Redo();Check(state.Scenarios.Items.Single().Id==show.Id,"redo scenario with identity");
        host.Width=380;host.Height=720;await Layout();scene.Frame();await Capture(host,"stage6-narrow");
        scene.Options.Motion=true;
        scene.Travel(end);host.Close();await Layout();
        Check(!scene.Animating,"closing map cancels frames");
        await Task.Run(CheckLargeViews);
        CheckPitchScale();
    }

    static async Task CheckPresenter(AnswerMapPane pane,MapScenario script)
    {
        var scene=pane.Scene;
        var screens=MapDisplay.Available();
        var left=new MapDisplay("L","Левый",-1920,0,1920,1080);
        var right=new MapDisplay("R","Правый",0,0,1920,1080);
        Check(MapDisplay.Plan([left,right],"R","",true)==(left,right),"speaker stays on the current monitor");
        Check(MapDisplay.Plan([left,right],"R","R",true)==(right,left),"audience display preference");
        Check(MapDisplay.Plan([left],"L","R",true)==(left,(MapDisplay?)null),"unplugged output falls back to one screen");
        Check(MapDisplay.Plan([left,left with{Id="copy"}],"L","",true).Desk==null,"no notes on mirrored displays");
        if(screens.Length<2)return;
        scene.Options.Presenter=true;
        scene.Options.AudienceDisplay=(screens.FirstOrDefault(s=>s.Width>s.Height)??screens[0]).Id;
        pane.PlayScenario(script,scene.State.Scenarios);
        await pane.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
        var pitch=pane.Pitch!;var audience=pane.ScreenWindow!;
        var desk=audience.OwnedWindows.Cast<Window>().Single();
        Check(pitch.AudienceOnly&&desk.Opacity==1&&MapDisplay.Current(desk)!=MapDisplay.Current(audience),"two separate windows for audience and notes");
        Check(Descendants<TextBlock>(desk).Any(t=>t.Text==script.Steps[0].Notes)&&
            !Descendants<TextBlock>(audience).Any(t=>t.Text==script.Steps[0].Notes),"private speaker notes");
        await Capture(audience,"stage6g-audience");await Capture(desk,"stage6g-speaker");
        pitch.TogglePause();long paused=pitch.ElapsedMs;
        await Task.Delay(100);Check(pitch.ElapsedMs==paused,"elapsed timer freezes on pause");pitch.TogglePause();
        string before=MapDisplay.Current(desk);
        Descendants<Button>(desk).Single(b=>b.Content as string=="Поменять экраны").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await pane.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
        Check(MapDisplay.Current(audience)==before&&desk.Opacity==1&&MapDisplay.Current(desk)!=before,"swap preserves separate presentation screens");
        await Capture(desk,"stage6g-landscape");
        pitch.Move(1);
        pane.UpdateDisplays([screens.First(s=>s.Id==MapDisplay.Current(desk))]);
        await Task.Delay(100);
        Check(!pitch.AudienceOnly&&pitch.Running&&pitch.Index==1,"monitor loss leaves single-screen presentation running at the same step");
        pitch.Exit();scene.Options.Presenter=false;scene.Options.AudienceDisplay="";
    }

    static async Task CheckPitchInk(AnswerMapPane pane,MapPitch pitch,int target)
    {
        var ink=pitch.Ink;
        var window=pane.ScreenWindow!;
        var point=ink.Topic(target);
        var start=new Point(point.X-228,point.Y+80);
        var end=new Point(point.X-106,point.Y+24);
        var local=ink.Local(start);
        Check((ink.ScreenPoint(local)-start).Length<.1,"map ink world coordinates");
        pitch.HandleKey(System.Windows.Input.Key.L);
        Check(ink.Tool==PitchTool.Laser,"L toggles laser");
        pane.Scene.Options.Motion=true;
        for(int i=0;i<45;i++)ink.Track(new(end.X-170+i*5,end.Y+Math.Cos(i*.1)*30));
        if(pane.Scene.Options.Animate)Check(ink.Fading&&ink.TrailCount>0,"laser trail started");
        await Capture(window,"stage6e-laser");
        await Task.Delay(450);
        Check(!ink.Fading&&ink.TrailCount==0,"laser tail expires and stops timer");
        pane.Scene.Options.Motion=false;
        ink.SetTool(PitchTool.Pencil);ink.Start(start);ink.Track(new(start.X+38,start.Y+24));ink.End(new(start.X+120,start.Y-18));
        ink.SetTool(PitchTool.Highlighter);ink.InkColor=1;
        ink.Start(new(point.X-65,point.Y));ink.End(new(point.X+40,point.Y));
        var draw=Descendants<Button>(pitch).First(b=>System.Windows.Automation.AutomationProperties.GetName(b)=="Рисование");
        draw.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var arrow=Descendants<Button>(pitch).First(b=>System.Windows.Automation.AutomationProperties.GetName(b)=="Стрелка");
        arrow.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        ink.InkColor=0;ink.Start(new(start.X,start.Y+60));ink.End(end);
        Check(ink.Count==3,"pen marker and arrow recorded");
        await Capture(window,"stage6e-draw");
        ink.SetTool(PitchTool.Eraser);ink.Start(end);ink.End(end);
        Check(ink.Count==2,"erase the targeted stroke");
        ink.Undo();Check(ink.Count==3,"undo eraser");
        pitch.Move(1);Check(ink.Count==0,"next slide is clear");
        ink.SetTool(PitchTool.Pencil);ink.Start(start);ink.End(end);
        Check(ink.Count==1&&(ink.ScreenPoint(ink.Local(end))-end).Length<.1,"slide ink relative coordinates");
        pitch.Move(-1);Check(ink.Count==3,"previous step restores annotations");
        ink.ClearAll();pitch.Move(1);Check(ink.Count==0,"clear all steps");
        pitch.Move(-1);ink.Undo();Check(ink.Count==3,"undo clear");
        ink.ClearAll();draw.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }
    static void CheckPitchScale()
    {
        var map=new AnswerMap("# Доклад\n"+string.Join("\n",Enumerable.Range(1,38).Select(i=>$"- Тема {i:00}")),DateTime.UnixEpoch,"Codex");
        var scene=new AnswerMapScene(map,new(){Arrangement="tree"},false,_=>throw new NotSupportedException());
        scene.Resize(1080,620);
        scene.Options.Mode=0;
        var steps=scene.Sequence(0);
        var zooms=new List<float>();
        foreach(int i in Enumerable.Range(2,38).Concat(Enumerable.Range(2,38).Reverse()))
        {
            scene.Project(steps[i],i,false);
            zooms.Add(scene.Scale);
        }
        Check(zooms.Min()>1&&zooms.Max()-zooms.Min()<.01,
            $"constant zoom on equal topics forward and back: {zooms.Min():0.00} to {zooms.Max():0.00}");
        scene.Options.Mode=1;
        scene.Options.Motion=true;
        scene.RequestFrame+=()=>{};
        foreach(int i in new[]{2,36,6,37,8,35,3,33,10,38})
        {
            scene.Project(steps[i],i,true);
            scene.AdvanceCamera();
            Check(scene.Destination.Zoom>1&&scene.Scale>1,"quick jump keeps branch zoom on step "+i);
        }
        scene.Project(steps[37],37,false);
        var pos=scene.Position(steps[37].Node);
        Check(Math.Abs(pos.X-540)<1&&Math.Abs(pos.Y-280)<1,"distant branch centred in usable viewport");
        scene.Project(steps[1],1,false);
        Check(scene.Scale<1,"overview still shows the entire tree");
        var manual=new MapCue(Guid.NewGuid(),Guid.NewGuid(),Camera:new(0,0,.33f));
        scene.Project(steps[3] with{Cue=manual},3,false);
        Check(Math.Abs(scene.Scale-.33)<.001,"explicit manual framing wins");
        scene.ReleaseImages();
    }

    static void CheckLargeViews()
    {
        foreach(int size in new[]{100,500,1000,2000})
        {
            var text=new System.Text.StringBuilder("# Большая карта\n");
            for(int i=1;i<size;i++)text.AppendLine(i%20==1?$"## Область {i}":$"- Компонент {i}");
            var map=new AnswerMap(text.ToString(),DateTime.UnixEpoch,"Codex");
            var view=new AnswerMapScene(map,new(),false,_=>throw new NotSupportedException());
            view.Resize(1280,720);view.ToggleOverview();view.FindNode(size-1);
            using var surface=SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(1280,720));
            view.Paint(surface.Canvas,1,false);
            var timer=System.Diagnostics.Stopwatch.StartNew();
            for(int frame=0;frame<16;frame++)
            {
                view.Pan(-1,2);
                view.Paint(surface.Canvas,1,frame>=8);
            }
            timer.Stop();
            Check(view.Sequence(0).Count==size+2&&view.Visible(size-1),
                $"render {size} topics with overview, {timer.Elapsed.TotalMilliseconds/16:F2} ms/frame, CPU 1280x720");
            view.SetZoom(.1);
            view.Paint(surface.Canvas,1,false);
            int builds=view.PictureBuilds;
            for(int i=0;i<5;i++){view.Pan(2,1);view.Paint(surface.Canvas,1,false);}
            view.Press(320,250,pan:true);view.Move(360,270);view.Paint(surface.Canvas,1,false);view.Release(360,270);
            Check(builds>0&&view.PictureBuilds==builds,"world geometry cached during pan "+size);
            view.ReleaseImages();
        }
    }
}
