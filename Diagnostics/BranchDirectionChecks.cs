using System.Text.Json;
using SkiaSharp;

namespace VibeCoder;

internal static partial class SelfTest
{
    static void CheckBranchDirections()
    {
        var map=AnswerMap.Project("План проекта",[],[]);
        var state=map.Initial();
        void Topic(int parent,string name,string note=""){state.Parents.Add(parent);state.Styles.Add(state.Parents.Count,new(name,note));}
        Topic(0,"Правила и границы","Комментарий относится к текущей теме. Он должен оставаться рядом с ветвью и не закрывать соседние карточки.");
        Topic(1,"Согласование условий");Topic(1,"Определения");Topic(1,"Вопросы");Topic(1,"Связанные задачи");
        Topic(5,"Первая задача");Topic(5,"Вторая задача");Topic(5,"Третья задача");
        if(Environment.GetEnvironmentVariable("VIBECODER_PITCH_FIXTURE") is {} path)
            state=JsonSerializer.Deserialize<MapState>(File.ReadAllText(path))!;
        state.Folded.Clear();
        var cue=new MapCue(Guid.NewGuid(),Guid.NewGuid(),Mode:MapDelivery.Branch,Transition:MapTransition.Instant);
        using var surface=SKSurface.Create(new SKImageInfo(1920,1080));
        void Picture(string name)
        {
            using var image=surface.Snapshot();
            using var png=image.Encode(SKEncodedImageFormat.Png,95);
            File.WriteAllBytes(Path.Combine(Out,name+".png"),png.ToArray());
        }
        foreach(var (mode,_,_) in AnswerMapPane.Structures)
        {
            foreach(var direction in Enum.GetValues<MapDirection>())
            {
                var copy=state.Copy();
                copy.Arrangement=mode;
                copy.Design=copy.Design with{Direction=direction};
                var before=JsonSerializer.Serialize(copy);
                var scene=new AnswerMapScene(map,copy,false,_=>throw new NotSupportedException());
                scene.Resize(1920,1080);
                var root=scene.Box(1);
                var relative=scene.Subtree(1).ToDictionary(i=>i,i=>new SKPoint(scene.Box(i).MidX-root.MidX,scene.Box(i).MidY-root.MidY));
                scene.Project(new(1,PitchKind.Topic,Cue:cue),1,false);
                scene.Paint(surface.Canvas,1,false);
                if(mode=="two-sided")Picture("branch-"+direction);
                if(direction==MapDirection.Down)Picture("branch-"+mode);
                bool hit=false;
                foreach(int i in scene.Subtree(1))
                {
                    if(!scene.Visible(i))throw new Exception($"Missing child in {mode}/{direction}");
                    var rect=scene.Box(i);
                    if(Math.Abs(rect.MidX-scene.Box(1).MidX-relative[i].X)>.1f||
                       Math.Abs(rect.MidY-scene.Box(1).MidY-relative[i].Y)>.1f)throw new Exception("Branch moved");
                    var a=scene.Screen(new(rect.Left,rect.Top));
                    var card=SKRect.Create(a.X,a.Y,rect.Width*scene.Scale,rect.Height*scene.Scale);
                    if(card.IntersectsWith(scene.CommentBox)||card.IntersectsWith(scene.ParentFragment))hit=true;
                }
                if(hit||scene.ParentFragment.IsEmpty||scene.CommentBox.IsEmpty||scene.CommentBox.IntersectsWith(scene.ParentFragment))
                    throw new Exception($"Presentation geometry {mode}/{direction}: overlap={hit}, parent={scene.ParentFragment}, note={scene.CommentBox}");
                scene.Project(new(0,PitchKind.Topic,Cue:cue),2,false);
                scene.Paint(surface.Canvas,1,false);
                if(!scene.ParentFragment.IsEmpty||before!=JsonSerializer.Serialize(copy))throw new Exception($"Root or state changed in {mode}");
                scene.ReleaseImages();
            }
            Check(true,mode+" · branch focus preserves positions, visible parent, readable comment and original state in all directions");
        }
    }
}
