using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;

namespace VibeCoder;

public static class Jira
{
    public static Uri Site(string text)
    {
        if(!Uri.TryCreate(text.TrimEnd('/')+"/",UriKind.Absolute,out var uri)||
           (uri.Scheme!="https" && !(uri.Scheme=="http"&&uri.IsLoopback))||
            uri.UserInfo!=""||uri.Query!=""||uri.Fragment!="")
            throw new ArgumentException("Введите базовый адрес Jira по HTTPS без имени пользователя, пароля и параметров.");
        return uri;
    }
    public static async Task<List<PageState>> Search(Preferences prefs,CancellationToken cancel)
    {
        var root=Site(prefs.Jira);
        using var handler=new HttpClientHandler {AllowAutoRedirect=false,UseDefaultCredentials=prefs.JiraAuth=="Windows"};
        using var http=new HttpClient(handler){BaseAddress=root,Timeout=TimeSpan.FromSeconds(35)};
        if(prefs.JiraAuth!="Windows")
        {
            string secret=Credentials.Read(Credentials.JiraKey(prefs));
            if(secret=="")throw new InvalidOperationException("Сохраните пароль или токен Jira в настройках.");
            http.DefaultRequestHeaders.Authorization=prefs.JiraAuth=="Basic"
                ?new("Basic",Convert.ToBase64String(Encoding.UTF8.GetBytes(prefs.User+":"+secret))):new("Bearer",secret);
        }
        return await Search(http,prefs,cancel);
    }

    internal static async Task<List<PageState>> Search(HttpClient client,Preferences prefs,CancellationToken cancel)
    {
        var docs=new List<PageState>();
        int total;
        do
        {
            using var r=await client.PostAsJsonAsync("rest/api/2/search",new
            {
                jql=prefs.Jql,startAt=docs.Count,maxResults=50,
                fields=new[]{"summary","description","status","assignee","priority","updated"}
            },cancel);
            if(!r.IsSuccessStatusCode)throw new HttpRequestException($"Jira вернула HTTP {(int)r.StatusCode}. Проверьте адрес, авторизацию и JQL.");
            var response=await r.Content.ReadFromJsonAsync<JsonObject>(cancel);
            var issues=response.Items("issues");
            total=response?["total"]?.GetValue<int>()??0;
            if(issues.Count==0)break;
            foreach(var item in issues)
            {
                var f=item?["fields"];
                docs.Add(new PageState {Kind=Kind.Issue,Site=prefs.Jira,Folder=prefs.Folder,Ticket=item.Str("key"),
                    Title=f.Str("summary"),Status=f?["status"].Str("name")??"",Body=f.Str("description"),
                    Usage="Исполнитель: "+(f?["assignee"].Str("displayName") is {Length:>0} name?name:"—")+
                        "    ·    Приоритет: "+f?["priority"].Str("name")});
            }
        }while(docs.Count<total&&docs.Count<500);
        return docs;
    }
}
