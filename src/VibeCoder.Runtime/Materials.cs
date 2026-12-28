using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;

namespace VibeCoder.Runtime;

public static class Materials
{
    public const int Limit=8*1024*1024;
    static readonly ConditionalWeakTable<Entry,Catalog> cache=new();
    sealed record Catalog(string Root,Message Message,Dictionary<string,ResultFile> Files);
    public static ResultFile? ProjectImage(string folder,string path,string[]? roots=null)
    {
        if(Results.Local(path,folder) is {Picture:true} direct)
        {
            if(roots==null)return direct;
            return Results.InDirectory(direct.Location,folder)&&(roots.Length==0||
                roots.Any(root=>Results.InDirectory(direct.Location,Path.GetFullPath(root,folder))))?direct:null;
        }
        if(roots is {Length:>0}||!new SourceLink(path).Bare)return null;
        var found=SourceLink.Find(folder,path);
        return found.Count==1&&Results.Local(found[0],folder) is {Picture:true} single?single:null;
    }

    public static string? ImageFormat(ReadOnlySpan<byte> b)
    {
        if(b.Length<12)return null;
        if(b.StartsWith((ReadOnlySpan<byte>)[137,80,78,71,13,10,26,10]))return "png";
        if(b.StartsWith((ReadOnlySpan<byte>)[255,216,255]))return "jpg";
        if(b.StartsWith("GIF87a"u8)||b.StartsWith("GIF89a"u8))return "gif";
        if(b.StartsWith("RIFF"u8)&&b[8..].StartsWith("WEBP"u8))return "webp";
        return null;
    }
    public static ResultFile[]? Import(byte[][]? bytes)
    {
        if(bytes==null)return [];
        if(bytes.Length>4||bytes.Any(b=>b==null||ImageFormat(b)==null)||bytes.Sum(b=>(long)b.Length)>Limit)return null;
        var files=new List<ResultFile>();
        foreach(var b in bytes)
        {
            var format=ImageFormat(b);
            var file=Results.Binary(format=="jpg"?"image/jpeg":"image/"+format,Convert.ToBase64String(b));
            if(file==null)return null;
            files.Add(file);
        }
        return files.ToArray();
    }
    static bool Allowed(ResultFile file,string folder,bool attached)
    {
        if(!file.CanAttach&&file.Format is not ("html" or "svg" or "chart" or "mermaid" or "javascript" or "css" or "text" or "markdown"))return false;
        if(file.Location=="")return file.Editable&&file.Source.Length is >0 and <=Limit;
        if(!File.Exists(file.Location))return false;
        return Results.InDirectory(file.Location,folder)||
            attached&&Results.InDirectory(file.Location,Path.Combine(Platform.DataDirectory,"Media"));
    }
    static Catalog Build(Entry entry,string folder)
    {
        var files=new Dictionary<string,ResultFile>();
        var offsets=new Dictionary<string,int>();
        var previews=new Dictionary<string,int>();
        void Add(ResultFile file,bool attached)
        {
            if(files.Count>=20||!Allowed(file,folder,attached))return;
            var id=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
                $"{entry.At.Ticks}\n{file.Format}\n{file.Location}\n{file.Source}")));
            files.TryAdd(id,file);
        }
        if(entry.File!=null)Add(entry.File,true);
        foreach(var item in entry.ExtraImages??[])Add(item,true);
        foreach(var item in entry.ImportedPictures??[])Add(item,true);
        var text=entry.Commentary?"":ChatText.Answer(entry);
        if(entry.Role is not ("Вы" or "Система" or "Команда" or "Файлы")&&entry.Text.Length>0)
        {
            var extracted=Results.Extract(text,folder,imageOffsets:offsets,previewOffsets:previews);
            foreach(var file in extracted.Files)Add(file,false);
            if(extracted.Files.All(f=>files.ContainsValue(f)))text=extracted.Text;
            else {offsets.Clear();previews.Clear();}
        }
        var descriptions=files.Select(pair=>new Material(pair.Key,Path.GetFileName(pair.Value.Name),pair.Value.Format,offsets.GetValueOrDefault(pair.Value.Location,-1),
            previews.GetValueOrDefault(pair.Value.Location,-1))).ToArray();
        var progress=ChatText.Progress(entry);
        return new(folder,new(entry.Role,text,entry.At,descriptions.Length>0?descriptions:null,progress==""?null:progress),files);
    }
    static Catalog Lookup(Entry entry,string folder)
    {
        var catalog=cache.GetValue(entry,e=>Build(e,folder));
        return catalog.Root==folder&&(catalog.Message.Progress!=null||ChatText.Offset(entry)==0)?catalog:Build(entry,folder);
    }
    public static Message[] Messages(Entry[] history,string folder)=>history.Select(e=>Lookup(e,folder).Message).ToArray();
    public static (Message[] Entries,string Live) Chat(Entry[] history,string folder,string agent,string live)
    {
        var timeline=ChatTimeline.Build(history,agent,live);
        var entries=new List<Message>(history.Length);
        for(int i=0;i<history.Length;i++)
        {
            var entry=history[i];
            if(timeline.BeforeAction.TryGetValue(i,out var update))
                entries.Add(new(agent,update,entry.At,Commentary:true));
            var message=Lookup(entry,folder).Message;
            if(entry.RunningTool)message=message with{Running=true};
            if(entry.Commentary)message=message with{Text=message.Progress??"",Progress=null,Commentary=true};
            else if(timeline.RemainingProgress.TryGetValue(i,out var rest))message=message with{Progress=rest==""?null:rest};
            entries.Add(message);
        }
        return (entries.ToArray(),ChatText.Clean(timeline.LiveStart>0?live[timeline.LiveStart..].TrimStart():live));
    }

    public static Reply Read(Entry[] history,string folder,string key)
    {
        if(key is {Length:64})
        foreach(var entry in history)
        {
            if(!Lookup(entry,folder).Files.TryGetValue(key,out var file))continue;
            bool attached=entry.File==file||entry.ExtraImages?.Contains(file)==true||entry.ImportedPictures?.Contains(file)==true;
            if(!Allowed(file,folder,attached))break;
            byte[] data;
            if(file.Location=="")data=Encoding.UTF8.GetBytes(file.Source);
            else
            {
                using var input=File.OpenRead(file.Location);
                if(input.Length>Limit)break;
                data=new byte[input.Length];input.ReadExactly(data);
            }
            if(data.Length>Limit||file.CanAttach&&ImageFormat(data)!=file.Format)break;
            return new(Data:data);
        }
        return new(Error:"Материал недоступен или превышает 8 МБ.");
    }
}
