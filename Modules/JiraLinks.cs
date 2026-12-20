using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace VibeCoder;

// The compact view of an issue that a map binding shows. Fetched is the time of the last answer from Jira.
public sealed record IssueLink(string Key,string Title,string Status,string Category,string Assignee,string Priority,
    string[] Versions,string Updated,DateTime Fetched,string Type="",string Project="",bool Missing=false);
public sealed record JiraChoice(string Id,string Name,string Detail="");
// Kind is string, text, number, date, datetime, option, options, cascade, user, users, group, groups, labels, issue or json.
// A json field takes the value exactly as the Jira REST API expects it, so no required field blocks the form.
public sealed record JiraField(string Id,string Name,string Kind,bool Required,JiraChoice[]? Options=null);
public sealed record JiraValue(string Id,string Kind,string Value);
public sealed record JiraForm(JiraChoice[] Projects,JiraChoice[] Types,JiraChoice[] Priorities,JiraChoice[] Versions,JiraField[] Fields,
    string Project,string Type,string[] Screen);
public sealed record JiraMove(string Id,string Name,string Status,string Category,JiraField[] Fields);
public sealed record JiraDraft(string Project,string Type,string Summary,string Description="",string Priority="",string Assignee="",
    string[]? Versions=null,JiraValue[]? Fields=null);

// Jira answered and refused. Unlike a broken connection, the request certainly had no effect.
public sealed class JiraRejected(string message):IOException(message);

public static partial class Jira
{
    // Tests and the self-check substitute the connection. Nothing else may set it.
    internal static Func<Preferences,HttpClient>? Connect;
    internal static HttpClient Open(Preferences prefs)=>Connect?.Invoke(prefs)??Client(prefs);

    static readonly string[] LinkFields=["summary","status","assignee","priority","updated","project","issuetype","fixVersions"];
    public static bool IssueKey(string? key)
    {
        if(key is not {Length:>=3 and <=100})return false;
        int dash=key.LastIndexOf('-');
        return dash>0&&dash<key.Length-1&&char.IsAsciiLetter(key[0])&&key.AsSpan(0,dash).IndexOfAnyExcept(Letters)<0&&
            key.AsSpan(dash+1).IndexOfAnyExceptInRange('0','9')<0;
    }
    static readonly System.Buffers.SearchValues<char> Letters=System.Buffers.SearchValues.Create(
        "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789_");
    static string Quote(string text)=>"\""+text.Replace("\\","\\\\").Replace("\"","\\\"")+"\"";

    static IssueLink Link(JsonNode? item)
    {
        var f=item?["fields"];
        return new(item.Str("key"),f.Str("summary"),Name(f?["status"]),f?["status"]?["statusCategory"].Str("key")??"",
            Person(f?["assignee"]),Name(f?["priority"]),f==null?[]:VersionNames(f,"fixVersions"),f.Str("updated"),DateTime.UtcNow,
            Name(f?["issuetype"]),f?["project"].Str("key")??"");
    }

    static async Task<string> Explain(HttpResponseMessage r,CancellationToken cancel)
    {
        string fallback=(int)r.StatusCode switch
        {
            401 or 403=>"Нет доступа. Проверьте авторизацию и права в Jira.",
            404=>"В Jira запись отсутствует или недоступна.",
            _=>"Jira вернула HTTP "+(int)r.StatusCode+"."
        };
        try
        {
            if(r.Content.Headers.ContentType?.MediaType!="application/json")return fallback;
            var body=await r.Content.ReadFromJsonAsync<JsonNode>(cancel);
            var parts=body.Items("errorMessages").Select(x=>x?.ToString()??"").ToList();
            if(body?["errors"] is JsonObject errors)parts.AddRange(errors.Select(e=>e.Key+": "+e.Value));
            parts.RemoveAll(string.IsNullOrWhiteSpace);
            return parts.Count==0?fallback:string.Join(" ",parts).Short(300);
        }
        catch(Exception ex) when(ex is System.Text.Json.JsonException or IOException or HttpRequestException){return fallback;}
    }
    // A reply below 500 proves that Jira processed and refused the request.
    static async Task Accept(HttpResponseMessage r,CancellationToken cancel)
    {
        if(r.IsSuccessStatusCode)return;
        string text=await Explain(r,cancel);
        if((int)r.StatusCode<500)throw new JiraRejected(text);
        throw new HttpRequestException(text);
    }

    static async Task<List<JsonNode>> Query(HttpClient http,string jql,int limit,CancellationToken cancel)
    {
        var rows=new List<JsonNode>();
        while(rows.Count<limit)
        {
            using var r=await http.PostAsJsonAsync("rest/api/2/search",new
            {
                jql,startAt=rows.Count,maxResults=Math.Min(100,limit-rows.Count),fields=LinkFields,validateQuery=false
            },cancel);
            await Accept(r,cancel);
            var page=await r.Content.ReadFromJsonAsync<JsonObject>(cancel);
            var issues=page.Items("issues");
            rows.AddRange(issues.OfType<JsonNode>());
            if(issues.Count==0||rows.Count>=(page?["total"]?.GetValue<int>()??0))break;
        }
        return rows;
    }

    // One search request refreshes up to a hundred bound issues.
    internal static async Task<IssueLink[]> Links(HttpClient http,IEnumerable<string> keys,CancellationToken cancel)
    {
        var wanted=keys.Where(IssueKey).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var found=new Dictionary<string,IssueLink>(StringComparer.OrdinalIgnoreCase);
        foreach(var chunk in wanted.Chunk(100))
        {
            List<JsonNode> rows;
            try{rows=await Query(http,"key in ("+string.Join(',',chunk.Select(Quote))+")",chunk.Length,cancel);}
            catch(JiraRejected) when(chunk.Length>1)
            {
                // Older servers reject the whole list when one key no longer exists.
                rows=[];
                foreach(string key in chunk)
                    try{rows.AddRange(await Query(http,"key = "+Quote(key),1,cancel));}
                    catch(JiraRejected){}
            }
            catch(JiraRejected){rows=[];}
            foreach(var row in rows)
            {
                var link=Link(row);
                if(link.Key!="")found[link.Key]=link;
            }
        }
        return wanted.Select(k=>found.GetValueOrDefault(k)??new(k,"","","","","",[],"",DateTime.UtcNow,Missing:true)).ToArray();
    }

    internal static async Task<IssueLink[]> Find(HttpClient http,string text,string filter,CancellationToken cancel)
    {
        text=text.Trim();
        int order=filter.LastIndexOf("order by",StringComparison.OrdinalIgnoreCase);
        string scope=(order<0?filter:filter[..order]).Trim();
        var parts=new List<string>();
        if(scope!="")parts.Add("("+scope+")");
        if(IssueKey(text))parts.Add("(key = "+Quote(text.ToUpperInvariant())+" OR summary ~ "+Quote(text)+")");
        else if(text!="")parts.Add("(summary ~ "+Quote(text)+" OR text ~ "+Quote(text)+")");
        var rows=await Query(http,string.Join(" AND ",parts)+" ORDER BY updated DESC",40,cancel);
        return rows.Select(Link).Where(l=>l.Key!="").ToArray();
    }

    static JiraChoice Choice(JsonNode? item)=>new(item.Str("id") is {Length:>0} id?id:item.Str("key"),
        item.Str("name") is {Length:>0} name?name:item.Str("value"),item.Str("description").Short(120));
    static JiraField Field(string id,JsonNode? meta)
    {
        var schema=meta?["schema"];
        string type=schema.Str("type"),items=schema.Str("items"),custom=schema.Str("custom");
        var allowed=meta.Items("allowedValues").Select(Choice).Where(c=>c.Id!="").ToArray();
        string kind=type switch
        {
            _ when custom.EndsWith(":gh-sprint")=>"number",
            _ when custom.EndsWith(":gh-epic-link")=>"issue",
            "option-with-child" when allowed.Length>0=>"cascade",
            "string" when custom.EndsWith(":textarea")||id is "description" or "environment"=>"text",
            "string"=>"string",
            "number"=>"number",
            "date"=>"date",
            "datetime"=>"datetime",
            "user"=>"user",
            "group"=>"group",
            "array" when items=="group"=>"groups",
            "array" when items=="string"=>"labels",
            "array" when items=="user"=>"users",
            "array" when allowed.Length>0=>"options",
            _ when allowed.Length>0=>"option",
            _=>"json"
        };
        // A cascading list offers each parent and each parent with a child. The id carries both: "parent/child".
        if(kind=="cascade")allowed=meta.Items("allowedValues").SelectMany(p=>{
            var parent=Choice(p);
            return new[]{parent}.Concat(p.Items("children").Select(Choice).Where(c=>c.Id!="")
                .Select(c=>new JiraChoice(parent.Id+"/"+c.Id,parent.Name+" › "+c.Name)));
        }).Where(c=>c.Id!="").ToArray();
        return new(id,meta.Str("name") is {Length:>0} name?name:id,kind,meta?["required"]?.GetValue<bool>()==true,allowed.Length==0?null:allowed);
    }
    static readonly HashSet<string> Standard=["project","issuetype","summary","description","priority","assignee","fixVersions","reporter"];
    static JiraField[] Required(IEnumerable<(string Id,JsonNode? Meta)> fields,bool creating=true)=>fields
        .Where(f=>!(creating&&Standard.Contains(f.Id))&&f.Meta?["required"]?.GetValue<bool>()==true&&f.Meta?["hasDefaultValue"]?.GetValue<bool>()!=true)
        .Select(f=>Field(f.Id,f.Meta)).ToArray();

    // Jira 8.4 and later expose create metadata per project and issue type. Earlier servers return one expanded document.
    internal static async Task<JiraForm> Form(HttpClient http,string project,string type,CancellationToken cancel)
    {
        var projects=(await Get(http,"rest/api/2/project",cancel)).AsArray().Select(p=>new JiraChoice(p.Str("key"),p.Str("name")))
            .Where(p=>p.Id!="").OrderBy(p=>p.Id,StringComparer.OrdinalIgnoreCase).ToArray();
        if(project==""||!projects.Any(p=>p.Id==project))return new(projects,[],[],[],[],"","",[]);
        string root="rest/api/2/issue/createmeta";
        JiraChoice[] types;
        (string Id,JsonNode? Meta)[] fields=[];
        JsonNode? legacy=null;
        try
        {
            var list=await Get(http,root+"/"+Uri.EscapeDataString(project)+"/issuetypes?maxResults=200",cancel);
            types=list.Items("values").Where(t=>t?["subtask"]?.GetValue<bool>()!=true).Select(Choice).ToArray();
        }
        catch(HttpRequestException)
        {
            var all=await Get(http,root+"?projectKeys="+Uri.EscapeDataString(project)+"&expand=projects.issuetypes.fields",cancel);
            legacy=all.Items("projects").FirstOrDefault();
            types=legacy.Items("issuetypes").Where(t=>t?["subtask"]?.GetValue<bool>()!=true).Select(Choice).ToArray();
        }
        if(types.Length==0)throw new IOException("В проекте "+project+" нет типов задач, доступных для создания.");
        if(!types.Any(t=>t.Id==type))type=types[0].Id;
        if(legacy!=null)
        {
            var meta=legacy.Items("issuetypes").FirstOrDefault(t=>t.Str("id")==type)?["fields"] as JsonObject;
            fields=meta?.Select(f=>(f.Key,f.Value)).ToArray()??[];
        }
        else
        {
            var rows=await Get(http,root+"/"+Uri.EscapeDataString(project)+"/issuetypes/"+Uri.EscapeDataString(type)+"?maxResults=500",cancel);
            fields=rows.Items("values").Select(f=>(f.Str("fieldId"),f)).ToArray();
        }
        var byId=fields.ToDictionary(f=>f.Id,f=>f.Meta);
        var priorities=byId.GetValueOrDefault("priority").Items("allowedValues").Select(Choice).ToArray();
        var versions=byId.GetValueOrDefault("fixVersions").Items("allowedValues")
            .Where(v=>v?["archived"]?.GetValue<bool>()!=true&&v?["released"]?.GetValue<bool>()!=true).Select(Choice).ToArray();
        return new(projects,types,priorities,versions,Required(fields),project,type,
            Standard.Where(byId.ContainsKey).ToArray());
    }

    internal static async Task<JiraChoice[]> Users(HttpClient http,string project,string issue,string text,CancellationToken cancel)
    {
        // Server matches "username", Cloud matches "query". Each ignores the other.
        string scope=issue!=""?"issueKey="+Uri.EscapeDataString(issue):"project="+Uri.EscapeDataString(project);
        var rows=await Get(http,"rest/api/2/user/assignable/search?"+scope+"&username="+Uri.EscapeDataString(text)+
            "&query="+Uri.EscapeDataString(text)+"&maxResults=20",cancel);
        return rows.AsArray().Select(u=>u.Str("name") is {Length:>0} name?new JiraChoice("name:"+name,Person(u),name):
            new JiraChoice("accountId:"+u.Str("accountId"),Person(u),u.Str("emailAddress"))).Where(u=>u.Id.Length>10||u.Id.StartsWith("name:")).ToArray();
    }

    static JsonNode Person(string id)
    {
        int cut=id.IndexOf(':');
        return cut<0?new JsonObject{["name"]=id}:new JsonObject{[id[..cut]]=id[(cut+1)..]};
    }
    static JsonNode? Encode(JiraValue value)
    {
        string text=value.Value.Trim();
        if(text=="")return null;
        return value.Kind switch
        {
            "string" or "text" or "date"=>text,
            "number"=>double.TryParse(text.Replace(',','.'),System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out double n)?n:
                throw new JiraRejected("Введите число в поле «"+value.Id+"»."),
            "option"=>new JsonObject{["id"]=text},
            "cascade"=>text.Split('/',2) is [var parent,var child]?new JsonObject{["id"]=parent,["child"]=new JsonObject{["id"]=child}}:new JsonObject{["id"]=text},
            "group"=>new JsonObject{["name"]=text},
            "groups"=>new JsonArray(text.Split(',',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries).Select(g=>(JsonNode)new JsonObject{["name"]=g}).ToArray()),
            "issue"=>IssueKey(text)?text.ToUpperInvariant():throw new JiraRejected("Укажите ключ задачи в поле «"+value.Id+"»."),
            "datetime"=>DateTime.TryParseExact(text,["yyyy-MM-dd HH:mm","yyyy-MM-dd H:mm","yyyy-MM-dd"],System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AssumeLocal,out var at)?Stamp(at):throw new JiraRejected("Введите дату и время в поле «"+value.Id+"» как ГГГГ-ММ-ДД ЧЧ:ММ."),
            "json"=>Raw(text,value.Id),
            "options"=>new JsonArray(text.Split(',',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries).Select(id=>(JsonNode)new JsonObject{["id"]=id}).ToArray()),
            "user"=>Person(text),
            "users"=>new JsonArray(Person(text)),
            "labels"=>new JsonArray(text.Split([' ',','],StringSplitOptions.RemoveEmptyEntries).Select(x=>(JsonNode)x).ToArray()),
            _=>throw new JiraRejected("Поле «"+value.Id+"» заполняется только в Jira.")
        };
    }
    // Jira expects an offset without a colon: 2026-12-20T14:30:00.000+0300.
    static string Stamp(DateTime local)
    {
        var offset=TimeZoneInfo.Local.GetUtcOffset(local);
        return local.ToString("yyyy-MM-dd'T'HH:mm:ss.fff",System.Globalization.CultureInfo.InvariantCulture)+
            (offset<TimeSpan.Zero?"-":"+")+offset.Duration().ToString("hhmm",System.Globalization.CultureInfo.InvariantCulture);
    }
    static JsonNode Raw(string text,string id)
    {
        try{return JsonNode.Parse(text,documentOptions:new(){MaxDepth=16})??throw new JiraRejected("Поле «"+id+"»: пустое значение JSON.");}
        catch(System.Text.Json.JsonException){throw new JiraRejected("Поле «"+id+"»: введите значение в формате JSON, например {\"id\":\"10001\"} или \"текст\".");}
    }
    static void Fill(JsonObject fields,JiraValue[]? values,bool creating=true)
    {
        foreach(var value in values??[])
        {
            if(value?.Id is not {Length:>0 and <=100}||value.Value is not {Length:<=32000}||creating&&Standard.Contains(value.Id))
                throw new JiraRejected("Некорректное поле задачи.");
            if(Encode(value) is {} node)fields[value.Id]=node;
        }
    }

    // Every issue created here carries the token of its form in an issue property. After a lost reply
    // only that token identifies the issue: titles repeat, and a similar issue must never be bound instead.
    internal const string RequestProperty="vibecoder.request";

    // Marked is false when the server refused issue properties and the issue was created without the token.
    internal static async Task<(string Key,bool Marked)> Create(HttpClient http,JiraDraft draft,string token,CancellationToken cancel)
    {
        string summary=draft.Summary?.ReplaceLineEndings(" ").Trim()??"";
        if(summary.Length is 0 or >255)throw new JiraRejected("Введите название задачи до 255 символов.");
        if(string.IsNullOrWhiteSpace(draft.Project)||string.IsNullOrWhiteSpace(draft.Type))throw new JiraRejected("Выберите проект и тип задачи.");
        if(draft.Description is {Length:>32000})throw new JiraRejected("Описание длиннее 32 000 символов.");
        if(token is not {Length:>=16 and <=64})throw new JiraRejected("Некорректный запрос создания задачи.");
        var fields=new JsonObject
        {
            ["project"]=new JsonObject{["key"]=draft.Project},["issuetype"]=new JsonObject{["id"]=draft.Type},["summary"]=summary
        };
        if(!string.IsNullOrWhiteSpace(draft.Description))fields["description"]=draft.Description;
        if(!string.IsNullOrEmpty(draft.Priority))fields["priority"]=new JsonObject{["id"]=draft.Priority};
        if(!string.IsNullOrEmpty(draft.Assignee))fields["assignee"]=Person(draft.Assignee);
        if(draft.Versions is {Length:>0} versions)fields["fixVersions"]=new JsonArray(versions.Select(v=>(JsonNode)new JsonObject{["id"]=v}).ToArray());
        Fill(fields,draft.Fields);
        var body=new JsonObject
        {
            ["fields"]=fields,
            ["properties"]=new JsonArray(new JsonObject{["key"]=RequestProperty,["value"]=new JsonObject{["token"]=token}})
        };
        try{return (await Post(body),true);}
        catch(JiraRejected refused) when(refused.Message.Contains("properties",StringComparison.OrdinalIgnoreCase))
        {
            // A refusal had no effect, so sending the issue once more without the property is safe.
            body.Remove("properties");
            return (await Post(body),false);
        }
        async Task<string> Post(JsonObject request)
        {
            using var r=await http.PostAsJsonAsync("rest/api/2/issue",request,cancel);
            await Accept(r,cancel);
            var created=await r.Content.ReadFromJsonAsync<JsonNode>(cancel);
            return created.Str("key") is {Length:>0} key?key:throw new HttpRequestException("Jira не вернула ключ созданной задачи.");
        }
    }

    // After a lost reply the issue may already exist. Only an issue that carries this very token counts:
    // the title narrows the search, the token decides.
    internal static async Task<string> Recent(HttpClient http,JiraDraft draft,string token,CancellationToken cancel)
    {
        string summary=draft.Summary.ReplaceLineEndings(" ").Trim();
        var rows=await Query(http,"project = "+Quote(draft.Project)+" AND reporter = currentUser() AND created >= \"-7d\" ORDER BY created DESC",50,cancel);
        foreach(var issue in rows.Select(Link).Where(l=>l.Title==summary&&IssueKey(l.Key)))
        {
            using var r=await http.GetAsync("rest/api/2/issue/"+Uri.EscapeDataString(issue.Key)+"/properties/"+RequestProperty,cancel);
            if(r.StatusCode==System.Net.HttpStatusCode.NotFound)continue;
            await Accept(r,cancel);
            var property=await r.Content.ReadFromJsonAsync<JsonNode>(cancel);
            if(property?["value"]?["token"]?.GetValueKind()==System.Text.Json.JsonValueKind.String&&property["value"]!["token"]!.GetValue<string>()==token)
                return issue.Key;
        }
        return "";
    }

    internal static async Task<IssueLink> One(HttpClient http,string key,CancellationToken cancel)
    {
        if(!IssueKey(key))throw new JiraRejected("Проверьте ключ Jira.");
        return Link(await Get(http,"rest/api/2/issue/"+Uri.EscapeDataString(key)+"?fields="+string.Join(',',LinkFields),cancel));
    }

    // Transitions always come from the server. Workflows differ between projects and issue types.
    internal static async Task<JiraMove[]> Moves(HttpClient http,string key,CancellationToken cancel)
    {
        if(!IssueKey(key))throw new JiraRejected("Проверьте ключ Jira.");
        var data=await Get(http,"rest/api/2/issue/"+Uri.EscapeDataString(key)+"/transitions?expand=transitions.fields",cancel);
        return data.Items("transitions").Select(t=>new JiraMove(t.Str("id"),t.Str("name"),Name(t?["to"]),t?["to"]?["statusCategory"].Str("key")??"",
            Required((t?["fields"] as JsonObject)?.Select(f=>(f.Key,f.Value))??[],false))).Where(t=>t.Id!="").ToArray();
    }

    internal static async Task Move(HttpClient http,string key,string move,JiraValue[]? values,CancellationToken cancel)
    {
        var body=new JsonObject{["transition"]=new JsonObject{["id"]=move}};
        var fields=new JsonObject();
        Fill(fields,values,false);
        if(fields.Count>0)body["fields"]=fields;
        using var r=await http.PostAsJsonAsync("rest/api/2/issue/"+Uri.EscapeDataString(key)+"/transitions",body,cancel);
        await Accept(r,cancel);
    }
}
