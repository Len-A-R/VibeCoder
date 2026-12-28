namespace VibeCoder.Runtime;

// Only these projections go over the wire. The database, process settings, CLI IDs and keys stay on the host.
public sealed record Request(string Action,string Id="",string Text="",string Title="",string Agent="Codex",
    string Model="",string Effort="",bool Direct=false,bool Edit=false,string Version="",string QuestionId="",
    bool Accept=false,Dictionary<string,string[]>? Answers=null,GitAction? Git=null,byte[][]? Images=null,string ProjectId="",DeviceClaim? Device=null,ChatEdit? Catalog=null,string ChatGroup="",string Ticket="",InputEdit? Input=null,MapEdit? Map=null,string[]? MapKeys=null,BoardRef[]? Sources=null,string BoardId="",string MapVersion="",MapQuestion? MapQuestion=null,LinkQuery? Link=null,PitchCommand? Pitch=null,MapBuildSpec? Build=null,MapReceipt? Receipt=null,MapWatch? Work=null,MapSheetData[]? Sheets=null,MapFileQuery? SourceQuery=null,AnalysisMode? Analysis=null)
{
    [System.Text.Json.Serialization.JsonIgnore] public DeviceRights? Rights {get;init;}
}

public sealed record PitchCommand(string Action,Guid Session=default,int Step=0);
public sealed record PitchStatus(Guid Session,int Step,int Count,bool Paused,string[]? Titles=null);

public sealed record Material(string Key,string Name,string Format,int Offset=-1,int PreviewOffset=-1);
public sealed record InputEdit(string Action,string Id="");
public sealed record PendingInput(string Id,string Text,int Images);
public sealed record InputList(PendingInput[] Items,bool Sending)
{
    public const string ContinueWarning=PageState.ContinueWarning;
    public static InputList From(PageState doc)=>new((doc.FollowUps??[]).Select(i=>
        new PendingInput(i.Id,i.Text,i.Images.Length)).ToArray(),doc.Steering?.Task.IsCompletedSuccessfully==true);
    public static Reply Edit(PageState doc,Request request)
    {
        if(request.Input is not {} action||doc.ReadOnlyHistory)return new(Error:"Действие недоступно.");
        if(Materials.Import(request.Images) is not {} files)return new(Error:"До четырёх изображений PNG, JPEG, GIF, WebP общим размером до 8 МБ.");
        var error=doc.EditInputs(action.Action,action.Id,request.Text,files,request.Accept);
        return new(doc.Id,Error:error,Inputs:From(doc));
    }
}
public sealed record Message(string Role,string Text,DateTime At,Material[]? Files=null,string? Progress=null,bool Commentary=false,bool Running=false);
public sealed record Question(string Key,string Title,string[] Options,bool Multiple,bool Secret,string Header="",string[]? Hints=null)
{
    internal static Question From(AgentQuestion q)=>new(q.Key,q.Title,q.Choices.Select(x=>x.Label).ToArray(),
        q.Multiple,q.Secret,q.Header,q.Choices.Select(x=>x.Hint).ToArray());
}
public sealed record Prompt(string Id,string Details,Question[] Questions)
{
    public static Prompt? From(PageState doc)=>(doc.ActiveSurvey??doc.PendingSurvey) is {IsSecret:false} poll?
        new(poll.Id,"",poll.Questions.Select(Question.From).ToArray()):null;
}
public sealed record Conversation(string Id,string Agent,string Model,string Title,string Status,string Activity,bool Busy,
    bool Direct,bool Edit,DateTime Updated,Prompt? Prompt,ChatInfo? Info=null,string BackgroundWork="",AnalysisMode Analysis=AnalysisMode.Off);
public sealed record Note(string Id,string Title,string Body,string Version);
public sealed record Issue(string Key,string Title,string Status,string Body,JiraMetadata? Meta=null,string Id="")
{
    public static Issue From(PageState page)=>new(page.Ticket,page.Title,page.Status,page.Body,JiraMetadata.Of(page),page.Id);
}
public sealed record Change(string Group,string Path);
public sealed record Edge(int From,int To,int Color,bool FromCommit);
public sealed record Revision(string Hash,string Author,string Subject,string Labels,DateTime At,string Full="",int Lane=0,int Color=0,string[]? Parents=null,Edge[]? Lines=null,bool FromAbove=false,string Remote="");
public sealed record GitAction(string Action,string Version,string Path="",string Group="",string Value="",string Hash="",
    string[]? Decisions=null,string Encoding="UTF-8",int Context=5);
public sealed record MergePart(string Left,string Right,string Draft,int FirstLine);
public sealed record ConflictView(string Token,string Encoding,bool LeftDeleted,bool RightDeleted,MergePart[] Parts,string Result,int[] Starts,int[] Lengths);
public sealed record RepoInfo(string Version,string[] Local,string[] Remote,string[] Tags,string[] Stashes,string[] Servers,bool CanWrite,string Tracking,string Operation,string MergeMessage="");
public sealed record Tool(string Agent,bool Cli,bool Api);
public sealed record Snapshot(string Project,string Version,Tool[] Tools,Conversation[] Chats,Note[] Notes,
    bool AllowChanges,bool Jira,bool Mobile,bool Observer,bool GitWrite=false,bool Browse=false,ChatLibrary? Library=null,BoardInfo[]? Boards=null);
public sealed record ConversationHit(string Chat,string Text,DateTime At);
public sealed record ProjectChoice(string Id,string Name);
public sealed record Reply(string Id="",string Error="",Snapshot? State=null,Message[]? Messages=null,string Live="",
    string Branch="",Change[]? Changes=null,Revision[]? Revisions=null,Issue[]? Issues=null,string Diff="",ModelInfo[]? Models=null,
    AgentEvent[]? Events=null,RepoInfo? Repo=null,ConflictView? Conflict=null,byte[]? Data=null,ProjectChoice[]? Projects=null,string ProjectId="",bool Revoked=false,ProjectEntry[]? Entries=null,ConversationHit[]? Hits=null,InputList? Inputs=null,string Usage="",MapState? Map=null,MapSuggestion[]? Suggestions=null,BoardView? Board=null,BoardOption[]? Options=null,BoardInfo[]? Boards=null,MapVersionInfo[]? Versions=null,MapResponse? MapResponse=null,LinkReply? Link=null,PitchStatus? Pitch=null,MapBuildEvent? BuildEvent=null,MapAudit[]? Operations=null,MapFeed? Feed=null,string? PairingCode=null,RelayRoute? Relay=null,bool RelayKnown=false,AnalysisFrame? Research=null);

public interface IProjectEndpoint
{
    Task<Reply> Execute(Request request,bool observer,CancellationToken cancel);
}

public sealed record LocalCommand(Request Command,bool Observer);
public sealed record ConnectionInfo(string Control,string View,DesktopIdentity? Identity=null);

public interface IWorkspace : IAsyncDisposable
{
    Task<Reply> Call(Request command,CancellationToken cancel=default);
}

public static class Protocol
{
    public const string Route="/v1/workspace";
    public static bool ReadAction(string action)=>action is "map-files" or "work-watch" or "list" or "chat" or "board-list" or "board-open" or "board-options" or "board-answers" or "map" or "material" or "find-messages" or "folder" or "read-file" or "read-reference" or "git" or "diff" or "jira" or "watch" or "history" or "commit-files" or "commit-diff"||ProjectLinks.Reads(action);
    internal static ConversationHit? Match(string id,IEnumerable<Entry> entries,string input)
    {
        if(input.Length is <1 or >256)return null;
        foreach(var entry in entries.TakeLast(200).Reverse())
        {
            if(entry.Role is "Команда" or "Файлы")continue;
            int pos=entry.Text.IndexOf(input,StringComparison.OrdinalIgnoreCase);
            if(pos<0)continue;
            int start=Math.Max(0,pos-34);
            return new(id,(start==0?"":"…")+entry.Text.Substring(start,Math.Min(135,entry.Text.Length-start)).ReplaceLineEndings(" "),entry.At);
        }
        return null;
    }
    public static IEnumerable<ConversationHit> Find(IEnumerable<PageState> chats,string term)=>chats
        .Select(p=>Match(p.Id,p.History,term)).OfType<ConversationHit>().Take(150);
    public static readonly string[] Agents=["Codex","Claude","Kimi"];
}
