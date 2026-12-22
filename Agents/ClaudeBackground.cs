using System.Text.Json.Nodes;

namespace VibeCoder;

// A stream-json "result" ends one model exchange. The CLI may still own running
// tasks and start a fresh exchange on their notification without another prompt.
internal sealed class ClaudeBackground
{
    readonly Dictionary<string,string> running=[];
    readonly HashSet<string> ambient=[];
    bool notified,between;
    internal int Count=>running.Count;
    internal bool AwaitingNext=>between&&Count==0;
    internal string Label=>Count switch
    {
        0=>between?"Claude обрабатывает результат":"",
        1=>"Claude выполняет фоновую задачу",
        _=>$"Claude работает в фоне · задач {Count}"
    };

    static bool Yes(JsonNode? item,string field)=>item?[field]?.GetValueKind()==System.Text.Json.JsonValueKind.True;
    void Start(JsonNode? item)
    {
        string id=item.Str("task_id"),run=item.Str("run_id");
        if(id=="")return;
        if(running.TryGetValue(id,out var prior)&&prior!=""&&string.CompareOrdinal(prior,run)>0)return;
        if(Yes(item,"ambient")){ambient.Add(id);running.Remove(id);return;}
        if(item?["is_backgrounded"]?.GetValueKind()==System.Text.Json.JsonValueKind.False)return;
        ambient.Remove(id);
        running[id]=run;
    }

    internal bool Observe(JsonNode message)
    {
        switch(message.Str("type"))
        {
            case "system":
                switch(message.Str("subtype"))
                {
                    case "background_tasks_changed" when message["tasks"] is JsonArray tasks:
                        // Full snapshot, including changes to ambient or parent status.
                        running.Clear();ambient.Clear();
                        foreach(var entry in tasks)Start(entry);
                        break;
                    case "task_started":
                        Start(message);
                        break;
                    case "task_notification":
                        var id=message.Str("task_id");
                        var run=message.Str("run_id");
                        if(!running.TryGetValue(id,out var prior)||prior!=""&&run!=""&&run!=prior)break;
                        running.Remove(id);
                        if(Yes(message,"ambient"))break;
                        // The notification may arrive just before the previous result.
                        // Its follow-up will start with the next system/init.
                        if(!between&&message.Str("status") is "completed" or "failed")notified=true;
                        return true;
                    case "init":between=notified=false;break;
                    case "status" when between&&message.Str("status")=="requesting":between=false;break;
                }
                break;
            case "user" when message["tool_use_result"] is JsonObject result:
                // Older clients expose background Bash via the structured result.
                var task=result.Str("backgroundTaskId");
                if(task!=""&&!ambient.Contains(task))running.TryAdd(task,"");
                break;
            case "assistant" or "stream_event" or "control_request" when between:
                between=false;break;
        }
        return false;
    }

    internal bool MoreAfterResult()
    {
        between=Count>0||notified;
        notified=false;
        return between;
    }
}
