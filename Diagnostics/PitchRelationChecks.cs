using System.Text.Json;
using SkiaSharp;

namespace VibeCoder;

internal static partial class SelfTest
{
    static void CheckPitchRelations()
    {
        var map=AnswerMap.Project("Связи",[],[]);
        var state=map.Initial();
        state.Parents.AddRange([0,1,1,0,4,0,0,0]);
        for(int i=1;i<=8;i++)state.Styles[i]=new("Тема "+i,i==1?"Комментарий к теме":"");
        state.Links.AddRange([new(1,2,"включает"),new(1,5,"проверяет"),new(6,1,"использует")]);
        int topic=1;
        if(Environment.GetEnvironmentVariable("VIBECODER_OUTLINE_FIXTURE") is {} path)
        {
            state=JsonSerializer.Deserialize<MapState>(File.ReadAllText(path))!;
            topic=state.Links.First(l=>l.Label=="проверяет"&&state.Styles[l.From].Title=="5. Две потребности").From;
        }
        state.Folded.Clear();
        var scene=new AnswerMapScene(map,state,false,_=>throw new NotSupportedException());
        var outside=scene.Options.Outside;
        var original=JsonSerializer.Serialize(state);
        void Render(int node,int width,int height,MapDelivery mode,string name,bool dark=false)
        {
            scene.Resize(width,height);
            var cue=new MapCue(Guid.NewGuid(),Guid.NewGuid(),Mode:mode,Transition:MapTransition.Instant);
            scene.Project(new(node,PitchKind.Topic,Cue:cue),1,false);
            using var surface=SKSurface.Create(new SKImageInfo(width,height));
            scene.Paint(surface.Canvas,1,dark);
            foreach(var relation in scene.PitchRelations)
                if(relation.Bounds.IntersectsWith(scene.ParentFragment)||relation.Bounds.IntersectsWith(scene.CommentBox)||
                   relation.Bounds.Bottom>height-76||relation.Bounds.Left<0||relation.Bounds.Right>width)
                    throw new Exception($"Relation overlaps another item: {name} {relation.Bounds} {scene.CommentBox}");
            if(name=="")return;
            using var image=surface.Snapshot();
            using var png=image.Encode(SKEncodedImageFormat.Png,95);
            File.WriteAllBytes(Path.Combine(Out,"pitch-relations-"+name+".png"),png.ToArray());
        }
        try
        {
            scene.Options.Outside=true;
            Render(topic,1920,1080,MapDelivery.Branch,"branch");
            Check(scene.PitchRelations.Any(r=>!r.Incoming&&r.Link.Label=="проверяет"&&!scene.Visible(r.Other)),"branch shows outgoing relation beyond projection");
            Check(!scene.ParentFragment.IsEmpty&&!scene.CommentBox.IsEmpty,"related topic leaves space for parent and comment");
            int target=scene.PitchRelations.First(r=>!r.Incoming).Other;
            Render(target,1280,720,MapDelivery.Branch,"incoming",true);
            Check(scene.PitchRelations.Any(r=>r.Incoming&&r.Other==topic),"branch shows incoming source");
            Render(topic,410,820,MapDelivery.Branch,"phone");
            Check(scene.PitchRelations.Count!=0,"narrow screen shows external relation");
            if(topic==1)
            {
                var card=scene.PitchRelations.Single();
                Check(scene.PageRelations(card.Bounds.MidX,card.Bounds.MidY,1),"overflow relation can be paged without advancing the slide");
                using var next=SKSurface.Create(new SKImageInfo(410,820));
                scene.Paint(next.Canvas,1,false);
                Check(scene.PitchRelations.Single().Other!=card.Other,"next external endpoint is shown");
            }
            Render(topic,1280,720,MapDelivery.Slide,"slide");
            Check(scene.PitchRelations.Count!=0,"slide names linked topics");
            Render(0,1280,720,MapDelivery.Branch,"");
            Check(scene.PitchRelations.Count==0&&original==JsonSerializer.Serialize(state),"moving to another topic clears references without changing the map");
            scene.Options.Outside=false;
            Render(topic,1280,720,MapDelivery.Branch,"");
            Check(scene.PitchRelations.Count==0,"presentation respects disabled external links");
        }
        finally{scene.Options.Outside=outside;scene.ReleaseImages();}
    }
}
