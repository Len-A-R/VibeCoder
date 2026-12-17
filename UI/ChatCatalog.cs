using System.Text.Json;

namespace VibeCoder;

// Only VibeCoder's organisation of the chats is stored here. Imported sessions
// retain their original location, read-only status and identity for deduplication.
public enum ChatSection { Dialogs, Archive, Trash }

internal sealed class ChatFolder
{
    internal const string Loose="ungrouped";
    public string Id {get;init;}=Guid.NewGuid().ToString("N");
    public string Project {get;init;}="";
    public string Title {get;set;}="";
    public string Ticket {get;set;}="";
    public string Color {get;set;}=Platform.DefaultAccent;
    public string Glyph {get;set;}="\uE8B7";
    public bool Collapsed {get;set;}
}

internal sealed class ChatCatalog
{
    const string Key="chats/catalog-v1";
    public List<ChatFolder> Groups {get;set;}=[];
    public Dictionary<string,string> Selection {get;set;}=[];
    public Dictionary<string,string> Membership {get;set;}=[];
    public HashSet<string> Pinned {get;set;}=[];
    public HashSet<string> Archive {get;set;}=[];
    public HashSet<string> Trash {get;set;}=[];
    public HashSet<string> CollapsedLoose {get;set;}=[];

    static string Project(string path)=>OperatingSystem.IsWindows()?LocalHistory.Normalize(path).ToUpperInvariant():LocalHistory.Normalize(path);
    internal static ChatCatalog Load(Store db)=>JsonSerializer.Deserialize<ChatCatalog>(db.Get(Key)??"{}")??new();
    internal void Save(Store db)=>db.Set(Key,JsonSerializer.Serialize(this));
    internal IEnumerable<ChatFolder> In(string path)
    {
        var key=Project(path);
        return Groups.Where(g=>g.Project==key);
    }
    internal ChatFolder? Find(string path,string id)=>In(path).FirstOrDefault(g=>g.Id==id);
    internal string Current(string path)=>Selection.GetValueOrDefault(Project(path),"");
    internal void Select(string path,string id)
    {
        var key=Project(path);
        if(id=="")Selection.Remove(key);
        else if(id==ChatFolder.Loose||Find(path,id)!=null)Selection[key]=id;
    }
    internal ChatFolder Create(string path,string title)
    {
        var group=new ChatFolder{Project=Project(path),Title=title};
        Groups.Add(group);return group;
    }
    internal void Dissolve(ChatFolder group)
    {
        if(!Groups.Remove(group))return;
        if(Selection.GetValueOrDefault(group.Project)==group.Id)Selection.Remove(group.Project);
        foreach(var id in Membership.Where(x=>x.Value==group.Id).Select(x=>x.Key).ToArray())Membership.Remove(id);
        CollapsedLoose.Remove(group.Project);
    }
    internal bool Collapsed(string path,ChatFolder? group)=>group?.Collapsed??CollapsedLoose.Contains(Project(path));
    internal void Collapse(string path,ChatFolder? group,bool collapse)
    {
        if(group!=null)group.Collapsed=collapse;
        else if(collapse)CollapsedLoose.Add(Project(path));
        else CollapsedLoose.Remove(Project(path));
    }
    internal string GroupOf(PageState page)=>Membership.GetValueOrDefault(page.Id,ChatFolder.Loose);
    internal bool Move(PageState page,string id)
    {
        if(page.Kind!=Kind.Chat||page.MainChat!=null||Trash.Contains(page.Id))return false;
        if(id==ChatFolder.Loose)Membership.Remove(page.Id);
        else if(Find(page.Folder,id) is {} target)Membership[page.Id]=target.Id;
        else return false;
        Collapse(page.Folder,Find(page.Folder,id),false);
        return true;
    }
    internal bool CanCreateIn(string project,string group)=>group==""||group==ChatFolder.Loose||Find(project,group)!=null;

    internal void AssignNew(PageState page,string group,string ticket)
    {
        if(group!=""&&group!=ChatFolder.Loose)Membership[page.Id]=group;
        page.Ticket=ticket!=""?ticket:Find(page.Folder,group)?.Ticket??"";
    }

    internal ChatInfo Describe(PageState chat)
    {
        var owner=chat.MainChat??chat;
        return new(GroupOf(owner),Pinned.Contains(owner.Id),chat.Pinned,chat.Ticket,Section(owner),chat.MainChat!=null);
    }

    internal ChatLibrary DescribeProject(string path,IEnumerable<PageState> pages,bool observer)
    {
        var groups=In(path).Select(g=>new FolderInfo(g.Id,g.Title,g.Ticket,g.Color,g.Glyph)).ToArray();
        var trash=observer?[]:pages.Where(p=>p.Kind==Kind.Chat&&Trash.Contains(p.Id)&&Project(p.Folder)==Project(path))
            .Select(p=>new RemovedChat(p.Id,p.Title,p.Agent,GroupOf(p))).ToArray();
        return new(groups,trash);
    }

    internal void SetSection(PageState chat,ChatSection target)
    {
        Archive.Remove(chat.Id);Trash.Remove(chat.Id);
        if(target==ChatSection.Archive)Archive.Add(chat.Id);
        if(target==ChatSection.Trash)Trash.Add(chat.Id);
    }

    // Only the host chooses the project and resolves the document. No arbitrary paths
    // or other projects' group ids are accepted from the device.
    internal string Apply(string project,PageState? page,ChatEdit edit,Func<PageState,ChatSection,bool> changeSection)
    {
        string Required(string? value,int limit)
        {
            if(string.IsNullOrWhiteSpace(value)||value.Length>limit||value.Any(char.IsControl))
                throw new IOException("Проверьте название и его длину.");
            return value.Trim();
        }
        var ticket=edit.Ticket?.Trim().ToUpperInvariant()??"";
        if(!ChatEdit.ValidTicket(ticket))throw new IOException("Проверьте ключ Jira.");
        if(edit.Action is "create" or "edit" or "dissolve")
        {
            var folder=edit.Action=="create"?null:Find(project,edit.Group);
            if(edit.Action!="create"&&folder==null)throw new IOException("Группа уже недоступна.");
            if(edit.Action=="dissolve"){Dissolve(folder!);return "";}
            var title=Required(edit.Name,80);
            if(title.Equals("Без группы",StringComparison.OrdinalIgnoreCase)||
               In(project).Any(x=>x!=folder&&x.Title.Equals(title,StringComparison.OrdinalIgnoreCase)))
                throw new IOException("Это название группы уже используется.");
            if(!ChatEdit.Icons.Contains(edit.Icon)||edit.Color is not {Length:7}||edit.Color[0]!='#'||!edit.Color.Skip(1).All(Uri.IsHexDigit))
                throw new IOException("Проверьте значок и цвет группы.");
            if(edit.Action=="create")folder=Create(project,title);
            folder!.Title=title;folder.Ticket=ticket;folder.Color=edit.Color;folder.Glyph=edit.Icon;
            return folder.Id;
        }
        if(page==null||page.Kind!=Kind.Chat||page.MainChat!=null||Project(page.Folder)!=Project(project)||
            Trash.Contains(page.Id)&&edit.Action!="restore")throw new IOException("Диалог недоступен.");
        switch(edit.Action)
        {
            case "move":
                if(edit.Group!=ChatFolder.Loose&&Find(project,edit.Group)==null)throw new IOException("Группа недоступна.");
                if(edit.Group==ChatFolder.Loose)Membership.Remove(page.Id);else Membership[page.Id]=edit.Group;
                break;
            case "rename":page.Title=Required(edit.Name,256);break;
            case "pin":if(edit.Enabled)Pinned.Add(page.Id);else Pinned.Remove(page.Id);break;
            case "favorite":page.Pinned=edit.Enabled;break;
            case "ticket":page.Ticket=ticket;break;
            case "archive":case "trash":case "restore":
                if(!changeSection(page,edit.Action switch{
                    "archive"=>ChatSection.Archive,"trash"=>ChatSection.Trash,_=>ChatSection.Dialogs}))
                    throw new IOException("Завершите работу агента или терминала в этом чате.");
                break;
            default:throw new IOException("Неизвестная команда для диалогов.");
        }
        return page.Id;
    }

    internal ChatSection Section(PageState page)=>Trash.Contains(page.Id)?ChatSection.Trash:
        Archive.Contains(page.Id)?ChatSection.Archive:ChatSection.Dialogs;
}
public sealed record ChatInfo(string Group,bool Pinned,bool Favorite,string Ticket,ChatSection Section,bool Side);
public sealed record FolderInfo(string Id,string Title,string Ticket,string Color,string Icon);
public sealed record RemovedChat(string Id,string Title,string Agent,string Group);
public sealed record ChatLibrary(FolderInfo[] Groups,RemovedChat[] Trash);
public sealed record ChatEdit(string Action,string Group="",string Name="",string Ticket="",bool Enabled=false,
    string Color=Platform.DefaultAccent,string Icon="\uE8B7")
{
    public const string Loose=ChatFolder.Loose;
    public static readonly string[] Icons=["\uE8B7","\uE8FD","\uE73A","\uE943","\uE7C3","\uE734"];
    public static bool ValidTicket(string? value)=>value is {Length:<=100}&&!value.Any(char.IsControl);
}
