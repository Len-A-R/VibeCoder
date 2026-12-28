using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace VibeCoder.Runtime;

[Flags]
public enum MapGrant { Read=0,Add=1,Edit=2,Move=4,Style=8,Delete=16,Bind=32,Code=64,Editor=Add|Edit|Move|Style }
public sealed record MapCommand(string SessionId,string CommandId,int Sequence,string Tool,JsonObject Arguments);
public sealed record MapProblem(string Code,string Message,int CurrentRevision,bool Retryable=false);
public sealed record MapReceipt(string CommandId,bool Success,int Revision,string? NodeId=null,string? ClientId=null,
    JsonNode? Data=null,MapProblem? Error=null,string? Guidance=null,bool Proposed=false);
public sealed record MapEffect(string Tool,int Node,int Other=-1,string Message="",int Added=0,int Links=0,int Bindings=0);
public sealed record MapTool(string Name,string Description,MapGrant Grant,JsonObject Schema);

public static class MapTools
{
    public const int Limit=65536;
    public static readonly JsonSerializerOptions Json=new(JsonSerializerDefaults.Web){MaxDepth=20,Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        UnmappedMemberHandling=System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow};
    public static readonly Dictionary<string,MapTool> All=Catalog();
    static Dictionary<string,MapTool> Catalog()
    {
        Dictionary<string,MapTool> tools=[];
        void Tool(string names,MapGrant grant,string description,string fields="")
        {
            foreach(string name in names.Split(' '))
            {
                string key="map_"+name;
                tools.Add(key,new(key,description,grant,Fields("mapId? revision?:integer "+fields)));
            }
        }
        const MapGrant read=MapGrant.Read,add=MapGrant.Add,edit=MapGrant.Edit,move=MapGrant.Move,
            style=MapGrant.Style,delete=MapGrant.Delete,bind=MapGrant.Bind;
        Tool("list open get_info",read,"Describe the one authorized document, its id, root and revision.");
        Tool("create",add,"Initialize the empty document explicitly prepared by the user.","title");
        Tool("rename",edit,"Rename this map.","title");
        Tool("save",read,"Return the last durably committed revision. Changes are saved automatically.");
        Tool("get_structure",read,"Read the current hierarchy. Page through at most 100 nodes.","offset?:integer");
        Tool("get_node get_children get_branch",read,"Read a topic, immediate children or subtree by stable id or clientId.","nodeId offset?:integer");
        Tool("get_selection get_relations get_bindings",read,"Read the current selection, cross-links or project bindings.");
        Tool("search",read,"Search titles and notes.","query offset?:integer");
        Tool("get_jira_tree",read,"Read the authorized Jira epic, its full hierarchy, status, progress and directed links. Page by offset.","offset?:integer");
        Tool("import_jira_tree",add|edit|bind,"Merge the authorized Jira tree under the selected root, including every task, subtask, status and internal link.");
        Tool("project_list",read,"List folders and text files under a project directory. Empty path lists allowed roots. Use next as offset.","path? offset?:integer");
        Tool("project_find",read,"Find project files and directories recursively by a literal name fragment. Use next as offset.","query path? offset?:integer");
        Tool("project_search",read,"Find literal text in source files under a directory. Up to five snippets per file with line numbers. Use next as offset.","query path? offset?:integer");
        Tool("project_read",read,"Read numbered lines of a source file. first and last are inclusive, next is the next first line.","path first?:integer last?:integer");
        Tool("project_repos",read,"List available Git repositories and current branches in this project.");
        Tool("project_history",read,"Look up recent commits in an available repository by subject or hash.","repo? query?");
        Tool("project_issue",read,"Read a Jira issue linked to the active map scope, by key.","key");
        Tool("list_sources",read,"List the materials explicitly selected for this run.");
        Tool("read_source",read,"Read up to 12000 characters of an approved source by zero-based index and character offset.","index:integer offset?:integer");
        Tool("find_source",read,"Locate a literal in the chosen source. Returns line and offset.","index:integer query offset?:integer");
        Tool("get_changes",read,"List committed operations since a revision.","since:integer");
        Tool("get_capabilities",read,"List permitted tools and map limits.");
        Tool("ask_user",read,"Ask the owner a specific clarification about the current map and wait for an answer.","text");
        Tool("progress",read,"Report actual work in a short sentence.","text");
        Tool("add_node",add,"Create one child. Use clientId in later calls.","parentId title clientId? comment? style?:style");
        Tool("add_nodes",add,"Create 1–40 ordered nodes atomically. Earlier clientIds can be parents.","nodes:nodes");
        Tool("update_node",edit,"Change a topic title or note.","nodeId title? comment?");
        Tool("move_node",move,"Move a branch to another parent.","nodeId parentId");
        Tool("reorder_node",move,"Move before or after a sibling.","nodeId siblingId after?:boolean");
        Tool("copy_branch",add,"Copy a subtree to parentId.","nodeId parentId clientId?");
        Tool("delete_node",delete,"Delete a subtree.","nodeId");
        Tool("add_floating_node",add,"Create a detached topic using automatic placement.","title clientId?");
        Tool("add_relation",add,"Add directed cross-link.","fromId toId label?");
        Tool("update_relation",edit,"Set cross-link caption.","fromId toId label");
        Tool("delete_relation",delete,"Remove directed cross-link.","fromId toId");
        Tool("add_summary",add,"Summarize selected topics.","nodeIds:ids title clientId?");
        Tool("update_summary",edit,"Rename a summary.","nodeIds:ids title");
        Tool("delete_summary",delete,"Remove a summary.","nodeIds:ids");
        Tool("add_group",style,"Group topics in a named region.","nodeIds:ids title");
        Tool("update_group",style,"Change the group name of topics.","nodeIds:ids title");
        Tool("delete_group",delete,"Remove group membership.","nodeIds:ids");
        Tool("add_zone",style,"Draw a zone around the topics.","nodeIds:ids title");
        Tool("update_zone",style,"Rename a zone.","zoneId title");
        Tool("delete_zone",delete,"Remove a zone.","zoneId");
        foreach(var part in new[]{"comment","checklist","equation","sticker","image"})
        {
            Tool("add_"+part,add,"Add "+part+(part=="image"?" using an existing authorized image asset id.":"."),"nodeId text");
            Tool("update_"+part,edit,"Change "+part+".","nodeId text");
            Tool("delete_"+part,delete,"Remove "+part+".","nodeId");
        }
        Tool("set_progress",edit,"Set percent complete (0–100), or -1 to clear.","nodeId percent:integer");
        Tool("set_style",style,"Change topic style.","nodeId style:style");
        Tool("set_color",style,"Set topic fill #RRGGBB.","nodeId color");
        Tool("set_layout",style|move,"Choose auto, tree, vertical, outline, mind, two-sided, fishbone, timeline, table or grid.","layout");
        Tool("set_theme",style,"Set theme variant (0–5).","variant:integer");
        Tool("set_branch_style",style,"Set branch stroke color and width.","nodeId color width?:integer");
        Tool("align distribute",move,"Align centres or distribute on axis x or y.","nodeIds:ids axis");
        Tool("bind_code",bind,"Attach an existing source file to a topic, optionally at specific lines. Use a project-relative file path, not a folder.","nodeId target first?:integer last?:integer");
        Tool("bind_jira bind_git bind_map",bind,"Bind to a verified project reference. Use refs/heads/... for a Git branch.",
            "nodeId target kind? repo? first?:integer last?:integer");
        Tool("remove_binding",bind|delete,"Remove the specified project binding.","nodeId bindingId");
        Tool("resolve_binding",read,"Read the current status of an existing binding.","bindingId");
        Tool("focus show_branch highlight expand collapse",read,"Suggest a viewport action subject to user camera mode.","nodeId");
        Tool("show_selection show_all",read,"Suggest showing the selection or fitting the map.");
        return tools;
    }
    internal static JsonObject Fields(string spec)
    {
        var properties=new JsonObject();var required=new JsonArray();
        foreach(var item in spec.Split(' ',StringSplitOptions.RemoveEmptyEntries))
        {
            var pair=item.Split(':');var key=pair[0].TrimEnd('?');
            if(!pair[0].EndsWith('?'))required.Add(key);
            properties[key]=(pair.Length==1?"string":pair[1]) switch{
                "style"=>Fields("fill? bold?:boolean color?"),
                "nodes"=>new JsonObject{["type"]="array",["maxItems"]=40,["items"]=Fields("parentId title clientId? comment? style?:style")},
                "ids"=>new JsonObject{["type"]="array",["maxItems"]=2000,["items"]=new JsonObject{["type"]="string"}},
                var type=>new JsonObject{["type"]=type}};
        }
        return new(){["type"]="object",["properties"]=properties,["required"]=required,["additionalProperties"]=false};
    }
    internal static void Validate(JsonNode? value,JsonNode schema)
    {
        static void Need(bool condition){if(!condition)throw new IOException("Проверьте параметры команды.");}
        switch(schema["type"]!.ToString())
        {
            case "object":
                if(value is not JsonObject obj)throw new IOException("Ожидается объект JSON.");
                foreach(var field in schema["required"]!.AsArray())Need(obj.ContainsKey(field!.ToString()));
                foreach(var (name,child) in obj)
                {
                    if(schema["properties"]![name] is not {} property)throw new IOException("Неизвестный параметр "+name.Short(40));
                    Validate(child,property);
                }
                break;
            case "array":
                if(value is not JsonArray list||list.Count==0||list.Count>schema["maxItems"]!.GetValue<int>())throw new IOException("Недопустимый размер списка.");
                foreach(var element in list)Validate(element,schema["items"]!);
                break;
            case "integer":Need(value is JsonValue n&&n.TryGetValue<int>(out _));break;
            case "boolean":Need(value is JsonValue b&&b.TryGetValue<bool>(out _));break;
            default:Need(value is JsonValue s&&s.TryGetValue<string>(out string? text)&&text?.Length<=8000);break;
        }
    }
}

// One protocol frame per line. A broken or mixed text stream is never searched for executable JSON.
public sealed class MapLines
{
    readonly StringBuilder pending=new();
    public IEnumerable<MapCommand> Feed(string chunk,bool end=false)
    {
        foreach(char ch in chunk)
        {
            if(ch=='\n'){if(pending.Length!=0)yield return Take();continue;}
            if(ch=='\r')continue;
            if(pending.Length>=MapTools.Limit)throw new IOException("Команда превышает 64 КБ.");
            pending.Append(ch);
        }
        if(end&&pending.Length!=0)yield return Take();
    }
    MapCommand Take()
    {
        string line=pending.ToString();pending.Clear();
        return JsonSerializer.Deserialize<MapCommand>(line,MapTools.Json)??throw new IOException("Пустая команда.");
    }
}
