using System.Text.Json;

namespace VibeCoder.Runtime;

// Each sheet has its own existing board storage key, source list, undo journal and edit token.
// Only the document appears in the project sidebar. Its first sheet retains the legacy key.
public sealed record SheetTab(string Id,string Title,string Version,bool Files=false,bool Deleted=false,bool Analysis=false);
public sealed record SheetBook(string Revision,string Update,SheetTab[] Tabs,string UndoMove="")
{
    public static SheetBook Of(BoardInfo info)=>info.Book??new(info.Version,info.Version,[new(info.Id,"Лист 1",info.Version,info.Files)]);
}

public sealed partial class ProjectMaps
{
    static bool CanOpen(BoardInfo owner,string id,bool files)=>(files||!owner.Files)&&
        owner.Book?.Tabs.Any(t=>t.Id==id&&!t.Deleted)==true;
    static bool Accessible(Store db,string folder,BoardInfo info,bool files)
    {
        if(info.Parent=="")return info.Book==null||CanOpen(info,info.Id,files);
        return db.Get(Prefix(folder)+info.Parent) is {} source&&JsonSerializer.Deserialize<Saved>(source) is {} home&&CanOpen(home.Info,info.Id,files);
    }
    sealed record Transfer(string From,string Added,Dictionary<string,Saved> Before,Dictionary<string,string> Versions);
    static string UndoKey(string key)=>"sheet-move/"+key;
    Saved Read(string id)
    {
        if(!AnswerMap.BoardId(id)||db.Get(Prefix(folder)+id) is not {} text||JsonSerializer.Deserialize<Saved>(text) is not {} saved||
           saved.Info.Files&&!files)throw new IOException("Лист недоступен.");
        return saved;
    }
    static void Redirect(MapState state,Dictionary<string,string> ids)
    {
        foreach(var (n,s) in state.Styles.ToArray())
            if(s.Details is {Bindings:{} links} d)
                state.Styles[n]=s with{Details=d with{Bindings=links.Select(b=>b.Kind=="map"&&ids.TryGetValue(b.Target,out var id)?b with{Target=id}:b).ToArray()}};
    }
    Reply ImportBook(Request r,Saved home,MapJobs jobs,Preferences prefs,bool mobile,IAgent? agent)
    {
        if(r.Sheets is not {Length:>0} pages)throw new IOException("Документ пуст.");
        new MapDocument(home.Info.Title,pages[0]?.State!,pages).Validate();
        var ids=pages.ToDictionary(p=>p.Id,p=>p==pages[0]?home.Info.Id:"board-"+Token());
        var tabs=new List<SheetTab>();
        var writes=new Dictionary<string,string>();
        foreach(var page in pages)
        {
            string id=ids[page.Id];
            var state=page.State.Copy();state.Revision=0;Redirect(state,ids);
            if(!state.Styles.TryGetValue(0,out var root)||root.Title=="")
                state.Styles[0]=(root??new()) with{Title=page.Title};
            var info=home.Info with{Id=id,Title=page.Title,Parent=home.Info.Id,Version=Token()};
            tabs.Add(new(id,page.Title,info.Version));
            if(id==home.Info.Id)home=home with{Info=home.Info with{Version=info.Version},Anchors=["root"],State=state};
            else writes[Prefix(folder)+id]=JsonSerializer.Serialize(new Saved(info,[],["root"],state));
        }
        home=home with{Info=home.Info with{Book=new(Token(),Token(),tabs.ToArray())}};
        db.SaveMap(Prefix(folder)+home.Info.Id,JsonSerializer.Serialize(home),null,null,related:writes);
        return Dispatch(new("board-open",BoardId:home.Info.Id){Rights=r.Rights},false,jobs,prefs,mobile,agent);
    }

    Reply ChangeBook(Request r,Saved home,MapJobs jobs,Preferences prefs,bool mobile,IAgent? agent)
    {
        var book=SheetBook.Of(home.Info);
        if(book.Revision!=r.Version)throw new IOException("Список листов изменился. Обновите карту.");
        var tabs=book.Tabs.ToList();
        var index=tabs.FindIndex(t=>t.Id==r.Id);
        if(index<0||tabs[index].Deleted!=(r.Text=="restore"))throw new IOException("Лист недоступен.");
        var tab=tabs[index];
        var selected=tab.Id;
        var source=selected==home.Info.Id?home:Read(selected);
        string name=r.Title?.Trim()??"";
        var writes=new Dictionary<string,string>();
        var undo=book.UndoMove;
        var undoKey=UndoKey(Prefix(folder)+home.Info.Id);
        void Unique()
        {
            if(name.Length is 0 or >100||name.Any(char.IsControl))throw new IOException("Введите название листа до 100 символов.");
            if(tabs.Any(t=>(t.Id!=tab.Id||r.Text!="rename")&&t.Title.Equals(name,StringComparison.OrdinalIgnoreCase)))
                throw new IOException("Такое имя уже занято, в том числе в корзине.");
        }
        switch(r.Text)
        {
            case "analysis":case "new":case "duplicate":case "copy":case "move":
                if(r.Text=="analysis")
                {
                    if(tabs.FirstOrDefault(t=>t.Analysis&&!t.Deleted) is {} existing)
                        return Dispatch(new("board-open",BoardId:existing.Id){Rights=r.Rights},false,jobs,prefs,mobile,agent);
                    name="Анализ";
                    for(int i=2;tabs.Any(t=>t.Title.Equals(name,StringComparison.OrdinalIgnoreCase));i++)name="Анализ "+i;
                }
                if(name=="")
                {
                    int number=1;
                    var names=tabs.Select(t=>t.Title).ToHashSet(StringComparer.OrdinalIgnoreCase);
                    do{name="Лист "+number++;}while(names.Contains(name));
                }
                Unique();
                selected="board-"+Token();
                var info=new BoardInfo(selected,name,home.Info.Group,false,0,Token(),DateTime.UtcNow,false,home.Info.Id);
                var state=new MapState{Design=source.State.Design,Arrangement=source.State.Arrangement};
                state.Styles[0]=new(name);
                var child=new Saved(info,[],["root"],state);
                if(r.Text=="duplicate")
                {
                    var copy=source.State.Copy();copy.Revision=0;
                    if(!copy.Styles.TryGetValue(0,out var root)||root.Title=="")copy.Styles[0]=(root??new()) with{Title=source.Info.Title};
                    Redirect(copy,new(){{tab.Id,selected}});
                    child=source with{Info=info with{Files=tab.Files,Count=source.Sources.Length},State=copy};
                }
                if(r.Text is "move" or "copy")
                {
                    if(source.Info.Version!=r.MapVersion)throw new IOException("Исходный лист изменился.");
                    var before=source;
                    (source,child)=SplitSheet(source,child,r);
                    if(r.Text=="move")
                    {
                        var saved=new Dictionary<string,Saved>{{tab.Id,before}};
                        var versions=new Dictionary<string,string>{{tab.Id,source.Info.Version},{selected,info.Version}};
                        var moved=child.State.Styles.Values.Select(s=>s.Details?.Anchor??"").Where(k=>k!="").ToHashSet();
                        bool Retarget(MapState value)
                        {
                            bool changed=false;
                            foreach(var (n,style) in value.Styles.ToArray())
                            {
                                bool Match(MapBinding b)=>b.Kind=="map"&&b.Target==tab.Id&&moved.Contains(b.Node);
                                if(style.Details is not {Bindings:{} links} data||!links.Any(Match))continue;
                                value.Styles[n]=style with{Details=data with{Bindings=links.Select(b=>Match(b)?b with{Target=selected}:b).ToArray()}};
                                changed=true;
                            }
                            return changed;
                        }
                        Retarget(child.State);Retarget(source.State);
                        for(int j=0;j<tabs.Count&&moved.Count>0;j++)
                        {
                            if(index==j)continue;
                            var other=tabs[j].Id==home.Info.Id?home:Read(tabs[j].Id);
                            var value=other.State.Copy();
                            if(!Retarget(value))continue;
                            saved[other.Info.Id]=other;value.Revision++;
                            var version=versions[other.Info.Id]=Token();
                            tabs[j]=tabs[j] with{Version=version};
                            other=other with{State=value,Info=other.Info with{Version=version,Updated=DateTime.UtcNow}};
                            if(other.Info.Id==home.Info.Id)home=other;
                            else writes[Prefix(folder)+other.Info.Id]=JsonSerializer.Serialize(other);
                        }
                        undo=selected;
                        writes[undoKey]=JsonSerializer.Serialize(new Transfer(tab.Id,selected,saved,versions));
                        tabs[index]=tab with{Version=source.Info.Version};
                        if(tab.Id==home.Info.Id)home=source;
                        else writes[Prefix(folder)+tab.Id]=JsonSerializer.Serialize(source);
                    }
                }
                tabs.Insert(index+1,new(selected,name,info.Version,child.Info.Files,Analysis:r.Text=="analysis"));
                writes[Prefix(folder)+selected]=JsonSerializer.Serialize(child);
                break;
            case "undo-move":
                if(undo==""||db.Get(undoKey) is not {} snapshot||JsonSerializer.Deserialize<Transfer>(snapshot) is not {} move||
                   move.Added!=undo||move.Versions.Any(p=>!tabs.Any(t=>t.Id==p.Key&&t.Version==p.Value&&!t.Deleted)||jobs.ActiveOn(p.Key)))
                    throw new IOException("Один из листов уже изменился или занят. Перенос нельзя отменить.");
                foreach(var (key,prior) in move.Before)
                {
                    var current=Read(key);
                    var restored=prior with{Info=current.Info with{Version=Token(),Updated=DateTime.UtcNow}};
                    restored.State.Revision=current.State.Revision+1;
                    int atIndex=tabs.FindIndex(t=>t.Id==key);
                    tabs[atIndex]=tabs[atIndex] with{Version=restored.Info.Version};
                    if(key==home.Info.Id)home=restored;
                    else writes[Prefix(folder)+key]=JsonSerializer.Serialize(restored);
                }
                int dropped=tabs.FindIndex(t=>t.Id==move.Added);
                tabs[dropped]=tabs[dropped] with{Deleted=true};
                selected=move.From;undo="";writes[undoKey]="";break;
            case "rename":
                Unique();tabs[index]=tab with{Title=name};break;
            case "reorder":
                if(!int.TryParse(r.Ticket,out int at)||(uint)at>=tabs.Count)throw new IOException("Неверная позиция листа.");
                tabs.RemoveAt(index);tabs.Insert(at,tab);break;
            case "delete":
                if(!r.Accept||tabs.Count(t=>!t.Deleted)<2)throw new IOException("В документе должен остаться хотя бы один лист.");
                if(jobs.ActiveOn(tab.Id))throw new IOException("Сначала завершите задачу агента на листе.");
                tabs[index]=tab with{Deleted=true};
                selected=tabs.Skip(index).Concat(tabs).First(t=>!t.Deleted).Id;break;
            case "restore":tabs[index]=tab with{Deleted=false};break;
            default:throw new IOException("Неизвестная команда листа.");
        }
        home=home with{Info=home.Info with{Book=new(Token(),Token(),tabs.ToArray(),undo),Updated=DateTime.UtcNow,Files=tabs.Any(t=>t.Files)}};
        db.SaveMap(Prefix(folder)+home.Info.Id,JsonSerializer.Serialize(home),null,null,related:writes);
        return Dispatch(new("board-open",BoardId:selected){Rights=r.Rights},false,jobs,prefs,mobile,agent);
    }

    (Saved,Saved) SplitSheet(Saved source,Saved target,Request request)
    {
        int root=request.Map?.Node??-1;
        var parts=source.Sources.Select(s=>Resolve(s)??throw new IOException("Один из источников листа недоступен.")).ToArray();
        var original=AnswerMap.Project(source.Info.Title,parts.Select(p=>new MapSource(p.Text,p.At)).ToArray(),parts.Select(p=>p.Title).ToArray());
        var state=source.State.Copy();
        if(!Anchors(original,parts).SequenceEqual(source.Anchors))throw new IOException("Обновите источники и сохраните лист.");
        var nodes=original.Edited(state).Nodes;
        if(root<=0||root>=nodes.Count||nodes[root].Omitted)throw new IOException("Выберите дочернюю ветвь.");
        var ids=new Dictionary<int,int>();
        void Visit(int n)
        {
            if(nodes[n].Omitted||!ids.TryAdd(n,ids.Count))return;
            foreach(int child in nodes[n].Children)Visit(child);
        }
        Visit(root);
        foreach(var summary in state.Summaries)
        {
            if(summary.Members.All(ids.ContainsKey))Visit(summary.Topic);
            else if(ids.ContainsKey(summary.Topic)||summary.Members.Any(ids.ContainsKey))
                throw new IOException("Ветвь пересекает сводку. Выберите более крупную ветвь.");
        }
        bool Inside(int n)=>ids.ContainsKey(n);
        if(state.Styles.Where(p=>p.Value.Region!="").GroupBy(p=>p.Value.Region).Any(g=>g.Any(p=>Inside(p.Key))&&g.Any(p=>!Inside(p.Key))))
            throw new IOException("Ветвь пересекает группу. Перенесите группу целиком.");
        bool move=request.Text=="move";
        void Connect(int from,int to,string caption)
        {
            if(Inside(from)==Inside(to)||!move&&!Inside(from))return;
            var dest=state.Styles.GetValueOrDefault(to)??new();
            var data=dest.Details??new();
            string anchor=data.Anchor==""?Token():data.Anchor;
            if(!move&&data.Anchor=="")throw new IOException("Сначала создайте адреса внешних узлов или перенесите всю ветвь.");
            state.Styles[to]=dest with{Details=data with{Anchor=anchor}};
            var style=state.Styles.GetValueOrDefault(from)??new();
            var d=style.Details??new();
            var link=new MapBinding(Token(),"map",Inside(to)?target.Info.Id:source.Info.Id,
                (caption==""?nodes[to].Title:caption).ReplaceLineEndings(" ").Short(100),Node:anchor);
            if(d.Bindings?.Any(b=>b.Same(link))!=true)
                state.Styles[from]=style with{Details=d with{Bindings=[..d.Bindings??[],link]}};
        }
        foreach(var edge in state.Links)Connect(edge.From,edge.To,edge.Label);
        foreach(var (id,s) in state.Styles.ToArray())
            if(s.Details?.Reference is {Kind:"node"} link)Connect(id,link.Node,"");
        var flat=state.Copy();flat.Parents.Clear();
        var split=new MapState{Design=state.Design,Arrangement=state.Arrangement,Serial=state.Serial};
        split.Import(flat,nodes.Count,ids.Count,n=>ids.TryGetValue(n,out int v)?v:null);
        split.Origins.Clear();split.ChildOrder.Clear();split.ParentOverrides.Clear();split.After.Clear();
        split.Offsets.Remove(0);split.Floating.Remove(0);
        foreach(var (old,n) in ids)
        {
            if(n!=0)split.Parents.Add(ids.GetValueOrDefault(nodes[old].Parent));
            var style=split.Styles.GetValueOrDefault(n)??new();
            if(style.Details?.Reference is {Kind:"source"})style=style with{Details=style.Details with{Reference=null}};
            split.Styles[n]=style with{Title=nodes[old].EditTitle};
            if(state.Guard(nodes,old)==MapProtection.Branch)split.Protection[n]=MapProtection.Branch;
        }
        AnswerMap.Project(target.Info.Title,[],[]).Validate(split);
        if(move)
        {
            var stub=new MapBinding(Token(),"map",target.Info.Id,target.Info.Title);
            var prior=state.Styles.GetValueOrDefault(root);
            state.Styles[root]=new(nodes[root].EditTitle,Details:new(Bindings:[stub],Anchor:prior?.Details?.Anchor??""));
            state.Links.RemoveAll(l=>Inside(l.From)||Inside(l.To));
            var removed=ids.Keys.Where(n=>n!=root).ToArray();
            if(removed.Length>0)state=original.Apply(state,new("delete-set",Selection:removed));
            else state.Revision++;
            original.Validate(state);
            source=source with{Info=source.Info with{Version=Token(),Updated=DateTime.UtcNow},State=state};
        }
        return (source,target with{State=split});
    }
}
