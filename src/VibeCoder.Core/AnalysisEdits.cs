using System.Text.Json.Serialization;

namespace VibeCoder;

public sealed partial class AnswerMap
{
    public bool IsResearch {get;}
    // One stable journal per dialogue, independent of the current level of detail.
    internal AnswerMap(string run)
    {
        IsResearch=true;Sources=[];Source="";Key=KeyFor(DateTime.UnixEpoch,"analysis/"+run);
    }
}

public sealed record AnalysisEdits(string[] Keys,MapState State,MapLink[] Removed);

public sealed partial class PageState
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public AnalysisEdits? ResearchEdits {get;set;}

    // The full editor keeps the sequence it opened. New events can arrive while a
    // user is typing. Apply their edit to that exact prefix, never to recycled IDs.
    public MapState EditAnalysis(int through,MapEdit edit)
    {
        if(ReadOnlyHistory||Research==null||through<1||through>Research.Length)
            throw new IOException("История анализа недоступна.");
        lock(analysisGate)
        {
            if(edit.Expected!=(ResearchEdits?.State.Revision??0))
                throw new IOException("Карта изменена в другом окне. Откройте редактор заново.");
            var frame=new AnalysisFrame(AnalysisMode.Detailed,Research[..through]);
            var original=new AnalysisGraph(frame,-1,AnalysisMode.Detailed);
            var visible=ResearchEdits==null?original:new AnalysisGraph(frame with{Edits=ResearchEdits},-1,AnalysisMode.Detailed);
            var next=visible.Map.Apply(visible.State,edit);
            ResearchEdits=original.Capture(next);
            AnalysisChanged();
            return next;
        }
    }
    readonly object analysisGate=new();
}

public sealed partial class AnalysisGraph
{
    // Keep only user changes to generated content. Untouched titles and statuses
    // must keep following the agent, even after a manual layout or colour change.
    internal AnalysisEdits Capture(MapState current)
    {
        var edits=current.Copy();
        foreach(var (id,style) in State.Styles)
        {
            if(!edits.Styles.TryGetValue(id,out var updated))continue;
            if(updated==style){edits.Styles.Remove(id);continue;}
            if(updated.Details is {} details&&details.Tag==style.Details?.Tag)
                edits.Styles[id]=updated with{Details=details with{Tag=""}};
        }
        var removed=State.Links.Except(current.Links).ToArray();
        edits.Links.RemoveAll(State.Links.Contains);
        return new(Nodes.Select(n=>n.Id).ToArray(),edits,removed);
    }

    void Restore(AnalysisEdits changes)
    {
        var state=changes.State;
        State.Design=state.Design;State.Revision=state.Revision;State.Arrangement=state.Arrangement;
        State.HideLinks=state.HideLinks;
        int? Translate(int i)=>Index.TryGetValue(changes.Keys[i],out int id)?id:null;
        foreach(var link in changes.Removed)
            if(Translate(link.From) is int from&&Translate(link.To) is int to)
                State.Links.RemoveAll(l=>l.From==from&&l.To==to);
        var fresh=new Dictionary<int,MapStyle>(State.Styles);
        State.Import(state,changes.Keys.Length,Nodes.Count,Translate);
        foreach(var (id,style) in fresh)
            if(State.Styles[id].Details is {Tag:""} details)
                State.Styles[id]=State.Styles[id] with{Details=details with{Tag=style.Details!.Tag}};
        // Manual topics have no chat message. Keep them selectable without
        // presenting them as agent evidence or sending them to another chat.
        for(int i=0;i<State.Parents.Count;i++)
        {
            int id=Nodes.Count;
            var key="manual/"+State.Identity(id);
            Nodes.Add(new(key,"","manual",State.Styles[id].Title,default));
            Index[key]=id;
        }
    }
}
