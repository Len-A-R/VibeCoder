using System.Collections.Immutable;

namespace VibeCoder;

// The centre is relative to the topic, in world units. Moving the branch also moves its saved framing.
public sealed record MapShot(float X,float Y,float Zoom);
public enum MapDelivery { Map, Branch, Slide }
public enum MapTransition { Default, Instant, Smooth }
public sealed record MapCue(Guid Id,Guid Target,string Title="",bool Enabled=true,MapDelivery Mode=MapDelivery.Map,
    MapShot? Camera=null,MapTransition Transition=MapTransition.Default,string Notes="",int Seconds=0);
public sealed record MapScenario(Guid Id,string Name,ImmutableArray<MapCue> Steps);

// Stable local references travel with .vmap, independently of project binding anchors.
// A removed topic loses its entry, not its steps. An index reused by another topic cannot revive it.
public sealed record MapScenarios(ImmutableDictionary<Guid,int> Targets,ImmutableArray<MapScenario> Items)
{
    public static MapScenarios Empty {get;}=new(ImmutableDictionary<Guid,int>.Empty,[]);
    public int Resolve(MapCue cue)=>Targets.GetValueOrDefault(cue.Target,-1);
    public MapScenarios Prune()
    {
        var used=Items.SelectMany(s=>s.Steps).Select(c=>c.Target).ToHashSet();
        return this with{Targets=Targets.RemoveRange(Targets.Keys.Where(k=>!used.Contains(k)))};
    }
    internal MapScenarios Import(MapScenarios source,IReadOnlyDictionary<int,int> ids)
    {
        if(source.Items.IsEmpty)return this;
        var targets=Targets.ToBuilder();
        var items=Items.ToBuilder();
        var existing=Items.Select(s=>s.Id).ToHashSet();
        var keys=new Dictionary<Guid,Guid>();
        foreach(var (key,old) in source.Targets)
        {
            if(!ids.TryGetValue(old,out var node))continue;
            var mapped=targets.ContainsKey(key)&&targets[key]!=node?Guid.NewGuid():key;
            targets[mapped]=node;keys[key]=mapped;
        }
        foreach(var scenario in source.Items)
        {
            if(!existing.Add(scenario.Id))continue;
            items.Add(scenario with{Steps=[..scenario.Steps.Select(step=>
                keys.TryGetValue(step.Target,out var key)?step with{Target=key}:step)]});
        }
        return new(targets.ToImmutable(),items.ToImmutable());
    }

    internal static void Validate(MapScenarios? value,int count)
    {
        static void Require(bool ok)
        {
            if(!ok)throw new IOException("Проверьте сценарии презентации и параметры шагов.");
        }
        if(value?.Targets==null||value.Items.IsDefault)throw new IOException("Повреждены сценарии карты.");
        Require(value.Targets.Count<=count&&value.Targets.All(p=>p.Key!=Guid.Empty&&(uint)p.Value<count));
        var ids=new HashSet<Guid>();
        int total=0,text=0;
        foreach(var scenario in value.Items)
        {
            if(scenario==null||scenario.Steps.IsDefault||string.IsNullOrWhiteSpace(scenario.Name))
                throw new IOException("Введите название сценария.");
            Require(scenario.Id!=Guid.Empty&&ids.Add(scenario.Id)&&scenario.Name.Length<=100&&!scenario.Name.Any(char.IsControl));
            var steps=new HashSet<Guid>();
            foreach(var step in scenario.Steps)
            {
                if(step==null||step.Notes==null||step.Title==null)throw new IOException("Шаг презентации повреждён.");
                Require(++total<=AnswerMap.Limit*4&&step.Id!=Guid.Empty&&steps.Add(step.Id)&&step.Target!=Guid.Empty&&
                    step.Title.Length<=240&&!step.Title.Any(char.IsControl)&&step.Notes.Length<=4000&&
                    Enum.IsDefined(step.Mode)&&Enum.IsDefined(step.Transition)&&step.Seconds is >=0 and <=3600);
                if(step.Camera is {} camera)Require(camera.Zoom is >=.0001f and <=4&&Math.Abs(camera.X)<=1e8&&Math.Abs(camera.Y)<=1e8);
                text+=step.Title.Length+step.Notes.Length;
            }
        }
        Require(text<=500000);
    }
}

public sealed partial class MapState
{
    public MapScenarios Scenarios {get;set;}=MapScenarios.Empty;
}
