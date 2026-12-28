using System.Text.RegularExpressions;

namespace VibeCoder;

internal sealed partial class AnalysisRun
{
    internal const string Waiting="Ожидает ответа";
    string branch="",cursor="";
    internal string? ActiveQuestion=>latest.Values.LastOrDefault(n=>n.Survey!=null&&n.Status==Waiting)?.Id;

    // A provider can finish its turn with a question followed by a list of choices.
    internal static bool QuestionWithChoices(string text)
    {
        int mark=text.LastIndexOf('?');
        if(mark<0)return false;
        if(text[(mark+1)..].Trim() is "**" or "__")return true;
        if(!text.AsSpan(mark).Contains('\n'))return false;
        var lines=text[(mark+1)..].Split('\n',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries);
        if(lines.Length>0&&lines[0] is "**" or "__")lines=lines[1..];
        return lines.Length>=2&&lines.All(line=>Regex.IsMatch(line,@"^(?:[-*+•]|\d{1,3}[.)]|[а-яА-Яa-zA-Z][.)])\s+\S"));
    }

    internal string? Ask(AgentSurvey survey)
    {
        if(!Enabled||survey.IsSecret)return null;
        string choices=string.Join("\n\n",survey.Questions.Select(q=>q.Title+
            string.Concat(q.Choices.Select(c=>"\n- "+c.Label+(c.Hint==""?"":" — "+c.Hint)))));
        return AskText(survey.AnalysisKey,choices,request.At);
    }
    string? AskText(string survey,string text,DateTime message)
    {
        lock(gate)
        {
            if(!Enabled||string.IsNullOrWhiteSpace(text))return null;
            if(survey!=""&&latest.Values.FirstOrDefault(x=>x.Survey==survey) is {} prior)return prior.Id;
            var title=Safe(text);
            var active=latest.GetValueOrDefault(cursor);
            var node=active is {Kind:"question" or "open",Survey:null}&&
                (title==active.Title||title.StartsWith(active.Title+"\n",StringComparison.Ordinal))?
                active with{Kind="question",Title=title,Message=message}:
                new Finding(Id+"/q"+(++serial),Id,"question",title,message,Parent:cursor==""?branch:cursor);
            Record(node with{Status=Waiting,Survey=survey},true);
            return node.Id;
        }
    }

    internal void Respond(string? id,Entry? reply,DateTime? asked=null)
    {
        lock(gate)
        {
            if(!Enabled||id==null||!latest.TryGetValue(id,out var prompt)||prompt.Status!=Waiting)return;
            Record(prompt with{Status=reply==null?"Пропущен":"Получен ответ",Message=asked??prompt.Message},reply==null);
            if(reply==null)return;
            liveFloor=0;
            string text=reply.Text;
            // A deferred response includes the question in its transport envelope.
            const string separator="\nОтвет — ";
            int split=text.IndexOf(separator,StringComparison.Ordinal);
            if(split>0&&text.LastIndexOf(separator,StringComparison.Ordinal)==split&&prompt.Title.StartsWith(text[..split],StringComparison.Ordinal))
                text=text[(split+separator.Length)..];
            cursor=branch=Id+"/reply"+(++serial);
            Record(new(branch,Id,"reply",Safe(text),reply.At,Parent:id),true);
        }
    }
}
