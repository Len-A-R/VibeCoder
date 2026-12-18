namespace VibeCoder;

public sealed partial class AnswerMap
{
    static bool ValidArt(MapArt item,MapDetails data)=>ColorValue(item.Color)&&item.Side is >=0 and <4&&item.Size is >=18 and <=480&&
        item.Value is {Length:>0}&&(item.Kind switch{
            "sticker"=>Line(item.Value,24),
            "illustration"=>Line(item.Value,48),
            "image"=>data.Media?.Any(f=>f.Kind=="image"&&f.Id==item.Value)==true,
            _=>false});

    static void ApplyArt(MapState state,List<MapNode> nodes,MapEdit edit)
    {
        int from=edit.Node,to=edit.Target;
        var source=state.Styles.GetValueOrDefault(from)??new();
        var data=source.Details??new();
        var list=MapCard.Objects(data).ToList();
        if((uint)edit.Item>=list.Count)throw new IOException("Объект больше недоступен.");
        var item=list[edit.Item];
        var file=item.Kind=="image"?data.Media?.FirstOrDefault(f=>f.Id==item.Value):null;
        if(edit.Action=="place-art")
        {
            if((uint)to>=nodes.Count||nodes[to].Omitted||edit.Y!=Math.Truncate(edit.Y)||edit.Y is <0 or >3)
                throw new IOException("Некорректная цель переноса.");
            item=item with{Size=edit.X,Side=(int)edit.Y};
            if(from==to)
            {
                list[edit.Item]=item;
                state.Styles[from]=source with{Details=MapCard.WithObjects(data,list)};
                return;
            }
            var destination=state.Styles.GetValueOrDefault(to)??new();
            var target=destination.Details??new();
            var objects=MapCard.Objects(target);
            if(file!=null)
            {
                if(target.Media?.Any(f=>f.Id==file.Id)==true)throw new IOException("Картинка уже есть в этом узле.");
                target=target with{Media=[..target.Media??[],file]};
            }
            state.Styles[to]=destination with{Details=MapCard.WithObjects(target,[..objects,item])};
        }
        list.RemoveAt(edit.Item);
        if(file!=null)data=data with{Media=data.Media!.Where(f=>f.Id!=file.Id).ToArray()};
        state.Styles[from]=source with{Details=MapCard.WithObjects(data,list)};
    }

    static bool ValidZone(MapZone zone)=>Guid.TryParseExact(zone.Id,"N",out _)&&Line(zone.Title,80)&&
        !string.IsNullOrWhiteSpace(zone.Title)&&Math.Abs(zone.X)<=1000000&&Math.Abs(zone.Y)<=1000000&&
        zone.Width is >=24 and <=2000000&&zone.Height is >=24 and <=2000000;
    static void ApplyZone(MapState state,MapEdit edit)
    {
        if(edit.Zone is not {} zone||!ValidZone(zone))throw new IOException("Проверьте название и границы зоны.");
        int index=state.Zones.FindIndex(z=>z.Id==zone.Id);
        if(edit.Action=="draw-zone"&&index<0)state.Zones.Add(zone);
        else if(index<0||edit.Action=="draw-zone")throw new IOException("Зона изменилась. Обновите карту.");
        else if(edit.Action=="drop-zone")state.Zones.RemoveAt(index);
        else state.Zones[index]=zone;
    }

    // Migrate old per-topic boundaries without storing any references to the original topics.
    internal MapState FreeZones(MapState state)
    {
        // Older files stored only a bracket and its caption. Append topics in stable order.
        for(int i=0;i<state.Summaries.Count;i++)
        {
            var summary=state.Summaries[i];
            if(summary.Topic>=0)continue;
            int id=Nodes.Count+state.Parents.Count;
            state.Parents.Add(0);state.Styles[id]=new(summary.Title);
            state.Summaries[i]=summary with{Topic=id};
        }
        var old=state.Styles.Where(s=>s.Value.Details?.Zone.Length>0).GroupBy(s=>s.Value.Details!.Zone).ToArray();
        if(old.Length==0)return state;
        var expanded=state.Copy();expanded.Folded.Clear();
        var points=Layout(expanded);
        foreach(var group in old)
        {
            var ids=group.Select(s=>s.Key).Where(points.ContainsKey).ToArray();
            if(ids.Length!=0)
            {
                double left=ids.Min(i=>points[i].X)-Width/2-17,top=ids.Min(i=>points[i].Y)-Height/2-17;
                var hash=System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Key+"\n"+group.Key));
                state.Zones.Add(new(new Guid(hash[..16]).ToString("N"),group.Key,left,top,
                    ids.Max(i=>points[i].X)+Width/2+17-left,ids.Max(i=>points[i].Y)+Height/2+17-top));
            }
            foreach(var pair in group)state.Styles[pair.Key]=pair.Value with{Details=pair.Value.Details! with{Zone=""}};
        }
        return state;
    }
}
