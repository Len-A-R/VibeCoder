using System.Text;
using System.Text.Json;

namespace VibeCoder.Runtime;

// The desktop supplies the project root and device permission. A tool cannot choose either.
public sealed record MapFileQuery(string Action,string[] Folders,string Path="",string Query="",int First=0,int Last=0,int Offset=0);

internal static class MapProjectFiles
{
    static readonly StringComparer Names=OperatingSystem.IsWindows()?StringComparer.OrdinalIgnoreCase:StringComparer.Ordinal;
    static readonly HashSet<string> Ignore=new(StringComparer.OrdinalIgnoreCase){
        ".git",".svn",".hg",".vs",".idea",".ssh",".gnupg",".aws",".azure",".kube",".docker",".codex",".claude",".kimi",
        ".nuget","node_modules","bin","obj","__pycache__","VibeCoder.Data",".npmrc",".netrc",".pypirc",".git-credentials",
        "appsettings.secrets.json","credentials.json","secrets","secrets.yml","secrets.yaml"};
    static readonly HashSet<string> Extensions=new(StringComparer.OrdinalIgnoreCase){
        ".pas",".dpr",".dpk",".dproj",".groupproj",".dfm",".fmx",".inc",".sql",".psql",".ddl",".cs",".csproj",
        ".sln",".slnx",".props",".targets",".vb",".fs",".xaml",".axaml",".razor",".c",".h",".cpp",".hpp",
        ".cc",".cxx",".swift",".go",".rs",".java",".kt",".kts",".scala",".py",".rb",".php",".lua",".sh",
        ".ps1",".cmd",".bat",".js",".jsx",".ts",".tsx",".mjs",".cjs",".vue",".svelte",".html",".htm",".css",
        ".scss",".less",".xml",".toml",".yaml",".yml",".json",".jsonc",".md",".txt",".rst",".proto",".graphql",
        ".gradle",".dart",".r",".pl",".asm",".cmake",".cshtml",".resx",".conf",".ini",".config",".csv"};
    static bool Allowed(string relative)=>relative.Length<=1024&&MapMaterial.SafePath(relative)&&
        !relative.Split('/').Any(s=>Ignore.Contains(s)||s.StartsWith('.')||s.Contains('~')||s.Any(char.IsControl)||
            s.EndsWith(' ')||s.EndsWith('.')||s.Contains(':')||s.Contains('\\'));
    static bool TextFile(string path)=>Extensions.Contains(Path.GetExtension(path))||
        Path.GetFileName(path) is "Dockerfile" or "Makefile" or "Jenkinsfile" or "README";
    static string Normalize(string root,string raw)
    {
        if(raw==null||raw.Length>2048||raw.Any(char.IsControl))throw new IOException("Недопустимый путь.");
        var value=raw.Trim().Trim('"').Replace('\\','/');
        if(value.StartsWith("//")||value.Split('/').Contains("..")||value.StartsWith('/')&&OperatingSystem.IsWindows()||
            Path.IsPathRooted(value)&&!Path.IsPathFullyQualified(value))throw new IOException("Укажите путь внутри проекта.");
        var path=Path.TrimEndingDirectorySeparator(Path.GetFullPath(value==""?".":value,root));
        if(!Results.InDirectory(path,root))throw new IOException("Путь не найден, содержит ссылку или находится вне открытого проекта.");
        var relative=Path.GetRelativePath(root,path).Replace(Path.DirectorySeparatorChar,'/');
        if(relative==".")return "";
        if(!Allowed(relative)||relative.Split('/').Any(s=>s.Length==0))throw new IOException("Доступ к этому пути закрыт.");
        return relative;
    }
    static bool Within(string path,string folder)=>folder==""||Names.Equals(path,folder)||
        path.StartsWith(folder+"/",OperatingSystem.IsWindows()?StringComparison.OrdinalIgnoreCase:StringComparison.Ordinal);
    static string[] Lines(string root,string path)
    {
        if(!TextFile(path))throw new IOException("Выберите текстовый файл исходного кода.");
        var file=Path.Combine(root,path);
        if(!Results.InDirectory(file,root)||!File.Exists(file)||
            (File.GetAttributes(file)&(FileAttributes.System|FileAttributes.Device|FileAttributes.ReparsePoint))!=0)
            throw new IOException("Файл недоступен.");
        return MapMaterial.Clean(Platform.ReadTextFile(file)).ReplaceLineEndings("\n").Split('\n');
    }

    internal static Reply Read(string root,MapFileQuery? q,CancellationToken cancel)
    {
        try
        {
            if(q==null||q.Folders is not {Length:<=32}||q.Query is not {Length:<=200}||q.Offset is <0 or >1000000||
               !Path.IsPathFullyQualified(root))throw new IOException("Проверьте параметры чтения проекта.");
            root=Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
            var folders=q.Folders.Select(f=>Normalize(root,f)).Distinct(Names).ToArray();
            if(folders.Any(f=>f==""||!Directory.Exists(Path.Combine(root,f))))throw new IOException("Выберите существующие подкаталоги проекта.");
            bool scoped=folders.Length!=0;
            var path=Normalize(root,q.Path);
            bool overview=scoped&&path=="";
            if(scoped&&!overview&&!folders.Any(f=>Within(path,f)))throw new IOException("Путь вне выбранных каталогов.");
            Reply Result(object data)=>new(Id:path,Live:JsonSerializer.Serialize(data,MapTools.Json));
            if(q.Action=="info")return Result(new{project=Path.GetFileName(root),folders,readOnly=true});
            if(q.Action is "read" or "bind")
            {
                if(path==""||Directory.Exists(Path.Combine(root,path)))throw new IOException("Это каталог. Запросите map_project_list, затем выберите файл.");
                var rows=Lines(root,path);
                if(q.Action=="bind")return Result(new{path});
                int first=q.First==0?1:q.First,last=q.Last==0?rows.Length:q.Last;
                if(first<1||first>rows.Length||last<first)throw new IOException($"Проверьте диапазон. В файле {rows.Length} строк.");
                var text=new StringBuilder();int i=first;
                for(;i<=Math.Min(rows.Length,last)&&i-first<240;i++)
                {
                    if(text.Length>0&&text.Length+rows[i-1].Length>12000)break;
                    text.Append(i).Append(": ").AppendLine(rows[i-1].Short(12000));
                }
                return Result(new{path,first,last=i-1,total=rows.Length,next=i<=Math.Min(rows.Length,last)?i:0,text=text.ToString()});
            }
            if(q.Action is not ("list" or "find" or "search")||q.Action!="list"&&string.IsNullOrWhiteSpace(q.Query))
                throw new IOException("Укажите строку поиска.");
            if(overview&&q.Action=="list")return Result(new{entries=folders.Select(f=>new ProjectEntry(f,true)),next=0});
            if(!Directory.Exists(Path.Combine(root,path)))throw new IOException("Укажите каталог проекта.");
            var dirs=new Queue<string>(overview?folders:[path]);
            var entries=new List<ProjectEntry>();var hits=new List<object>();
            int visited=0,files=0,chars=0;
            long bytes=0;
            var options=new EnumerationOptions{IgnoreInaccessible=true,AttributesToSkip=FileAttributes.System|FileAttributes.ReparsePoint};
            Reply Page(int next)=>Result(new{entries,hits,next,visited,files});
            while(dirs.TryDequeue(out var dir))
            {
                cancel.ThrowIfCancellationRequested();
                var current=Path.Combine(root,dir);
                if(!Results.InDirectory(current,root))continue;
                foreach(var entry in new DirectoryInfo(current).EnumerateFileSystemInfos("*",options))
                {
                    cancel.ThrowIfCancellationRequested();
                    var rel=dir==""?entry.Name:dir+"/"+entry.Name;
                    if(!Allowed(rel))continue;
                    bool directory=entry is DirectoryInfo;
                    if(!directory&&!TextFile(rel))continue;
                    if(directory&&q.Action!="list")dirs.Enqueue(rel);
                    if(++visited<=q.Offset)continue;
                    if(visited-q.Offset>40000||entries.Count>=100||hits.Count>=40||chars>=14000||files>=400||bytes>=12_000_000)
                        return Page(visited-1);
                    if(q.Action!="search")
                    {
                        if(q.Action=="list"||entry.Name.Contains(q.Query,StringComparison.OrdinalIgnoreCase))
                        {entries.Add(new(rel,directory));chars+=rel.Length;}
                        continue;
                    }
                    if(directory||entry is not FileInfo info||info.Length>8*1024*1024)continue;
                    bytes+=info.Length;files++;
                    try
                    {
                        var rows=Lines(root,rel);int matches=0;
                        for(int i=0;i<rows.Length;i++)
                        {
                            if(i%256==0)cancel.ThrowIfCancellationRequested();
                            int at=rows[i].IndexOf(q.Query,StringComparison.OrdinalIgnoreCase);
                            if(at<0)continue;
                            var snippet=rows[i][Math.Max(0,at-80)..].Short(250);
                            hits.Add(new{path=rel,line=i+1,text=snippet});chars+=rel.Length+snippet.Length;
                            if(++matches>=5||hits.Count>=40||chars>=14000)break;
                        }
                    }
                    catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or System.Text.RegularExpressions.RegexMatchTimeoutException){}
                }
            }
            return Page(0);
        }
        catch(Exception ex) when(ex is ArgumentException or NotSupportedException or UnauthorizedAccessException or
            System.Text.RegularExpressions.RegexMatchTimeoutException or IOException)
        {
            return new(Error:ex.GetType()==typeof(IOException)?ex.Message.Short(220):"Не удалось прочитать исходники. Проверьте путь и права.");
        }
    }
}
