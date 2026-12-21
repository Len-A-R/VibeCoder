using System.Text.Json;
using System.Text.Json.Nodes;

namespace VibeCoder.Runtime;

// Bound to the workspace that opened this map. The model never supplies the roots.
public sealed class MapProjectReader(IWorkspace service,string[] folders)
{
    readonly string[] roots=[..folders];
    public bool Full=>roots.Length==0;
    async Task<Reply> Call(Request request,CancellationToken cancel)
    {
        var result=await service.Call(request,cancel);
        if(result.Error!="")throw new IOException(result.Error.Short(220));
        return result;
    }

    async Task<Reply> File(MapFileQuery query,CancellationToken cancel)=>
        await Call(new("map-files",SourceQuery:query),cancel);

    public async Task<JsonNode> Describe(CancellationToken cancel)
    {
        var reply=await File(new("info",roots),cancel);
        if(reply.Live=="")throw new IOException("Обновите VibeCoder на компьютере для чтения исходников.");
        return JsonNode.Parse(reply.Live)!;
    }
    internal async Task<string> Canonical(string target,CancellationToken cancel)=>
        (await File(new("bind",roots,target),cancel)).Id;

    internal async Task<object> Read(string tool,JsonObject args,CancellationToken cancel)
    {
        if(tool=="map_project_issue")
        {
            var issue=(await Call(new("link-jira-issue",Link:new(Key:args.Str("key"))),cancel)).Link?.Issue;
            if(issue==null||issue.Missing)throw new IOException("Задача Jira недоступна.");
            return new{issue.Key,title=MapMaterial.Clean(issue.Title).Short(500),issue.Status,issue.Type,issue.Priority,issue.Updated};
        }
        if(tool is "map_project_repos" or "map_project_history")
        {
            if(!Full)throw new IOException("История Git доступна только в режиме чтения проекта.");
            var repos=(await Call(new("link-repos"),cancel)).Link?.Repos??[];
            if(tool=="map_project_repos")return repos.Where(r=>MapMaterial.SafePath(r.Id)).Take(80).Select(r=>new{r.Id,r.Name,r.Branch});
            var repo=args.Str("repo");
            if(!repos.Any(r=>r.Id==repo)||!MapMaterial.SafePath(repo))throw new IOException("Выберите репозиторий из map_project_repos.");
            var list=await Call(new("link-commits",Link:new(Repo:repo,Text:args.Str("query"))),cancel);
            return (list.Revisions??[]).Take(40).Select(c=>new{hash=c.Full,c.At,subject=MapMaterial.Clean(c.Subject).Short(180)});
        }
        int Number(string name)=>args[name]?.GetValue<int>()??0;
        var reply=await File(new(tool["map_project_".Length..],roots,args.Str("path"),args.Str("query"),Number("first"),Number("last"),Number("offset")),cancel);
        return JsonNode.Parse(reply.Live)??throw new IOException("Нет ответа от компьютера проекта.");
    }
}
