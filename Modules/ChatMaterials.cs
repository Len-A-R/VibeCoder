namespace VibeCoder;

internal sealed record ChatMaterial(ResultFile File,int? Entry=null,PageState? Document=null)
{
    internal string Title=>Document?.Title??File.Name;
}

internal sealed record ChatMaterials(List<ChatMaterial> Outputs,List<ChatMaterial> Sources)
{
    internal static ResultFile? Picked(string path,string folder)
    {
        if(Results.Local(path,folder,true) is {} result)return result;
        if(!Path.IsPathFullyQualified(path)||!File.Exists(path))return null;
        return new(Path.GetFileName(path),Path.GetExtension(path).Equals(".md",StringComparison.OrdinalIgnoreCase)?"markdown":"text",path);
    }

    // Work on snapshots. No filesystem reads or Markdown parsing on the dispatcher.
    internal static Task<ChatMaterials> Read(MainWindow host,PageState chat,CancellationToken cancel)
    {
        var entries=chat.History.ToArray();
        var agent=chat.Agent;var folder=chat.Folder;
        var drafts=chat.DraftImages;
        var added=chat.ChatSources?.ToArray()??[];
        var tabs=host.Pages.Where(p=>p.Kind==Kind.Result&&p.ParentChat==chat.Id&&p.Result!=null&&MainWindow.SameFolder(folder,p.Folder))
            .OrderByDescending(p=>p.Updated).Select(p=>(File:p.Result!,Source:p.IsChatSource,Page:p)).ToArray();
        return Task.Run(()=>{
            var outputs=new Section();var sources=new Section();
            for(int i=drafts.Length-1;i>=0;i--)sources.Add(drafts[i],-1-i);
            foreach(var file in added.Reverse())sources.Add(file);
            foreach(var tab in tabs)
                if(!tab.Source)outputs.Add(tab.File,document:tab.Page);
            for(int i=entries.Length-1;i>=0;i--)
            {
                cancel.ThrowIfCancellationRequested();
                var entry=entries[i];
                if(entry.Role!=agent&&entry.Role!="Вы"&&entry.Role!="Результат")continue;
                var section=entry.Role=="Вы"?sources:outputs;
                foreach(var file in ChatPicture.Parts(entry,agent,folder).Files)
                    section.Add(file,i);
            }
            return new ChatMaterials(outputs.Items,sources.Items);
        },cancel);
    }

    sealed class Section
    {
        internal readonly List<ChatMaterial> Items=[];
        readonly HashSet<ResultFile> inline=[];
        readonly Dictionary<string,int> locations=new(StringComparer.OrdinalIgnoreCase);
        internal void Add(ResultFile file,int? entry=null,PageState? document=null)
        {
            if(file.Location=="")
            {
                if(!inline.Add(file))return;
            }
            else if(!locations.TryAdd(file.Location,Items.Count))
            {
                int index=locations[file.Location];
                if(Items[index].Entry==null&&entry!=null)Items[index]=Items[index] with {Entry=entry};
                return;
            }
            Items.Add(new(file,entry,document));
        }
    }
}
