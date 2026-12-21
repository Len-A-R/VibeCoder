using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.IO;

namespace VibeCoder;

// Direct API conversations never use a CLI token or execute model-suggested local actions.
public sealed class Api : IAgent
{
    internal static readonly HttpClient Http=new(new HttpClientHandler{AllowAutoRedirect=false}) {Timeout=TimeSpan.FromMinutes(10)};
    public static string Key(string agent)=>"API/"+agent;
    public static string[] Suggestions(string agent)=>agent switch
    {
        "Codex"=>["gpt-5.4","gpt-5-mini"],
        "Claude"=>["claude-sonnet-4-6","claude-opus-4-6"],
        _=>["kimi-k3.1-pro","kimi-k3"]
    };

    internal static HttpRequestMessage Build(Turn t,string key)
    {
        var d=t.Doc;
        var endpoint=d.Agent switch
        {
            "Codex"=>"https://api.openai.com/v1/responses",
            "Claude"=>"https://api.anthropic.com/v1/messages",
            "Kimi"=>"https://api.moonshot.ai/v1/chat/completions",
            _=>throw new NotSupportedException()
        };
        var req=new HttpRequestMessage(HttpMethod.Post,endpoint);
        object MessageContent(Entry entry)
        {
            if(entry.Role!="Вы"||!entry.Images.Any())return entry.Text;
            var content=new List<object>();
            if(entry.Text!="")content.Add(new {type=d.Agent=="Codex"?"input_text":"text",text=entry.Text});
            content.AddRange(entry.Images.Select(file=>file.ImageInput(d.Agent,true)));
            return content;
        }
        var main=t.Context?.Entries.Select(e=>e with {
            File=e.File!=null&&File.Exists(e.File.Location)?e.File:null,
            ExtraImages=e.ExtraImages?.Where(f=>File.Exists(f.Location)).ToArray()
        }).Where(e=>e.Text!=""||e.Images.Any())??[];
        var messages=(t.MapContext??[]).Concat(main).Concat(d.History).Where(e=>!e.ExcludeFromApi&&(e.Role=="Вы"||e.Role==d.Agent))
            .Select(e=>new {role=e.Role=="Вы"?"user":"assistant",content=MessageContent(e)}).ToArray();
        var body=new Dictionary<string,object>{{"model",d.Model},{"stream",true}};
        body[d.Agent=="Codex"?"input":"messages"]=messages;
        if(d.Agent=="Claude")
        {
            req.Headers.Add("x-api-key",key);req.Headers.Add("anthropic-version","2023-06-01");
            body["max_tokens"]=8192;
            if(d.Effort!="")body["output_config"]=new{effort=d.Effort};
        }
        else
        {
            req.Headers.Authorization=new("Bearer",key);
            if(d.Agent=="Codex")
            {
                body["store"]=false;
                if(d.Effort!="")body["reasoning"]=new {effort=d.Effort};
            }
            else if(d.Effort!="")body["reasoning_effort"]=d.Effort;
        }
        req.Content=JsonContent.Create(body);
        return req;
    }
    public async Task Run(Turn t)
    {
        var key=Platform.ReadSecret(Key(t.Doc.Agent));
        if(key=="")throw new InvalidOperationException("Сохраните API-ключ в настройках. Локальный агент не будет запущен.");
        if(t.Doc.Model=="")throw new InvalidOperationException("Укажите идентификатор модели API.");
        using var request=Build(t,key);
        using var response=await Http.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,t.Cancel);
        if(!response.IsSuccessStatusCode)
        {
            var text=await response.Content.ReadAsStringAsync(t.Cancel);
            throw new HttpRequestException($"API {(int)response.StatusCode}: "+text.Replace(key,"•••").Short(600));
        }
        using var reader=new StreamReader(await response.Content.ReadAsStreamAsync(t.Cancel));
        await Stream(t,reader);
    }
    internal static async Task Stream(Turn t,TextReader reader)
    {
        while(await reader.ReadLineAsync(t.Cancel) is {} line)
        {
            if(!line.StartsWith("data:"))continue;
            var payload=line[5..].Trim();
            if(payload=="[DONE]")return;
            if(payload.Length==0)continue;
            var j=JsonNode.Parse(payload)!;
            var type=j.Str("type");
            if(type=="response.output_item.done"&&j["item"].Str("type")=="image_generation_call")
                Results.Record(t.Doc,Results.Binary("image/png",j["item"].Str("result")));
            if(type=="content_block_start")Results.Block(t.Doc,j["content_block"]);
            if(j.Items("choices").FirstOrDefault()?["delta"]?["content"] is JsonArray parts)
            {
                foreach(var part in parts.OfType<JsonObject>())
                {
                    if(part.Str("type")=="text")t.Append(part.Str("text"));
                    else if(part["image_url"].Str("url") is {Length:>0} url&&url.StartsWith("data:image/"))
                        Results.Record(t.Doc,Results.FromDataUri(url));
                    else Results.Block(t.Doc,part);
                }
                continue;
            }
            if(j["error"]!=null||type is "response.failed" or "response.incomplete")
                throw new InvalidOperationException((j.Str("error")+" "+j["response"].Str("error")+" "+type).Short());
            var text=type switch
            {
                "response.output_text.delta"=>j.Str("delta"),
                "content_block_delta"=>j["delta"].Str("text"),
                _=>j.Items("choices").FirstOrDefault()?["delta"].Str("content")
            };
            if(!string.IsNullOrEmpty(text))t.Append(text);
            var usage=j["usage"]??j["response"]?["usage"];
            if(usage!=null)t.Doc.Usage="Выход "+(usage["output_tokens"]??usage["completion_tokens"])+" ток.";
            if(type is "response.completed" or "message_stop")return;
        }
        throw new EndOfStreamException("Соединение с API оборвалось до завершения ответа.");
    }
}
