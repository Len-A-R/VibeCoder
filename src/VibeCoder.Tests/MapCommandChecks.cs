using System.Text.Json;
using System.Text.Json.Nodes;
using VibeCoder;
using VibeCoder.Runtime;

internal static class MapCommandChecks
{
    internal static async Task Run(string root,Action<bool,string> check)
    {
        var map=AnswerMap.Project("План",[],[]);
        var state=map.Initial();
        var directory=Path.Combine(root,"command");
        Directory.CreateDirectory(directory);
        using var db=new Store(directory);
        Task<MapState> Save(MapEdit edit,CancellationToken cancel)
        {
            cancel.ThrowIfCancellationRequested();
            return Task.FromResult(state=AnswerMaps.Save(db,"demo",map,edit));
        }
        var agent=new MapCommandSession("demo",map,()=>state,Save,MapGrant.Editor|MapGrant.Delete);
        MapCommand Cmd(string tool,object args)=>new(agent.SessionId,"cmd-"+agent.Next,agent.Next,tool,
            JsonSerializer.SerializeToNode(args,MapTools.Json)!.AsObject());
        async Task<MapReceipt> Send(string tool,object args,bool ok=true)
        {
            var r=await agent.Execute(Cmd(tool,args),default);
            if(r.Success!=ok)throw new IOException(tool+" "+r.Error?.Message);
            return r;
        }
        var first=Cmd("map_create",new{title="Мой проект"});
        check((await agent.Execute(first with{Sequence=2},default)).Error?.Code=="SEQUENCE","reject reordered frame");
        check((await agent.Execute(first with{SessionId="x"},default)).Error?.Code=="SESSION","reject wrong session");
        await agent.Execute(first,default);
        var line=new MapLines();
        var frame=Cmd("map_add_node",new{title="Клиент 🚀",clientId="a",parentId="root"});
        string json=JsonSerializer.Serialize(frame,MapTools.Json).Replace("\\uD83D\\uDE80","🚀");
        foreach(char c in json)if(line.Feed(c.ToString()).Any())throw new Exception("incomplete frame");
        var added=await agent.Execute(line.Feed("\n").Single(),default);
        check(added.Success&&added.NodeId!=null&&state.Parents.Count==1,"fragmented unicode command committed");
        check(await agent.Execute(frame,default)==added&&state.Revision==2,"idempotent delivery");
        try{line.Feed("```json\n"+json+"\n").ToArray();check(false,"markdown isolation");}
        catch(JsonException){check(true,"markdown rejected without scanning for commands");}
        await Send("map_add_nodes",new{nodes=new[]{new{parentId="a",clientId="b",title="B"},new{parentId="b",clientId="c",title="C"}}});
        check(map.Edited(state).Nodes[3].Parent==2,"local aliases within a batch");
        await Send("map_move_node",new{nodeId="a",parentId="c"},false);
        await Send("map_add_node",new{parentId="none",title="нет"},false);
        await Send("map_add_node",new{mapId="other",parentId="root",title="нет"},false);
        await Send("map_add_node",new{parentId="root",title="нет",script="bad"},false);
        check(state.Revision==3,"cycle, invalid id, scope and schema fail atomically");
        await Send("map_add_relation",new{fromId="a",toId="c",label="связь"});
        await Send("map_add_group",new{nodeIds=new[]{"b","c"},title="Компоненты"});
        await Send("map_add_zone",new{nodeIds=new[]{"b","c"},title="Зона"});
        await Send("map_add_summary",new{nodeIds=new[]{"b","c"},title="Итог"});
        await Send("map_add_comment",new{nodeId="b",text="Комментарий"});
        await Send("map_add_checklist",new{nodeId="b",text="Шаг 1\nШаг 2"});
        await Send("map_add_sticker",new{nodeId="b",text="★"});
        await Send("map_set_color",new{nodeId="b",color="#abcdef"});
        await Send("map_set_layout",new{layout="mind"});
        check(state.Links.Count==1&&state.Summaries.Count==1&&state.Zones.Count==1&&state.Styles[2].Region=="Компоненты","object commands");
        var branch=new MapCommandSession("demo",map,()=>state,Save,MapGrant.Editor,2);
        check(!(await branch.Execute(new(branch.SessionId,"1",1,"map_get_node",new(){["nodeId"]=added.NodeId}),default)).Success,"branch scope");
        var observer=new MapCommandSession("demo",map,()=>state,Save,MapGrant.Read);
        check(!(await observer.Execute(frame with{SessionId=observer.SessionId,Sequence=1},default)).Success,"observer cannot edit");
        await Save(new("style",1,Style:new("Вручную")),default);
        var stale=await Send("map_update_node",new{nodeId="a",title="Другое"},false);
        check(stale.Error?.Code=="NODE_CHANGED"&&state.Styles[1].Title=="Вручную","manual change protected");
        await Send("map_get_structure",new{});
        await Send("map_delete_node",new{nodeId="c"});
        check(AnswerMaps.Load(db,"demo",map).AgentKeys[1]==added.NodeId,"stable key persisted in SQLite");
        var withheld=new MapCommandSession("demo",map,()=>state,Save,MapGrant.Editor){IncludeContent=false};
        check(!withheld.Tools.Any(t=>t.Name=="map_get_structure")&&
            !(await withheld.Execute(new(withheld.SessionId,"read",1,"map_get_node",new(){["nodeId"]="root"}),default)).Success,"withheld content is unavailable to tools");
        var image=new MapAsset(Guid.NewGuid().ToString("N"),"diagram.png","image");
        await Save(new("metadata",1,Style:new(Details:new(Media:[image]))),default);
        await Send("map_get_structure",new{});
        await Send("map_add_image",new{nodeId="b",text=image.Id});
        check(state.Styles[2].Details!.Art!.Any(a=>a.Value==image.Id),"image references an authorized asset");
        await Send("map_add_image",new{nodeId="b",text="C:/unavailable.png"},false);
        using var cancelled=new CancellationTokenSource();cancelled.Cancel();
        try{await agent.Execute(Cmd("map_delete_node",new{nodeId="a"}),cancelled.Token);check(false,"cancellation");}
        catch(OperationCanceledException){check(true,"stop rejects new calls");}
        foreach(int limit in new[]{10,100,500,1000,AnswerMap.Limit})
        {
            while(map.Edited(state).Nodes.Count<limit)
            {
                int start=map.Edited(state).Nodes.Count;
                await Send("map_add_nodes",new{nodes=Enumerable.Range(start,Math.Min(40,limit-start)).Select(i=>new{parentId="root",title="Шаг "+i})});
            }
            check(map.Edited(state).Nodes.Count==limit,"stream "+limit+" nodes");
        }
        await Send("map_add_node",new{parentId="root",title="лишний"},false);
        check(map.Edited(AnswerMaps.Load(db,"demo",map)).Nodes.Count==AnswerMap.Limit,"limit and reopen");
    }
}
