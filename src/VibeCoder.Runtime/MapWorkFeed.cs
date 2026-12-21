namespace VibeCoder.Runtime;

public sealed record MapWatch(Guid Stream=default,long Since=0,int Revision=-1,Guid Run=default,string Action="",string Text="",Guid Question=default);
public sealed record MapWorker(Guid Id,string Agent,int Slot,int Node,string Message,bool Paused,
    int Nodes,int Links,int Bindings,long Tokens,Guid QuestionId,string Question);
public sealed record MapIncrement(long Sequence,int From,int To,MapPatch Patch);
public sealed record MapFeed(Guid Stream,long Sequence,int Revision,MapWorker[] Agents,MapIncrement[] Changes,MapState? Full=null)
{
    public MapState Apply(AnswerMap original,MapState state)
    {
        if(Full!=null)
        {
            original.Original.Validate(Full);
            if(Full.Revision!=Revision)throw new IOException("Повторите полную загрузку.");
            return Full;
        }
        foreach(var change in Changes)
        {
            if(change.From!=state.Revision||change.To!=change.From+1)throw new IOException("Пропущено изменение карты.");
            state=MapPatch.Apply(original,state,[change.Patch]);state.Revision=change.To;
        }
        if(state.Revision!=Revision)throw new IOException("Версия карты не совпадает.");
        return state;
    }
}

// Bounded change feed. The editor owns camera state. The stream never carries prompts,
// selected files, provider settings, undo records or editable transport handles.
public sealed class MapWorkFeed
{
    readonly Queue<MapIncrement> log=[];
    public Guid Id {get;}=Guid.NewGuid();
    long sequence;
    public void Add(int revision,MapPatch patch)
    {
        log.Enqueue(new(++sequence,revision-1,revision,patch));
        while(log.Count>96)log.Dequeue();
    }
    public MapFeed Read(MapWatch request,MapState state,MapWorker[] agents)
    {
        var changes=log.Where(e=>e.Sequence>request.Since&&e.To>request.Revision).ToArray();
        int version=request.Revision;
        if(request.Stream==Id&&request.Since<=sequence&&request.Since>=sequence-log.Count)
        {
            foreach(var step in changes){if(step.From!=version)break;version=step.To;}
            if(version==state.Revision)return new(Id,sequence,version,agents,changes);
        }
        return new(Id,sequence,state.Revision,agents,[],state);
    }
}
