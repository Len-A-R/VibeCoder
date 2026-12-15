using System.Text.Json.Nodes;

namespace VibeCoder;

internal sealed record AgentQuestion(string Key,string Header,string Title,(string Label,string Hint)[] Choices,bool Multiple,bool Secret)
{
    internal static AgentQuestion[] Parse(JsonNode? request,bool claude)
    {
        return request.Items("questions").OfType<JsonObject>().Select(q=>new AgentQuestion(
            claude?q.Str("question"):q.Str("id"),q.Str("header"),q.Str("question"),
            q.Items("options").OfType<JsonObject>().Select(x=>(x.Str("label"),x.Str("description"))).ToArray(),
            q["multiSelect"]?.GetValue<bool>()==true,q["isSecret"]?.GetValue<bool>()==true))
            .Where(x=>x.Key!=""&&x.Title!="").ToArray();
    }
    internal static Dictionary<string,string[]>? Answer(Turn turn,JsonNode? request,bool claude)
    {
        turn.PendingQuestion=false;
        var questions=Parse(request,claude);
        return questions.Length==0?null:turn.Ask?.Invoke(questions);
    }
}
