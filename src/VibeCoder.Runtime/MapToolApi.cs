using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace VibeCoder.Runtime;

// A dedicated tool turn. Ordinary chat SSE remains text and cannot trigger document edits.
internal static class MapToolApi
{
    internal static async Task<string> Run(Turn turn,MapNative bridge,HttpClient? transport=null)
    {
        var cancel=turn.Cancel;var agent=turn.Doc.Agent;
        string key=transport==null?Platform.ReadSecret(Api.Key(agent)):"fixture";
        if(key=="")throw new IOException("Сохраните API-ключ в настройках.");
        bool open=agent=="Codex",claude=agent=="Claude";
        string field=open?"input":"messages";
        using var template=Api.Build(turn,key);
        var body=(await template.Content!.ReadFromJsonAsync<JsonObject>(cancel))!;
        var messages=body[field]!.AsArray();
        var tools=new JsonArray();
        foreach(var tool in bridge.Tools)
        {
            var definition=new JsonObject{["name"]=tool.Name,["description"]=tool.Description, [claude?"input_schema":"parameters"]=tool.Schema.DeepClone()};
            if(open){definition["type"]="function";definition["strict"]=false;}
            tools.Add(open||claude?definition:new JsonObject{["type"]="function",["function"]=definition});
        }
        body["tools"]=tools;
        if(open){body["parallel_tool_calls"]=false;body["include"]=new JsonArray("reasoning.encrypted_content");}
        long previous=0;
        for(int round=0;round<64;round++)
        {
            cancel.ThrowIfCancellationRequested();
            using var request=Api.Build(turn,key);
            request.Content?.Dispose();request.Content=JsonContent.Create(body);
            using var response=await (transport??Api.Http).SendAsync(request,HttpCompletionOption.ResponseHeadersRead,cancel);
            if(!response.IsSuccessStatusCode)throw new IOException($"API {agent} · HTTP {(int)response.StatusCode}. Проверьте поддержку инструментов и выбранную модель.");
            using var reader=new StreamReader(await response.Content.ReadAsStreamAsync(cancel));
            void Chunk(string fragment)
            {
                if(turn.Analyzing&&fragment.Length>0)turn.Append(fragment);
            }
            var text=new StringBuilder();var reasoning=new StringBuilder();
            var blocks=new JsonArray();var results=new JsonArray();
            var chunks=new SortedDictionary<int,JsonObject>();var inputs=new Dictionary<int,StringBuilder>();
            bool completed=false;long incoming=0,outgoing=0;
            async Task Invoke(string id,string name,string json)
            {
                if(string.IsNullOrEmpty(id)||id.Length>120||json.Length>MapTools.Limit||JsonNode.Parse(json) is not JsonObject args)
                    throw new InvalidDataException("Провайдер вернул некорректный вызов.");
                var result=await bridge.Invoke(id,name,args,cancel);
                string output=JsonSerializer.Serialize(result,MapTools.Json);
                results.Add(open?new JsonObject{["type"]="function_call_output",["call_id"]=id,["output"]=output}:
                    claude?new JsonObject{["type"]="tool_result",["tool_use_id"]=id,["content"]=output,["is_error"]=!result.Success}:
                    new JsonObject{["role"]="tool",["tool_call_id"]=id,["content"]=output});
            }
            while(await reader.ReadLineAsync(cancel) is {} line)
            {
                if(!line.StartsWith("data:",StringComparison.Ordinal))continue;
                string payload=line[5..].Trim();
                if(payload=="[DONE]"){completed=true;break;}
                if(payload.Length==0)continue;
                var e=JsonNode.Parse(payload)!.AsObject();
                string type=e.Str("type");
                if((e["usage"]??e["response"]?["usage"]??e["message"]?["usage"]) is {} usage)
                {
                    if(usage["total_tokens"] is {} total){incoming=total.GetValue<long>();outgoing=0;}
                    else
                    {
                        incoming=usage["input_tokens"]?.GetValue<long>()??incoming;
                        outgoing=usage["output_tokens"]?.GetValue<long>()??outgoing;
                    }
                    turn.MapUsage?.Invoke(previous+incoming+outgoing);
                }
                if(e["error"]!=null||type is "response.failed" or "response.incomplete")throw new IOException("Прерван поток "+agent+".");
                if(open)
                {
                    if(type=="response.output_text.delta"){text.Append(e.Str("delta"));Chunk(e.Str("delta"));}
                    if(type=="response.output_item.done"&&e["item"] is JsonObject item)
                    {
                        if(turn.Analyzing&&item.Str("type")=="image_generation_call")
                            Results.Record(turn.Doc,Results.Binary("image/png",item.Str("result")));
                        blocks.Add(item.DeepClone());
                        if(item.Str("type")=="function_call")await Invoke(item.Str("call_id"),item.Str("name"),item.Str("arguments"));
                    }
                    if(type=="response.completed"){completed=true;break;}
                }
                else if(claude)
                {
                    int i=e["index"]?.GetValue<int>()??0;
                    if(type=="content_block_start")
                    {
                        if(turn.Analyzing)Results.Block(turn.Doc,e["content_block"]);
                        chunks[i]=e["content_block"]!.AsObject();inputs[i]=new();
                    }
                    if(type=="content_block_delta")
                    {
                        var delta=e["delta"];
                        if(delta.Str("type")=="input_json_delta")
                        {
                            inputs[i].Append(delta.Str("partial_json"));
                            if(inputs[i].Length>MapTools.Limit)throw new InvalidDataException();
                        }
                        else if(delta.Str("type")=="text_delta"){text.Append(delta.Str("text"));Chunk(delta.Str("text"));chunks[i]["text"]=chunks[i].Str("text")+delta.Str("text");}
                        else if(delta.Str("type")=="thinking_delta")chunks[i]["thinking"]=chunks[i].Str("thinking")+delta.Str("thinking");
                        else if(delta.Str("type")=="signature_delta")chunks[i]["signature"]=delta.Str("signature");
                    }
                    if(type=="content_block_stop")
                    {
                        var block=chunks[i];
                        if(block.Str("type")=="tool_use")
                        {
                            if(inputs[i].Length>0)block["input"]=JsonNode.Parse(inputs[i].ToString());
                            await Invoke(block.Str("id"),block.Str("name"),block["input"]!.ToJsonString());
                        }
                        blocks.Add(block.DeepClone());
                    }
                    if(type=="message_stop"){completed=true;break;}
                }
                else
                {
                    var choice=e.Items("choices").FirstOrDefault();var delta=choice?["delta"];
                    if(turn.Analyzing&&delta?["content"] is JsonArray parts)
                    {
                        foreach(var part in parts.OfType<JsonObject>())
                            if(part.Str("type")=="text"){text.Append(part.Str("text"));Chunk(part.Str("text"));}
                            else Results.Block(turn.Doc,part);
                    }
                    else {text.Append(delta.Str("content"));Chunk(delta.Str("content"));}
                    reasoning.Append(delta.Str("reasoning_content"));
                    foreach(var piece in delta.Items("tool_calls").OfType<JsonObject>())
                    {
                        int i=piece["index"]!.GetValue<int>();
                        if(!chunks.TryGetValue(i,out var block))
                        {
                            chunks[i]=block=new JsonObject{["type"]="function",["function"]=new JsonObject()};
                            inputs[i]=new();
                        }
                        if(piece["id"]!=null)block["id"]=piece.Str("id");
                        var fn=piece["function"];
                        if(fn?["name"]!=null)block["function"]!["name"]=fn.Str("name");
                        inputs[i].Append(fn.Str("arguments"));
                        if(inputs[i].Length>MapTools.Limit)throw new InvalidDataException();
                    }
                    if(choice.Str("finish_reason")=="tool_calls")
                    {
                        foreach(var (i,block) in chunks)
                        {
                            string args=inputs[i].ToString();
                            block["function"]!["arguments"]=args;
                            await Invoke(block.Str("id"),block["function"].Str("name"),args);blocks.Add(block);
                        }
                        completed=true;break;
                    }
                    if(choice.Str("finish_reason")=="length")throw new IOException("Достигнут лимит ответа Kimi.");
                }
            }
            if(!completed)throw new IOException("Соединение с API оборвалось.");
            previous+=incoming+outgoing;
            if(results.Count==0)return text.ToString();
            if(open)
            {
                foreach(var block in blocks)messages.Add(block!.DeepClone());
                foreach(var result in results)messages.Add(result!.DeepClone());
            }
            else if(claude)
            {
                messages.Add(new JsonObject{["role"]="assistant",["content"]=blocks});
                messages.Add(new JsonObject{["role"]="user",["content"]=results});
            }
            else
            {
                var message=new JsonObject{["role"]="assistant",["content"]=text.ToString(),["tool_calls"]=blocks};
                if(reasoning.Length>0)message["reasoning_content"]=reasoning.ToString();
                messages.Add(message);
                foreach(var result in results)messages.Add(result!.DeepClone());
            }
        }
        throw new IOException("Достигнут предел 64 циклов API. Запустите продолжение.");
    }
}
