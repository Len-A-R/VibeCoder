using VibeCoder.Runtime;

namespace VibeCoder;

internal sealed partial class AnswerMapPane
{
    // Only desktop documents backed by the local project can publish a presentation.
    internal string PresentationFolder {get;set;}="";
    internal bool PresentationFiles {get;set;}
}

internal sealed partial class MapPitch
{
    // DesktopRelay and both GUI hosts dispatch on their UI thread. The project directory
    // resolves the folder from the granted project before any presentation lookup.
    static readonly List<MapPitch> broadcasts=[];
    readonly Guid sessionId=Guid.NewGuid();
    readonly string folder;
    readonly bool needsFiles;

    internal static Reply Remote(string project,Request request,bool observer)
    {
        if(observer||request.Rights is not {Mode:1 or 2} rights)
            return new(Error:"Для пульта нужно право управления.");
        if(request.Pitch is not {} command||string.IsNullOrEmpty(project))
            return new(Error:"Укажите команду пульта.");
        bool Match(MapPitch pitch)=>!pitch.ended&&(!pitch.needsFiles||rights.Files)&&
            string.Equals(pitch.folder,project,OperatingSystem.IsWindows()?StringComparison.OrdinalIgnoreCase:StringComparison.Ordinal);
        var live=broadcasts.LastOrDefault(p=>Match(p)&&(command.Session==Guid.Empty||p.sessionId==command.Session));
        if(live==null)return new(Error:"В выбранном проекте нет доступного показа.");
        if(command.Action!="status"&&command.Session!=live.sessionId)return new(Error:"Обновите подключение пульта.");
        switch(command.Action)
        {
            case "status":break;
            case "next":live.Move(1);break;
            case "previous":live.Move(-1);break;
            case "pause":if(!live.Paused)live.TogglePause();break;
            case "resume":if(live.Paused)live.TogglePause();break;
            case "go" when (uint)command.Step<live.Steps.Count:live.Go(command.Step);break;
            case "finish":live.Exit();return new();
            default:return new(Error:"Недоступная команда или шаг презентации.");
        }
        // Never forward the map, the presenter's notes or the local project path.
        var titles=command.Session==Guid.Empty?live.Steps.Select(s=>s.Caption(live.display).Short(72)).ToArray():null;
        return new(Pitch:new(live.sessionId,live.Index,live.Steps.Count,live.Paused,titles));
    }
}
