using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace VibeCoder;

public sealed record JiraTreeItem(string Key,string Parent,string Title,string Status,string Category,
    int? Percent,bool Estimated,int Closed,int Children);
public sealed record JiraTreeLink(string From,string To,string Label);
public sealed record JiraTree(JiraTreeItem[] Items,JiraTreeLink[] Links,int External)
{
    public static string? Reference(string text)
    {
        var trimmed=text.Trim();
        if(Jira.IssueKey(trimmed))return trimmed.ToUpperInvariant();
        var url=Regex.Match(trimmed,@"https?://[^\s<>""()]+?/browse/[A-Za-z][A-Za-z0-9_]*-\d+\b",RegexOptions.IgnoreCase);
        if(url.Success)return url.Value;
        var key=Regex.Match(trimmed,@"\b[A-Z][A-Z0-9_]*-\d+\b");
        return key.Success?key.Value:null;
    }

    // Only the user's new request can select this path. Never inspect a model response or chat history.
    public static string? Requested(string prompt)
    {
        if(!Regex.IsMatch(prompt,@"\b(эпик\w*|epic|jira)\b",RegexOptions.IgnoreCase)||
            !Regex.IsMatch(prompt,@"дерев|иерарх|карт[уыа]|tree|mindmap",RegexOptions.IgnoreCase)||
            !Regex.IsMatch(prompt,@"постро|созда|собер|обнови|покаж|build|create|refresh",RegexOptions.IgnoreCase))return null;
        // An ambiguous comparison of multiple tickets belongs in the regular assistant.
        if(Regex.Matches(prompt,@"\b[A-Z][A-Z0-9_]*-\d+\b",RegexOptions.IgnoreCase)
            .Select(m=>m.Value).Distinct(StringComparer.OrdinalIgnoreCase).Take(2).Count()>1)return null;
        return Reference(prompt);
    }
}

public static partial class Jira
{
    static readonly string[] TreeFields=["summary","issuetype","status","parent","subtasks","issuelinks","progress","aggregateprogress","timetracking"];
    static string TreeKey(string reference,Uri site)
    {
        if(IssueKey(reference))return reference.ToUpperInvariant();
        if(Uri.TryCreate(reference,UriKind.Absolute,out var uri)&&uri.UserInfo==""&&
            new Uri(site,"browse/").IsBaseOf(uri)&&IssueKey(uri.Segments.Last()))return uri.Segments.Last().ToUpperInvariant();
        throw new IOException("Укажите ключ задачи или ссылку на задачу в настроенной Jira.");
    }
    public static async Task<JiraTree> ReadTree(Preferences settings,string reference,CancellationToken cancel)
    {
        using var http=Open(settings);
        return await ReadTree(http,reference,cancel);
    }

    internal static async Task<JiraTree> ReadTree(HttpClient http,string reference,CancellationToken cancel)
    {
        var key=TreeKey(reference,http.BaseAddress!);
        string fields=string.Join(",",TreeFields);
        using var rootResult=await http.GetAsync($"rest/api/2/issue/{key}?fields={fields}",cancel);
        await Accept(rootResult,cancel);
        var root=await rootResult.Content.ReadFromJsonAsync<JsonObject>(cancel)??throw new IOException("Jira не вернула задачу.");
        var issues=new Dictionary<string,(string Parent,JsonNode Fields)>(StringComparer.OrdinalIgnoreCase);
        var pending=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        void Add(JsonNode issue,string parent)
        {
            string id=issue.Str("key");
            if(!IssueKey(id)||issue["fields"] is not JsonObject data||data.Str("summary")==""||data["status"].Str("name")=="")
                throw new IOException("Jira вернула неполную карточку задачи.");
            if(issues.ContainsKey(id))return;
            if(issues.Count>=AnswerMap.Limit)throw new IOException("Дерево превышает лимит карты в 2 000 узлов.");
            issues.Add(id,(parent,data));
            foreach(var sub in data.Items("subtasks"))
            {
                string child=sub.Str("key");
                if(!IssueKey(child))throw new IOException("У подзадачи отсутствует ключ.");
                if(!issues.ContainsKey(child))pending[child]=id;
            }
        }
        Add(root,"");key=root.Str("key");
        async Task Pages(string? jql,Action<JsonNode> accept)
        {
            int start=0;
            while(true)
            {
                using var result=jql==null?
                    await http.GetAsync($"rest/agile/1.0/epic/{key}/issue?startAt={start}&maxResults=100&fields={fields}",cancel):
                    await http.PostAsJsonAsync("rest/api/2/search",new{jql,startAt=start,maxResults=100,fields=TreeFields},cancel);
                if(jql==null&&start==0&&result.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.BadRequest)
                {
                    using var meta=await http.GetAsync("rest/api/2/field",cancel);
                    await Accept(meta,cancel);
                    var list=await meta.Content.ReadFromJsonAsync<JsonArray>(cancel);
                    string field=list?.FirstOrDefault(f=>f?["schema"].Str("custom").EndsWith(":gh-epic-link")==true).Str("id")??"";
                    if(!field.StartsWith("customfield_")||!int.TryParse(field[12..],out int number)||number<=0)
                        throw new IOException("Jira не предоставила поле Epic Link.");
                    jql=$"cf[{number}] = {key} ORDER BY key";continue;
                }
                await Accept(result,cancel);
                var page=await result.Content.ReadFromJsonAsync<JsonObject>(cancel);
                if(page?["issues"] is not JsonArray rows||page["startAt"]?.GetValue<int>() is int offset&&offset!=start)
                    throw new IOException("Нарушена последовательность страниц Jira.");
                foreach(var row in rows)accept(row??throw new IOException("Не удалось прочитать задачу Jira."));
                start+=rows.Count;
                if(page["total"]?.GetValue<int>() is int total?start>=total:page["isLast"]?.GetValue<bool>()==true)break;
                if(rows.Count==0||start>AnswerMap.Limit)throw new IOException("Jira не вернула все страницы дерева.");
            }
        }
        string type=root["fields"]!["issuetype"].Str("name");
        if(type.Equals("Epic",StringComparison.OrdinalIgnoreCase)||type.Equals("Эпик",StringComparison.OrdinalIgnoreCase)||
            root["fields"]!["issuetype"]?["hierarchyLevel"]?.GetValue<int>()==1)
            await Pages(null,i=>Add(i,key));
        while(pending.Count>0)
        {
            var batch=pending.Keys.Take(60).ToArray();
            await Pages("key in ("+string.Join(",",batch)+")",i=>{
                if(pending.TryGetValue(i.Str("key"),out var parent))Add(i,parent);
            });
            foreach(var child in batch)
            {
                if(!issues.ContainsKey(child))throw new IOException($"Jira не вернула подзадачу {child}. Проверьте права на чтение.");
                pending.Remove(child);
            }
        }
        var children=issues.Keys.ToDictionary(k=>k,_=>new List<string>());
        var links=new HashSet<JiraTreeLink>();
        int external=0;
        foreach(var (id,(parent,f)) in issues)
        {
            string actual=f["parent"].Str("key");
            if(parent!="")children[issues.ContainsKey(actual)?actual:parent].Add(id);
            foreach(var edge in f.Items("issuelinks"))
            {
                bool outward=edge?["outwardIssue"]!=null;
                string other=edge?[outward?"outwardIssue":"inwardIssue"].Str("key")??"";
                if(!issues.ContainsKey(other)){external++;continue;}
                if(id==other)continue;
                string label=edge!["type"].Str("outward");
                if(label=="")label=edge["type"].Str("name");
                links.Add(new(outward?id:other,outward?other:id,label));
            }
        }
        var items=new List<JiraTreeItem>();
        void Visit(string id,int depth)
        {
            if(depth>64)throw new IOException("Слишком глубокая иерархия задач.");
            var (_,f)=issues[id];
            string status=f["status"].Str("name"),category=f["status"]!["statusCategory"].Str("key");
            var sub=children[id];
            int pos=items.Count;items.Add(null!);
            var direct=new List<JiraTreeItem>();
            foreach(string child in sub.Order(StringComparer.Ordinal))
            {
                int index=items.Count;Visit(child,depth+1);direct.Add(items[index]);
            }
            int? percent=Reported(f["aggregateprogress"])??Reported(f["progress"]);
            bool estimated=percent==null;
            percent??=category=="done"?100:direct.Count>0&&direct.All(i=>i.Percent!=null)?
                (int)Math.Round(direct.Average(i=>i.Percent!.Value),MidpointRounding.AwayFromZero):Estimate(status,category);
            items[pos]=new(id,id==key?"":issues.ContainsKey(f["parent"].Str("key"))?f["parent"].Str("key"):issues[id].Parent,
                f.Str("summary"),status,category,percent,estimated&&percent!=null,direct.Count(i=>i.Category=="done"),sub.Count);
        }
        Visit(key,0);
        if(items.Count!=issues.Count)throw new IOException("В Jira найдена циклическая иерархия задач.");
        return new([..items],[..links],external);
    }
    static int? Reported(JsonNode? value)
    {
        if(value?["percent"] is JsonValue p&&p.TryGetValue<double>(out var pct)&&pct is >=0 and <=100)return (int)Math.Round(pct);
        if(value?["total"] is JsonValue t&&t.TryGetValue<double>(out var total)&&total>0&&
            value["progress"] is JsonValue v&&v.TryGetValue<double>(out var time)&&time>=0)
            return (int)Math.Round(Math.Min(100,100*time/total),MidpointRounding.AwayFromZero);
        return null;
    }
    static int? Estimate(string status,string category)
    {
        var name=status.Trim().ToLowerInvariant();
        if(name is "waiting for qa" or "ready for qa" or "in qa" or "testing" or "тестирование" or "ожидает тестирования" or "ожидание qa")return 80;
        if(name is "in development" or "in progress" or "в разработке" or "разработка" or "в работе")return 50;
        if(category=="new"||name is "waiting for development" or "pending for return to backlog" or "ожидание" or "ожидание разработки")return 0;
        return null;
    }
}
