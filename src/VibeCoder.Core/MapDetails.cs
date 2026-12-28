namespace VibeCoder;

public sealed partial class AnswerMap
{
    static bool ValidRoute(MapRoute? route)
    {
        static bool Offset(MapPoint? point)=>point is not {} p||Math.Abs(p.X)<=500000&&Math.Abs(p.Y)<=500000;
        return route==null||route.Start is >=0 and <=4&&route.End is >=0 and <=4&&Offset(route.First)&&Offset(route.Second);
    }

    MapState ApplySummary(MapState state,List<MapNode> nodes,MapEdit edit)
    {
        var ids=(edit.Selection??[edit.Node]).Distinct().Order().ToArray();
        if(ids.Length is 0 or >Limit||ids.Any(id=>(uint)id>=nodes.Count||nodes[id].Omitted))throw new IOException("Выберите узлы для сводки.");
        int index=state.Summaries.FindIndex(s=>s.Members.Order().SequenceEqual(ids));
        string text=edit.Label?.Trim()??"";
        if(index<0)
        {
            if(text=="")throw new IOException("Сводка не найдена.");
            if(nodes.Count>=Limit)throw new IOException("Достигнут предел числа узлов.");
            state.Parents.Add(0);state.Styles[nodes.Count]=new(text);
            state.Summaries.Add(new(ids,text,nodes.Count));
        }
        else
        {
            var old=state.Summaries[index];
            if(text=="")
            {
                // Removing just the brace keeps the child branches and their contents.
                for(int i=0;i<state.Parents.Count;i++)if(state.Parents[i]==old.Topic)state.Parents[i]=0;
                return state.Removed(Nodes.Count,old.Topic);
            }
            state.Styles[old.Topic]=state.Styles[old.Topic] with{Title=text};
            state.Summaries[index]=old with{Title=text};
        }
        return state;
    }

    static void ApplyDetails(MapState state,List<MapNode> nodes,MapEdit edit)
    {
        var ids=(edit.Selection??[edit.Node]).Distinct().Order().ToArray();
        if(ids.Length is 0 or >Limit||ids.Any(id=>(uint)id>=nodes.Count||nodes[id].Omitted))throw new IOException("Повторите выделение.");
        foreach(int id in ids)
        {
            var style=state.Styles.GetValueOrDefault(id)??new();
            var data=style.Details??new();
            var value=edit.Style?.Details??new();
            data=edit.Target switch
            {
                1=>data with{Tag=value.Tag},
                2=>data with{Progress=value.Progress,Minutes=value.Minutes},
                3 or 4=>ApplySticker(data,edit),
                _=>value with{Bindings=data.Bindings,Anchor=data.Anchor}
            };
            state.Styles[id]=style with{Details=data};
        }
    }

    static bool Line(string? s,int max)=>s!=null&&s.Length<=max&&!s.Any(char.IsControl);
    static int DetailSize(MapDetails? details)
    {
        if(details==null)return 0;
        if(details.Issue is {} stamp&&(!Jira.IssueKey(stamp.Key)||!Line(stamp.Status,90)||
            stamp.Percent is <0 or >100||stamp.Children is <0 or >Limit||stamp.Closed<0||stamp.Closed>stamp.Children))
            throw new IOException("Недопустимый статус задачи Jira.");
        var d=details;
        if(!Line(d.Tag,60)||!Line(d.Zone,48)||d.Progress is <-1 or >100||d.Minutes is <0 or >5256000||
           d.Checklist is not {Length:<=8000}||!Line(d.Url,2048)||!Line(d.Sticker,24)||!Line(d.Illustration,48)||
           !Line(d.Formula,512)||d.Url!=""&&(!Uri.TryCreate(d.Url,UriKind.Absolute,out var uri)||uri.Scheme is not ("http" or "https")))
            throw new IOException("Проверьте параметры темы и адрес ссылки.");
        if(d.Media!=null&&(d.Media.Length>12||d.Media.Any(a=>a==null||!Guid.TryParseExact(a.Id,"N",out _)||
            !Line(a.Name,160)||a.Name.IndexOfAny(['/','\\',':'])>=0||a.Name is "" or "." or ".."||a.Kind is not ("file" or "image" or "audio"))))
            throw new IOException("Некорректное вложение или превышен лимит 12 файлов на узел.");
        if(d.Media?.Any(a=>!double.IsFinite(a.Aspect)||a.Aspect<=0)==true||
            d.Art is { } objects&&(objects.Length>24||objects.Any(a=>a==null||!ValidArt(a,d))))
            throw new IOException("Недопустимый размер или положение объекта.");
        return BindingSize(d)+(d.Art?.Length??0)*80+d.Tag.Length+d.Zone.Length+d.Checklist.Length+d.Formula.Length+d.Url.Length+(d.Media?.Length??0)*200;
    }

    void ValidateExtras(MapState state)
    {
        if(state.ImportedImages is {} imported&&(imported.Count>Limit*12||imported.Any(key=>!Guid.TryParseExact(key,"N",out _))))
            throw new IOException("Некорректный список изображений ответа.");
        int count=Nodes.Count+state.Parents.Count;
        if(state.Zones==null||state.Zones.Count>256||state.Zones.Any(z=>z==null||!ValidZone(z))||
            state.Zones.Select(z=>z.Id).Distinct().Count()!=state.Zones.Count)
            throw new IOException("Некорректная зона на карте.");
        if(state.After==null||state.Summaries==null||state.Serial<0||state.After.Any(x=>x.Key<Nodes.Count||x.Key>=count||x.Value<0||x.Value>=x.Key)||
            state.Summaries.Count>256||state.Summaries.Any(s=>s==null||s.Members is not {Length:>=1 and <=Limit}||
                s.Members.Any(id=>(uint)id>=count)||s.Title is not {Length:<=8000}||s.Title.Any(c=>char.IsControl(c)&&c is not ('\r' or '\n' or '\t')))||state.Summaries.Sum(s=>s.Members.Length)>10000)
            throw new IOException("Некорректные данные сводки или порядка узлов.");
        var owners=new HashSet<int>();
        foreach(var summary in state.Summaries)
        {
            int id=summary.Topic;
            if(id<Nodes.Count||id>=count||state.Parents[id-Nodes.Count]!=0||!owners.Add(id)||state.Floating.ContainsKey(id)||
               summary.Members.Any(m=>m>=id)||summary.Members.Distinct().Count()!=summary.Members.Length||
               state.Styles.GetValueOrDefault(id)?.Title!=summary.Title)
                throw new IOException("Недопустимый узел сводки.");
        }
    }
}
