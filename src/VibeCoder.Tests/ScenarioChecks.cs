using System.Text.Json;
using VibeCoder;

internal static class ScenarioChecks
{
    internal static void Run(Action<bool,string> check)
    {
        var map=new AnswerMap("# План\n## Сервер\n## Клиент",DateTime.UnixEpoch,"Codex");
        var state=JsonSerializer.Deserialize<MapState>("{}")!;
        check(state.Scenarios.Items.IsEmpty,"older maps open without scenarios");
        state=map.Apply(state,new("child",1));
        state=map.Apply(state,new("child",2));
        int a=3,b=4;
        var cue=new MapCue(Guid.NewGuid(),Guid.NewGuid(),"Введение",Mode:MapDelivery.Branch,Camera:new(10,20,1.25f),
            Transition:MapTransition.Smooth,Notes:"Переключить экран",Seconds:7);
        var next=new MapCue(Guid.NewGuid(),Guid.NewGuid(),Enabled:false);
        var one=new MapScenario(Guid.NewGuid(),"Обзор",[cue,next]);
        var two=new MapScenario(Guid.NewGuid(),"Подробно",[next,cue]);
        var shows=new MapScenarios(MapScenarios.Empty.Targets.Add(cue.Target,b).Add(next.Target,a),[one,two]);
        var request=new MapEdit("scenarios",Expected:state.Revision,Scenarios:shows);
        var saved=map.Apply(state,JsonSerializer.Deserialize<MapEdit>(JsonSerializer.Serialize(request))!);
        check(state.Scenarios.Items.IsEmpty&&saved.Scenarios.Items[0].Steps[0]==cue,"edit round trip and immutable snapshot");
        var moved=map.Apply(saved,new("reparent",b,1));
        moved=map.Apply(moved,new("style",b,Style:new("Новая тема")));
        check(map.Edited(moved).Nodes[moved.Scenarios.Resolve(cue)] is {Title:"Новая тема",Parent:1},"rename and move keep the same target");
        var compact=map.Apply(moved,new("delete",a));
        check(compact.Scenarios.Resolve(cue)==a&&compact.Scenarios.Resolve(next)==-1,"deleted and renumbered topics remain distinct");
        var doc=MapDocument.Capture(map,compact);
        var file=MapFiles.Load(MapFiles.Native(doc,_=>[]),"vmap",out _);
        var entries=file.State.Scenarios;
        check(entries.Items.Length==2&&entries.Items[1].Steps.SequenceEqual(new[]{next,cue})&&
            file.Root().Edited(file.State).Nodes[entries.Resolve(cue)].Title=="Новая тема","vmap preserves order, references, notes and framing");
        var undone=map.Apply(compact,new("restore",Snapshot:moved,Expected:compact.Revision));
        check(undone.Scenarios.Resolve(next)==a&&undone.Scenarios.Resolve(cue)==b,"version restoration recovers deleted target");
        void Reject(MapEdit edit,string name)
        {
            try{map.Apply(saved,edit);check(false,name);}
            catch(IOException){check(true,name);}
        }
        Reject(request,"stale edits rejected");
        Reject(new("scenarios",Scenarios:shows with{Items=[one with{Steps=[cue,cue]}]}),"duplicate step id rejected");
        Reject(new("scenarios",Scenarios:shows with{Items=[one with{Steps=[cue with{Camera=new(0,0,float.NaN)}]}]}),"invalid camera rejected");
    }
}
