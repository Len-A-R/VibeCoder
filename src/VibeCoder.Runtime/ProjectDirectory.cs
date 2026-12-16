namespace VibeCoder.Runtime;

// A client can name only projects currently owned by this application session.
// The selection is part of every request, never shared between devices.
public sealed class ProjectDirectory(Func<string[]> opened,Func<string> active,
    Func<string,Request,bool,CancellationToken,Task<Reply>> dispatch) : IProjectEndpoint
{
    static readonly StringComparer comparer=OperatingSystem.IsWindows()?StringComparer.OrdinalIgnoreCase:StringComparer.Ordinal;
    readonly Dictionary<string,string> ids=new(comparer);
    public void Forget(string folder)=>ids.Remove(folder);
    public async Task<Reply> Execute(Request request,bool observer,CancellationToken cancel)
    {
        if(observer&&!Protocol.ReadAction(request.Action))return new(Error:"Доступно только чтение.");
        var paths=opened().Where(p=>!string.IsNullOrEmpty(p)).Distinct(comparer).ToArray();
        foreach(var old in ids.Keys.Except(paths,comparer).ToArray())ids.Remove(old);
        foreach(var path in paths)if(!ids.ContainsKey(path))ids.Add(path,Guid.NewGuid().ToString("N"));
        string Name(string path)
        {
            string name=Path.GetFileName(path);
            if(name=="")return path;
            var duplicates=paths.Where(p=>comparer.Equals(Path.GetFileName(p),name)).ToList();
            return duplicates.Count<2?name:name+" · "+Path.GetFileName(Path.GetDirectoryName(path))+" · "+(duplicates.IndexOf(path)+1);
        }
        var choices=paths.Select(p=>new ProjectChoice(ids[p],Name(p))).ToArray();
        var folder=paths.FirstOrDefault(path=>ids[path]==request.ProjectId);
        if(request.ProjectId==""&&request.Action=="list")
            folder=paths.FirstOrDefault(path=>comparer.Equals(path,active()))??paths.FirstOrDefault();
        if(folder==null)
        {
            if(request.Action=="list"&&paths.Length==0)
                return new(State:new("Нет открытых проектов","empty",[],[],[],false,false,true,true),Projects:[]);
            return new(Error:"Проект закрыт на компьютере.",Projects:choices);
        }
        var key=ids[folder];
        var reply=await dispatch(folder,request,observer,cancel);
        if(!ids.TryGetValue(folder,out var current)||current!=key)return new(Error:"Проект уже закрыт.");
        if(request.Action!="list")return reply;
        if(reply.State is {} state)reply=reply with {State=state with {Project=Name(folder)}};
        return reply with {ProjectId=key,Projects=choices};
    }
}
