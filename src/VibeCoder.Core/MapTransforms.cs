namespace VibeCoder;

public sealed record MapPartId(int Owner,int Index);
public sealed record MapObjectEdit(string[] Zones,MapPartId[] Links,MapPartId[] Art,
    Dictionary<int,MapPoint>? TopicShifts=null,Dictionary<string,MapPoint>? ZoneShifts=null);

public sealed partial class MapState
{
    // Alignment is applied after automatic layout so a mixed subtree cannot undo it.
    public Dictionary<int,MapPoint> Adjustments {get;set;}=[];
}

public sealed partial class AnswerMap
{
    MapState EditObjects(MapState state,List<MapNode> nodes,MapEdit edit)
    {
        if(edit.Objects is not {Zones:{} zones,Links:{} links,Art:{} art} objects||
            zones.Length>256||links.Length>Limit||art.Length>Limit*24)throw new IOException("Недопустимое выделение.");
        if(edit.Action=="delete-objects")
        {
            state.Zones.RemoveAll(z=>zones.Contains(z.Id));
            var edges=links.ToHashSet();
            state.Links.RemoveAll(l=>edges.Contains(new(l.From,l.To)));
            foreach(var item in art.Distinct().OrderByDescending(a=>a.Index))
            {
                if((uint)item.Owner>=nodes.Count||nodes[item.Owner].Omitted)throw new IOException("Изображение недоступно.");
                ApplyArt(state,nodes,new("remove-art",item.Owner,Item:item.Index));
            }
            return edit.Selection is {Length:>0}?EditSelection(nodes,state,edit with{Action="delete-set"}):state;
        }
        if(objects.TopicShifts!=null)
            foreach(var (id,delta) in objects.TopicShifts)
            {
                if((uint)id>=nodes.Count||nodes[id].Omitted)throw new IOException("Узел недоступен.");
                var old=state.Adjustments.GetValueOrDefault(id);
                state.Adjustments[id]=new(old.X+delta.X,old.Y+delta.Y);
            }
        if(objects.ZoneShifts!=null)
            foreach(var (id,delta) in objects.ZoneShifts)
            {
                var zone=state.Zones.FirstOrDefault(z=>z.Id==id)??throw new IOException("Зона недоступна.");
                ApplyZone(state,new("change-zone",Zone:zone with{X=zone.X+delta.X,Y=zone.Y+delta.Y}));
            }
        return state;
    }
}
