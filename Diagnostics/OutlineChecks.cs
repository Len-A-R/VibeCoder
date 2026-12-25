using System.Diagnostics;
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
        CheckFoldMotion(scene,surface,roots[0]);
        if(scene.Options.Animate&&scene.Options.FoldMotion)
            foreach(var (mode,_,_) in AnswerMapPane.Structures)
            {
                var sample=map.Initial();
                sample.Arrangement=mode;
                sample.Parents.AddRange([0,1,1,0,4]);
                for(int i=1;i<=5;i++)sample.Styles[i]=new("Тема "+i);
                var view=new AnswerMapScene(map,sample,false,_=>throw new NotSupportedException());
                view.Resize(960,600);
                long started=0;
                view.RequestFrame+=()=>started=Stopwatch.GetTimestamp();
                var camera=view.Viewport;
                foreach(bool closing in new[]{true,false})
                {
                    view.LocalFold(1);
                    view.AdvanceCamera(started+Stopwatch.Frequency/20);
                    view.Paint(surface.Canvas,1,false);
                    Check(view.Folding&&view.Visible(2)!=closing,mode+" · intermediate branch frame");
                    view.AdvanceCamera(started+Stopwatch.Frequency*3);
                    Check(!view.Animating&&view.Visible(2)!=closing,mode+" · settled branch frame");
                }
                Check(view.Viewport==camera,mode+" · automatic fit restored after reopening");
                view.ReleaseImages();
            }
        scene.ReleaseImages();
    }

    static void CheckFoldMotion(AnswerMapScene scene,SKSurface surface,int parent)
    {
        var options=scene.Options;
        var saved=(options.Motion,options.FoldMotion,options.Speed);
        var original=JsonSerializer.Serialize(scene.State);
        var child=scene.Map.Nodes[parent].Children[0];
        var initial=scene.Box(child);
        var title=scene.TitleBox(parent);
        scene.Travel(new(title.MidX+320,title.MidY+300,1),animate:false);
        int requested=0;
        long began=0;
        void Request(){requested++;began=Stopwatch.GetTimestamp();}
        void Click()
        {
            var title=scene.TitleBox(parent);
            var p=scene.Screen(new(title.Right-17,title.MidY));
            scene.Press(p.X,p.Y);scene.Release(p.X,p.Y);
        }
        SKRect? Paint(string name="")
        {
            SKRect? box=null;
            scene.Painted=id=>{if(id==child)box=scene.Box(id);};
            scene.Paint(surface.Canvas,1,false);
            scene.Painted=null;
            if(name!="")
            {
                using var image=surface.Snapshot();
                using var data=image.Encode(SKEncodedImageFormat.Png,95);
                File.WriteAllBytes(Path.Combine(Out,"outline-"+name+".png"),data.ToArray());
            }
            return box;
        }
        void Finish()=>scene.AdvanceCamera(Stopwatch.GetTimestamp()+Stopwatch.Frequency*3);
        scene.RequestFrame+=Request;
        try
        {
            Check(JsonSerializer.Deserialize<MapNavigationOptions>("{}")!.FoldMotion,"branch animation defaults on with older settings");
            options.Motion=true;options.FoldMotion=false;options.Speed=100;
            Check(!JsonSerializer.Deserialize<MapNavigationOptions>(JsonSerializer.Serialize(options))!.FoldMotion,"branch animation preference survives a settings round trip");
            scene.LocalFold(parent);
            Check(!scene.Folding&&!scene.Visible(child)&&requested==0,"branch animation switches off independently");
            scene.LocalFold(parent);
            options.FoldMotion=true;options.Motion=false;
            scene.LocalFold(parent);
            Check(!scene.Folding&&!scene.Visible(child),"global motion switch overrides branch animation");
            scene.LocalFold(parent);
            options.Motion=true;
            if(!options.Animate)return;

            Click();
            Check(requested>0&&scene.Folding&&!scene.Visible(child)&&Paint()==initial,"collapse retains the first frame while hiding children from hit testing");
            scene.AdvanceCamera(began+Stopwatch.Frequency/10);
            var mid=Paint("fold-mid");
            Check(mid!=null&&mid!=initial&&scene.Folding&&!scene.Visible(child),"collapse paints intermediate node positions");
            Click();
            Check(scene.Folding&&scene.Visible(child)&&Paint()==mid,"second click reverses the transition at its current position");
            Finish();
            Check(!scene.Animating&&Paint()==initial,"reopening restores the exact node coordinates");

            scene.LocalFold(parent);
            Finish();
            Check(!scene.Animating&&Paint("fold-closed")==null,"collapsed children leave the final frame");
            scene.LocalFold(parent);
            var start=began;
            if(Environment.GetEnvironmentVariable("VIBECODER_OUTLINE_FIXTURE")!=null)
                for(int i=0;i<12;i++)
                {
                    scene.AdvanceCamera(start+Stopwatch.Frequency*i/50);
                    Paint("step-"+i.ToString("D2"));
                }
            Finish();
            Check(Paint("fold-open")==initial&&!scene.Folding,"expansion finishes at layout coordinates");
            scene.Depth(0,1);
            Check(scene.Folding&&!scene.Visible(child),"depth changes animate");
            Finish();
            scene.ShowPart(0,"next");
            Check(scene.Folding&&scene.Visible(child),"revealing the next level animates");
            scene.StopMotion();
            Check(!scene.Animating&&JsonSerializer.Serialize(scene.State)==original,"stopping the transition leaves stored folds and offsets unchanged");
        }
        finally
        {
            scene.RequestFrame-=Request;scene.Painted=null;
            (options.Motion,options.FoldMotion,options.Speed)=saved;
        }
    }
}
