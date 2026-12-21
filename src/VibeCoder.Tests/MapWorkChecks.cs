using VibeCoder;
using VibeCoder.Runtime;
using System.Text.Json.Nodes;

internal static class MapWorkChecks
{
    internal static async Task Run(string root,Action<bool,string> check)
    {
        var map=new AnswerMap("# Документ\n## Первая\n- Вложенная\n## Вторая",DateTime.UnixEpoch,"Codex");
        var state=map.Initial();
        void Edit(MapEdit edit)=>state=map.Apply(state,edit);
        var agent=new MapCommandSession("map",map,()=>state,(edit,_)=>Task.FromResult(state=map.Apply(state,edit)),MapGrant.Editor|MapGrant.Delete);
        Task<MapReceipt> Do(string tool,JsonObject args)=>agent.Execute(new(agent.SessionId,Guid.NewGuid().ToString("N"),agent.Next,tool,args),default);
        Edit(new("style",1,Style:new("Ручное название")));
        check((await Do("map_update_node",new(){["nodeId"]="n3",["title"]="Независимо"})).Success,"independent branch after user edit");
        check((await Do("map_update_node",new(){["nodeId"]="n1",["title"]="Устарело"})).Error?.Code=="NODE_CHANGED"&&state.Styles[1].Title=="Ручное название","same-node conflict survives independent commit");
        check((await agent.ResolveConflict(agent.Conflict!,"Совместное название","",default)).Success&&
            state.Styles[1].Title=="Совместное название","explicit conflict merge checks the current revision");
        Edit(new("style",1,Style:new("Ручное название","api_key=local-demo-secret")));
        var read=await Do("map_get_node",new(){["nodeId"]="n1"});
        check(read.Success&&!read.Data!.ToJsonString().Contains("local-demo-secret"),"topic credentials masked before provider response");
        var addOnly=new MapCommandSession("map",map,()=>state,(_,_)=>throw new Exception("unexpected write"),MapGrant.Add);
        check((await addOnly.Execute(new(addOnly.SessionId,"add",1,"map_add_comment",new(){["nodeId"]="n1",["text"]="extra"}),default)).Error?.Code=="DENIED","add-only cannot edit a pre-existing topic");
        check((await Do("map_add_comment",new(){["nodeId"]="n1",["text"]="Примечание"})).Success,"refresh one topic");
        Edit(new("protect",1,Item:(int)MapProtection.Branch));
        await Do("map_get_structure",new());
        check((await Do("map_add_node",new(){["parentId"]="n2",["title"]="X"})).Error?.Code=="PROTECTED","inherited branch protection");
        check((await Do("map_delete_node",new(){["nodeId"]="n1"})).Error?.Code=="PROTECTED","cannot remove a protected branch");
        Edit(new("protect",1,Item:(int)MapProtection.Content));
        await Do("map_get_structure",new());
        check((await Do("map_set_color",new(){["nodeId"]="n1",["color"]="#447755"})).Success,"content lock permits style");
        check((await Do("map_update_node",new(){["nodeId"]="n1",["title"]="X"})).Error?.Code=="PROTECTED","content protected");
        var sample=MapMaterial.Slice("src/Stock.cs","header\npassword=demo-test-value\nclass Stock {}\nend",2,3);
        check(!sample.Text.Contains("demo-test-value")&&!MapMaterial.SafePath("config/.env.local"),"credentials excluded from material");
        var scoped=new MapCommandSession("map",map,()=>state,(_,_)=>throw new Exception(),MapGrant.Read){Materials=[sample]};
        var found=await scoped.Execute(new(scoped.SessionId,"search",1,"map_find_source",new(){["index"]=0,["query"]="Stock"}),default);
        check(found.Success&&found.Data!["line"]!.GetValue<int>()==3,"selected code keeps original line numbering");
        var denied=await scoped.Execute(new(scoped.SessionId,"bad",2,"map_read_source",new(){["index"]=1}),default);
        check(!denied.Success,"agent cannot name an unselected source");
        var feed=new MapWorkFeed();
        for(int i=1;i<=100;i++)feed.Add(i,new MapPatch(4,[]));
        check(feed.Read(new MapWatch(feed.Id,1,1),new MapState{Revision=100},[]).Full!=null,"overflowing the bounded log falls back to snapshot");
        var before=state;
        await Do("map_add_node",new(){["parentId"]="root",["title"]="Агент"});
        var patch=MapPatch.Between(map,before,state);
        Edit(new("create",0,Style:new("Пользователь")));
        var reverted=MapPatch.Apply(map,state,[patch],true);
        check(map.Edited(reverted).Nodes.Last().Title=="Пользователь"&&reverted.Parents.Count==1,"sparse undo preserves later independent node");
        var restored=MapPatch.Apply(map,reverted,[patch]);
        check(restored.Parents.Count==2&&restored.Protection[1]==MapProtection.Content,"redo and locks");
    }
}
