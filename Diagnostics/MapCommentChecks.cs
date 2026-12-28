using SkiaSharp;

namespace VibeCoder;

internal static partial class SelfTest
{
    static async Task CheckMapComments(CancellationToken cancel)
    {
        CheckBranchLines();
        CheckTimelineSpacing();
        CheckOutlineSpacing();
        CheckBranchDirections();
        CheckPitchRelations();
        var map=AnswerMap.Project("Потребности",[],[]);
        var state=map.Initial();
        state=map.Apply(state,new("create",0,Style:new("Остатки")));
        state=map.Apply(state,new("create",0,Style:new("Срок поставки","Сравните дату поставки с датой потребности.\nЕсли товар придёт позже, отметьте риск задержки.")));
        state=map.Apply(state,new("create",0,Style:new("Количество")));
        state=map.Apply(state,new("create",2,Style:new("Проверить дату")));
        state=map.Apply(state,new("create",2,Style:new("Уточнить у поставщика")));
        var original=System.Text.Json.JsonSerializer.Serialize(state);
        var scene=new AnswerMapScene(map,state,false,_=>throw new NotSupportedException());
        using var surface=SKSurface.Create(new SKImageInfo(960,600));
        void Paint(string name="",bool dark=false)
        {
            scene.Paint(surface.Canvas,1,dark);
            if(name=="")return;
            using var image=surface.Snapshot();
            using var data=image.Encode(SKEncodedImageFormat.Png,100);
            File.WriteAllBytes(Path.Combine(Out,"comment-"+name+".png"),data.ToArray());
        }
        void Hover(int node)
        {
            var p=scene.Position(node);
            scene.Hover(p.X,p.Y);
        }
        bool Clear()
        {
            var r=scene.CommentBox;var b=scene.Box(2);
            var p=scene.Screen(new(b.Left,b.Top));var q=scene.Screen(new(b.Right,b.Bottom));
            return !r.IsEmpty&&r.Left>=0&&r.Top>=0&&r.Right<=scene.ViewWidth&&r.Bottom<=scene.ViewHeight&&
                !r.IntersectsWith(new SKRect(p.X,p.Y,q.X,q.Y));
        }
        scene.Resize(960,600);scene.Frame();
        Hover(2);Paint("hover");
        Check(Clear()&&scene.Selected==0,"hover opens a comment without selecting the node");
        Hover(1);Paint();
        Check(scene.CommentBox.IsEmpty,"no comment on a plain node");
        scene.SetZoom(.42);Hover(2);Paint("small",true);
        Check(Clear(),"comment readable at reduced zoom in dark theme");
        scene.PointerGone();Paint();
        Check(scene.CommentBox.IsEmpty,"pointer exit hides comment");
        scene.SetZoom(1);
        foreach(var (x,y) in new[]{(130,100),(830,100),(130,480),(830,480)})
        {
            var p=scene.Position(2);scene.Pan(x-p.X,y-p.Y);
            Hover(2);Paint();Check(Clear(),$"comment within viewport at {x},{y}");
        }
        scene.Resize(350,550);scene.Travel(new((float)scene.Viewport.X,(float)scene.Viewport.Y,1),animate:false);
        var here=scene.Position(2);scene.Pan(175-here.X,245-here.Y);
        Hover(2);Paint();Check(Clear(),"narrow screen uses vertical placement");
        scene.Resize(960,600);
        var step=new PitchStep(2,PitchKind.Topic);
        foreach(var mode in new[]{MapDelivery.Map,MapDelivery.Branch,MapDelivery.Slide})
        {
            var cue=new MapCue(Guid.NewGuid(),Guid.NewGuid(),Mode:mode);
            scene.Project(step with{Cue=cue},2,false);
            scene.PointerGone();Paint(mode.ToString(),mode==MapDelivery.Branch);
            Check(mode==MapDelivery.Slide?!scene.CommentBox.IsEmpty:Clear(),"projected focus shows comment in "+mode);
            scene.Project(new(1,PitchKind.Topic,Cue:cue),3,false);Paint();
            Check(scene.CommentBox.IsEmpty,"moving to a plain topic clears the previous comment in "+mode);
        }
        scene.RequestFrame+=()=>{};
        var animated=new MapCue(Guid.NewGuid(),Guid.NewGuid(),Mode:MapDelivery.Map,Transition:MapTransition.Smooth);
        scene.Project(step with{Cue=animated},2,true);Paint();
        Check(scene.Animating?scene.CommentBox.IsEmpty:Clear(),"no detached bubble during camera flight");
        while(scene.Animating)
        {
            await Task.Delay(16,cancel);
            scene.AdvanceCamera();
        }
        Paint();
        Check(Clear(),"comment appears when presentation camera settles");
        scene.Project(new(2,PitchKind.Overview),1,false);Paint();
        Check(scene.CommentBox.IsEmpty,"overview has no stale comment");
        scene.Project(new(2,PitchKind.End),4,false);Paint();
        Check(scene.CommentBox.IsEmpty,"closing overview has no stale comment");
        Check(original==System.Text.Json.JsonSerializer.Serialize(state),"comments do not alter map geometry or content");
        var longer=state.Copy();
        longer.Styles[2]=longer.Styles[2] with{Comment=string.Join("\n",Enumerable.Range(1,70).Select(i=>"Пункт "+i))};
        scene=new AnswerMapScene(map,longer,false,_=>throw new NotSupportedException());
        scene.Resize(960,600);scene.Frame();Hover(2);Paint();
        var box=scene.CommentBox;
        Check(scene.ScrollComment(box.MidX,box.MidY,-1)&&scene.CommentOffset>0,"long comment scrolls independently");
        scene.Hover(box.MidX,box.MidY);Paint();
        Check(!scene.CommentBox.IsEmpty,"pointer can move onto a scrolling comment");
        scene.PointerGone();Paint();
        Check(scene.CommentOffset==0&&scene.CommentBox.IsEmpty,"long comment resets on exit");
    }
}
