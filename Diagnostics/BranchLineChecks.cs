using System.Text.Json;
using SkiaSharp;

namespace VibeCoder;

internal static partial class SelfTest
{
    static void CheckBranchLines()
    {
        var map=AnswerMap.Project("План",[],[]);
        using var surface=SKSurface.Create(new SKImageInfo(1150,860));
        void Picture(string name)
        {
            using var image=surface.Snapshot();
            using var bytes=image.Encode(SKEncodedImageFormat.Png,95);
            File.WriteAllBytes(Path.Combine(Out,"spine-"+name+".png"),bytes.ToArray());
        }
        void Verify(AnswerMapScene scene,int parent,bool local)
        {
            var state=scene.State;
            var children=scene.Map.Nodes[parent].Children.Where(scene.Visible).ToArray();
            if(children.Length==0)return;
            var style=scene.BranchStyle(parent);
            var lines=scene.ListSegments(parent,style,local,[]).ToArray();
            var arms=lines.Where(l=>!l.Stem).ToArray();
            if(!arms.Select(l=>l.Child).Order().SequenceEqual(children.Order()))
                throw new IOException("Missing list branch");
            var stem=lines.Single(l=>l.Stem).Path;
            foreach(var arm in arms)
            {
                var point=arm.Path.A;
                var origin=stem.Trace?[1]??stem.A;
                var extent=new SKRect(Math.Min(origin.X,stem.D.X),Math.Min(origin.Y,stem.D.Y),
                    Math.Max(origin.X,stem.D.X),Math.Max(origin.Y,stem.D.Y));
                extent.Inflate(.02f,.02f);
                if(!extent.Contains(point.X,point.Y))
                    throw new IOException("Branch misses the common stem");
                var end=arm.Path.D;
                var card=scene.Box(arm.Child);
                var actual=card;actual.Inflate(.02f,.02f);
                if(!actual.Contains(end.X,end.Y))throw new IOException("Branch endpoint outside its card");
                if(Math.Min(Math.Min(Math.Abs(card.Top-end.Y),Math.Abs(card.Bottom-end.Y)),
                    Math.Min(Math.Abs(card.Left-end.X),Math.Abs(card.Right-end.X)))>.01)
                    throw new IOException("Branch misses its card");
                if(style.Shape==0&&arm.Path.Mode!=0||style.Shape==2&&arm.Path.Mode!=2)
                    throw new IOException("List style was overridden");
            }
            foreach(var segment in lines)
            foreach(int other in scene.Subtree(0).Where(i=>i!=segment.Child&&i!=parent&&scene.Visible(i)))
            {
                var box=scene.Box(other);box.Inflate(-.5f,-.5f);
                for(int i=0;i<=100;i++)
                {
                    var p=segment.Path.At(i/100f);
                    if(box.Contains(p.X,p.Y))
                        throw new IOException($"{state.Arrangement}/{state.Design.Direction} {parent}->{segment.Child}, stem={segment.Stem} crosses {other}: {p} in {box}");
                }
            }
        }
        foreach(string mode in new[]{"timeline","grid","outline","tree"})
        {
            bool local=mode=="tree";
            foreach(var direction in Enum.GetValues<MapDirection>())
            foreach(int shape in Enumerable.Range(0,4))
            {
                var state=map.Initial();
                state.Arrangement=mode;
                state.Design=state.Design with{Direction=direction};
                state.Parents.AddRange([0,1,2,2,1,0,6,7,6]);
                state.Styles[0]=new("План",Design:new(Branch:new(Shape:shape,Taper:true)));
                for(int i=1;i<=9;i++)state.Styles[i]=new("Тема "+i,Design:new(
                    Structure:local&&i is 1 or 6?5:0,Width:i==4?282:182));
                if(shape==1)state.Folded.Add(2);
                state.Styles[7]=state.Styles[7] with{Design=state.Format(7) with{Branch=new(Shape:(shape+1)%4)}};
                var scene=new AnswerMapScene(map,state,false,_=>throw new NotSupportedException());
                scene.Resize(1150,860);
                scene.Paint(surface.Canvas,1,false);
                if(scene.BranchStyle(1)!=new MapStroke(Shape:shape))throw new IOException("Wrong inherited branch style");
                if(scene.BranchStyle(7).Shape!=(shape+1)%4)throw new IOException("Branch override was ignored");
                foreach(int i in new[]{1,2,6,7}.Where(scene.Visible))Verify(scene,i,local);
                scene.ReleaseImages();
            }
            Check(true,mode+" · shared stems reach every child without crossing sibling cards in all directions and shapes");
        }
        if(Environment.GetEnvironmentVariable("VIBECODER_SPINE_FIXTURE") is not {} path)return;
        var sample=JsonSerializer.Deserialize<MapState>(File.ReadAllText(path))!;
        var source=map.Edited(sample);
        int target=source.Nodes.Single(x=>x.Title=="5. Приёмка").Id;
        foreach(int shape in new[]{-1,0,1,2,3})
        {
            var state=sample.Copy();
            if(shape>=0)state.Styles[0]=state.Styles[0] with{Design=state.Format(0) with{Branch=new(Shape:shape,Taper:true)}};
            var scene=new AnswerMapScene(map,state,false,_=>throw new NotSupportedException());
            scene.Resize(1150,860);
            var origin=scene.Box(target);
            scene.Travel(new(origin.MidX+85/.9f,origin.Top+365/.9f,.9f),animate:false);
            scene.Paint(surface.Canvas,1,false);
            Picture(shape<0?"timeline":"shape-"+shape);
            foreach(var id in scene.Subtree(0).Where(i=>i>0&&scene.Visible(i)))Verify(scene,id,false);
            scene.ReleaseImages();
        }
        Check(true,"timeline · user sample with inherited steps and four branch shapes");
    }
}
