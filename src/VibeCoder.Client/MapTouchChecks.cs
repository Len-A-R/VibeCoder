using Avalonia;
using Avalonia.Input;

namespace VibeCoder;

internal sealed partial class AnswerMapCanvas
{
    // --capture ... --section map-touch exercises the same handlers as Android/iOS.
    internal static void CheckMapTouches()
    {
        foreach(bool writable in new[]{false,true})
        {
            var map=AnswerMap.Project("Карта",[],[]);
            var state=map.Initial();
            int writes=0,renames=0;
            var view=new AnswerMapScene(map,state,writable,edit=>{writes++;return Task.FromResult(state);});
            view.Quick+=_=>renames++;
            var canvas=new AnswerMapCanvas(view,()=>false);
            view.Resize(400,600);
            var box=view.Box(0);
            void Reset()=>view.Travel(new(box.MidX,box.MidY,1),animate:false);
            void Down(int id,int x,int y,int clicks=1)=>canvas.TouchStart(id,new Point(x,y),clicks,KeyModifiers.None);
            void Move(int id,int x,int y)=>canvas.TouchMove(id,new Point(x,y));
            void Up(int id,int x,int y)=>canvas.TouchEnd(id,new Point(x,y));
            void Expect(double zoom,double x,double y)
            {
                var point=view.Position(0);
                if(Math.Abs(view.Scale-zoom)>.0001||Math.Abs(point.X-x)>.01||Math.Abs(point.Y-y)>.01||
                    writes!=0||renames!=0)throw new IOException($"Unexpected map gesture: {view.Scale}, {point}, edits={writes}, rename={renames}");
            }

            Reset();
            Down(11,150,300,2);Down(24,250,300);
            Move(11,120,280);Move(24,320,280);
            Expect(2,220,280);
            Move(11,175,300);Move(24,225,300);
            Expect(.5,200,300);
            Down(39,325,300);Up(11,175,300);
            Move(24,235,320);Move(39,335,320);
            Expect(.5,210,320);
            canvas.TouchEnd(39,null);
            Move(24,10,10);Up(24,10,10);
            Expect(.5,210,320);

            Reset();
            Down(1,200,300);Move(1,150,300);
            Down(2,250,300);
            Move(1,100,300);Move(2,300,300);
            Expect(2,writable?200:100,300);
            canvas.ResetTouches();
            if(view.Pinching||view.Interacting)throw new IOException("Capture loss left a map gesture active.");

            Reset();
            Down(1,190,300);Down(2,210,300);
            Move(1,25,300);Move(2,375,300);Expect(4,200,300);
            Move(1,35,300);Move(2,385,300);Expect(4,210,300);
            Up(2,385,300);Up(1,35,300);
            Reset();
            Down(1,20,20);Move(1,40,50);Up(1,40,50);
            Expect(1,220,330);
            Down(1,220,330);Up(1,220,330);
            if(!view.HasTopic||view.Pinching||view.Interacting)throw new IOException("Single tap after pinch failed.");
            view.ReleaseImages();
        }
    }
}
