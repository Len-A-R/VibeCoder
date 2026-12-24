using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using static VibeCoder.GitClient;

namespace VibeCoder.Runtime;

public sealed record LinkQuery(string Key="",string Repo="",string Text="",bool Refresh=false,string Token="",string Expected="",
    string Move="",JiraDraft? Draft=null,JiraValue[]? Fields=null,string Project="",string Type="",bool Scoped=false);
public sealed record RepoLink(string Id,string Name,string Branch);
public sealed record RefLink(string Kind,string Name,string Hash,string Subject,DateTime At);
// Node addresses the linking node in the other map. Target is the anchor it points to here, or "" for the whole map.
public sealed record BackLink(string Board,string Title,string Node,string NodeTitle,string Target);
public sealed record LinkReply(LinkState[]? States=null,IssueLink[]? Issues=null,RepoLink[]? Repos=null,RefLink[]? Refs=null,
    JiraForm? Form=null,JiraMove[]? Moves=null,BackLink[]? Back=null,IssueLink? Issue=null,JiraChoice[]? Users=null,
    bool Conflict=false,string Notice="",JiraTree? Tree=null);

// The computer that owns the project resolves every binding. A phone never receives Jira credentials,
// absolute paths or direct access to a repository.
public sealed class ProjectLinks(string folder,Store db,Preferences prefs,object gate)
{
    public static bool Handles(string action)=>action.StartsWith("link-",StringComparison.Ordinal);
    public static bool Reads(string action)=>action is "link-state" or "link-repos" or "link-refs" or "link-commits" or "link-commit" or "link-commit-diff" or "link-issues"
        or "link-jira-form" or "link-jira-users" or "link-jira-moves" or "link-jira-issue" or "link-jira-tree" or "link-back";
    sealed record Cache(string Site,Dictionary<string,IssueLink> Items);
    // GetOrAdd may run its factory more than once under contention. A Lazy is published once, and only that one starts the request.
    static readonly ConcurrentDictionary<string,Lazy<Task<string>>> creating=new();
    static readonly ConcurrentDictionary<string,SemaphoreSlim> moving=new();
    static readonly ConcurrentDictionary<string,(DateTime At,RepoLink[] Repos)> repositories=new();
    static readonly TimeSpan Fresh=TimeSpan.FromSeconds(20);

    static string Hash(string value)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    string Scope=>Hash(GitConfig.RootKey(folder))[..24];
    string CacheKey=>StorageKey(folder);
    internal static string StorageKey(string folder)=>"jira-links/"+Hash(GitConfig.RootKey(folder))[..24];
    Dictionary<string,IssueLink> Known()
    {
        lock(gate)
        {
            try
            {
                if(db.Get(CacheKey) is {} json&&JsonSerializer.Deserialize<Cache>(json) is {} cache&&cache.Site==prefs.Jira&&cache.Items!=null)
                    return new(cache.Items,StringComparer.OrdinalIgnoreCase);
            }
            catch(JsonException){}
            return new(StringComparer.OrdinalIgnoreCase);
        }
    }
    void Remember(IEnumerable<IssueLink> issues)
    {
        var items=Known();
        foreach(var issue in issues)
        {
            // A lost issue keeps its last known title, so a broken chip still says what it pointed to.
            if(issue.Missing&&items.TryGetValue(issue.Key,out var old))items[issue.Key]=old with{Missing=true,Fetched=issue.Fetched};
            else items[issue.Key]=issue;
        }
        while(items.Count>2000)items.Remove(items.MinBy(p=>p.Value.Fetched).Key);
        lock(gate)db.Set(CacheKey,JsonSerializer.Serialize(new Cache(prefs.Jira,items)));
    }

    sealed class Unconfirmed(string message):IOException(message);
    static string Offline(Exception ex)=>ex is JiraRejected or Unconfirmed?ex.Message:"Jira недоступна: "+ex.Message.Short(160);
    static bool Network(Exception ex)=>ex is HttpRequestException or IOException or InvalidOperationException or ArgumentException or
        JsonException or TaskCanceledException;

    public async Task<Reply> Execute(Request request,bool observer,bool files,CancellationToken cancel)
    {
        try
        {
            var q=request.Link??new();
            string action=request.Action;
            if(!Handles(action)||observer&&!Reads(action))return new(Error:"Подключение доступно только для просмотра.");
            if(action.StartsWith("link-jira",StringComparison.Ordinal)||action=="link-issues")
            {
                if(prefs.Jira=="")return new(Error:"Jira не настроена для этого проекта.");
                if(!Reads(action)&&!request.Accept)return new(Error:"Подтвердите изменение в Jira.");
            }
            switch(action)
            {
                case "link-state":return await States(request.BoardId,q.Refresh,files,cancel);
                case "link-back":return new(Link:new(Back:Back(request.BoardId,files)));
                case "link-repos":return new(Link:new(Repos:await Repos(cancel)));
                case "link-refs":return new(Link:new(Refs:await Refs(Root(q.Repo),cancel)));
                case "link-commits":return await Commits(Root(q.Repo),q.Text?.Trim()??"",q.Key??"",cancel);
                case "link-commit":return await Commit(Root(q.Repo),q.Key??"","",cancel);
                case "link-commit-diff":
                    // A diff shows file contents, so it needs the same permission as reading the files.
                    if(!files)return new(Error:"Для просмотра изменений нужен доступ к файлам проекта.");
                    return await Commit(Root(q.Repo),q.Key??"",q.Text??"",cancel);
                case "link-issues":
                {
                    if(q.Text is not {Length:<=200})return new(Error:"Запрос длиннее 200 символов.");
                    using var http=Jira.Open(prefs);
                    var found=await Jira.Find(http,q.Text,q.Scoped?prefs.Jql:"",cancel);
                    Remember(found);
                    return new(Link:new(Issues:found));
                }
                case "link-jira-form":
                {
                    using var http=Jira.Open(prefs);
                    return new(Link:new(Form:await Jira.Form(http,q.Project??"",q.Type??"",cancel)));
                }
                case "link-jira-users":
                {
                    if(q.Text is not {Length:<=100})return new(Error:"Запрос длиннее 100 символов.");
                    if(q.Key!=""&&!Jira.IssueKey(q.Key))return new(Error:"Проверьте ключ Jira.");
                    using var http=Jira.Open(prefs);
                    return new(Link:new(Users:await Jira.Users(http,q.Project??"",q.Key,q.Text,cancel)));
                }
                case "link-jira-tree":
                    if(q.Key is not {Length:>0 and <=1024})return new(Error:"Укажите ссылку или ключ Jira.");
                    return new(Link:new(Tree:await Jira.ReadTree(prefs,q.Key,cancel)));
                case "link-jira-issue":
                {
                    // Any bound issue, not only those of the saved filter. Read only.
                    using var http=Jira.Open(prefs);
                    var issue=(await Jira.Links(http,[q.Key],cancel)).Single();
                    Remember([issue]);
                    var known=issue.Missing?Known().GetValueOrDefault(issue.Key)??issue:issue;
                    known=known with{Missing=issue.Missing};
                    // The same description as the chip tooltip, formatted here once for every client.
                    return new(Link:new(Issue:known,Notice:Tip(known)));
                }
                case "link-jira-moves":
                {
                    using var http=Jira.Open(prefs);
                    var issue=await Jira.One(http,q.Key,cancel);
                    Remember([issue]);
                    return new(Link:new(Issue:issue,Moves:await Jira.Moves(http,q.Key,cancel)));
                }
                case "link-jira-create":return await Create(q);
                case "link-jira-move":return await Move(q);
                default:return new(Error:"Неизвестная команда.");
            }
        }
        catch(OperationCanceledException) when(cancel.IsCancellationRequested){throw;}
        catch(Exception ex) when(Network(ex)||ex is UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            bool jira=request.Action.Contains("jira")||request.Action=="link-issues";
            return new(Error:jira?Offline(ex):ex.Message.Short(300));
        }
    }

    // ---- State of every binding of one map ----

    static string Tip(IssueLink issue)
    {
        var rows=new List<string>{issue.Key+(issue.Title==""?"":" · "+issue.Title)};
        if(issue.Missing)rows.Add("Задача не найдена в Jira или недоступна.");
        if(issue.Status!="")rows.Add("Статус: "+issue.Status);
        if(issue.Type!="")rows.Add("Тип: "+issue.Type);
        rows.Add("Исполнитель: "+(issue.Assignee==""?"не назначен":issue.Assignee));
        if(issue.Priority!="")rows.Add("Приоритет: "+issue.Priority);
        if(issue.Versions.Length>0)rows.Add("Версия: "+string.Join(", ",issue.Versions));
        if(issue.Updated!="")rows.Add("Обновлена: "+Jira.Date(issue.Updated));
        rows.Add("Проверено: "+issue.Fetched.ToLocalTime().ToString("dd.MM.yyyy HH:mm"));
        return string.Join("\n",rows);
    }
    static LinkState Describe(MapBinding b,IssueLink? issue,bool configured)
    {
        if(issue==null)return new(b.Id,Tip:b.Target+(b.Label==""?"":" · "+b.Label)+"\n"+(configured?"Сведения ещё не получены из Jira.":"Jira не настроена для этого проекта."));
        return new(b.Id,Status:issue.Missing?"нет доступа":issue.Status,Tone:issue.Category,Broken:issue.Missing,Tip:Tip(issue));
    }

    async Task<Reply> States(string board,bool refresh,bool files,CancellationToken cancel)
    {
        MapBinding[] bindings;
        lock(gate)
        {
            if(ProjectMaps.Peek(db,folder,board,files) is not {} doc)return new(Error:"Карта недоступна.");
            bindings=doc.State.Bindings().Select(x=>x.Binding).Take(4000).ToArray();
        }
        var states=new List<LinkState>();
        string notice="";
        var keys=bindings.Where(b=>b.Kind=="jira").Select(b=>b.Target).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if(keys.Length>0)
        {
            var known=Known();
            if(refresh&&prefs.Jira!="")
            {
                var stale=keys.Where(k=>!known.TryGetValue(k,out var hit)||DateTime.UtcNow-hit.Fetched>Fresh).ToArray();
                if(stale.Length>0)
                    try
                    {
                        using var http=Jira.Open(prefs);
                        Remember(await Jira.Links(http,stale,cancel));
                        known=Known();
                    }
                    catch(Exception ex) when(Network(ex)&&!cancel.IsCancellationRequested)
                    {notice=Offline(ex)+" Показаны сохранённые сведения.";}
            }
            states.AddRange(bindings.Where(b=>b.Kind=="jira").Select(b=>Describe(b,known.GetValueOrDefault(b.Target),prefs.Jira!="")));
        }
        var code=bindings.Where(b=>b.Kind=="code").ToArray();
        if(code.Length>0)
            states.AddRange(files?await Task.Run(()=>Code(code,cancel),cancel):
                code.Select(b=>new LinkState(b.Id,Tip:b.Target+"\nНет права чтения файлов проекта.")));
        var git=bindings.Where(b=>b.Git).ToArray();
        foreach(var group in git.GroupBy(b=>b.Repo))states.AddRange(await Git(group.Key,group.ToArray(),cancel));
        lock(gate)
            foreach(var b in bindings.Where(b=>b.Kind=="map"))states.Add(Map(b,files));
        return new(Link:new(States:states.ToArray(),Notice:notice));
    }

    LinkState[] Code(MapBinding[] bindings,CancellationToken cancel)
    {
        var result=new List<LinkState>();
        foreach(var file in bindings.GroupBy(b=>b.Target))
        {
            cancel.ThrowIfCancellationRequested();
            var reply=ProjectFiles.ReadCore(folder,new("read-file",Text:file.Key),cancel);
            foreach(var b in file)
            {
                if(reply.Error.Contains("1 МБ")){result.Add(new(b.Id,Tip:b.Target+"\nФайл больше 1 МБ. Положение строк не проверяется."));continue;}
                if(reply.Error!=""){result.Add(new(b.Id,Broken:true,Tip:b.Target+"\nФайл удалён, переименован или недоступен."));continue;}
                if(b.First==0||reply.Data!=null){result.Add(new(b.Id,Tip:b.Target));continue;}
                var place=CodeAnchor.Locate(b,reply.Live);
                result.Add(place.State switch
                {
                    "exact"=>new(b.Id,Tip:b.Target+"\nСтроки "+b.Lines),
                    "moved"=>new(b.Id,Caption:(b with{First=place.First,Last=place.Last}).Caption,First:place.First,Last:place.Last,
                        Tip:b.Target+"\nФрагмент сместился: строки "+place.First+"–"+place.Last+" (было "+b.Lines+").",Note:"moved"),
                    "ambiguous"=>new(b.Id,Tip:b.Target+"\nФрагмент найден в нескольких местах. Откройте привязку и выберите нужное.",Note:"ambiguous"),
                    _=>new(b.Id,Tip:b.Target+"\nФрагмент изменён. Откройте привязку, чтобы указать строки заново.",Note:"changed")
                });
            }
        }
        return result.ToArray();
    }

    LinkState Map(MapBinding b,bool files)
    {
        if(ProjectMaps.Peek(db,folder,b.Target,true) is not {} target)
            return new(b.Id,Broken:true,Tip:(b.Label==""?"Карта":b.Label)+"\nКарта удалена.");
        if(target.Info.Files&&!files)return new(b.Id,Caption:target.Info.Title,Tip:target.Info.Title+"\nДля этой карты нужен доступ к файлам проекта.");
        if(b.Node=="")return new(b.Id,Caption:target.Info.Title,Tip:"Карта «"+target.Info.Title+"»");
        int node=target.State.FindAnchor(b.Node);
        if(node<0||target.State.Excluded.Contains(node))
            return new(b.Id,Caption:target.Info.Title,Broken:true,Tip:"Карта «"+target.Info.Title+"»\nУзел «"+b.Label+"» удалён.");
        string title=target.State.Styles[node].Title is {Length:>0} current?current.ReplaceLineEndings(" "):b.Label;
        var task=target.State.Styles[node].Details;
        string progress=task?.Issue?.ProgressText??(task is {Progress:>=0}?task.Progress+"%":"");
        return new(b.Id,Caption:(target.Info.Title.Short(28)+" › "+title).Short(60),Status:progress,Tone:task?.Progress==100?"done":"",Tip:"Карта «"+target.Info.Title+"»\nУзел «"+title+"»");
    }

    BackLink[] Back(string board,bool files)
    {
        lock(gate)
        {
            var result=new List<BackLink>();
            foreach(var info in ProjectMaps.AllSheets(db,folder,files))
            {
                if(ProjectMaps.Peek(db,folder,info.Id,files) is not {} doc)continue;
                foreach(var (node,binding) in doc.State.Bindings())
                {
                    if(binding.Kind!="map"||binding.Target!=board||info.Id==board&&binding.Node=="")continue;
                    var style=doc.State.Styles[node];
                    result.Add(new(info.Id,doc.Info.Title,binding.Id,style.Title.ReplaceLineEndings(" ").Short(80),binding.Node));
                    if(result.Count>=500)return result.ToArray();
                }
            }
            return result.ToArray();
        }
    }

    // ---- Git. Every command here only reads. Following a binding never touches the working copy. ----

    static bool Marker(string path)=>Path.Exists(Path.Combine(path,".git"));
    string Root(string? repo)
    {
        repo??="";
        if(repo.Length>1024||repo.Split('/').Any(p=>p is "." or ".."||p.IndexOfAny(['\\',':','\0'])>=0)||repo.StartsWith('/')||repo.EndsWith('/'))
            throw new IOException("Некорректный репозиторий.");
        string path=repo==""?folder:Path.GetFullPath(repo,folder);
        if(repo!=""&&(!Results.InDirectory(path,folder)||!Marker(path)))throw new IOException("Репозиторий «"+repo+"» недоступен.");
        if(repo==""&&!Inside(folder))throw new IOException("В корне проекта нет репозитория Git.");
        return path;
    }
    static bool Inside(string path)
    {
        for(var dir=new DirectoryInfo(path);dir!=null;dir=dir.Parent)if(Marker(dir.FullName))return true;
        return false;
    }
    static async Task<string> Branch(string root,CancellationToken cancel)
    {
        try{return (await GitRead(root,cancel,"symbolic-ref","--short","-q","HEAD")).Trim();}
        catch(IOException){return "";}
    }
    async Task<RepoLink[]> Repos(CancellationToken cancel)
    {
        string key=GitConfig.RootKey(folder);
        if(repositories.TryGetValue(key,out var cached)&&DateTime.UtcNow-cached.At<TimeSpan.FromSeconds(15))return cached.Repos;
        var found=new List<RepoLink>();
        if(Inside(folder))found.Add(new("",new DirectoryInfo(folder).Name,await Branch(folder,cancel)));
        else
        {
            var paths=await Task.Run(()=>{
                var list=new List<string>();
                var pending=new Queue<(string Path,int Depth)>();
                pending.Enqueue((folder,0));
                var options=new EnumerationOptions{IgnoreInaccessible=true,AttributesToSkip=FileAttributes.System|FileAttributes.ReparsePoint};
                int visited=0;
                while(pending.TryDequeue(out var item)&&visited<20000&&list.Count<200)
                {
                    cancel.ThrowIfCancellationRequested();
                    try
                    {
                        foreach(var path in Directory.EnumerateDirectories(item.Path,"*",options))
                        {
                            visited++;
                            string name=Path.GetFileName(path);
                            if(name is ".git" or ".agent-work" or "node_modules")continue;
                            // A repository is a boundary. Its submodules belong to it.
                            if(Marker(path))list.Add(path);
                            else if(item.Depth<6)pending.Enqueue((path,item.Depth+1));
                        }
                    }
                    catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){}
                }
                return list;
            },cancel);
            foreach(string path in paths.OrderBy(p=>p,StringComparer.OrdinalIgnoreCase))
            {
                string id=Path.GetRelativePath(folder,path).Replace(Path.DirectorySeparatorChar,'/');
                found.Add(new(id,id,await Branch(path,cancel)));
            }
        }
        var repos=found.ToArray();
        repositories[key]=(DateTime.UtcNow,repos);
        return repos;
    }

    static async Task<RefLink[]> Refs(string root,CancellationToken cancel)
    {
        string text=await GitRead(root,cancel,"for-each-ref","--count=3000","--sort=-committerdate",
            "--format=%(refname)%1f%(objectname)%1f%(*objectname)%1f%(creatordate:unix)%1f%(subject)","refs/heads","refs/remotes","refs/tags");
        var rows=new List<RefLink>();
        foreach(string line in text.Split('\n',StringSplitOptions.RemoveEmptyEntries))
        {
            var p=line.TrimEnd('\r').Split('\u001f');
            if(p.Length<5||p[0].EndsWith("/HEAD",StringComparison.Ordinal))continue;
            string kind=p[0].StartsWith("refs/heads/")?"branch":p[0].StartsWith("refs/remotes/")?"remote":"tag";
            rows.Add(new(kind,p[0],p[2]!=""?p[2]:p[1],p[4].Short(120),
                long.TryParse(p[3],out long unix)?DateTimeOffset.FromUnixTimeSeconds(unix).UtcDateTime:DateTime.UnixEpoch));
        }
        return rows.ToArray();
    }

    // Key limits the list to the history of one branch, tag or commit.
    static async Task<Reply> Commits(string root,string text,string revision,CancellationToken cancel)
    {
        if(text.Length>200||text.Any(char.IsControl))return new(Error:"Введите до 200 символов для поиска.");
        bool hash=revision.Length is 40 or 64&&revision.All(Uri.IsHexDigit);
        if(revision!=""&&!hash&&!AnswerMap.ValidBinding(new(MapBinding.NewId(),revision.StartsWith("refs/heads/")?"branch":
            revision.StartsWith("refs/remotes/")?"remote":"tag",revision)))return new(Error:"Некорректная ссылка Git.");
        const string format="--format=%H%x1f%an%x1f%ct%x1f%D%x1f%s";
        var rows=new List<Revision>();
        void Parse(string output)
        {
            foreach(string line in output.Split('\n',StringSplitOptions.RemoveEmptyEntries))
            {
                var p=line.TrimEnd('\r').Split('\u001f',5);
                if(p.Length<5||rows.Any(r=>r.Full==p[0]))continue;
                rows.Add(new(p[0][..7],p[1],p[4].Short(160),p[3],
                    long.TryParse(p[2],out long unix)?DateTimeOffset.FromUnixTimeSeconds(unix).UtcDateTime:DateTime.UnixEpoch,p[0]));
            }
        }
        if(revision!="")
        {
            Parse(await GitRead(root,cancel,"log","--date-order","-n","200",format,revision+(hash?"^{commit}":""),"--"));
            return new(Revisions:rows.ToArray());
        }
        if(text.Length is >=4 and <=64&&text.All(Uri.IsHexDigit))
            try{Parse(await GitRead(root,cancel,"log","-n","1",format,text+"^{commit}","--"));}
            catch(IOException){}
        if(text=="")Parse(await GitRead(root,cancel,"log","--all","--date-order","-n","200",format,"--"));
        else
        {
            Parse(await GitRead(root,cancel,"log","--all","--date-order","-n","150","-i","--fixed-strings","--grep="+text,format,"--"));
            Parse(await GitRead(root,cancel,"log","--all","--date-order","-n","50","-i","--fixed-strings","--author="+text,format,"--"));
        }
        return new(Revisions:rows.ToArray());
    }

    // The files of one commit, or the diff of one of its files, in the repository of the binding. Read only.
    static async Task<Reply> Commit(string root,string hash,string path,CancellationToken cancel)
    {
        if(hash.Length is not (40 or 64)||!hash.All(Uri.IsHexDigit))return new(Error:"Укажите полный SHA коммита.");
        var details=await GitHistory.Details(root,hash,cancel);
        if(path=="")return new(Changes:details.Files.Select(f=>new Change(f.Code,f.Path)).ToArray(),Live:details.Message);
        if(!details.Files.Any(f=>f.Path==path))return new(Error:"В коммите нет такого файла.");
        return new(Diff:await GitRead(root,cancel,"show","--format=","--root","--diff-merges=first-parent","--no-show-signature","--no-color",
            "--no-textconv","--no-ext-diff","--no-renames","-U5",hash,"--",":(top,literal)"+path));
    }

    async Task<LinkState[]> Git(string repo,MapBinding[] bindings,CancellationToken cancel)
    {
        string name=repo==""?"":repo+" · ";
        string root;
        try{root=Root(repo);}
        catch(IOException){return bindings.Select(b=>new LinkState(b.Id,Broken:true,Tip:(repo==""?"Репозиторий проекта":repo)+"\nРепозиторий недоступен.")).ToArray();}
        var result=new List<LinkState>();
        try
        {
            var refs=bindings.Any(b=>b.Kind is "branch" or "remote" or "tag")?(await Refs(root,cancel)).ToDictionary(r=>r.Name):[];
            var known=new HashSet<string>();
            var commits=bindings.Where(b=>b.Kind=="commit").Select(b=>b.Target).Distinct().ToArray();
            if(commits.Length>0)
            {
                string answer=await GitRun(root,cancel,string.Join("\n",commits.Select(c=>c+"^{commit}"))+"\n",false,"cat-file","--batch-check");
                var lines=answer.Split('\n',StringSplitOptions.RemoveEmptyEntries);
                for(int i=0;i<Math.Min(lines.Length,commits.Length);i++)
                    if(lines[i].Contains(" commit "))known.Add(commits[i]);
            }
            foreach(var b in bindings)
                result.Add(b.Kind switch
                {
                    "repo"=>new(b.Id,Tip:"Репозиторий "+(repo==""?new DirectoryInfo(folder).Name:repo)),
                    "commit"=>known.Contains(b.Target)?new(b.Id,Tip:name+"коммит "+b.Target+(b.Label==""?"":"\n"+b.Label)):
                        new(b.Id,Broken:true,Tip:name+"коммит "+b.Target[..7]+"\nКоммит недоступен в репозитории."),
                    _=>refs.TryGetValue(b.Target,out var found)?new(b.Id,Tip:name+b.KindName+" "+b.ShortTarget+"\n"+found.Hash[..Math.Min(7,found.Hash.Length)]+" "+found.Subject):
                        new(b.Id,Broken:true,Tip:name+b.KindName+" "+b.ShortTarget+"\n"+(b.Kind=="tag"?"Тег удалён.":"Ветка удалена или переименована."))
                });
        }
        catch(Exception ex) when(ex is IOException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            result.Clear();
            result.AddRange(bindings.Select(b=>new LinkState(b.Id,Tip:name+b.Caption+"\nGit недоступен: "+ex.Message.Short(120))));
        }
        return result.ToArray();
    }

    // ---- Jira writes. Each one answers an explicit, confirmed user action. ----

    async Task<Reply> Create(LinkQuery q)
    {
        if(q.Draft is not {} draft||!Guid.TryParseExact(q.Token,"N",out _))return new(Error:"Некорректный запрос создания задачи.");
        string mark="jira-created/"+Scope+"/"+q.Token;
        string? done;
        lock(gate)done=db.Get(mark);
        // The same form submitted twice, or retried after a timeout, must yield one issue.
        if(done is {Length:>1})return await Created(done);
        var run=creating.GetOrAdd(mark,_=>new Lazy<Task<string>>(Run,LazyThreadSafetyMode.ExecutionAndPublication));
        try{return await Created(await run.Value);}
        // Not an error: the issue may exist. The form offers to check again or, by an explicit choice, to create a new one.
        catch(Unconfirmed ex){return new(Link:new(Conflict:true,Notice:ex.Message));}
        finally{creating.TryRemove(new(mark,run));}

        async Task<string> Run()
        {
            // Only one run of a request exists at a time. Read its outcome here, not before joining: a run that
            // finished in between has already recorded the key or the uncertain mark.
            string? recorded;
            lock(gate)recorded=db.Get(mark);
            if(recorded is {Length:>1})return recorded;
            bool uncertain=recorded=="?";
            // The client may disconnect. The request still runs to completion so that its outcome is recorded.
            using var limit=new CancellationTokenSource(TimeSpan.FromSeconds(60));
            using var http=Jira.Open(prefs);
            string key="";
            if(uncertain)
            {
                // The issue was sent once already. Only the issue with this request's token may be bound, and nothing is sent again.
                key=await Jira.Recent(http,draft,q.Token,limit.Token);
                if(key=="")throw new Unconfirmed("Задача с отметкой этого запроса в Jira не найдена. Поиск Jira может обновляться с задержкой: проверьте ещё раз через минуту или посмотрите задачи в Jira. Если задачи там нет, создайте её заново.");
            }
            else
            {
                lock(gate)db.Set(mark,"?");
                try{key=(await Jira.Create(http,draft,q.Token,limit.Token)).Key;}
                catch(JiraRejected){lock(gate)db.Set(mark,"");throw;}
                // No connection was established, so the request certainly did not reach Jira.
                catch(HttpRequestException ex) when(ex.HttpRequestError is HttpRequestError.ConnectionError or HttpRequestError.NameResolutionError)
                {
                    lock(gate)db.Set(mark,"");throw;
                }
                catch(Exception ex) when(Network(ex)||ex is OperationCanceledException)
                {
                    try{key=await Jira.Recent(http,draft,q.Token,limit.Token);}
                    catch(Exception again) when(Network(again)||again is OperationCanceledException){}
                    if(key=="")throw new Unconfirmed("Связь с Jira прервалась, и создание задачи не подтверждено. «Проверить ещё раз» найдёт задачу, если Jira её всё-таки создала. Если её нет и в Jira, создайте задачу заново.");
                }
            }
            lock(gate)db.Set(mark,key);
            return key;
        }
        async Task<Reply> Created(string key)
        {
            IssueLink issue=new(key,draft.Summary.ReplaceLineEndings(" ").Trim(),"","","","",[],"",DateTime.UtcNow,Project:draft.Project);
            try
            {
                using var http=Jira.Open(prefs);
                using var limit=new CancellationTokenSource(TimeSpan.FromSeconds(20));
                issue=await Jira.One(http,key,limit.Token);
            }
            catch(Exception ex) when(Network(ex)||ex is OperationCanceledException){}
            Remember([issue]);
            return new(Link:new(Issue:issue));
        }
    }

    async Task<Reply> Move(LinkQuery q)
    {
        if(!Jira.IssueKey(q.Key)||q.Move is not {Length:>0 and <=40}||q.Expected is not {Length:<=200})return new(Error:"Некорректный запрос перехода.");
        var guard=moving.GetOrAdd(Scope+"/"+q.Key.ToUpperInvariant(),_=>new(1,1));
        if(!await guard.WaitAsync(0))return new(Error:"Статус этой задачи уже изменяется. Дождитесь завершения.");
        try
        {
            using var limit=new CancellationTokenSource(TimeSpan.FromSeconds(60));
            using var http=Jira.Open(prefs);
            // Compare with what the user saw. Someone else may have moved the issue meanwhile.
            var before=await Jira.One(http,q.Key,limit.Token);
            Remember([before]);
            if(q.Expected!=""&&before.Status!=q.Expected)
                return new(Link:new(Issue:before,Conflict:true,Notice:"Статус задачи уже изменён в Jira: «"+before.Status+"». Переход не выполнен. Сведения обновлены."));
            var moves=await Jira.Moves(http,q.Key,limit.Token);
            if(moves.FirstOrDefault(m=>m.Id==q.Move) is not {} move)
                return new(Link:new(Issue:before,Moves:moves,Conflict:true,Notice:"Этот переход больше недоступен. Выберите действие из обновлённого списка."));
            try{await Jira.Move(http,q.Key,q.Move,q.Fields,limit.Token);}
            catch(Exception ex) when(ex is not JiraRejected&&(Network(ex)||ex is OperationCanceledException))
            {
                IssueLink? now=null;
                try{now=await Jira.One(http,q.Key,limit.Token);}
                catch(Exception again) when(Network(again)||again is OperationCanceledException){}
                if(now==null||now.Status!=move.Status||move.Status==before.Status)
                    throw new Unconfirmed("Связь с Jira прервалась. Статус мог не измениться: обновите сведения перед повтором.");
            }
            var after=await Jira.One(http,q.Key,limit.Token);
            Remember([after]);
            return new(Link:new(Issue:after));
        }
        finally{guard.Release();}
    }
}
