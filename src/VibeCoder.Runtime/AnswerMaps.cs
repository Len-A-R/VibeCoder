using System.Text.Json;

namespace VibeCoder.Runtime;

public static class AnswerMaps
{
    static string Key(string chat,AnswerMap map)=>"answer-map/"+chat+"/"+map.Key;

    public static MapState Load(Store db,string chat,AnswerMap map)
    {
        var saved=db.Get(Key(chat,map));
        if(saved!=null)return map.FreeZones(JsonSerializer.Deserialize<MapState>(saved)??map.Initial());
        var state=map.Initial();
        // Copy existing connections once. Edits to a combined map never change the source maps.
        if(map.Keys is {} keys)
            for(int i=0;i<keys.Length;i++)
            {
                if(db.Get("answer-map/"+chat+"/"+keys[i]) is not {} part)continue;
                int start=map.Nodes[0].Children[i];
                int end=i+1<keys.Length?map.Nodes[0].Children[i+1]:map.Nodes.Count;
                if(JsonSerializer.Deserialize<MapState>(part) is {} source)state.Import(source,end-start,map.Nodes.Count,n=>n+start);
            }
        map.FreeZones(state);
        map.Validate(state);
        return state;
    }

    public static MapState Save(Store db,string chat,AnswerMap map,MapEdit edit)
    {
        var current=Load(db,chat,map);
        string key=Key(chat,map);
        string action=edit.Action;
        if(action=="restore-version")
        {
            var version=JsonSerializer.Deserialize<MapState>(db.VersionBody(key,edit.Label));
            edit=new("restore",Snapshot:version,Expected:edit.Expected);
        }
        var next=map.Apply(current,edit);
        db.SaveMap(key,JsonSerializer.Serialize(next),new(Guid.NewGuid().ToString("N"),DateTime.UtcNow,
            map.Nodes[0].Title.Short(100),current.Revision,action),JsonSerializer.Serialize(current));
        return next;
    }

    public static MapVersionInfo[] Versions(Store db,string chat,AnswerMap map)=>db.Versions(Key(chat,map));

    public static AnswerMap Resolve(PageState chat,Entry[] history,Request request)
    {
        var keys=request.MapKeys??[request.Text];
        if(keys.Length is <1 or >AnswerMap.SourceLimit||keys.Any(k=>k is not {Length:64})||
           keys.Distinct().Count()!=keys.Length||request.Text!=AnswerMap.KeyForSet(keys))
            throw new IOException("Некорректный набор ответов.");
        var selected=Materials.Messages(history,chat.Folder)
            .Where(m=>m.Role==chat.Agent&&!string.IsNullOrWhiteSpace(m.Text))
            .Select(m=>new MapSource(m.Text,m.At)).Where(m=>keys.Contains(m.Key))
            .DistinctBy(m=>m.Key).ToArray();
        if(!selected.Select(m=>m.Key).SequenceEqual(keys))
            throw new IOException("Ответ больше недоступен. Откройте диалог заново.");
        return AnswerMap.Create(selected,chat.Agent);
    }

    // The host resolves the original answer in this project's visible messages.
    // Clients cannot supply source text, a different chat ID, or a storage key.
    public static Reply Handle(Store db,PageState chat,Entry[] history,Request request,bool observer)
    {
        bool write=request.Action=="map-edit";
        if(write&&(observer||request.Map==null))return new(Error:"Изменение карты недоступно.");
        try
        {
            var map=Resolve(chat,history,request);
            if(request.Action=="map-versions")return new(Versions:Versions(db,chat.Id,map));
            return new(Map:write?Save(db,chat.Id,map,request.Map!):Load(db,chat.Id,map));
        }
        catch(IOException ex){return new(Error:ex.Message);}
    }
}
