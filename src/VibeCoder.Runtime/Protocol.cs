namespace VibeCoder.Runtime;

// Only these projections go over the wire. The database, process settings, CLI IDs and keys stay on the host.
public sealed record Request(string Action,string Id="",string Text="",string Title="",string Agent="Codex",
    string Model="",string Effort="",bool Direct=false,bool Edit=false,string Version="",string QuestionId="",
    bool Accept=false,Dictionary<string,string[]>? Answers=null);

public sealed record Message(string Role,string Text,DateTime At);
public sealed record Question(string Key,string Title,string[] Options,bool Multiple,bool Secret);
public sealed record Prompt(string Id,string Details,Question[] Questions);
public sealed record Conversation(string Id,string Agent,string Model,string Title,string Status,string Activity,bool Busy,
    bool Direct,bool Edit,DateTime Updated,Prompt? Prompt);
public sealed record Note(string Id,string Title,string Body,string Version);
public sealed record Issue(string Key,string Title,string Status,string Body);
public sealed record Change(string Group,string Path);
public sealed record Revision(string Hash,string Author,string Subject,string Labels,DateTime At);
public sealed record Tool(string Agent,bool Cli,bool Api);
public sealed record Snapshot(string Project,string Version,Tool[] Tools,Conversation[] Chats,Note[] Notes,
    bool AllowChanges,bool Jira,bool Mobile,bool Observer);
public sealed record Reply(string Id="",string Error="",Snapshot? State=null,Message[]? Messages=null,string Live="",
    string Branch="",Change[]? Changes=null,Revision[]? Revisions=null,Issue[]? Issues=null,string Diff="",ModelInfo[]? Models=null,
    AgentEvent[]? Events=null);

public interface IProjectEndpoint
{
    Task<Reply> Execute(Request request,bool observer,CancellationToken cancel);
}

public sealed record LocalCommand(Request Command,bool Observer);
public sealed record ConnectionInfo(string Control,string View);

public interface IWorkspace : IAsyncDisposable
{
    Task<Reply> Call(Request command,CancellationToken cancel=default);
}

public static class Protocol
{
    public const string Route="/v1/workspace";
    public static bool ReadAction(string action)=>action is "list" or "chat" or "git" or "diff" or "jira" or "watch";
    public static readonly string[] Agents=["Codex","Claude","Kimi"];
}
