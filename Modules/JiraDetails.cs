using System.Globalization;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace VibeCoder;

public sealed record JiraMetadata(string Project,string Type,string Priority,string Assignee,string StatusCategory,string Updated,
    string[]? Versions=null,string[]? FixVersions=null)
{
    public static JiraMetadata Of(PageState page)
    {
        if(page.JiraInfo is {} info)return info;
        // Versions through 0.3 kept priority and assignee together in the visible caption.
        var parts=page.Usage.Split("    ·    ",2);
        return new(page.Ticket.Split('-')[0],"",parts.Length>1?parts[1].Replace("Приоритет: ",""):"",
            parts[0].Replace("Исполнитель: ",""),"","");
    }
}

public sealed record JiraAttachment(string Id,string Name,string Author,long Size,string Created,string Content,
    string Thumbnail="",string MimeType="")
{
    public bool IsImage=>MimeType.StartsWith("image/",StringComparison.OrdinalIgnoreCase)||
        Results.Format(Name) is "png" or "jpg" or "bmp" or "gif" or "webp" or "tiff" or "svg";
}
public sealed record JiraComment(string Author,string Created,string Updated,string Body);
public sealed record JiraLink(string Relation,string Key,string Title,string Status);
public sealed record JiraDetails(JsonNode Fields,Dictionary<string,string> Attributes,List<JiraAttachment> Attachments,
    List<JiraComment> Comments,List<JiraLink> Links,string CommentError);

public static partial class Jira
{
    static readonly string[] ListFields=["summary","description","status","assignee","priority","updated","project","issuetype",
        "versions","fixVersions"];
    static readonly string[] DetailFields=[..ListFields,"creator","reporter","created","resolution","resolutiondate","duedate",
        "labels","components","environment","timetracking","attachment","comment","issuelinks","parent","subtasks"];

    static string Person(JsonNode? user)=>user.Str("displayName") is {Length:>0} n?n:user.Str("name");
    static string Name(JsonNode? item)=>item.Str("name");
    static string[] VersionNames(JsonNode fields,string key)=>fields.Items(key).Select(Name)
        .Select(name=>name.Trim()).Where(name=>name.Length>0).Distinct(StringComparer.Ordinal).ToArray();
    internal static string Date(string text)
    {
        if(text.Length==10&&DateTime.TryParseExact(text,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var date))
            return date.ToString("dd.MM.yyyy");
        if(text.Length>5&&text[^5] is '+' or '-'&&text[^3]!=':')text=text.Insert(text.Length-2,":");
        return DateTimeOffset.TryParse(text,CultureInfo.InvariantCulture,DateTimeStyles.None,out var dt)
            ?dt.ToLocalTime().ToString("dd.MM.yyyy  HH:mm"):text;
    }
    internal static void ApplyFields(PageState doc,JsonNode? fields)
    {
        if(fields==null)return;
        var assignee=Person(fields["assignee"]);
        var priority=Name(fields["priority"]);
        doc.Title=fields.Str("summary");
        doc.Status=Name(fields["status"]);
        doc.Body=fields.Str("description");
        doc.Usage="Исполнитель: "+(assignee==""?"—":assignee)+"    ·    Приоритет: "+priority;
        doc.JiraInfo=new(fields["project"].Str("key") is {Length:>0} project?project:doc.Ticket.Split('-')[0],
            Name(fields["issuetype"]),priority,assignee,fields["status"]?["statusCategory"].Str("key")??"",fields.Str("updated"),
            VersionNames(fields,"versions"),VersionNames(fields,"fixVersions"));
    }

    static void Check(HttpResponseMessage r)
    {
        if(r.IsSuccessStatusCode)return;
        throw new HttpRequestException((int)r.StatusCode switch
        {
            401 or 403=>"Нет доступа. Проверьте авторизацию и права в Jira.",
            404=>"В Jira запись отсутствует или недоступна.",
            _=>"Jira вернула HTTP "+(int)r.StatusCode+"."
        });
    }
    static async Task<JsonNode> Get(HttpClient client,string url,CancellationToken cancel)
    {
        using var r=await client.GetAsync(url,cancel);
        Check(r);
        if(r.Content.Headers.ContentType?.MediaType=="text/html")
            throw new InvalidDataException("Сервер вернул страницу входа. Проверьте авторизацию Jira.");
        return await r.Content.ReadFromJsonAsync<JsonNode>(cancel)??throw new InvalidDataException("Пустой ответ Jira.");
    }
    public static async Task<JiraDetails> Details(Preferences prefs,string key,CancellationToken cancel)
    {
        using var http=Client(prefs);
        return await Details(http,key,cancel);
    }

    internal static async Task<JiraDetails> Details(HttpClient http,string key,CancellationToken cancel)
    {
        var path="rest/api/2/issue/"+Uri.EscapeDataString(key);
        var issue=await Get(http,path+"?fields="+string.Join(',',DetailFields),cancel);
        var f=issue["fields"]??throw new InvalidDataException("Нет полей задачи.");
        var metadata=new Dictionary<string,string>();
        void Field(string name,string? value){if(!string.IsNullOrWhiteSpace(value))metadata[name]=value;}
        string Multiple(string field)=>string.Join(", ",f.Items(field).Select(Name));
        Field("Проект",Name(f["project"]));Field("Тип",Name(f["issuetype"]));
        Field("Исполнитель",Person(f["assignee"]) is {Length:>0} owner?owner:"Не назначен");
        Field("Приоритет",Name(f["priority"]));
        Field("Автор",Person(f["reporter"]));Field("Создатель",Person(f["creator"]));
        Field("Создана",Date(f.Str("created")));Field("Обновлена",Date(f.Str("updated")));
        Field("Срок",Date(f.Str("duedate")));Field("Решение",Name(f["resolution"]));
        Field("Решена",Date(f.Str("resolutiondate")));Field("Компоненты",Multiple("components"));
        Field("Затронутые версии",string.Join(", ",VersionNames(f,"versions")));
        Field("Исправить в",string.Join(", ",VersionNames(f,"fixVersions")));
        Field("Метки",string.Join(", ",f.Items("labels").Select(x=>x?.ToString())));
        Field("Оценка",f["timetracking"].Str("originalEstimate"));Field("Затрачено",f["timetracking"].Str("timeSpent"));
        Field("Осталось",f["timetracking"].Str("remainingEstimate"));Field("Окружение",f.Str("environment"));
        var links=new List<JiraLink>();
        void Link(string relation,JsonNode? related)
        {
            if(related==null||related.Str("key")=="")return;
            links.Add(new(relation,related.Str("key"),related["fields"].Str("summary"),Name(related["fields"]?["status"])));
        }
        Link("Родитель",f["parent"]);
        foreach(var sub in f.Items("subtasks"))Link("Подзадача",sub);
        foreach(var item in f.Items("issuelinks").OfType<JsonObject>())
        {
            Link(item["type"].Str("inward"),item["inwardIssue"]);
            Link(item["type"].Str("outward"),item["outwardIssue"]);
        }

        var files=f.Items("attachment").OfType<JsonObject>().Select(a=>new JiraAttachment(a.Str("id"),a.Str("filename"),
            Person(a["author"]),a["size"]?.GetValue<long>()??0,a.Str("created"),a.Str("content"),
            a.Str("thumbnail"),a.Str("mimeType"))).ToList();
        var comments=new List<JiraComment>();
        var error="";
        try
        {
            var batch=f["comment"];
            int next=0;
            if(batch?["startAt"]?.GetValue<int>()>0)batch=null;
            while(true)
            {
                batch??=await Get(http,path+"/comment?startAt="+next+"&maxResults=50",cancel);
                var rows=batch.Items("comments");
                if((batch["startAt"]?.GetValue<int>()??next)!=next)throw new InvalidDataException("Jira вернула другую страницу комментариев.");
                foreach(var c in rows.OfType<JsonObject>())
                    comments.Add(new(Person(c["author"]),c.Str("created"),c.Str("updated"),c.Str("body")));
                next+=rows.Count;
                if(next>=(batch["total"]?.GetValue<int>()??next))break;
                if(rows.Count==0)throw new InvalidDataException("Получены не все комментарии.");
                batch=null;
            }
        }
        catch(Exception ex) when(!cancel.IsCancellationRequested){error=ex.Message.Short();}
        return new(f,metadata,files,comments,links,error);
    }

    public static async Task<string> Download(Preferences prefs,JiraAttachment file,CancellationToken cancel)
    {
        using var http=Client(prefs);
        return await Download(http,file,cancel);
    }

    static Uri AttachmentUri(Uri root,JiraAttachment file,bool thumbnail)
    {
        var link=thumbnail?file.Thumbnail:file.Content;
        var area=thumbnail?"thumbnail":"attachment";
        if(!long.TryParse(file.Id,NumberStyles.None,CultureInfo.InvariantCulture,out var id)||id<=0||
           !Uri.TryCreate(root,link,out var url)||url.UserInfo!=""||url.Query!=""||url.Fragment!=""||
           !new Uri(root,$"secure/{area}/{id}/").IsBaseOf(url))
            throw new InvalidDataException("Ссылка вложения не соответствует серверу Jira.");
        return url;
    }

    static string AttachmentPath(Uri root,JiraAttachment file)
    {
        var extension=Path.GetExtension(file.Name).ToLowerInvariant();
        if(extension.Length>15||!extension.Skip(1).All(char.IsAsciiLetterOrDigit))extension="";
        var key=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(root.AbsoluteUri)));
        return Path.Combine(Platform.DataDirectory,"JiraAttachments",key[..16],file.Id,"attachment"+extension);
    }

    internal static async Task<string> Download(HttpClient http,JiraAttachment file,CancellationToken cancel)
    {
        var root=http.BaseAddress!;
        var url=AttachmentUri(root,file,false);
        var target=AttachmentPath(root,file);
        var folder=Path.GetDirectoryName(target)!;
        using var response=await http.GetAsync(url,HttpCompletionOption.ResponseHeadersRead,cancel);
        Check(response);
        if(response.Content.Headers.ContentType?.MediaType=="text/html"&&Path.GetExtension(target) is not (".htm" or ".html"))
            throw new InvalidDataException("Вместо вложения получена страница входа.");
        Directory.CreateDirectory(folder);
        var temp=Path.Combine(folder,Guid.NewGuid().ToString("N")+".part");
        try
        {
            await using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None,81920,true))
            {
                await response.Content.CopyToAsync(output,cancel);
                if(file.Size>0&&output.Length!=file.Size)throw new IOException("Размер вложения не совпадает с данными Jira.");
            }
            File.Move(temp,target,true);
            return target;
        }
        finally { if(File.Exists(temp))File.Delete(temp); }
    }

    static readonly SemaphoreSlim ThumbnailSlots=new(4);
    const int ThumbnailLimit=8*1024*1024;
    public static async Task<byte[]?> Thumbnail(Preferences prefs,JiraAttachment file,CancellationToken cancel)
    {
        if(!file.IsImage)return null;
        await ThumbnailSlots.WaitAsync(cancel);
        try
        {
            using var client=Client(prefs);
            return await Thumbnail(client,file,cancel);
        }
        finally{ThumbnailSlots.Release();}
    }

    internal static async Task<byte[]?> Thumbnail(HttpClient client,JiraAttachment file,CancellationToken cancel)
    {
        if(!file.IsImage)return null;
        var root=client.BaseAddress!;
        async Task<byte[]?> Read(Uri uri)
        {
            using var response=await client.GetAsync(uri,HttpCompletionOption.ResponseHeadersRead,cancel);
            if(response.StatusCode==System.Net.HttpStatusCode.NotFound)return null;
            Check(response);
            var mime=response.Content.Headers.ContentType?.MediaType;
            if(mime!=null&&!mime.StartsWith("image/",StringComparison.OrdinalIgnoreCase)&&mime!="application/octet-stream")return null;
            if(response.Content.Headers.ContentLength>ThumbnailLimit)return null;
            await response.Content.LoadIntoBufferAsync(ThumbnailLimit,cancel);
            return await response.Content.ReadAsByteArrayAsync(cancel);
        }
        if(!string.IsNullOrWhiteSpace(file.Thumbnail))
        {
            var bytes=await Read(AttachmentUri(root,file,true));
            if(bytes is {Length:>0})return bytes;
        }
        // A server without thumbnails can still supply a small raster image.
        if(file.Size is <=0 or >ThumbnailLimit||Results.Format(file.Name)=="svg")return null;
        var original=AttachmentUri(root,file,false);
        var cache=AttachmentPath(root,file);
        if(File.Exists(cache)&&new FileInfo(cache).Length==file.Size)return await File.ReadAllBytesAsync(cache,cancel);
        return await Read(original);
    }
}
