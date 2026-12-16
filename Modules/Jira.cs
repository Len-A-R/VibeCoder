using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;

namespace VibeCoder;

public static partial class Jira
{
    public static Uri Site(string text)
    {
        if(!Uri.TryCreate(text.TrimEnd('/')+"/",UriKind.Absolute,out var uri)||
           (uri.Scheme!="https" && !(uri.Scheme=="http"&&uri.IsLoopback))||
            uri.UserInfo!=""||uri.Query!=""||uri.Fragment!="")
            throw new ArgumentException("Введите базовый адрес Jira по HTTPS без имени пользователя, пароля и параметров.");
        return uri;
    }
    static HttpClient Client(Preferences prefs)
    {
        var root=Site(prefs.Jira);
        System.Net.Http.Headers.AuthenticationHeaderValue? authorization=null;
        if(prefs.JiraAuth!="Windows")
        {
            string secret=Platform.ReadSecret(Platform.JiraKey(prefs));
            if(secret=="")throw new InvalidOperationException("Сохраните пароль или токен Jira в настройках.");
            authorization=prefs.JiraAuth=="Basic"
                ?new("Basic",Convert.ToBase64String(Encoding.UTF8.GetBytes(prefs.User+":"+secret))):new("Bearer",secret);
        }
        var handler=new HttpClientHandler {AllowAutoRedirect=false,UseDefaultCredentials=prefs.JiraAuth=="Windows"};
        var http=new HttpClient(handler){BaseAddress=root,Timeout=TimeSpan.FromSeconds(35)};
        http.DefaultRequestHeaders.Authorization=authorization;
        return http;
    }

    public static async Task<List<PageState>> Search(Preferences prefs,CancellationToken cancel)
    {
        using var http=Client(prefs);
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
                fields=ListFields
            },cancel);
            if(!r.IsSuccessStatusCode)throw new HttpRequestException($"Jira вернула HTTP {(int)r.StatusCode}. Проверьте адрес, авторизацию и JQL.");
            var response=await r.Content.ReadFromJsonAsync<JsonObject>(cancel);
            var issues=response.Items("issues");
            total=response?["total"]?.GetValue<int>()??0;
            if(issues.Count==0)break;
            foreach(var item in issues)
            {
                var doc=new PageState {Kind=Kind.Issue,Site=prefs.Jira,Folder=prefs.Folder,Ticket=item.Str("key")};
                ApplyFields(doc,item?["fields"]);
                docs.Add(doc);
            }
        }while(docs.Count<total&&docs.Count<500);
        return docs;
    }
}
