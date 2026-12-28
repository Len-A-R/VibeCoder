using System.Text.Json.Nodes;

namespace VibeCoder;

internal sealed record AgentChoice(string Label,string Hint);
internal sealed record AgentQuestion(string Key,string Header,string Title,AgentChoice[] Choices,bool Multiple,bool Secret)
{
    internal static AgentQuestion[] Parse(JsonNode? request,bool claude)
    {
        return request.Items("questions").OfType<JsonObject>().Select((q,index)=>{
            var title=q.Str("question") is {Length:>0} question?question:q.Str("title");
            var key=claude?title:q.Str("id") is {Length:>0} id?id:index.ToString();
            var options=q.Items("options").Select(x=>x is JsonObject
                ?new AgentChoice(x.Str("label"),x.Str("description")):new AgentChoice(x?.ToString()??"",""))
                .Where(x=>!string.IsNullOrWhiteSpace(x.Label)).ToArray();
            return new AgentQuestion(key,q.Str("header"),title,options,q.Str("multiSelect")=="true",q.Str("isSecret")=="true");
        }).Where(x=>x.Key!=""&&x.Title!="").ToArray();
    }
    internal static async Task<Dictionary<string,string[]>?> Answer(Turn turn,JsonNode? request,bool claude)
    {
        var questions=Parse(request,claude);
        if(questions.Length==0||turn.Ask==null)return null;
        var survey=new AgentSurvey(Guid.NewGuid().ToString("N"),questions);
        var prompt=turn.Doc.ResearchRun?.Ask(survey);
        Dictionary<string,string[]>? answers;
        try{answers=await turn.Ask(questions);}
        catch{turn.Doc.ResearchRun?.Respond(prompt,null);throw;}
        if(answers!=null&&!questions.Any(q=>q.Secret))
        {
            var doc=turn.Doc;
            if(doc.Live!=""){doc.Add(doc.Agent,doc.Live);doc.Live="";}
            doc.Add(doc.Agent,AgentSurvey.Markup(questions));
            doc.Add("Вы",string.Join("\n",questions.Select(q=>string.Join(", ",answers[q.Key]))));
            turn.AnswerStart=0;
            var current=doc.ResearchRun;
            current?.Respond(prompt??current.ActiveQuestion,doc.History[^1],doc.History[^2].At);
        }
        else turn.Doc.ResearchRun?.Respond(prompt,null);
        return answers;
    }
}

internal sealed record AgentSurvey(string Id,AgentQuestion[] Questions)
{
    internal readonly TaskCompletionSource<Dictionary<string,string[]>?> Response=new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal int Index;
    internal readonly Dictionary<string,string> Text=[];
    internal readonly Dictionary<string,HashSet<int>> Selected=[];
    internal static string Markup(AgentQuestion[] questions)=>string.Join("\n\n",questions.Select(q=>q.Title+
        string.Concat(q.Choices.Select(x=>"\n- "+x.Label))));
    internal string Format(Dictionary<string,string[]> values)=>string.Join("\n\n",
        Questions.Select(q=>q.Title+"\nОтвет — "+string.Join(", ",values[q.Key])));
    public string? OriginalId {get;init;}
    internal string AnalysisKey=>OriginalId??Id;
    internal bool IsSecret=>Questions.Any(q=>q.Secret);
    internal bool Valid(Dictionary<string,string[]>? values)=>values!=null&&values.Count==Questions.Length&&
        Questions.All(q=>values.TryGetValue(q.Key,out var answer)&&answer.Length>0&&(q.Multiple||answer.Length==1)&&
            answer.All(s=>!string.IsNullOrWhiteSpace(s)));
    internal bool Respond(Dictionary<string,string[]>? values)=>
        (values==null||Valid(values))&&Response.TrySetResult(values);
}
