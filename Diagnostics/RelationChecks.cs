using System.Text.Json;
using System.Windows.Automation;
using System.Windows.Threading;
using SkiaSharp;

namespace VibeCoder;

internal static partial class SelfTest
{
    static async Task RelationChecks(MainWindow w,CancellationToken cancel)
    {
        var original=AnswerMap.Project("Связи проекта",[],[]);
        var state=original.Initial();
        state.Arrangement="outline";
        for(int i=1;i<=27;i++)
        {
            state.Parents.Add(0);state.Styles[i]=new("Тема "+i);
        }
        state.Links=[new(12,2,"использует",true),new(12,8,"использует"),new(25,12,"проверяет",true),
            new(1,8,"определяет"),new(22,2,"проверяет"),new(18,9,"обновляет"),new(24,7,"зависит")];
        int focus=12;
        var scene=new AnswerMapScene(original,state,true,_=>throw new IOException("Unexpected edit"));
        var pane=new AnswerMapPane(scene,()=>false,k=>(Brush)w.FindResource(k),n=>new TextBlock{Text=n.Title},_=>{},null);
        var host=new Window{Content=new Border{Child=pane},Width=1360,Height=820,ShowInTaskbar=false,Owner=w,Left=-12000,Top=-12000,WindowStartupLocation=WindowStartupLocation.Manual};
        var motion=scene.Options.Motion;
        async Task Layout(){await w.Dispatcher.InvokeAsync(host.UpdateLayout,DispatcherPriority.ApplicationIdle);}
        void Click(string hint)=>Descendants<Button>(pane).First(b=>AutomationProperties.GetName(b)==hint&&b.IsVisible)
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        try
        {
            scene.Options.Motion=false;
            host.Show();await Layout();
            scene.Select(focus,true);await Layout();
            Check(scene.Relations==RelationView.Selected&&scene.ShownLinks.Count()==3,"selected links view is the default");
            scene.SetRelations(flow:RelationFlow.Incoming);
            Check(scene.ShownLinks.Single().From==25,"incoming filter");
            scene.SetRelations(flow:RelationFlow.Outgoing,origin:RelationOrigin.Manual,kind:"использует");
            Check(scene.ShownLinks.Single().To==8,"combine direction, type and author");
            scene.SetRelations(origin:RelationOrigin.Agent);
            Check(scene.ShownLinks.Single().To==2,"AI provenance filter");
            scene.SetRelations(reset:true);
            Click("Скрыть связи");await Layout();
            Check(!scene.ShownLinks.Any(),"hide all supplementary links");
            Click("Все связи");await Layout();
            Check(scene.ShownLinks.Count()==7,"show all supplementary links");
            void Geometry(AnswerMapScene view)
            {
                List<SKRect> labels=[];
                int hits=0;
                foreach(var link in view.ShownLinks)
                {
                    if(view.PathFor(link) is not {} path)continue;
                    var box=view.LinkLabel(path,link.Label);
                    if(labels.Any(r=>r.IntersectsWith(box)))throw new Exception("Overlapping relation captions");
                    labels.Add(box);
                    foreach(var node in view.Map.Nodes.Where(n=>view.Visible(n.Id)))
                    {
                        var obstacle=view.Box(node.Id);
                        if(obstacle.IntersectsWith(box))throw new Exception("Caption overlaps "+node.Id);
                        if(node.Id==link.From||node.Id==link.To)continue;
                        for(int i=1;i<200;i++)
                        {
                            var point=path.At(i/200f);
                            if(!obstacle.Contains(point.X,point.Y))continue;
                            hits++;
                            break;
                        }
                    }
                }
                Check(hits==0&&labels.Count>0,$"{view.State.Arrangement} · {labels.Count} captions clear of each other and cards, {hits} routes through nodes");
            }
            Geometry(scene);
            Check(scene.DestinationHints.Count==0,"all-links view has no idle destination labels");
            Check(scene.PathFor(state.Links[0])!.D!=scene.PathFor(state.Links[4])!.D,"distinct endpoint slots on one side of a card");
            Click("Связи выбранного узла");await Layout();
            scene.Travel(scene.Viewport with{Zoom=.43f},animate:false);await Layout();
            Check(scene.DestinationHints.Count==0,"no destination labels over the zoomed-out map");
            scene.Travel(scene.Viewport with{Zoom=1},animate:false);await Layout();
            var active=state.Links[1];
            var midpoint=scene.Screen(scene.PathFor(active)!.At(.5f));
            // Simulate the short line crossings of a fast horizontal pointer sweep.
            for(int i=0;i<20;i++)
            {
                scene.Hover(midpoint.X,midpoint.Y);
                scene.AdvanceRelationHover(Environment.TickCount64+100);
                if(scene.HighlightedEdge!=null)throw new Exception("Short crossing flashed a relation");
                scene.Hover(10,100);
                scene.AdvanceRelationHover(Environment.TickCount64+100);
            }
            Check(scene.HighlightedEdge==null&&scene.LinkAt(midpoint.X,midpoint.Y)==active,
                "fast crossings do not activate spotlight and clicks still hit immediately");
            using var bitmap=new SKBitmap((int)scene.ViewWidth,(int)scene.ViewHeight);
            using var canvas=new SKCanvas(bitmap);
            scene.Paint(canvas,1,false);
            var baseline=bitmap.Pixels;
            scene.Hover(midpoint.X,midpoint.Y);
            await WaitForRepo(()=>scene.HighlightedEdge==active&&!scene.RelationTooltip.IsEmpty,
                "deliberate hover shows the link tooltip even with motion disabled",cancel);
            scene.Paint(canvas,1,false);
            var spotlight=bitmap.Pixels;
            int samples=0,preserved=0;
            var adjacent=scene.Box(focus-1);
            var cornerPoint=scene.Screen(new(adjacent.Left,adjacent.Top));
            for(int y=(int)cornerPoint.Y;y<cornerPoint.Y+adjacent.Height*scene.Scale;y++)
            for(int x=(int)cornerPoint.X;x<cornerPoint.X+adjacent.Width*scene.Scale;x++)
            {
                if((uint)x>=bitmap.Width||(uint)y>=bitmap.Height)continue;
                int at=y*bitmap.Width+x;
                if(baseline[at].Red>145)continue;
                samples++;
                if(spotlight[at].Alpha==255&&spotlight[at].Red<200)preserved++;
            }
            Check(samples>10&&preserved>samples*.9,"unrelated node text stays visible while spotlight is active");
            scene.Hover(10,100);
            scene.AdvanceRelationHover(Environment.TickCount64+60);
            Check(scene.HighlightedEdge==active,"brief pointer gap keeps highlight");
            scene.Hover(midpoint.X,midpoint.Y);await Layout();
            Check(scene.HotEdge==active&&!scene.RelationTooltip.IsEmpty,"hover follows routed geometry and shows the direction");
            scene.Options.Motion=true;
            Check(!scene.Options.Animate||scene.AdvanceCamera(),"hover requests animation frames when motion is enabled");
            scene.Options.Motion=false;
            scene.Hover(10,100);
            scene.AdvanceRelationHover(Environment.TickCount64+250);
            Check(scene.HighlightedEdge==null&&scene.RelationTooltip.IsEmpty,"leaving a link clears tooltip and highlight");
            scene.PointerGone();await Layout();
            var chip=scene.DestinationHints.FirstOrDefault(b=>b.Node==25);
            Check(chip!=null,"offscreen endpoint has a clickable hint");
            foreach(var hint in scene.DestinationHints)
            foreach(var n in scene.Map.Nodes.Where(n=>scene.Visible(n.Id)))
            {
                var rect=scene.Box(n.Id);var corner=scene.Screen(new(rect.Left,rect.Top));
                if(SKRect.Create(corner.X,corner.Y,rect.Width*scene.Scale,rect.Height*scene.Scale).IntersectsWith(hint.Bounds))
                    throw new Exception("Offscreen hint obscures a card");
            }
            scene.Press(chip!.Bounds.MidX,chip.Bounds.MidY);scene.Release(chip.Bounds.MidX,chip.Bounds.MidY);await Layout();
            Check(scene.Selected==25,"edge hint reveals destination");
            scene.Select(focus,true);await Layout();
            var before=scene.Viewport;
            Click("Фокус на связях узла");await Layout();
            Click("Показать связи · Тема 8");await Layout();
            Check(pane.RelationCenter==8&&scene.Selected==focus,"pivot to neighbor without changing underlying selection");
            pane.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,
                PresentationSource.FromVisual(host),0,System.Windows.Input.Key.Escape){RoutedEvent=System.Windows.Input.Keyboard.KeyDownEvent});
            await Layout();
            Check(pane.RelationCenter<0&&scene.Viewport==before&&!scene.CanUndo&&state.Revision==0,"escape restores position without modifying the map");
            if(Environment.GetEnvironmentVariable("VIBECODER_RELATION_FIXTURE") is {} path)
            {
                var copy=JsonSerializer.Deserialize<MapState>(File.ReadAllText(path))!;
                copy.Folded.Clear();
                scene=new AnswerMapScene(original,copy,true,_=>throw new IOException("Unexpected edit"));
                pane=new AnswerMapPane(scene,()=>false,k=>(Brush)w.FindResource(k),n=>new TextBlock{Text=n.Title},_=>{},null);
                ((Border)host.Content).Child=pane;await Layout();
                focus=scene.Map.Nodes.Single(n=>n.Title=="2. Свой заказ").Id;
                scene.Select(focus,true);await Layout();
                scene.SetRelations(view:RelationView.All);
                Geometry(scene);
                foreach(var (mode,_,_) in AnswerMapPane.Structures)
                {
                    if(mode=="outline")continue;
                    var trial=copy.Copy();trial.Arrangement=mode;
                    var view=new AnswerMapScene(original,trial,true,_=>throw new IOException("Unexpected edit"));
                    view.SetRelations(view:RelationView.All);
                    view.Resize(1200,820);
                    Geometry(view);
                }
            }
            Click("Все связи");await Layout();
            await Capture(host,"relations-all");
            Click("Связи выбранного узла");await Layout();
            Click("Раскладка и мини-карта");await Layout();
            Click("Фильтры и связи узла");await Layout();
            var filter=Descendants<ComboBox>(pane).Single(c=>AutomationProperties.GetName(c)=="Автор связи");
            filter.SelectedIndex=1;await Layout();
            Check(scene.Origin==RelationOrigin.Manual&&scene.ShownLinks.All(l=>!l.Ai),"sidebar applies the author filter");
            Click("Сбросить фильтры связей");await Layout();
            Check(!scene.Filtered,"clear sidebar filters");
            await Capture(host,"relations-selected");
            Click("Фокус на связях узла");await Layout();
            await Capture(host,"relations-focus");
            pane.Dismiss();await Layout();
            var sample=scene.ShownLinks.FirstOrDefault(l=>scene.Visible(l.From)&&scene.Visible(l.To));
            if(sample!=null)
            {
                var p=scene.Screen(scene.PathFor(sample)!.At(.05f));
                scene.Hover(p.X,p.Y);
                await WaitForRepo(()=>scene.HighlightedEdge!=null,"hover preview settled",cancel);
                await Layout();
                await Capture(host,"relations-hover");
            }
        }
        finally{scene.Options.Motion=motion;host.Close();}
    }
}
