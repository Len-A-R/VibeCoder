namespace VibeCoder;

public sealed class MapReviewPlan
{
    readonly List<HashSet<int>> requires=[];
    readonly Dictionary<string,int> writer=new();
    readonly Dictionary<string,int> creators=new();
    public List<MapAudit> Steps {get;}=[];
    public HashSet<int> Included {get;}=[];
    public void Add(MapAudit operation)
    {
        int i=Steps.Count;
        var parents=new HashSet<int>();
        foreach(string key in operation.Patch.Dependencies())
            if(creators.TryGetValue(key,out var creator))parents.Add(creator);
        foreach(var c in operation.Patch.Changes)
        {
            if(writer.TryGetValue(c.Key,out var prior))parents.Add(prior);
            writer[c.Key]=i;
            if(c.Before==null&&c.Key.StartsWith("p:"))creators[c.Key[2..]]=i;
        }
        requires.Add(parents);Steps.Add(operation);Included.Add(i);
    }
    public void Include(int index,bool yes)
    {
        if(yes)
        {
            var pending=new Stack<int>();pending.Push(index);
            while(pending.TryPop(out int i))
                if(Included.Add(i))foreach(int prior in requires[i])pending.Push(prior);
        }
        else
        {
            Included.Remove(index);
            for(int i=index+1;i<Steps.Count;i++)if(!requires[i].IsSubsetOf(Included))Included.Remove(i);
        }
    }
    public MapState Apply(AnswerMap original,MapState current)=>MapPatch.Apply(original,current,
        Included.Order().Select(i=>Steps[i].Patch));
}
