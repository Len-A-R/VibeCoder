using System.IO;
using System.Security.Cryptography;
using System.Text;
using VibeCoder.Runtime;

namespace VibeCoder;

internal static partial class MapMedia
{
    internal sealed record Source(string Chat,Material[]? Files);
    sealed record Picture(MapNode Node,string Name,string Address,Material? Material=null);

    static IEnumerable<Picture> Proposed(AnswerMap map,int index,Source source)
    {
        var nodes=map.Nodes.Where(n=>n.SourceIndex==index&&!n.Omitted).ToArray();
        if(nodes.Length==0)yield break;
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var node in nodes)
        foreach(var run in node.Markup?.Runs??[])
        {
            if(run.ProjectLink is not {IsPicture:true,First:0} target||!seen.Add(target.Path))continue;
            yield return new(node,Path.GetFileName(target.Path),target.Path);
        }
        // Embedded Markdown pictures have already become chat thumbnails. Their offsets
        // point into the displayed Markdown, the same coordinate space as the map.
        foreach(var item in source.Files??[])
        {
            if(item.Offset<0||!new SourceLink(item.Name).IsPicture)continue;
            var node=nodes.Where(n=>n.Start<=item.Offset).OrderBy(n=>n.Start).ThenBy(n=>n.Depth).LastOrDefault()??nodes[0];
            yield return new(node,item.Name,item.Key,item);
        }
    }

    internal static async Task<MapState?> Prepare(AnswerMap map,MapState current,Source?[] sources,
        string folder,IWorkspace service,bool browse)
    {
        var next=current.Copy();
        bool changed=false;
        for(int i=0;i<map.Sources.Length;i++)
        {
            if(sources[i] is not {} source)continue;
            changed|=await Attach(next,Proposed(map,i,source).Where(p=>current.Guard(map.Nodes,p.Node.Id)==MapProtection.None),map.Sources[i].Key,source.Chat,folder,service,browse);
        }
        return changed?next:null;
    }

    // A native map task can add or revise topics without creating a chat answer.
    // Include only references in the changed topics and keep the task's folder scope.
    internal static async Task<MapState> PrepareTask(AnswerMap original,MapState before,MapState after,
        string folder,string[] roots,IWorkspace service)
    {
        if(string.IsNullOrEmpty(folder))return after;
        var changed=after.Styles.Where(p=>{
            var old=before.Styles.GetValueOrDefault(p.Key);
            return p.Value.Title!=old?.Title||p.Value.Comment!=old?.Comment;
        }).ToArray();
        if(changed.Length==0)return after;
        var next=after.Copy();
        var nodes=original.Edited(after).Nodes;
        var context=new SourceLinkContext();
        foreach(var (id,style) in changed)
        {
            if(nodes[id].Omitted||after.Guard(nodes,id)!=MapProtection.None)continue;
            var files=new List<Picture>();
            foreach(var text in new[]{style.Title,style.Comment})
            {
                var runs=AnswerMap.ParseTitle(text)?.Runs??[new TopicRun(text)];
                foreach(var run in runs)
                {
                    var path=run.Url==null?SourceLink.FromText(run.Text):SourceLink.Parse(run.Url,run.Text);
                    if(path==null)continue;
                    path=context.Resolve(path);
                    if(path.IsPicture)files.Add(new(nodes[id],Path.GetFileName(path.Path),path.Path));
                }
            }
            if(files.Count!=0)await Attach(next,files,folder+":"+original.Key+":"+after.Identity(id),"",folder,service,true,roots);
        }
        return next;
    }

    static async Task<bool> Attach(MapState next,IEnumerable<Picture> pictures,string sourceKey,string chat,
        string folder,IWorkspace service,bool browse,string[]? roots=null)
    {
        bool changed=false;
        foreach(var picture in pictures)
        {
            int node=picture.Node.Id;
            var style=next.Styles.GetValueOrDefault(node)??new();
            var data=style.Details??new();
            string key=sourceKey+"\n"+picture.Address;
            string id=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..32].ToLowerInvariant();
            bool imported=next.ImportedImages?.Contains(id)==true;
            if(imported)
            {
                var existing=next.Styles.Values.SelectMany(s=>s.Details?.Media??[]).FirstOrDefault(a=>a.Id==id);
                if(existing==null||File.Exists(FilePath(existing))&&File.Exists(FilePath(existing)+".png"))continue;
            }
            else if(next.Excluded.Contains(node)||
                data.Media is {Length:>=12}||MapCard.Objects(data).Length>=24)continue;
            try
            {
                MapAsset? asset;
                if(picture.Material==null&&!browse)continue;
                if(picture.Material==null&&folder!="")
                {
                    asset=await Task.Run(async ()=>{
                        var file=Materials.ProjectImage(folder,picture.Address,roots);
                        if(file==null)return null;
                        await using var input=File.OpenRead(file.Location);
                        return await Store(input,file.Name,"image",id);
                    });
                }
                else
                {
                    var command=picture.Material!=null?new Request("material",Id:chat,Text:picture.Material.Key):
                        new Request("read-reference",Text:picture.Address);
                    var reply=await service.Call(command);
                    if(reply.Data is not {Length:>0} bytes)continue;
                    asset=await Task.Run(async ()=>{
                        using var input=new MemoryStream(bytes);
                        return await Store(input,picture.Name,"image",id);
                    });
                }
                if(imported||asset==null)continue;
                next.Styles[node]=style with{Details=data with{Media=[..data.Media??[],asset]}};
                (next.ImportedImages??=[]).Add(id);
                changed=true;
            }
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or InvalidOperationException)
            {
                // A missing or unreadable image must not prevent the answer map from opening.
            }
        }
        return changed;
    }
}
