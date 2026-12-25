namespace VibeCoder.Runtime;

public sealed record ProjectEntry(string Path,bool Directory);

public static class ProjectFiles
{
    // Wire paths always use '/', relative to the project selected by the desktop.
    static bool Segment(string name)=>!string.IsNullOrEmpty(name)&&name is not ("." or "..")&&
        !name.Equals(".git",StringComparison.OrdinalIgnoreCase)&&name.IndexOfAny(['\\',':','\0'])<0&&
        (!OperatingSystem.IsWindows()||!name.EndsWith('.')&&!name.EndsWith(' '));

    public static Task<string> LocalPath(string root,SourceLink link)=>Task.Run(()=>{
        string path=Path.GetFullPath(link.Path,root);
        if(!link.IsFolder&&link.Bare&&!File.Exists(path))
        {
            var found=SourceLink.Find(root,link.Path);
            if(found.Count!=1)throw new IOException("Не удалось однозначно определить файл проекта.");
            path=found[0];
        }
        path=Path.TrimEndingDirectorySeparator(path);
        if(!Results.InDirectory(path,root)||!(link.IsFolder?Directory.Exists(path):File.Exists(path))||
           !Path.GetRelativePath(root,path).Split(Path.DirectorySeparatorChar).All(Segment))
            throw new IOException("Объект недоступен в этом проекте.");
        return path;
    });

    public static Task<Reply> Read(string root,Request command,bool allowed,CancellationToken cancel)
    {
        if(!allowed)return Task.FromResult(new Reply(Error:"На компьютере отключено чтение файлов проекта."));
        return Task.Run(()=>command.Action=="map-files"?MapProjectFiles.Read(root,command.SourceQuery,cancel):ReadCore(root,command,cancel),cancel);
    }

    internal static Reply ReadCore(string root,Request command,CancellationToken cancel)
    {
        try
        {
            string relative=command.Text;
            bool folderLink=command.Action=="read-reference"&&relative.EndsWith('/');
            if(folderLink)relative=Path.TrimEndingDirectorySeparator(relative);
            if(command.Action=="read-reference"&&Path.IsPathFullyQualified(relative))
            {
                if(relative.StartsWith("//")||relative.StartsWith(@"\\")||!Results.InDirectory(relative,root))
                    return new(Error:"Ссылка за пределами проекта.");
                relative=Path.GetRelativePath(root,relative).Replace(Path.DirectorySeparatorChar,'/');
            }
            if(folderLink)command=command with{Action="folder",Title=""};
            if(relative.Length>2048||relative!=""&&!relative.Split('/').All(Segment))
                return new(Error:"Недопустимый путь к файлу.");
            if(Path.IsPathRooted(relative))return new(Error:"Недопустимый путь.");
            string current=relative==""?root:Path.GetFullPath(relative,root);
            // A bare `Unit.pas:42` cited by an agent: use the only project file with this name.
            if(command.Action=="read-reference"&&!File.Exists(current)&&relative!=""&&!relative.Contains('/'))
            {
                var found=SourceLink.Find(root,relative,2,cancel);
                if(found.Count>1)return new(Error:"В проекте несколько файлов «"+relative+"».");
                if(found.Count==1)current=found[0];
            }
            if(!Results.InDirectory(current,root))return new(Error:"Путь вне проекта или содержит ссылку.");
            if(command.Action is "read-file" or "read-reference")
            {
                if(!File.Exists(current)||File.GetAttributes(current).HasFlag(FileAttributes.System))return new(Error:"Файл недоступен.");
                var info=new FileInfo(current);
                if(info.Length>1_000_000||info.Attributes.HasFlag(FileAttributes.Device))return new(Error:"Просмотр доступен для файлов до 1 МБ.");
                if(command.Action=="read-reference"&&command.Title=="download")
                {
                    using var input=File.OpenRead(current);
                    return new(Data:MapFiles.ReadBounded(input,1_000_000));
                }
                if(Results.Format(current) is "png" or "jpg" or "gif" or "webp")
                {
                    var bytes=File.ReadAllBytes(current);
                    if(Materials.ImageFormat(bytes)==null)return new(Error:"Не удалось прочитать изображение.");
                    return new(Data:bytes);
                }
                return new(Live:Platform.ReadTextFile(current));
            }
            if(command.Action!="folder"||!Directory.Exists(current))return new(Error:"Каталог недоступен.");
            var rows=new List<ProjectEntry>();
            var stack=new Stack<DirectoryInfo>();
            stack.Push(new DirectoryInfo(current));
            string query=command.Title.Trim();
            bool search=query!="";
            var options=new EnumerationOptions{IgnoreInaccessible=true,AttributesToSkip=FileAttributes.ReparsePoint|FileAttributes.System};
            int visited=0;
            while(stack.TryPop(out var folder))
            {
                cancel.ThrowIfCancellationRequested();
                if(!Results.InDirectory(folder.FullName,root))continue;
                foreach(var file in folder.EnumerateFileSystemInfos("*",options))
                {
                    cancel.ThrowIfCancellationRequested();
                    if(!Segment(file.Name))continue;
                    bool directory=file is DirectoryInfo;
                    if(search&&directory)stack.Push((DirectoryInfo)file);
                    if(!search||file.Name.Contains(query,StringComparison.OrdinalIgnoreCase))
                        rows.Add(new(Path.GetRelativePath(root,file.FullName).Replace(Path.DirectorySeparatorChar,'/'),directory));
                    if(++visited>=40000||rows.Count>=(search?200:1500))return List(true);
                }
            }
            return List(false);
            Reply List(bool limited)=>new(Id:limited?"limit":"",Entries:rows.OrderByDescending(x=>x.Directory)
                .ThenBy(x=>x.Path,StringComparer.OrdinalIgnoreCase).ToArray());
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {return new(Error:"Файл или папка недоступны для просмотра.");}
    }
}
