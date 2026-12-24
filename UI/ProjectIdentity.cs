using Microsoft.Win32;
using System.Text.Json;
using VibeCoder.Runtime;

namespace VibeCoder;

public partial class MainWindow
{
    static string ProjectNameKey(string path)=>"project-name/"+LocalHistory.Normalize(path).ToUpperInvariant();
    internal string ProjectLabel(string path)=>Db.Get(ProjectNameKey(path)) is {Length:>0} name?name:FolderLabel(path);
    void UpdateProjectTitle()=>Title=HasProject?ProjectLabel(Pref.Folder)+"   —   VibeCoder":"VibeCoder";

    internal void SetProjectName(string path,string name)
    {
        if(!ownedProjects.Contains(path))return;
        name=name.Trim();
        if(name.Length>80||name.Any(char.IsControl)){Info("Название проекта должно содержать не более 80 символов без управляющих знаков.");return;}
        Db.Set(ProjectNameKey(path),name);
        foreach(var window in session.Windows)
        {
            window.RenderProjects();window.UpdateProjectTitle();
        }
    }

    void RenameProject(string path)
    {
        if(Ask(this,"Название проекта · пустое значение вернёт имя папки",ProjectLabel(path)) is { } name)SetProjectName(path,name);
    }

    void ChangeProjectFolder(string path)
    {
        var picker=new OpenFolderDialog{Title="Новая папка проекта "+ProjectLabel(path),
            InitialDirectory=Directory.Exists(path)?path:Directory.Exists(Pref.Folder)?Pref.Folder:Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)};
        if(picker.ShowDialog(this)==true)RebindProject(path,picker.FolderName);
    }

    static string ScopeKey(string project,string scope)
    {
        string root=LocalHistory.Normalize(project).ToUpperInvariant();
        return SameFolder(project,scope)?root:root+"|"+LocalHistory.Normalize(scope).ToUpperInvariant();
    }

    static string RebasePath(string value,string path,string target)
    {
        if(value.Length==0||!Path.IsPathFullyQualified(value))return value;
        try
        {
            if(SameFolder(value,path))return target;
            string full=Path.GetFullPath(value);
            string relative=Path.GetRelativePath(path,full);
            if(Path.IsPathRooted(relative)||relative==".."||relative.StartsWith(".."+Path.DirectorySeparatorChar,StringComparison.Ordinal))return value;
            return Path.GetFullPath(relative,target);
        }
        catch(Exception ex) when(ex is IOException or ArgumentException or NotSupportedException){return value;}
    }

    static ResultFile? RebaseFile(ResultFile? file,string path,string target)=>file==null?null:
        file with{Location=RebasePath(file.Location,path,target)};

    static void RebindDocuments(IEnumerable<PageState> documents,string path,string target)
    {
        void Rebind(PageState page)
        {
            page.Folder=target;
            if(page.FilePath.Length>0)page.FilePath=RebasePath(page.FilePath,path,target);
            page.Result=RebaseFile(page.Result,path,target);
            if(page.DraftImages.Length>0)page.SetImages(page.DraftImages.Select(file=>RebaseFile(file,path,target)!).ToArray());
            for(int i=0;i<page.History.Count;i++)
            {
                var entry=page.History[i];
                if(entry.File==null&&entry.ImportedPictures==null&&entry.ExtraImages==null)continue;
                page.History[i]=entry with{File=RebaseFile(entry.File,path,target),
                    ImportedPictures=entry.ImportedPictures?.Select(file=>RebaseFile(file,path,target)!).ToArray(),
                    ExtraImages=entry.ExtraImages?.Select(file=>RebaseFile(file,path,target)!).ToArray()};
            }
            foreach(var side in page.SideChats)Rebind(side);
        }
        foreach(var page in documents)Rebind(page);
    }

    internal bool RebindProject(string path,string folder)
    {
        path=LocalHistory.Normalize(path);
        if(!ownedProjects.Contains(path))return false;
        string target;
        try{target=LocalHistory.Normalize(Path.GetFullPath(folder));}
        catch(Exception ex) when(ex is IOException or ArgumentException or NotSupportedException){Info(ex.Message);return false;}
        if(!Directory.Exists(target)){Info("Папка недоступна: "+target);return false;}
        if(SameFolder(path,target))return true;
        if(session.OwnerOf(target)!=null||Pages.Any(page=>SameFolder(page.Folder,target))||Catalog.In(target).Any())
        {Info("С выбранной папкой уже связан другой проект VibeCoder.");return false;}
        if(Conversations.Any(page=>SameFolder(page.Folder,path)&&(page.Busy||page.Waiting))||
           Pages.Any(page=>SameFolder(page.Folder,path)&&boardJobs.ActiveOn(page.Id)))
        {Info("Остановите агентов в этом проекте перед сменой папки.");return false;}
        if(SameFolder(path,Pref.Folder)&&!CanChangeGit){Info("Дождитесь завершения операции Git.");return false;}

        SaveProject();
        string oldRoot=LocalHistory.Normalize(path).ToUpperInvariant(),newRoot=LocalHistory.Normalize(target).ToUpperInvariant();
        string? selection=Db.Get("git-selected/"+oldRoot);
        string oldScope=SameFolder(path,Pref.Folder)&&GitScope.Length>0?GitScope:selection??path;
        string newScope=RebasePath(oldScope,path,target);
        string oldScopeKey=ScopeKey(path,oldScope),newScopeKey=ScopeKey(target,newScope);
        var moves=new List<(string From,string To)>();
        void Move(string from,string to)=>moves.Add((from,to));
        Move(ProjectNameKey(path),ProjectNameKey(target));Move(TabAccentKey(path),TabAccentKey(target));
        Move("project-view/"+oldRoot,"project-view/"+newRoot);
        Move("git-selected/"+oldRoot,"git-selected/"+newRoot);
        Move("git-view/"+oldScopeKey,"git-view/"+newScopeKey);
        Move("git-auto-fetch/"+oldScopeKey,"git-auto-fetch/"+newScopeKey);
        Move("git-tags/order/"+oldScopeKey,"git-tags/order/"+newScopeKey);
        Move("git-tags/recent/"+oldScopeKey,"git-tags/recent/"+newScopeKey);
        Move("jira-view/"+oldRoot+"|"+Pref.Jira+"|"+Pref.User,"jira-view/"+newRoot+"|"+Pref.Jira+"|"+Pref.User);
        Move("issues/"+path+"|"+Pref.Jira,"issues/"+target+"|"+Pref.Jira);
        Move(ProjectLinks.StorageKey(path),ProjectLinks.StorageKey(target));
        string oldLayout="layout/"+oldRoot+"/",newLayout="layout/"+newRoot+"/";
        foreach(string name in Db.Layouts(oldLayout))
        {
            Move(oldLayout+name,newLayout+name);Move("side/"+oldLayout+name,"side/"+newLayout+name);
        }
        string oldMap=ProjectMaps.Prefix(path),newMap=ProjectMaps.Prefix(target);
        foreach(string id in Db.Layouts(oldMap))Move(oldMap+id,newMap+id);
        foreach(string id in Db.Layouts("sheet-move/"+oldMap))Move("sheet-move/"+oldMap+id,"sheet-move/"+newMap+id);

        var documents=Pages.Where(page=>SameFolder(page.Folder,path)).ToArray();
        try
        {
            var storedDocuments=documents.Select(page=>JsonSerializer.Deserialize<PageState>(JsonSerializer.Serialize(page))!).ToArray();
            RebindDocuments(storedDocuments,path,target);
            var storedCatalog=JsonSerializer.Deserialize<ChatCatalog>(JsonSerializer.Serialize(Catalog))!;
            storedCatalog.Rebind(path,target);
            Db.RebindProject(moves,oldMap,newMap,storedDocuments,ChatCatalog.Key,JsonSerializer.Serialize(storedCatalog));
        }
        catch(Exception ex){Info("Не удалось изменить папку проекта. "+ex.Message.Short());return false;}

        RebindDocuments(documents,path,target);Catalog.Rebind(path,target);session.DeviceRevision++;
        if(selection!=null)Db.Set("git-selected/"+newRoot,newScope);
        var config=GitConfig.Current;var repositories=config.Repositories.ToDictionary(pair=>pair.Key,pair=>pair.Value);
        bool configChanged=false;
        foreach(var pair in config.Repositories)
        {
            string next=RebasePath(pair.Key,path,target);
            if(next==pair.Key)continue;
            repositories.Remove(pair.Key);repositories[next]=pair.Value;configChanged=true;
        }
        if(configChanged)(config with{Repositories=repositories}).Save(Db);

        static void Replace(List<string> paths,string path,string target)
        {
            for(int i=0;i<paths.Count;i++)if(SameFolder(paths[i],path))paths[i]=target;
            var unique=new HashSet<string>(FolderComparer);
            for(int i=paths.Count-1;i>=0;i--)if(!unique.Add(paths[i]))paths.RemoveAt(i);
        }
        Replace(Pref.OpenProjects,path,target);Replace(Pref.PinnedProjects,path,target);Replace(Pref.Projects,path,target);
        if(Pref.ChatGroups.Remove(LocalHistory.Normalize(path),out bool expanded))Pref.ChatGroups[LocalHistory.Normalize(target)]=expanded;
        ownedProjects.Remove(path);ownedProjects.Add(target);
        bool current=SameFolder(path,Pref.Folder);
        if(current)Pref.Folder=target;
        link?.Forget(path);
        if(current)LoadProject();else{RenderProjects();UpdateNav();}
        foreach(var window in session.Windows.Where(window=>window!=this))
        {
            window.RenderProjects();window.UpdateProjectTitle();window.QueueNav();
        }
        Flush();Info("Папка проекта изменена: "+target);
        return true;
    }
}
