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
            map.Nodes[0].Title.Short(100),current.Revision,action),()=>JsonSerializer.Serialize(current),MapAudit.Capture(map,edit,current,next));
        return next;
    }

    public static MapAudit[] Operations(Store db,string chat,AnswerMap map)=>db.Operations(Key(chat,map));
    public static MapVersionInfo[] Versions(Store db,string chat,AnswerMap map)=>db.Versions(Key(chat,map));

    public static MapSource[] NewAnswers(AnswerMap current,IEnumerable<MapSource> options)
    {
        var ordered=options.DistinctBy(s=>s.Key).ToArray();
        int last=Array.FindIndex(ordered,s=>s.Key==current.Sources[^1].Key);
        if(last<0)throw new IOException("Исходный ответ больше недоступен. Обновите диалог.");
        var known=current.Sources.Select(s=>s.Key).ToHashSet();
        return ordered.Skip(last+1).Where(s=>!known.Contains(s.Key)).ToArray();
    }

    // A single-answer map acquires a common root on its first extension. The
    // old source IDs shift by one. Custom topics follow the entire source prefix.
    public static MapState Extend(Store db,PageState chat,AnswerMap original,int expected,MapSource[] additions)
    {
        if(additions.Length==0)throw new IOException("Нет новых ответов.");
        var current=Load(db,chat.Id,original);
        if(expected!=current.Revision)throw new IOException("Карта изменилась. Проверьте обновления заново.");
        var combined=AnswerMap.Create([..original.Sources,..additions],chat.Agent);
        string key=Key(chat.Id,combined);
        if(db.Get(key)!=null)throw new IOException("Карта с этим набором ответов уже сохранена. Откройте её через выбор ответов.");
        var state=new MapState{Design=current.Design,Arrangement=current.Arrangement,HideLinks=current.HideLinks,
            Revision=checked(current.Revision+1)};
        int shift=original.Sources.Length==1?1:0;
        state.Import(current,original.Original.Nodes.Count,combined.Nodes.Count,id=>id+shift);
        for(int i=original.Sources.Length;i<combined.Sources.Length;i++)
        {
            var part=AnswerMap.Create([combined.Sources[i]],chat.Agent);
            int start=combined.Nodes[0].Children[i];
            var prior=Load(db,chat.Id,part);
            state.Import(prior,part.Nodes.Count,combined.Nodes.Count,id=>start+id);
        }
        combined.Validate(state);
        db.Set(key,JsonSerializer.Serialize(state));
        return state;
    }

    static MapSource[] Available(PageState chat,Entry[] history)=>Materials.Messages(history
        .Where((e,i)=>e.Role==chat.Agent&&!e.Commentary&&!(i==history.Length-1&&chat.PendingSurvey!=null&&chat.ActiveSurvey==null))
        .ToArray(),chat.Folder).Where(m=>!string.IsNullOrWhiteSpace(m.Text)).Select(m=>new MapSource(m.Text,m.At)).DistinctBy(m=>m.Key).ToArray();

    public static AnswerMap Resolve(PageState chat,Entry[] history,Request request)
    {
        var keys=request.MapKeys??[request.Text];
        if(keys.Length is <1 or >AnswerMap.SourceLimit||keys.Any(k=>k is not {Length:64})||
           keys.Distinct().Count()!=keys.Length||request.Text!=AnswerMap.KeyForSet(keys))
            throw new IOException("Некорректный набор ответов.");
        var selected=Available(chat,history).Where(m=>keys.Contains(m.Key)).ToArray();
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
        // Bindings belong to project maps. An answer map lives inside one chat and has no project addresses.
        if(write&&request.Map!.Action is "bind" or "rebind" or "unbind" or "anchor")return new(Error:"Привязки доступны в картах проекта.");
        if(write&&request.Map!.Fragment is {} piece)request=request with{Map=request.Map with{Fragment=piece.Unbound()}};
        try
        {
            var map=Resolve(chat,history,request);
            if(request.Action=="map-append")
            {
                if(observer||!request.Accept||request.Sources is not {Length:>0 and <=AnswerMap.SourceLimit} refs||
                    refs.Any(r=>r==null||r.Id!=chat.Id||r.Kind!="answer")||request.Map?.Expected is not {} expected)
                    throw new IOException("Укажите новые ответы из этого диалога.");
                var additions=NewAnswers(map,Available(chat,history)).Where(s=>refs.Any(r=>r.Key==s.Key)).ToArray();
                if(!refs.Select(r=>r.Key).SequenceEqual(additions.Select(s=>s.Key)))
                    throw new IOException("Набор новых ответов изменился.");
                return new(Map:Extend(db,chat,map,expected,additions));
            }
            if(request.Action=="map-versions")return request.Accept?new(Operations:Operations(db,chat.Id,map)):new(Versions:Versions(db,chat.Id,map));
            return new(Map:write?Save(db,chat.Id,map,request.Map!):Load(db,chat.Id,map));
        }
        catch(IOException ex){return new(Error:ex.Message);}
    }
}
