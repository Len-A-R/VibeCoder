using CommunityToolkit.Mvvm.ComponentModel;
using System.Collections.ObjectModel;
using System.Text.Json.Serialization;

namespace VibeCoder;

public enum Kind { Chat, Note, Issue, Monitor, Guide, Library, Git, Result }
public sealed record Entry(string Role, string Text, DateTime At, bool ExcludeFromApi=false,ResultFile? File=null);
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
    public string Session { get; set; } = "";
    public DateTime Updated { get; set; } = DateTime.Now;
    public ObservableCollection<Entry> History { get; set; } = [];
    [ObservableProperty] string title = "";
    [ObservableProperty] string body = "";
    [ObservableProperty] string draft = "";
    [ObservableProperty] ResultFile? attachment;
    [ObservableProperty] string model = "";
    [ObservableProperty] string effort = "";
    [ObservableProperty] string ticket = "";
    [ObservableProperty] bool direct;
    [ObservableProperty] bool pinned;
    [ObservableProperty] bool edit;
    [ObservableProperty] string status = "";
    [ObservableProperty] string usage = "";
    [ObservableProperty] JiraMetadata? jiraInfo;
    [ObservableProperty] [property: JsonIgnore] string live = "";
    [ObservableProperty] [property: JsonIgnore] string activity = "";
    [ObservableProperty] [property: JsonIgnore] bool busy;
    [ObservableProperty] [property: JsonIgnore] bool waiting;
    [JsonIgnore] public CancellationTokenSource? Stop { get; set; }
    [JsonIgnore] public string Caption => Kind == Kind.Issue ? Ticket : Title.Length > 42 ? Title[..41]+"…" : Title;
    [JsonIgnore] public string Subtitle => Kind == Kind.Chat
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
    public string Folder { get; set; } = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    public List<string> Projects { get; set; } = [];
    public string Jira { get; set; } = "";
    public string User { get; set; } = "";
    public string Jql { get; set; } = "assignee = currentUser() AND resolution = Unresolved ORDER BY updated DESC";
    public string JiraAuth { get; set; } = "Windows";
    public Dictionary<string,string> Paths { get; set; } = [];
    public bool Dark { get; set; }
    public double Rail { get; set; } = 264;
    public bool RailHidden { get; set; }
    public string Category { get; set; } = "chats";
    public string MarkdownMode { get; set; } = "edit";
    public string Instructions { get; set; } = "";
    public string Active { get; set; } = "";
    public bool Maximized { get; set; }
    public double Width { get; set; } = 1320;
    public double Height { get; set; } = 840;
}
