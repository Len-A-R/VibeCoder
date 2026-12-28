using SkiaSharp;
using VibeCoder.Runtime;

namespace VibeCoder;

internal enum WatchMode { Free, Follow, Overview, Branch }

internal sealed partial class AnswerMapScene
{
    internal event Action? ManualCamera;
    internal bool Interacting=>pressed!=null||EditingNode>=0||EditingLink!=null;
    internal int AgentNode {get;private set;}=-1;
    internal WatchMode Watch;
    internal bool FollowingHeld {get;private set;}
    string agentName="";
    SKBitmap? agentLogo;
    SKPoint cursorStart,cursorEnd;
    long motionAt;
    MapEffect? effect;
    Dictionary<int,MapPoint>? previousPositions;
    AnswerMap? previousMap;
    SKRect deleted;
    string deletedName="";
    float Phase=>!Options.Animate?1:Math.Clamp((Environment.TickCount64-motionAt)/300f,0,1);
    bool AgentAnimating=>AgentNode>=0&&Options.Animate&&Environment.TickCount64-motionAt<1500;
    SKColor AgentTone=>MarkerTone(slot);
    internal void RememberPositions()
    {
        previousPositions=centers;previousMap=Map;
    }
    void Manual()
    {
        if(AnalysisCamera!=null)AnalysisCamera();
        if(agentName==""||Watch==WatchMode.Free||FollowingHeld)return;
        FollowingHeld=true;ManualCamera?.Invoke();
    }
    internal void BeginAgent(string name,WatchMode mode)
    {
        EndAgent();agentName=name;Watch=mode;FollowingHeld=false;
        using var resource=typeof(AnswerMapScene).Assembly.GetManifestResourceStream("MapAgent."+name.ToLowerInvariant()+".png");
        if(resource!=null)agentLogo=SKBitmap.Decode(resource);
    }
    internal void EndAgent()
    {
        agentLogo?.Dispose();agentLogo=null;agentName="";AgentNode=-1;effect=null;
        previousMap=null;previousPositions=null;deletedName="";Redraw?.Invoke();
    }
    internal void Observe(MapEffect operation)
    {
        if(operation.Tool=="map_progress"||agentName=="")return;
        int id=operation.Node;
        if(!Valid(id))id=VisibleRoot;
        if(!Visible(id)&&!FollowingHeld&&Watch!=WatchMode.Free)
        {
            OpenPath(id,LocalFolds());centers=Layout();RepairSelection();
        }
        if(!Visible(id))return;
        var box=Box(id);
        var target=new SKPoint(box.Right-6,box.Bottom-4);
        cursorStart=AgentNode<0?new(target.X+32,target.Y+20):CursorPoint();
        cursorEnd=target;AgentNode=id;motionAt=Environment.TickCount64;effect=operation;
        deletedName="";
        if(operation.Tool=="map_delete_node"&&previousMap!=null&&previousPositions!=null&&
            previousPositions.TryGetValue(operation.Other,out var point)&&(uint)operation.Other<previousMap.Nodes.Count)
        {
            deleted=SKRect.Create((float)point.X-W/2,(float)point.Y-H/2,W,H);
            deletedName=previousMap.Nodes[operation.Other].Title.Short(18);
        }
        if(!FollowingHeld)
        {
            if(Watch!=WatchMode.Free)
            {
                if(operation.Tool=="map_show_all"){FitMap();return;}
                if(operation.Tool=="map_show_selection"){FitSelection();return;}
                if(operation.Tool=="map_show_branch"){Travel(Fitted(Branch(id)),id);return;}
                if(operation.Tool=="map_focus"){Travel(Fitted([id]),id);return;}
                if(operation.Tool=="map_expand"&&Folds.Contains(id)||operation.Tool=="map_collapse"&&!Folds.Contains(id))
                    {LocalFold(id,followAgent:true);return;}
            }
            FollowAgent(Watch);
        }
        if(FollowingHeld||Watch==WatchMode.Free)Flash(id);
        RequestFrame?.Invoke();Redraw?.Invoke();
    }
    internal void FollowAgent(WatchMode mode)
    {
        Watch=mode;FollowingHeld=false;
        int id=AgentNode;
        if(id<0||!Visible(id))return;
        if(mode==WatchMode.Free){StopMotion();return;}
        int parent=Map.Nodes[id].Parent;
        var framing=mode switch{
            WatchMode.Overview=>Fitted(centers.Keys,1.12f),
            WatchMode.Branch=>Fitted(Branch(parent>=0?parent:id)),
            _=>Fitted(parent>=0?[id,parent]:[id],1.18f)};
        // Leave headroom for the pinned activity panel.
        Travel(framing with{Y=framing.Y-24/framing.Zoom},id,duration:280);
    }
    SKPoint CursorPoint()
    {
        float t=Phase;t=t*t*(3-2*t);
        return new(cursorStart.X+(cursorEnd.X-cursorStart.X)*t,cursorStart.Y+(cursorEnd.Y-cursorStart.Y)*t);
    }
    bool Appearing(int id)=>effect is {Added:>0}&&Phase<1&&previousPositions!=null&&!previousPositions.ContainsKey(id);
    void PaintAgentChange(SKCanvas canvas,SKColor paper)
    {
        if(AgentNode<0||exporting||Phase>=1||effect==null)return;
        float t=Phase;using var pen=new SKPaint{IsAntialias=true,Color=AgentTone,StrokeCap=SKStrokeCap.Round};
        if(effect.Tool=="map_add_relation"&&Visible(AgentNode)&&Visible(effect.Other)&&
            PathFor(new(AgentNode,effect.Other,"")) is {} curve)
        {
            pen.StrokeWidth=3/Scale;
            var last=curve.A;
            for(int i=1;i<=28;i++){var pt=curve.At(i*t/28);canvas.DrawLine(last,pt,pen);last=pt;}
        }
        if(deletedName!="")
        {
            pen.Color=paper.WithAlpha((byte)(210*(1-t)));canvas.DrawRoundRect(deleted,9,9,pen);
            pen.Typeface=regular.Value;pen.TextSize=13;pen.Color=AgentTone.WithAlpha((byte)(245*(1-t)));
            canvas.DrawText(deletedName,deleted.Left+8,deleted.MidY,pen);
        }
    }
    void PaintAgent(SKCanvas canvas,float density)
    {
        if(AgentNode<0||!Visible(AgentNode)||exporting||Transient)return;
        var tip=Screen(CursorPoint());
        if(tip.X<0||tip.Y<0||tip.X>=width||tip.Y>=height)return;
        canvas.Save();canvas.Scale(density);
        float age=Environment.TickCount64-motionAt;
        byte alpha=Options.Animate?(byte)Math.Clamp(255-(age-830)*.24f,100,255):(byte)220;
        using var pen=new SKPaint{IsAntialias=true,Color=AgentTone.WithAlpha(alpha),TextSize=12,Typeface=bold.Value};
        var w=pen.MeasureText(agentName)+36;
        float left=tip.X+w+12>width?tip.X-w-4:tip.X+8;
        float top=tip.Y+42>AvailableHeight?tip.Y-32:tip.Y+12;
        canvas.DrawRoundRect(SKRect.Create(left,top,w,24),10,10,pen);
        using var pointer=new SKPath();
        pointer.MoveTo(tip);pointer.LineTo(tip.X+4,tip.Y+16);pointer.LineTo(tip.X+8,tip.Y+9);
        pointer.LineTo(tip.X+16,tip.Y+5);pointer.Close();canvas.DrawPath(pointer,pen);
        pen.Color=SKColors.White.WithAlpha(alpha);pen.Style=SKPaintStyle.Stroke;pen.StrokeWidth=1.2f;canvas.DrawPath(pointer,pen);
        pen.Style=SKPaintStyle.Fill;canvas.DrawText(agentName,left+24,top+16,pen);
        if(agentLogo!=null)
        {
            canvas.DrawCircle(left+12,top+12,8,pen);
            pen.FilterQuality=SKFilterQuality.Medium;
            canvas.DrawBitmap(agentLogo,SKRect.Create(left+5,top+5,14,14),pen);
        }
        canvas.Restore();
    }
}
