using System.Text.Json;
using SkiaSharp;

namespace VibeCoder;

internal static partial class SelfTest
{
    static void CheckOutlineSpacing()
    {
        var map=AnswerMap.Project("План проекта",[],[]);
        var state=map.Initial();
        state.Arrangement="outline";state.Design=state.Design with{Direction=MapDirection.Right};
        for(int i=1;i<=5;i++)
        {
            int parent=state.Parents.Count+1;
            state.Parents.Add(0);state.Styles[parent]=new("Этап "+i,Design:new(Structure:5));
            for(int j=0;j<7;j++)
            {
                state.Parents.Add(parent);
                state.Styles[state.Parents.Count]=new("Задача "+j,Design:new(Width:j==4?280:182));
            }
        }
        if(Environment.GetEnvironmentVariable("VIBECODER_OUTLINE_FIXTURE") is {} path)
            state=JsonSerializer.Deserialize<MapState>(File.ReadAllText(path))!;
        var scene=new AnswerMapScene(map,state,false,_=>throw new NotSupportedException());
        using var surface=SKSurface.Create(new SKImageInfo(1520,845));
        scene.Resize(1520,845);
        var origin=scene.Box(0);
        scene.Travel(new(origin.Left+710/.62f,origin.Top+110/.62f,.62f),animate:false);
        scene.Paint(surface.Canvas,1,false);
        using var frame=surface.Snapshot();
        using var data=frame.Encode(SKEncodedImageFormat.Png,95);
        File.WriteAllBytes(Path.Combine(Out,"outline-mixed.png"),data.ToArray());
        var roots=scene.Map.Nodes[0].Children;
        var boxes=roots.Select(id=>scene.Subtree(id).Where(scene.Visible).Select(scene.Box).Aggregate(SKRect.Union)).ToArray();
        var gaps=boxes.Zip(boxes.Skip(1),(a,b)=>b.Left-a.Right).ToArray();
        File.WriteAllText(Path.Combine(Out,"outline-spacing.txt"),string.Join(" ",gaps.Select(n=>n.ToString("F1"))));
        Check(gaps.All(n=>n is >=10 and <=50),"columns use the actual visible widths of their vertical lists");
        scene.ReleaseImages();
    }
}
