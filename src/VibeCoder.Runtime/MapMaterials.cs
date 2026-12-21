using System.Text.RegularExpressions;

namespace VibeCoder.Runtime;

// Explicit materials are immutable and addressed by number, independent of project browsing.
public sealed record MapMaterial(string Kind,string Title,string Text,int First=1)
{
    static readonly Regex Credentials=new(
        @"(?im)^.*(?:password|passwd|secret|api[-_ ]?key|private[-_ ]?key|access[-_ ]?token|connectionstring|authorization|пароль|токен|\btoken\b)\s*[""']?\s*[:=].*$|\bBearer\s+\S+|\b(?:sk-|ghp_|github_pat_)[a-zA-Z0-9_\-]{10,}|://[^/\s:]+:[^/\s@]+@|\beyJ[\w-]+\.[\w-]+\.[\w-]+",
        RegexOptions.CultureInvariant,TimeSpan.FromSeconds(1));
    public static string Clean(string text)
    {
        if(text.Contains("-----BEGIN",StringComparison.Ordinal)&&text.Contains("PRIVATE KEY",StringComparison.Ordinal))
            return "[Содержимое с приватным ключом не передано]";
        return Credentials.Replace(text,"[скрыто]");
    }
    internal static void Redact(System.Text.Json.Nodes.JsonNode node)
    {
        if(node is System.Text.Json.Nodes.JsonObject obj)
        {
            foreach(var pair in obj.ToArray())
                if(pair.Value is System.Text.Json.Nodes.JsonValue v&&v.TryGetValue<string>(out var text))
                {
                    if(pair.Key is "title" or "text" or "comment" or "caption" or "status" or "label" or "checklist" or "formula" or "answer")
                        obj[pair.Key]=Clean(text);
                }
                else if(pair.Value!=null)Redact(pair.Value);
        }
        else if(node is System.Text.Json.Nodes.JsonArray items)foreach(var entry in items)if(entry!=null)Redact(entry);
    }
    public static bool SafePath(string path)=>!path.Replace((char)92,'/').Split('/').Any(piece=>piece.ToLowerInvariant() is ".ssh" or ".git" or ".aws" or ".gnupg" or ".azure" or ".kube" or ".npmrc" or ".netrc" or "credentials.json"||
        piece.StartsWith(".env",StringComparison.OrdinalIgnoreCase)||Regex.IsMatch(piece,
            @"(?i)^(id_rsa|id_ed25519|credentials|secrets\.json|.*\.(pfx|p12|key|pem|kdbx|keystore))$"));
    public static MapMaterial Slice(string path,string source,int first,int last)
    {
        if(!SafePath(path)||source.Contains('\0'))throw new IOException("Этот файл не подходит для анализа.");
        var rows=Clean(source).ReplaceLineEndings("\n").Split('\n');
        first=first==0?1:first;last=last==0?rows.Length:last;
        if(first<1||first>last||last>rows.Length)throw new IOException("Проверьте диапазон строк.");
        return new("code",path,string.Join('\n',rows[(first-1)..last]),first);
    }
    public static async Task<MapMaterial> Load(IWorkspace service,BoardRef reference,int first=0,int last=0,CancellationToken cancel=default)
    {
        string key=reference.Id;
        async Task<Reply> Read(Request request)
        {
            var value=await service.Call(request,cancel);
            if(value.Error!="")throw new IOException(value.Error);
            return value;
        }
        switch(reference.Kind)
        {
            case "file":
                if(!SafePath(key))throw new IOException("Секретные файлы нельзя добавлять.");
                var file=await Read(new("read-file",Text:key));
                if(file.Data!=null)throw new IOException("Выберите текстовый файл.");
                return Slice(key,file.Live,first,last);
            case "folder":
                var files=(await Read(new("folder",Text:key))).Entries??[];
                return new("folder",key==""?"Корень проекта":key,string.Join("\n",files.Where(x=>SafePath(x.Path))
                    .Select(x=>x.Path+(x.Directory?"/":""))));
            case "git":
                var changes=(await Read(new("link-commits",Link:new(Repo:key,Text:reference.Key)))).Revisions??[];
                return new("git","Git · "+key,Clean(string.Join("\n",changes.Select(c=>c.Full+" "+c.Subject))));
            case "board":
                var board=await Read(new("board-open",BoardId:key));
                if(board.Board==null||board.Map==null)throw new IOException("Карта недоступна.");
                var nodes=board.Board.Build().Edited(board.Map).Nodes;
                return new("board",Clean(board.Board.Info.Title),Clean(string.Join("\n",nodes.Where(n=>!n.Omitted)
                    .Select(n=>$"{n.Id} ← {n.Parent}  {n.Title}  {board.Map.Styles.GetValueOrDefault(n.Id)?.Comment}"))));
            case "issue":
                var issue=(await Read(new("link-jira-issue",Link:new(Key:key)))).Link?.Issue;
                if(issue==null||issue.Missing)throw new IOException("Задача Jira недоступна.");
                return new("jira",issue.Key,Clean(issue.Title+" · "+issue.Status+" · "+issue.Assignee));
            default:
                var source=await Read(new("board-source",Sources:[reference]));
                return new(reference.Kind,Clean(source.Id),Clean(source.Live));
        }
    }
}
