using System.Text.Json;
using System.Text.Json.Nodes;

namespace VibeCoder.Runtime;

// One session is a capability for one already opened document. Transports cannot substitute
// a folder, a database key, a file name or an arbitrary MapEdit.
public sealed partial class MapCommandSession
{
    readonly AnswerMap original;
    readonly Func<MapState> read;
    readonly Func<MapEdit,CancellationToken,Task<MapState>> save;
    readonly Dictionary<string,MapReceipt> replies=[];
    readonly Dictionary<string,string> aliases=[];
    readonly List<(int Revision,MapEffect Change)> history=[];
    readonly SemaphoreSlim serial=new(1,1);
    readonly int scope;
    readonly int[] selection;
    readonly string? scopeKey;
    int seen,bytes;
    public string SessionId {get;}=Guid.NewGuid().ToString("N");
    public string MapId {get;}
    public int Next {get;private set;}=1;
    public MapGrant Grants {get;}
    public Func<MapBinding,CancellationToken,Task<MapBinding>>? Verify {get;init;}
    public Func<MapBinding,string>? Status {get;init;}
    public Func<CancellationToken,Task<JiraTree>>? JiraSource {get;init;}
    public MapAuthor? Author {get;init;}
    public bool Preview {get;init;}
    public MapMaterial[] Materials {get;init;}=[];
    public MapProjectReader? Project {get;init;}
    public bool AllowCodeBinding {get;init;}=true;
    public bool IncludeContent {get;init;}=true;
    public Func<string,CancellationToken,Task<string>>? Ask {get;init;}
    public Action<long>? Usage {get;init;}
    public Action<bool>? Connection {get;init;}
    public MapCommand? FailedCommand {get;private set;}
    public Task<MapReceipt> Retry(CancellationToken cancel)
    {
        if(FailedCommand is not {} cmd)throw new IOException("Нет команды для повтора.");
        return Execute(cmd with{Sequence=Next,CommandId=Guid.NewGuid().ToString("N")},cancel);
    }
    public Func<bool>? Paused {get;init;}
    public Func<string?>? Guidance {get;init;}
    public bool NativeCorrection {get;internal set;}
    public Func<string>? PendingCorrection {get;init;}
    public Action<string>? ConfirmedCorrection {get;init;}
    public event Action<MapEffect>? Applied;
    public MapCommandSession(string mapId,AnswerMap map,Func<MapState> read,Func<MapEdit,CancellationToken,Task<MapState>> save,
        MapGrant grants,int scope=0,int[]? selection=null)
    {
        original=map.Original;MapId=mapId;this.read=read;this.save=save;Grants=grants;
        this.scope=scope;this.selection=selection??[];
        var state=observed=read();seen=state.Revision;scopeKey=state.AgentKeys.GetValueOrDefault(scope);
    }
    public IEnumerable<MapTool> Tools=>MapTools.All.Values.Where(t=>
        (Grants.HasFlag(t.Grant)||t.Name=="map_bind_code"&&Project!=null&&Grants.HasFlag(MapGrant.Code|MapGrant.Edit))&&
        (!t.Name.StartsWith("map_project_",StringComparison.Ordinal)||Project!=null&&
            (Project.Full||t.Name is not ("map_project_repos" or "map_project_history"))&&
            (IncludeContent||t.Name!="map_project_issue"))&&
        (AllowCodeBinding||t.Name!="map_bind_code")&&
        (Ask!=null||t.Name!="map_ask_user")&&
        (Materials.Length!=0||t.Name is not ("map_list_sources" or "map_read_source" or "map_find_source"))&&
        (JiraSource!=null||t.Name is not ("map_get_jira_tree" or "map_import_jira_tree"))&&
        (IncludeContent||t.Name.StartsWith("map_project_",StringComparison.Ordinal)||t.Name is "map_list_sources" or "map_read_source" or "map_find_source" or "map_get_jira_tree" or "map_import_jira_tree" or "map_save" or "map_get_capabilities" or "map_progress" or "map_add_node" or "map_add_nodes" or "map_add_floating_node" or "map_add_relation" or "map_create")&&
        (scope==0||t.Name is not ("map_create" or "map_rename" or "map_set_layout" or "map_set_theme" or "map_add_floating_node"
            or "map_add_summary" or "map_update_summary" or "map_delete_summary" or "map_add_zone" or "map_update_zone" or "map_delete_zone" or "map_delete_node"))&&
        (Verify!=null||!t.Name.StartsWith("map_bind_")));
    public async Task<MapReceipt> Execute(MapCommand cmd,CancellationToken cancel)
    {
        await serial.WaitAsync(cancel);
        try
        {
            cancel.ThrowIfCancellationRequested();
            var state=read();ObserveExternal(state);
            MapReceipt Fail(string code,string text,bool retry=false)=>new(cmd.CommandId??"",false,read().Revision,
                Error:new(code,text,read().Revision,retry));
            if(cmd.SessionId!=SessionId||string.IsNullOrWhiteSpace(cmd.CommandId)||cmd.CommandId.Length>120)
                return Fail("SESSION","Неверный сеанс или идентификатор команды.");
            if(replies.TryGetValue(cmd.CommandId,out var prior))return prior;
            if(cmd.Sequence!=Next)return Fail("SEQUENCE","Ожидается команда "+Next,true);
            if(Next>4096||bytes>16*1024*1024)return Fail("LIMIT","Запустите продолжение в новом сеансе.");
            MapReceipt result;
            try
            {
                if(cmd.Arguments==null||cmd.Arguments.ToJsonString().Length>MapTools.Limit||cmd.Tool==null||!MapTools.All.TryGetValue(cmd.Tool,out var tool))
                    throw new IOException("Недопустимый инструмент или размер команды.");
                MapTools.Validate(cmd.Arguments,tool.Schema);
                if(cmd.Arguments["mapId"] is {} map&&map.ToString()!=MapId||!Tools.Contains(tool))
                    result=Fail("DENIED","Действие вне разрешённой карты или области.");
                else if(tool.Grant!=MapGrant.Read&&cmd.Arguments["revision"] is {} rev&&rev.GetValue<int>()!=state.Revision)
                    result=Fail("NODE_CHANGED","Карта изменилась. Сначала запросите map_get_structure.",true);
                else
                {
                    if(scope!=0&&scopeKey==null&&seen!=state.Revision&&original.Custom(scope))
                        return Fail("SCOPE_CHANGED","Повторно выберите ветвь после изменения карты.");
                    result=await Perform(cmd,state,cancel);
                }
            }
            catch(MapConflict e){result=Fail(e.Code,e.Message,e.Code=="NODE_CHANGED");}
            catch(Exception e) when(e is IOException or ArgumentException or InvalidOperationException or JsonException or OverflowException)
            {result=Fail(read().Revision==state.Revision?"INVALID":"NODE_CHANGED",e.Message.Short(280),true);}
            if(!NativeCorrection&&Guidance?.Invoke() is {Length:>0} note)result=result with{Guidance=note};
            if(result.Error?.Retryable==true)FailedCommand=cmd;
            else if(result.Success&&FailedCommand?.Tool==cmd.Tool)FailedCommand=null;
            replies.Add(cmd.CommandId,result);Next++;
            bytes+=JsonSerializer.SerializeToUtf8Bytes(result,MapTools.Json).Length;
            return result;
        }
        finally{serial.Release();}
    }

    async Task<MapReceipt> Perform(MapCommand command,MapState state,CancellationToken cancel)
    {
        var before=state;
        var map=original.Edited(state);
        var nodes=map.Nodes;
        var a=command.Arguments;
        string tool=command.Tool;
        int root=scopeKey==null?scope:state.AgentKeys.FirstOrDefault(x=>x.Value==scopeKey,new(-1,"")).Key;
        bool Valid(int id)=>(uint)id<nodes.Count&&!nodes[id].Omitted;
        if(!Valid(root))throw new IOException("Выбранная ветвь недоступна.");
        bool Allowed(int id)
        {
            if(!Valid(id))return false;
            for(int p=id;p>=0;p=nodes[p].Parent)if(p==root)return true;
            return false;
        }
        string Key(int id)=>id==root?"root":state.AgentKeys.GetValueOrDefault(id)??"n"+id;
        var keys=nodes.Where(n=>Allowed(n.Id)).ToDictionary(n=>Key(n.Id),n=>n.Id);
        var pending=new Dictionary<string,string>();
        int Id(string name)
        {
            string key=pending.GetValueOrDefault(name)??aliases.GetValueOrDefault(name)??name;
            if(!IncludeContent&&key!="root"&&!pending.ContainsValue(key)&&!aliases.ContainsValue(key))
                throw new IOException("Содержимое карты не предоставлено.");
            return keys.TryGetValue(key,out int id)?id:throw new IOException("Узел вне области или не найден: "+name.Short(60));
        }
        int Node(string field)=>Id(a.Str(field));
        int[] Set()=>a["nodeIds"]!.AsArray().Select(i=>Id(i!.ToString())).Distinct().ToArray();
        int Integer(string key,int fallback=0)=>a[key]?.GetValue<int>()??fallback;
        string Title(JsonObject obj)
        {
            string title=obj.Str("title").Trim();
            if(title==""||title.Any(c=>char.IsControl(c)&&c is not ('\r' or '\n' or '\t')))throw new IOException("Введите заголовок.");
            return title;
        }
        MapStyle Styled(MapStyle style,JsonObject? settings)
        {
            if(settings==null)return style;
            if(!Grants.HasFlag(MapGrant.Style))throw new IOException("Оформление не разрешено.");
            var d=style.Design??new();
            if(settings["fill"]!=null)d=d with{FillColor=settings.Str("fill"),Fill=2};
            var text=d.Text??new();
            if(settings["color"]!=null)text=text with{Color=settings.Str("color")};
            if(settings["bold"]!=null)text=text with{Weight=settings["bold"]!.GetValue<bool>()?3:1};
            return style with{Design=d with{Text=text}};
        }
        string Register(int id,JsonObject obj)
        {
            string key=Guid.NewGuid().ToString("N");
            state.AgentKeys[id]=key;keys[key]=id;
            if(obj["clientId"]!=null)
            {
                string alias=obj.Str("clientId");
                if(string.IsNullOrWhiteSpace(alias)||alias.Length>80||keys.ContainsKey(alias)||aliases.ContainsKey(alias)||!pending.TryAdd(alias,key))
                    throw new IOException("Повторный или недопустимый clientId.");
            }
            return key;
        }
        int initial=state.Revision,focus=-1,other=-1,added=0;
        string? assigned=null;
        JsonNode? data=null;
        void Output(object value)=>data=JsonSerializer.SerializeToNode(value,MapTools.Json);
        void Apply(MapEdit edit)=>state=original.Apply(state,edit);
        int target=a["nodeId"]!=null?Node("nodeId"):root;
        var style=state.Styles.GetValueOrDefault(target)??new();
        var details=style.Details??new();
        string text=a.Str("text");
        int newLinks=0,newBindings=0;
        bool view=false;
        object Topic(int id)=>new{id=Key(id),parent=id==root?null:Key(nodes[id].Parent),title=nodes[id].Title.Short(240),
            children=nodes[id].Children.Count,protection=state.Guard(nodes,id).ToString(),comment=state.Styles.GetValueOrDefault(id)?.Comment.Short(220)};
        void Page(IEnumerable<int> ids)
        {
            var list=ids.Where(Allowed).Skip(Math.Max(0,Integer("offset"))).Take(100).Select(Topic).ToArray();
            Output(list);
        }
        switch(tool)
        {
            case "map_ask_user":
                if(string.IsNullOrWhiteSpace(text))throw new IOException("Введите вопрос.");
                Output(new{answer=await Ask!(text,cancel)});break;
            case "map_project_issue":
                if(!state.Bindings().Any(x=>Allowed(x.Node)&&x.Binding.Kind=="jira"&&x.Binding.Target==a.Str("key")))
                    throw new IOException("Выберите задачу Jira, связанную с доступным узлом.");
                goto case "map_project_read";
            case "map_project_list":case "map_project_find":case "map_project_search":case "map_project_read":
            case "map_project_repos":case "map_project_history":
                Output(await Project!.Read(tool,a,cancel));break;
            case "map_list_sources":
                Output(Materials.Select((source,index)=>new{index,source.Title,source.Kind,source.First,length=source.Text.Length}));break;
            case "map_read_source":case "map_find_source":
            {
                int index=Integer("index"),offset=Integer("offset");
                if((uint)index>=Materials.Length)throw new IOException("Источник не выбран.");
                var source=Materials[index];
                if((uint)offset>source.Text.Length)throw new IOException("Недопустимое смещение.");
                if(tool=="map_find_source")
                {
                    offset=source.Text.IndexOf(a.Str("query"),offset,StringComparison.OrdinalIgnoreCase);
                    if(offset<0){Output(new{found=false});break;}
                }
                int line=source.First+source.Text.AsSpan(0,offset).Count('\n');
                int end=Math.Min(offset+12000,source.Text.Length);
                if(end>offset&&char.IsHighSurrogate(source.Text[end-1]))end--;
                Output(new{source.Title,source.Kind,line,offset,next=end==source.Text.Length?-1:end,text=source.Text[offset..end]});break;
            }
            case "map_get_jira_tree":
            {
                var tree=await JiraSource!(cancel);
                var items=tree.Items.Skip(Math.Max(0,Integer("offset"))).Take(100).ToArray();
                var visible=items.Select(i=>i.Key).ToHashSet();
                Output(new{total=tree.Items.Length,items,links=tree.Links.Where(l=>visible.Contains(l.From)),tree.External});
                break;
            }
            case "map_import_jira_tree":
            {
                var tree=await JiraSource!(cancel);
                cancel.ThrowIfCancellationRequested();
                var merged=MapJiraTree.Merge(original,state,tree,root);
                added=merged.Parents.Count-state.Parents.Count;
                newLinks=Math.Max(0,merged.Links.Count-state.Links.Count);
                newBindings=merged.Bindings().Count()-state.Bindings().Count();
                state=merged;focus=root;
                Output(new{issues=tree.Items.Length,links=tree.Links.Length,added,newBindings,tree.External});
                break;
            }
            case "map_get_capabilities":Output(new{tools=Tools.Select(t=>t.Name),limit=AnswerMap.Limit,scope=Key(root)});break;
            case "map_list":case "map_open":case "map_get_info":case "map_save":
                Output(new{mapId=MapId,title=nodes[root].Title,root="root",count=keys.Count,revision=initial});break;
            case "map_get_structure":Page(keys.Values);seen=initial;changed.Clear();break;
            case "map_get_node":changed.Remove(state.Identity(target));Output(new{node=Topic(target),title=nodes[target].Title,style.Comment,style.Region,details.Checklist,details.Progress,
                details.Formula,details.Issue,assets=details.Media?.Select(m=>new{m.Id,m.Name,m.Kind})});break;
            case "map_get_children":Page(nodes[target].Children);break;
            case "map_get_branch":
                bool Inside(int id){for(int p=id;p>=0;p=nodes[p].Parent)if(p==target)return true;return false;}
                Page(keys.Values.Where(Inside));break;
            case "map_get_selection":Page(selection);break;
            case "map_search":Page(keys.Values.Where(i=>nodes[i].Title.Contains(a.Str("query"),StringComparison.OrdinalIgnoreCase)||
                state.Styles.GetValueOrDefault(i)?.Comment.Contains(a.Str("query"),StringComparison.OrdinalIgnoreCase)==true));break;
            case "map_get_relations":Output(state.Links.Where(l=>Allowed(l.From)&&Allowed(l.To)).Select(l=>new{from=Key(l.From),to=Key(l.To),l.Label}));break;
            case "map_get_bindings":Output(state.Bindings().Where(e=>Allowed(e.Node)).Select(e=>new{node=Key(e.Node),e.Binding.Id,e.Binding.Kind,e.Binding.Caption}));break;
            case "map_get_changes":Output(history.Where(h=>h.Revision>Integer("since")).Select(h=>new{h.Revision,h.Change}).Take(100));break;
            case "map_progress":case "map_focus":case "map_show_branch":case "map_show_selection":case "map_show_all":
            case "map_highlight":case "map_expand":case "map_collapse":focus=target;view=true;break;
            case "map_create":case "map_rename":case "map_update_node":
                if(tool=="map_create"&&nodes.Any(n=>n.Id!=0&&!n.Omitted))throw new IOException("Карта уже заполнена.");
                if(a["title"]==null&&a["comment"]==null)throw new IOException("Нет изменений.");
                Apply(new("style",target,Style:style with{Title=a["title"]==null?style.Title:Title(a),
                    Comment=a["comment"]==null?style.Comment:a.Str("comment")}));focus=target;break;
            case "map_add_node":case "map_add_nodes":
                var created=new List<object>();
                state=state.Copy();
                foreach(var obj in a["nodes"] is JsonArray many?many.OfType<JsonObject>():[a])
                {
                    int parent=Id(obj.Str("parentId"));focus=original.Nodes.Count+state.Parents.Count;
                    if(focus>=AnswerMap.Limit)throw new IOException("Достигнут предел числа узлов.");
                    var content=Styled(new(Title(obj),obj.Str("comment")),obj["style"] as JsonObject);
                    state.Parents.Add(parent);state.Styles[focus]=content;
                    for(int p=parent;p>=0;p=p<nodes.Count?nodes[p].Parent:state.Parents[p-original.Nodes.Count])state.Folded.Remove(p);
                    assigned=Register(focus,obj);added++;
                    created.Add(new{nodeId=assigned,clientId=obj.Str("clientId")});
                }
                original.Validate(state);Output(created);break;
            case "map_add_floating_node":
                var positions=map.Layout(state);
                Apply(new("floating",X:positions.Values.Max(p=>p.X)+300,Y:positions.Values.Average(p=>p.Y)));
                focus=nodes.Count;Apply(new("style",focus,Style:new(Title(a))));assigned=Register(focus,a);added++;break;
            case "map_move_node":case "map_reorder_node":
                if(target==root)throw new IOException("Нельзя переместить корень области.");
                if(tool=="map_move_node")Apply(new("reparent",target,Node("parentId")));
                else Apply(new("reparent",target,nodes[target].Parent,a["after"]?.GetValue<bool>()==true?"after":"before",Item:Node("siblingId")));
                focus=target;break;
            case "map_copy_branch":
                var part=map.CopyBranches(state,[target]);Apply(new("paste",Node("parentId"),Fragment:part));
                focus=nodes.Count;assigned=Register(focus,a);added=part.Topics.Length;break;
            case "map_delete_node":
                if(target==root)throw new IOException("Корень защищён.");
                other=target;Apply(new("delete-set",Selection:[target]));focus=root;break;
            case "map_add_relation":case "map_update_relation":case "map_delete_relation":
                focus=Node("fromId");other=Node("toId");
                Apply(new(tool=="map_add_relation"?"link":tool=="map_update_relation"?"relabel":"unlink",focus,other,a.Str("label")));break;
            case "map_add_group":case "map_update_group":case "map_delete_group":
                var group=Set();focus=group[0];Apply(new("group",Selection:group,Label:tool=="map_delete_group"?"":Title(a)));break;
            case "map_add_summary":case "map_update_summary":case "map_delete_summary":
                var owners=Set();
                var existing=state.Summaries.FirstOrDefault(s=>s.Members.Order().SequenceEqual(owners.Order()));
                if((existing==null)!=(tool=="map_add_summary"))throw new IOException("Проверьте состав сводки.");
                Apply(new("summary",Selection:owners,Label:tool=="map_delete_summary"?"":Title(a)));
                focus=tool=="map_delete_summary"?root:existing?.Topic??nodes.Count;
                if(existing==null){added++;assigned=Register(focus,a);}break;
            case "map_add_zone":case "map_align":case "map_distribute":
                var set=Set();focus=set[0];var points=map.Layout(state);
                if(set.Any(i=>!points.ContainsKey(i)))throw new IOException("Сначала раскройте узлы.");
                if(tool=="map_add_zone")
                {
                    double x=set.Min(i=>points[i].X),y=set.Min(i=>points[i].Y);
                    var zone=new MapZone(MapBinding.NewId(),Title(a),x-115,y-54,set.Max(i=>points[i].X)-x+230,set.Max(i=>points[i].Y)-y+108);
                    Apply(new("draw-zone",Zone:zone));Output(new{zoneId=zone.Id});
                }
                else
                {
                    bool horizontal=a.Str("axis")=="x";
                    if(set.Length<2||a.Str("axis") is not ("x" or "y"))throw new IOException("Нужны ось и несколько тем.");
                    double Axis(int i)=>horizontal?points[i].X:points[i].Y;
                    var order=set.OrderBy(Axis).ToArray();
                    var shifts=new Dictionary<int,MapPoint>();
                    for(int j=0;j<order.Length;j++)
                    {
                        double goal=tool=="map_align"?Axis(focus):Axis(order[0])+(Axis(order[^1])-Axis(order[0]))*j/(order.Length-1);
                        double delta=goal-Axis(order[j]);shifts[order[j]]=horizontal?new(delta,0):new(0,delta);
                    }
                    Apply(new("position-set",Objects:new([],[],[],shifts)));
                }
                break;
            case "map_update_zone":case "map_delete_zone":
                var current=state.Zones.FirstOrDefault(z=>z.Id==a.Str("zoneId"))??throw new IOException("Зона не найдена.");
                Apply(tool=="map_update_zone"?new("change-zone",Zone:current with{Title=Title(a)}):new("drop-zone",Zone:current));break;
            case "map_set_color":case "map_set_style":
                Apply(new("style",target,Style:Styled(style,a["style"] as JsonObject??new JsonObject{["fill"]=a.Str("color")})));focus=target;break;
            case "map_set_branch_style":
                var d=state.Format(target);
                Apply(new("style",target,Style:style with{Design=d with{Branch=(d.Branch??new()) with{Color=a.Str("color"),Width=Integer("width",2)}}}));
                focus=target;break;
            case "map_set_layout":Apply(new("arrange",Label:a.Str("layout")));focus=root;break;
            case "map_set_theme":Apply(new("appearance",Design:state.Design with{Variant=Integer("variant")}));focus=root;break;
            case "map_bind_code":case "map_bind_git":case "map_bind_jira":case "map_bind_map":
                string kind=tool=="map_bind_git"?a.Str("kind"):tool[9..];
                if(tool=="map_bind_git"&&kind is not ("branch" or "commit" or "repo" or "remote" or "tag"))throw new IOException("Укажите тип Git.");
                var binding=new MapBinding(MapBinding.NewId(),kind,a.Str("target"),Repo:a.Str("repo"),First:Integer("first"),Last:Integer("last",Integer("first")));
                if(kind=="code"&&Project!=null)binding=binding with{Target=await Project.Canonical(binding.Target,cancel)};
                if(!AnswerMap.ValidBinding(binding)||Verify==null)throw new IOException(kind=="code"?
                    "Укажите файл относительно корня проекта и корректный диапазон строк.":"Привязка недоступна.");
                binding=await Verify(binding,cancel);Apply(new("bind",target,Binding:binding));focus=target;Output(new{bindingId=binding.Id});break;
            case "map_remove_binding":Apply(new("unbind",target,Label:a.Str("bindingId")));focus=target;break;
            case "map_resolve_binding":
                var value=state.Bindings().FirstOrDefault(e=>Allowed(e.Node)&&e.Binding.Id==a.Str("bindingId")).Binding??throw new IOException("Нет привязки.");
                Output(new{value.Caption,status=Status?.Invoke(value)});break;
            default:
                var action=tool.Split('_');
                bool remove=action[1]=="delete",insert=action[1]=="add";
                string Content(string old)=>remove?"":insert&&old!=""?old+"\n"+text:text;
                switch(action[^1])
                {
                    case "comment":style=style with{Comment=Content(style.Comment)};break;
                    case "checklist":details=details with{Checklist=Content(details.Checklist)};break;
                    case "progress":details=details with{Progress=Integer("percent")};break;
                    case "equation":
                        if(insert&&details.Formula!="")throw new IOException("Уравнение уже есть.");
                        details=details with{Formula=remove?"":text};break;
                    case "image":case "sticker":
                        string type=action[^1];var objects=MapCard.Objects(details).ToList();
                        int at=objects.FindIndex(o=>o.Kind==type);
                        if(!insert&&at<0)throw new IOException("Объект не найден.");
                        if(!insert)objects.RemoveAt(at);
                        if(!remove&&type=="image")
                        {
                            var image=state.Styles.Where(p=>Allowed(p.Key)).SelectMany(p=>p.Value.Details?.Media??[])
                                .FirstOrDefault(f=>f.Kind=="image"&&f.Id==text)??throw new IOException("Изображение отсутствует в области карты.");
                            if(details.Media?.Any(f=>f.Id==image.Id)!=true)details=details with{Media=[..details.Media??[],image]};
                        }
                        if(!remove)objects.Add(new(type,text,type=="image"?140:40));
                        details=MapCard.WithObjects(details,objects);break;
                    default:throw new IOException("Нет обработчика.");
                }
                Apply(new("style",target,Style:style with{Details=details}));focus=target;break;
        }
        bool write=MapTools.All[tool].Grant!=MapGrant.Read;
        var effect=new MapEffect(tool,focus,other,tool=="map_progress"?text.Short(160):"",added,tool=="map_add_relation"?1:newLinks,tool.StartsWith("map_bind_")?1:newBindings);
        if(write)
        {
            cancel.ThrowIfCancellationRequested();
            if(read().Revision!=initial)throw new IOException("Карта изменилась.");
            var diff=before.Protection.Count!=0||changed.Count!=0?MapPatch.Between(original,before,state):null;
            if(!Grants.HasFlag(MapGrant.Edit)&&tool.StartsWith("map_add_")&&a["nodeId"]!=null&&
                !aliases.ContainsValue(Key(target)))
                throw new MapConflict("DENIED","Редактирование существующих узлов не разрешено.");
            try{if(diff!=null)CheckChanges(original,before,state,diff,changed);}
            catch(MapConflict e) when(e.Code=="NODE_CHANGED"&&tool=="map_update_node")
            {
                Conflict=new(initial,before.Identity(target),nodes[target].Title,style.Comment,
                    a["title"]?.ToString(),a["comment"]?.ToString());throw;
            }
            state=await save(new("restore",Snapshot:state,Expected:initial,Author:Author==null?null:Author with{Tool=tool,Session=SessionId}),cancel);
            if(state.Revision!=initial+1)throw new IOException("Сохранение не подтверждено.");
            observed=state;seen=state.Revision;
            if(tool=="map_update_node")Conflict=null;
            foreach(var pair in pending)aliases.Add(pair.Key,pair.Value);
            history.Add((seen,effect));
        }
        if(write||view)Applied?.Invoke(effect);
        if(data!=null)MapMaterial.Redact(data);
        return new(command.CommandId,true,state.Revision,assigned,a["clientId"]?.ToString(),data,Proposed:Preview&&write);
    }
}
