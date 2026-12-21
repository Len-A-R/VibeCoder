namespace VibeCoder.Runtime;

public sealed class MapConflict(string code,string message):IOException(message)
{
    public string Code {get;}=code;
}

public sealed record TopicConflict(int Revision,string Identity,string Original,string Note,string? Title,string? Comment);

public sealed partial class MapCommandSession
{
    public TopicConflict? Conflict {get;private set;}
    public async Task<MapReceipt> ResolveConflict(TopicConflict conflict,string title,string comment,CancellationToken cancel)
    {
        if(conflict!=Conflict||read().Revision!=conflict.Revision||FailedCommand is not {Tool:"map_update_node"} failed)
            throw new IOException("Карта изменилась. Сначала обновите сведения о теме.");
        var args=failed.Arguments.DeepClone().AsObject();
        args["revision"]=conflict.Revision;
        if(conflict.Title!=null)args["title"]=title;
        if(conflict.Comment!=null)args["comment"]=comment;
        changed.Remove(conflict.Identity);
        return await Execute(failed with{Arguments=args,Sequence=Next,CommandId=Guid.NewGuid().ToString("N")},cancel);
    }
    public void ReleaseBuffers(){replies.Clear();history.Clear();}

    MapState observed;
    readonly HashSet<string> changed=[];
    void ObserveExternal(MapState state)
    {
        if(ReferenceEquals(observed,state))return;
        if(observed.Revision!=state.Revision)
        {
            var diff=MapPatch.Between(original,observed,state);
            changed.UnionWith(diff.Topics());
            foreach(var item in diff.Changes)if(!item.Key.Contains(':')||item.Key.StartsWith("z:"))changed.Add(item.Key);
        }
        observed=state;
    }

    public static void CheckChanges(AnswerMap original,MapState before,MapState after,MapPatch diff,ISet<string>? changed=null)
    {
        if(changed!=null&&(diff.Topics().Any(changed.Contains)||diff.Changes.Any(d=>changed.Contains(d.Key))))
            throw new MapConflict("NODE_CHANGED","Этот объект был изменён. Перечитайте его перед повторной правкой.");
        if(before.Protection.Count==0)return;
        var old=original.Original.Edited(before).Nodes;
        var current=original.Original.Edited(after).Nodes;
        var ids=old.ToDictionary(n=>before.Identity(n.Id),n=>n.Id);
        var next=current.ToDictionary(n=>after.Identity(n.Id),n=>n.Id);
        static void Deny()=>throw new MapConflict("PROTECTED","Объект защищён от изменений ИИ.");
        foreach(var part in diff.Changes)
        {
            var pieces=part.Key.Split(':');
            if(pieces[0]=="g")Deny();
            foreach(string key in pieces.Skip(1))
            {
                if(!ids.TryGetValue(key,out var id))continue;
                var guard=before.Guard(old,id);
                if(guard==MapProtection.None)continue;
                MapProtection aspect=pieces[0] switch{
                    "f"=>MapProtection.Style,
                    "p" when part.After!=null=>MapProtection.Position,
                    "o" or "h"=>MapProtection.Position,
                    "c" or "l" or "s"=>MapProtection.Content,
                    _=>MapProtection.Node};
                if((guard&aspect)!=0)Deny();
            }
            if(part.Key=="layout"&&before.Protection.Values.Any(g=>g.HasFlag(MapProtection.Position)))Deny();
            if(part.Key=="design"&&before.Protection.Values.Any(g=>g.HasFlag(MapProtection.Style)))Deny();
        }
        foreach(string key in diff.Topics())
        {
            if(!next.TryGetValue(key,out int id))continue;
            if(after.Guard(current,id)==MapProtection.Branch)Deny();
        }
        foreach(var (id,guard) in before.Protection)
        {
            if(!next.TryGetValue(before.Identity(id),out int at)||current[at].Omitted&&!old[id].Omitted)Deny();
            if(!guard.HasFlag(MapProtection.Position))continue;
            var oldPath=Path(old,before,id);var newPath=Path(current,after,at);
            if(!oldPath.SequenceEqual(newPath))Deny();
        }
        static IEnumerable<string> Path(List<MapNode> nodes,MapState state,int id)
        {
            for(int p=id;p>=0;p=nodes[p].Parent)yield return state.Identity(p);
        }
    }
}
