using CommunityToolkit.Mvvm.ComponentModel;
using System.Collections.ObjectModel;
using System.Text.Json.Serialization;

namespace VibeCoder;

public enum Kind { Chat, Note, Issue, Monitor, Guide, Library, Git, Result, ProjectFile, GitGraph }
public enum AgentAccess { ReadOnly, Ask, AutoReview, Full }
[Flags] public enum SignalChannels { Off=0, Sound=1, Windows=2 }
public sealed record Entry(string Role, string Text, DateTime At, bool ExcludeFromApi=false,ResultFile? File=null)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public ResultFile[]? ImportedPictures {get;init;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public ResultFile[]? ExtraImages {get;init;}
    [JsonIgnore] public IEnumerable<ResultFile> Images=>File is {CanAttach:true} image?
        new[]{image}.Concat(ExtraImages??[]):ExtraImages??[];
}
public sealed record ModelInfo(string Id, string Name, string[] Efforts, string Default)
{
    public override string ToString() => Name;
}

public sealed partial class PageState : ObservableObject
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public Kind Kind { get; set; }
    public string Agent { get; set; } = "";
    public string Folder { get; set; } = "";
    public string Site { get; set; } = "";
    public ResultFile? Result { get; set; }
    public string ParentChat { get; set; } = "";
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public PageState? SideChat {get;set;}
    [JsonIgnore] internal PageState? MainChat {get;set;}
    [ObservableProperty] bool sideOpen;
    public double SideFraction {get;set;}=.44;
    public int SharedEntries {get;set;}
    public string Session { get; set; } = "";
    public string FilePath { get; set; } = "";
    public bool Imported { get; set; }
    public bool Archived { get; set; }
    public DateTime Updated { get; set; } = DateTime.Now;
    public ObservableCollection<Entry> History { get; set; } = [];
    [ObservableProperty] string title = "";
    [ObservableProperty] string body = "";
    [ObservableProperty] string draft = "";
    // Keep reading the original single attachment in existing drafts.
    [ObservableProperty] ResultFile? attachment;
    [ObservableProperty] ResultFile[] extraAttachments=[];
    [JsonIgnore] public ResultFile[] DraftImages=>Attachment is {} first?[first,..ExtraAttachments]:ExtraAttachments;
    internal void SetImages(ResultFile[] files)
    {
        ExtraAttachments=files.Length>1?files[1..]:[];
        Attachment=files.FirstOrDefault();
    }
    [ObservableProperty] string model = "";
    [ObservableProperty] string effort = "";
    [ObservableProperty] string ticket = "";
    [ObservableProperty] bool direct;
    [ObservableProperty] bool pinned;
    [ObservableProperty] AgentAccess access;
    // Older databases used a binary "Edit" property. Never infer unattended access from it.
    [JsonPropertyName("Edit"),JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public bool LegacyEdit
    {
        get=>false;
        set{if(value&&Access==AgentAccess.ReadOnly)Access=AgentAccess.Ask;}
    }
    [ObservableProperty] string status = "";
    [ObservableProperty] string usage = "";
    [ObservableProperty] JiraMetadata? jiraInfo;
    [ObservableProperty] [property: JsonIgnore] string live = "";
    [ObservableProperty] [property: JsonIgnore] string activity = "";
    [ObservableProperty] [property: JsonIgnore] bool busy;
    [ObservableProperty] [property: JsonIgnore] bool waiting;
    [JsonIgnore] public CancellationTokenSource? Stop { get; set; }
    [JsonIgnore] public bool ReadOnlyHistory=>Imported&&(Archived||!Directory.Exists(Folder));
    [JsonIgnore] public string Caption => Kind == Kind.Issue ? Ticket : Title.Length > 42 ? Title[..41]+"…" : Title;
    [JsonIgnore] public string Subtitle => Kind==Kind.Chat&&Imported&&!Busy&&!Waiting&&Status!="Нужен ответ"
        ? $"{Agent}  ·  {(Archived?"Архив":Updated.ToString("dd.MM.yy HH:mm"))}" : Kind == Kind.Chat
        ? $"{Agent}{(Direct ? " API" : "")}  ·  {(Waiting ? "Ожидает решения" : Busy ? "Работает" : Status)}"
        : Kind == Kind.Issue ? $"{Ticket}  ·  {Status}" : Updated.ToString("dd.MM  HH:mm");
    [JsonIgnore] public string Icon => Kind switch
    {
        Kind.Issue => "J", Kind.Note => "✎", Kind.Library => "≡", Kind.Monitor => "◷", _ => "V"
    };
    public void Refresh()
    {
        OnPropertyChanged(nameof(Caption));
        OnPropertyChanged(nameof(Subtitle));
    }
    public void Add(string role, string text) => History.Add(new(role, text, DateTime.Now));
}

public sealed class Preferences
{
    // Windows share the project lists, CLI paths and history groups, but navigate independently.
    internal Preferences ForFolder(string folder)
    {
        var copy=(Preferences)MemberwiseClone();
        copy.Folder=folder;
        return copy;
    }

    internal void UseSettings(Preferences source)
    {
        Jira=source.Jira;JiraAuth=source.JiraAuth;User=source.User;Jql=source.Jql;
        Dark=source.Dark;AccentColor=source.AccentColor;
        OnQuestion=source.OnQuestion;OnFinished=source.OnFinished;
    }

    public string Folder { get; set; } = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    public List<string> Projects { get; set; } = [];
    public List<string> OpenProjects { get; set; } = [];
    public List<string> PinnedProjects { get; set; } = [];
    public string Jira { get; set; } = "";
    public string User { get; set; } = "";
    public string Jql { get; set; } = "assignee = currentUser() AND resolution = Unresolved ORDER BY updated DESC";
    public string JiraAuth { get; set; } = "Windows";
    public Dictionary<string,string> Paths { get; set; } = [];
    public bool Dark { get; set; }
    public string AccentColor { get; set; } = ThemeAccent.Default;
    public SignalChannels OnFinished { get; set; }
    public SignalChannels OnQuestion { get; set; }
    public double Rail { get; set; } = 264;
    public bool RailHidden { get; set; }
    public string Category { get; set; } = "chats";
    public Dictionary<string,bool> ChatGroups { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public string MarkdownMode { get; set; } = "edit";
    public string Instructions { get; set; } = "";
    public string Active { get; set; } = "";
    public bool Maximized { get; set; }
    public double Width { get; set; } = 1320;
    public double Height { get; set; } = 840;
}
