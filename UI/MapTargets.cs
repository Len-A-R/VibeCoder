using SkiaSharp;

namespace VibeCoder;

internal sealed partial class AnswerMapScene
{
    internal bool HasTopic {get;private set;}
    internal string? SelectedRegion {get;private set;}
    internal int SummaryIndex=>SelectionCount==1&&SelectedRegion==null&&EdgeSelection==null&&SelectedArt==null?
        State.Summaries.FindIndex(s=>s.Topic==Selected):-1;
    internal MapSummary? SelectedSummary=>SummaryIndex is >=0 and var index?State.Summaries[index]:null;
    internal bool Empty=>!Mixed&&!HasTopic&&SelectedSummary==null&&SelectedRegion==null&&ChosenZone==null&&EdgeSelection==null&&SelectedArt==null;
    internal string InspectorTarget=>Mixed?"mixed":EdgeSelection!=null?"edge":SelectedSummary!=null?"summary":
        SelectedRegion!=null?"region":ChosenZone!=null?"zone":SelectedArt!=null?"art":
        !HasTopic?"map":Selected==0?"root":SelectionCount>1?"multi":"node";

    void ResetTarget(bool topic=false)
    {
        SelectedRegion=null;HasTopic=topic;
    }
    void RepairTarget(MapEdit edit)
    {
        if(edit.Action is "child" or "sibling" or "floating" or "create" or "delete" or "delete-set" or "attach")
            ResetTarget(true);
        if(edit.Action=="group"&&edit.Label.Trim()!="")SelectedRegion=edit.Label.Trim();
        if(SelectedRegion!=null&&!State.Styles.Any(p=>p.Value.Region==SelectedRegion))SelectedRegion=null;
        if(Selected>=Map.Nodes.Count)Selected=0;
    }

    internal (SKRect Box,int Side,float Top,float Bottom)? Bracket(int index)
    {
        if((uint)index>=State.Summaries.Count)return null;
        var summary=State.Summaries[index];
        if(!centers.ContainsKey(summary.Topic)||AnswerMap.SummaryPosition(summary,centers,Card,Map.Nodes) is not {} p)return null;
        return (Box(summary.Topic),p.Side,(float)p.Top,(float)p.Bottom);
    }

    internal (SKRect Box,SKRect Tag) RegionBounds(string name,int[] ids)
    {
        var areas=ids.Where(centers.ContainsKey).Select(Box).ToArray();
        if(areas.Length==0)return default;
        var bounds=new SKRect(areas.Min(p=>p.Left)-8,areas.Min(p=>p.Top)-8,areas.Max(p=>p.Right)+8,areas.Max(p=>p.Bottom)+8);
        var design=State.Regions.GetValueOrDefault(name);
        float font=design?.Text is {Size:>0} text?text.Size:12;
        float w=Math.Min(bounds.Width-8,Math.Max(48,name.Length*font*.72f+18)),h=font*1.6f+4;
        int align=design?.Text?.Align??0;
        float x=align==2?bounds.MidX-w/2:align==3?bounds.Right-w-5:bounds.Left+5;
        return (bounds,SKRect.Create(x,bounds.Top-h,w,h));
    }

    internal void PickSummary(int index)
    {
        if(Bracket(index)==null)return;
        ClearSelection(false);Select(State.Summaries[index].Topic);
    }
    internal void PickRegion(string name)
    {
        var members=State.Styles.Where(p=>p.Value.Region==name&&centers.ContainsKey(p.Key)).Select(p=>p.Key).ToArray();
        if(members.Length==0)return;
        ClearSelection(false);Choose(members);SelectedRegion=name;SelectionVersion++;Notify();
    }

    float BraceTip(int index,int side)
    {
        var summary=State.Summaries[index];
        var box=AnswerMap.SummaryPosition(summary,centers,Card,Map.Nodes)!.Value.Box;
        return (float)(side>0?box.X:box.Right);
    }
    float AddRadius=>Math.Clamp(10/Scale,7,18);
    float SummaryPlus(SKRect box,int side)=>(side>0?box.Right:box.Left)+side*(AddRadius+6);

    bool TargetPress(double x,double y,bool probe=false)
    {
        if(Linking||ZoneMode||preview!=null||Saving)return false;
        var p=World(x,y);
        for(int i=State.Summaries.Count-1;i>=0;i--)
        {
            if(Bracket(i) is not {} s)continue;
            var rect=s.Box;
            float anchor=BraceTip(i,s.Side);
            if(Writable&&SummaryIndex==i&&Distance(p,new(SummaryPlus(rect,s.Side),rect.MidY))*Scale<=Math.Max(13,AddRadius*Scale+2))
            {
                if(!probe)_=Edit(new("child",State.Summaries[i].Topic));return true;
            }
            if(rect.Contains(p.X,p.Y)||Math.Abs(p.X-(anchor-15*s.Side))<=16&&p.Y>=s.Top-4&&p.Y<=s.Bottom+4)
            {if(!probe)PickSummary(i);return true;}
        }
        foreach(var group in State.Styles.Where(s=>s.Value.Region!="").GroupBy(s=>s.Value.Region))
        {
            var (rect,label)=RegionBounds(group.Key,group.Select(s=>s.Key).ToArray());
            if(rect.Width==0)continue;
            var a=rect;var b=rect;a.Inflate(4/Scale,4/Scale);b.Inflate(-4/Scale,-4/Scale);
            if(label.Contains(p.X,p.Y)||a.Contains(p.X,p.Y)&&!b.Contains(p.X,p.Y))
            {if(!probe)PickRegion(group.Key);return true;}
        }
        return false;
    }

    internal void AddFloating(double x,double y)
    {
        if(!Writable||Saving||Linking||ZoneMode||preview!=null)return;
        var p=World(x,y);
        ClearSelection();
        _=Edit(new("floating",X:p.X,Y:p.Y));
    }
}
