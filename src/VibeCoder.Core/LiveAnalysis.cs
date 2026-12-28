using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace VibeCoder;

public enum AnalysisMode { Off, Brief, Standard, Detailed }
public sealed record Evidence(string Target,string Label);
public sealed record Finding(string Id,string Run,string Kind,string Title,DateTime Message,
    string Note="",string Status="",Evidence[]? Links=null,MapBinding? Source=null,string Url="",int Image=-1,string Parent="",string? Survey=null)
{
    [JsonIgnore] public string Label=>Kind switch {
        "task"=>"◎ Задача","question"=>"? Вопрос","open"=>"? Открытый вопрос","fact"=>"◆ Факт",
        "hypothesis"=>"◇ Гипотеза","check"=>"✓ Проверка","conflict"=>"⚠ Противоречие",
        "conclusion"=>"⇒ Вывод","source"=>"▤ Источник","result"=>"↳ Результат",
        "update"=>"＋ Уточнение","reply"=>"↳ Ваш ответ",_=>"› Действие"};
    [JsonIgnore] public string Caption=>Label+(Status==""?"":" · "+Status);
    public bool Visible(AnalysisMode mode)=>mode==AnalysisMode.Detailed||
        Kind=="result"&&Status=="Ответ"||Kind is "task" or "question" or "open" or "fact" or "conclusion" or "update" or "reply"||
        mode==AnalysisMode.Standard&&Kind is not ("action" or "result")&&Status is not ("Опровергнуто" or "Ошибка");
}
public sealed record AnalysisEvent(int Sequence,DateTime At,Finding Item);
public sealed record AnalysisFrame(AnalysisMode Mode,AnalysisEvent[] Events,string Warning="",AnalysisEdits? Edits=null)
{
    public static readonly string[] Names=["Без карты","Краткий","Стандартный","Подробный"];
    public static readonly string[] Relations=["подтверждает","опровергает","противоречит","основано на","уточняет","вызывает","зависит от","требует проверки"];
    public static readonly string[] Commands=["Покажи доказательства","Проверь гипотезу","Изучи подробнее","Исключи из анализа","Добавь замечание","Сопоставь"];
    public static string Prompt(string verb,IEnumerable<Finding> items,string note="")=>
        verb+" "+string.Join(" и ",items.Select(x=>$"«{x.Title}» [{x.Id}]"))+(note==""?"":". "+note);
    public Dictionary<string,Finding> At(int step)
    {
        Dictionary<string,Finding> result=[];
        foreach(var e in Events.Take(step<0?Events.Length:step))result[e.Item.Id]=e.Item;
        return result;
    }
    public static IEnumerable<Finding> Reasons(Dictionary<string,Finding> items,string id)
    {
        // Direction matters: "A confirms B" and "B is based on A" describe the same dependency.
        var next=items.Values.SelectMany(n=>(n.Links??[]).Select(l=>
            l.Label is "подтверждает" or "опровергает" or "уточняет"?(l.Target,n.Id):(n.Id,l.Target))).ToLookup(p=>p.Item1,p=>p.Item2);
        HashSet<string> seen=[id];Queue<string> queue=new();queue.Enqueue(id);
        while(queue.TryDequeue(out var key))
            foreach(var k in next[key])if(seen.Add(k)&&items.TryGetValue(k,out var n)){yield return n;queue.Enqueue(k);}
    }
}

public sealed partial class PageState
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public AnalysisMode AnalysisMode {get;set;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public AnalysisEvent[]? Research {get;set;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? AnalysisWarning {get;set;}
    [JsonIgnore] internal AnalysisRun? ResearchRun;
    internal void AnalysisChanged(bool open=false)
    {
        OnPropertyChanged(nameof(Research));
        if(open)OnPropertyChanged("OpenResearch");
    }
    public AnalysisFrame? AnalysisSnapshot(bool permitted=true)=>!permitted||Research==null?null:new(AnalysisMode,Research,AnalysisWarning??"",ResearchEdits);
    public void SetAnalysis(AnalysisMode mode)
    {
        if(!Enum.IsDefined(mode)||AnalysisMode==mode)return;
        var before=AnalysisMode;AnalysisMode=mode;
        if(ResearchRun!=null)ResearchRun.Switch(before);
        else AnalysisChanged();
        OnPropertyChanged(nameof(AnalysisMode));
    }
    internal Finding? WaitingAnalysis(string survey)
    {
        if(Research is not {Length:>0})return null;
        var lastRun=Research[^1].Item.Run;
        var question=Research.LastOrDefault(e=>e.Item.Run==lastRun&&e.Item.Survey==survey)?.Item;
        return question?.Status==AnalysisRun.Waiting?question:null;
    }
    internal void SkipAnalysis(string survey)
    {
        if(WaitingAnalysis(survey) is not {} question)return;
        if(ResearchRun!=null){ResearchRun.Respond(question.Id,null);return;}
        Research=[..Research!,new(Research!.Length+1,DateTime.UtcNow,question with{Status="Пропущен"})];
        AnalysisChanged();
    }
    internal void RecoverAnalysis()
    {
        if(!Enum.IsDefined(AnalysisMode))AnalysisMode=AnalysisMode.Off;
        if(Research is {Length:0})Research=null;
        if(Research==null)return;
        // Legacy snapshots flattened whitespace and kept only the first 84 characters.
        // Match both the message and its original preview before restoring any content.
        var messages=History.Where(e=>e.Role=="Вы"||e.Role==Agent).ToLookup(e=>e.At);
        for(int i=0;i<Research.Length;i++)
        {
            var e=Research[i];var node=e.Item;
            bool answer=node.Kind=="result"&&node.Status=="Ответ";
            if(!answer&&node.Kind is not ("task" or "update")||node.Title.Length>85)continue;
            var entry=messages[node.Message].FirstOrDefault(m=>m.Role==(answer?Agent:"Вы"));
            if(entry==null)continue;
            var text=answer?ChatText.Answer(entry):entry.Text;
            var preview=text.Short(2048).ReplaceLineEndings(" ").Trim();
            if(new string(preview.Select(c=>char.IsControl(c)?' ':c).ToArray()).Short(84)!=node.Title)continue;
            Research[i]=e with{Item=node with{Title=AnalysisRun.Safe(text)}};
        }
        // Older chats stored a waiting question as an ordinary final result.
        if(Status=="Нужен ответ"&&Research[^1].Item is {Kind:"task",Status:"Нужен ответ"} task&&
            !Research.Any(e=>e.Item.Run==task.Run&&e.Item.Survey!=null))
        {
            var pending=PendingSurvey;
            int at=Array.FindLastIndex(Research,e=>e.Item.Run==task.Run&&e.Item.Kind=="result"&&e.Item.Status=="Ответ");
            if(at>=0&&pending?.IsSecret!=true)
            {
                var old=Research[at];
                var parent=Research.Take(at).LastOrDefault(e=>e.Item.Run==task.Run&&e.Item.Kind is not ("task" or "action"))?.Item.Id??"";
                Research[at]=old with{Item=old.Item with{Kind="question",Status=AnalysisRun.Waiting,Parent=parent,
                    Survey=pending?.AnalysisKey??"",Title=pending==null?old.Item.Title:AnalysisRun.Safe(AgentSurvey.Markup(pending.Questions))}};
            }
        }
        foreach(var item in Research.Where(e=>e.Item.Kind is "task" or "action").GroupBy(e=>e.Item.Id).Select(g=>g.Last().Item))
            if(item.Status=="В работе")Research=[..Research,new(Research.Length+1,DateTime.UtcNow,item with{Status="Прервано"})];
    }
}

// One writer per executing request. Immutable snapshots also serve the device and history views.
internal sealed partial class AnalysisRun(PageState doc,Entry request,Action persist,string? continuation,Finding? answering=null)
{
    internal readonly string Id=continuation??Guid.NewGuid().ToString("N");
    internal readonly bool StartedEnabled=doc.AnalysisMode!=AnalysisMode.Off;
    internal bool Enabled=>doc.AnalysisMode!=AnalysisMode.Off;
    internal DateTime RequestedAt=>request.At;
    internal bool Published {get;private set;}
    readonly object gate=new();
    readonly Dictionary<string,Finding> latest=[];
    int serial,liveFloor;
    long saved;
    public static string Safe(string text)
    {
        var value=text.ReplaceLineEndings("\n").Trim();
        if(Regex.IsMatch(value,@"(?i)password|passwd|secret|bearer |authorization|token\s*[:=]|api[-_ ]?key|private key|sk-[\w-]{12}|парол|://[^/\s]+@|[?&]\w+="))
            return "Содержимое скрыто";
        return new string(value.Select(c=>char.IsControl(c)&&c is not ('\n' or '\t')?' ':c).ToArray());
    }
    internal void Switch(AnalysisMode before)
    {
        lock(gate)
        {
            if(!Enabled)
            {
                foreach(var pending in latest.Values.Where(x=>x.Kind=="action"&&x.Status=="В работе").ToArray())
                    Record(pending with{Status="Сбор остановлен"});
                if(latest.TryGetValue(Id,out var task))Record(task with{Status="Сбор остановлен"},true);
                return;
            }
            if(before!=AnalysisMode.Off){doc.AnalysisChanged();return;}
            if(latest.Count>0)liveFloor=doc.Live.Length;
            bool first=latest.Count==0;
            if(first)
            {
                doc.AnalysisWarning=StartedEnabled?null:"Включено во время ответа. Инструменты анализа доступны со следующего запроса.";
                if(continuation!=null&&doc.Research!=null)
                    foreach(var e in doc.Research.Where(e=>e.Item.Run==Id))latest[e.Item.Id]=e.Item;
                serial=doc.Research?.Length??0;
            }
            var root=latest.GetValueOrDefault(Id)??new Finding(Id,Id,"task",string.IsNullOrWhiteSpace(request.Text)?"Вложение":Safe(request.Text),request.At);
            Record(root with{Status="В работе"},true,first&&continuation==null);
            if(first&&answering!=null)Respond(answering.Id,request);
            else if(continuation!=null&&first)
            {
                branch=latest.Values.LastOrDefault(x=>x.Kind=="reply")?.Id??"";
                Correction(request);
            }
            if(first&&doc.PendingSurvey is {IsSecret:false} offered)Ask(offered);
            if(first&&doc.ActiveSurvey is {IsSecret:false} active)Ask(active);
            if(first&&!StartedEnabled)
            {
                foreach(var e in doc.History.Skip(doc.History.IndexOf(request)+1).ToArray())
                    if(e.Role is "Команда" or "Файлы")Action(e,e.RunningTool?"В работе":"Завершено");
                if(doc.Live.Length>0&&doc.PendingSurvey==null&&doc.ActiveSurvey==null)Result(doc.Live,request.At,"Промежуточный");
            }
        }
    }
    internal void Warning(string text){doc.AnalysisWarning=text;doc.AnalysisChanged();}
    void Record(Finding item,bool flush=false,bool open=false)
    {
        if(latest.GetValueOrDefault(item.Id)==item)return;
        latest[item.Id]=item;
        var log=doc.Research??[];
        doc.Research=[..log,new(log.Length+1,DateTime.UtcNow,item)];
        doc.AnalysisChanged(open);
        if(flush||Environment.TickCount64-saved>750)
        {
            try{persist();saved=Environment.TickCount64;}
            catch(Exception){Warning("Карту не удалось сохранить. Данные остались в памяти.");}
        }
    }
    internal void Correction(Entry entry)
    {
        liveFloor=0;
        lock(gate)if(Enabled)Record(new(Id+"/u"+(++serial),Id,"update",Safe(entry.Text),entry.At,Parent:branch));
    }
    internal void Action(Entry entry,string status)
    {
        if(!Enabled)return;
        lock(gate)
        {
            if(!Enabled)return;
            var text=entry.Text.Split('\n',2)[0];
            if(text.Contains("map_analysis",StringComparison.OrdinalIgnoreCase)||text.Contains("map_ask_user",StringComparison.OrdinalIgnoreCase))return;
            string title=entry.ImportedPictures?.Length>0||text.StartsWith("Просмотр изображения")?"Просмотр изображения":
                Regex.IsMatch(text,@"(?i)\bgit\b")?"Git":Regex.IsMatch(text,@"(?i)jira")?"Jira":
                Regex.IsMatch(text,@"(?i)\b(test|pytest|tests)\b")?"Тесты":
                Regex.IsMatch(text,@"(?i)\b(sql|sqlcmd|psql)\b")?"База данных":
                Regex.IsMatch(text,@"(?i)search|поиск|\brg\b|grep")?"Поиск":
                Regex.IsMatch(text,@"(?i)read|Get-Content|\bcat\b")?"Чтение файла":entry.Role;
            var key=Id+"/a"+entry.At.Ticks;
            if(latest.TryGetValue(key,out var old)&&old.Status=="Сбор остановлен")return;
            Record(new(key,Id,"action",title,entry.At,Status:status,Image:entry.ImportedPictures?.Length>0?0:-1,Parent:old?.Parent??branch));
        }
    }
    internal void Answer(int start,DateTime at)
    {
        int from=Math.Max(start,liveFloor);
        if(!Enabled||from>=doc.Live.Length)return;
        var text=doc.Live[from..];
        if(doc.PendingSurveys is {Length:>0} offered)
        {
            foreach(var survey in offered)
            {
                Ask(survey);
                text=AsyncQuestions.WithoutCard(text,survey);
                if(text.Trim()==AgentSurvey.Markup(survey.Questions))text="";
            }
            if(text.Trim()!="")Result(text,at,"Промежуточный");
            return;
        }
        if(doc.Status=="Нужен ответ")AskText("",ChatText.Clean(text),at);
        else Result(text,at,"Ответ");
    }
    void Result(string text,DateTime at,string status)
    {
        lock(gate)if(Enabled&&text.Trim()!="")Record(new(Id+"/r"+(++serial),Id,"result",Safe(ChatText.Clean(text)),at,Status:status,Parent:branch));
    }
    internal void Publish(Finding node)
    {
        lock(gate)
        {
            if(!Enabled)throw new IOException("Сбор отключён.");
            if(branch!=""&&!latest.ContainsKey(node.Id)&&(node.Parent==""||node.Parent==latest[branch].Parent))
                node=node with{Parent=branch};
            if(node.Parent!=""&&(!latest.ContainsKey(node.Parent)||node.Parent==node.Id))
                throw new IOException("Сначала опубликуйте родительский узел.");
            int depth=0;
            for(var key=node.Parent;key!="";key=latest[key].Parent)
                if(++depth>60)throw new IOException("Слишком глубокая ветвь анализа.");
            if(latest.GetValueOrDefault(node.Id)?.Survey!=null)
                throw new IOException("Опрос сохранён. Для продолжения создайте новый узел.");
            if(node.Run!=Id||node.Id==Id||!node.Id.StartsWith(Id+"/n")||node.Links?.Any(l=>
                !AnalysisFrame.Relations.Contains(l.Label)||!latest.ContainsKey(l.Target)||l.Target==node.Id)==true)
                throw new IOException("Неизвестное основание или связь.");
            if(latest.TryGetValue(node.Id,out var prior))
            {
                if(node.Parent!=""&&node.Parent!=prior.Parent)throw new IOException("Нельзя менять родителя опубликованной темы.");
                if(prior.Source!=null&&node.Source!=null&&prior.Source.Same(node.Source))
                    node=node with{Source=node.Source with{Id=prior.Source.Id}};
                node=node with{Parent=prior.Parent,Links=(prior.Links??[]).Concat(node.Links??[]).Distinct().ToArray(),
                    Source=node.Source??prior.Source,Url=node.Url==""?prior.Url:node.Url,Note=node.Note==""?prior.Note:node.Note};
                if(node.Title==prior.Title&&node.Kind==prior.Kind&&node.Note==prior.Note&&node.Status==prior.Status&&
                    node.Source==prior.Source&&node.Url==prior.Url&&node.Links.SequenceEqual(prior.Links??[]))return;
            }
            if(node.Kind=="conclusion"&&node.Source==null&&node.Url=="")
            {
                var all=new Dictionary<string,Finding>(latest){[node.Id]=node};
                if(!AnalysisFrame.Reasons(all,node.Id).Any(x=>x.Kind is "fact" or "check" or "source"&&x.Status is not ("Ошибка" or "Отменено" or "Опровергнуто")))
                    throw new IOException("Для вывода укажите основания или оставьте открытый вопрос.");
            }
            Published=true;cursor=node.Id;Record(node,true);
        }
    }
    internal void Finish(string status)
    {
        lock(gate)
        {
            if(!Enabled||!latest.TryGetValue(Id,out var task))return;
            foreach(var action in latest.Values.Where(x=>x.Kind=="action"&&x.Status=="В работе").ToArray())
                Record(action with{Status=status=="Остановлен"?"Отменено":"Прервано"});
            if(status!="Нужен ответ")
                foreach(var pending in latest.Values.Where(x=>x.Survey!=null&&x.Status==Waiting).ToArray())
                    Record(pending with{Status="Прервано"});
            Record(task with{Status=status},true);
        }
    }
}
