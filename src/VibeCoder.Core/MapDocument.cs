using System.IO.Compression;
using System.Text.Json;

namespace VibeCoder;

// A document is a self-contained snapshot. Chat indices, Jira credentials and device
// bookmarks never have to be resolved on the machine opening the file.
public sealed record MapDocument(string Title,MapState State)
{
    public AnswerMap Root()=>AnswerMap.Project(Title,[],[]);
    public MapAsset[] Assets=>State.Styles.Values.SelectMany(s=>s.Details?.Media??[]).DistinctBy(a=>a.Id).ToArray();

    public static MapDocument Capture(AnswerMap original,MapState state,string? title=null)
    {
        var map=original.Original.Edited(state);
        var visible=map.Nodes.Where(n=>!n.Omitted).ToArray();
        var ids=visible.Select((n,i)=>(n.Id,i)).ToDictionary(x=>x.Id,x=>x.i);
        string name=(string.IsNullOrWhiteSpace(title)?visible[0].Title:title).Short(100).Trim();
        if(name=="")name="Карта";
        var source=state.Copy();
        source.Parents.Clear();
        var copy=new MapState{Design=state.Design,Arrangement=state.Arrangement,Serial=state.Serial,HideLinks=state.HideLinks};
        copy.Import(source,map.Nodes.Count,visible.Length,n=>ids.TryGetValue(n,out var id)?id:null);
        copy.Origins.Clear();copy.ParentOverrides.Clear();copy.After.Clear();copy.ChildOrder.Clear();
        foreach(var n in visible)
        {
            int id=ids[n.Id];
            if(id!=0)
            {
                int parent=ids[n.Parent];
                copy.Parents.Add(parent<id?parent:0);
                if(parent>=id)copy.ParentOverrides[id]=parent;
            }
            if(n.Children.Count>0)copy.ChildOrder[id]=n.Children.Where(ids.ContainsKey).Select(i=>ids[i]).ToArray();
            var style=copy.Styles.GetValueOrDefault(id)??new();
            if(style.Details is {Reference:{Kind:not "node"}} data)
                style=style with{Details=data with{Reference=null}};
            // Project bindings name files, issues and repositories of one workspace and stay out of portable files.
            if(style.Details is {} bound&&(bound.Bindings!=null||bound.Anchor!=""))
                style=style with{Details=bound with{Bindings=null,Anchor=""}};
            copy.Styles[id]=style with{Title=id==0&&n.EditTitle==name?"":n.EditTitle};
        }
        var doc=new MapDocument(name,copy);doc.Validate();return doc;
    }

    public void Validate()
    {
        if(string.IsNullOrWhiteSpace(Title)||Title.Length>100||Title.Any(char.IsControl)||State==null||
            State.Parents is not {Count:<AnswerMap.Limit}||State.Origins is not {Count:0}||State.Excluded is not {Count:0}||
            State.Styles==null||State.Styles.Values.Any(s=>s?.Details?.Reference is {Kind:not "node"}||s?.Details is {Bindings:not null} or {Anchor:not ""}))
            throw new IOException("Недопустимый документ карты.");
        try{Root().Validate(State);}
        catch(Exception ex) when(ex is NullReferenceException or ArgumentException or IndexOutOfRangeException or KeyNotFoundException)
        {throw new IOException("Повреждена структура документа.",ex);}
    }

    public MapDocument WithAssets(Dictionary<string,MapAsset> files)
    {
        var updated=State.Copy();
        foreach(var (id,style) in State.Styles)
        {
            if(style.Details is not {Media:{Length:>0} media} d)continue;
            var pictures=d.Art?.Select(a=>a.Kind=="image"?a with{Value=files[a.Value].Id}:a).ToArray();
            updated.Styles[id]=style with{Details=d with{Media=media.Select(a=>files[a.Id]).ToArray(),Art=pictures}};
        }
        var result=this with{State=updated};result.Validate();return result;
    }
}

public static partial class MapFiles
{
    const int TextLimit=8*1024*1024,AssetLimit=24*1024*1024;
    public const int Limit=128*1024*1024;
    static readonly JsonSerializerOptions Options=new(){MaxDepth=256};
    sealed record Envelope(string Format,int Version,MapDocument Document);
    public static byte[] ReadBounded(Stream stream,int limit=Limit)
    {
        using var buffer=new MemoryStream();
        var block=new byte[65536];
        int n;
        while((n=stream.Read(block,0,block.Length))>0)
        {
            if(buffer.Length+n>limit)throw new IOException("Превышен допустимый размер файла карты.");
            buffer.Write(block,0,n);
        }
        return buffer.ToArray();
    }
    static byte[] Entry(ZipArchive zip,string path,int limit=TextLimit)
    {
        var entry=zip.GetEntry(path)??throw new IOException("В архиве отсутствует "+path);
        if(entry.Length<=0||entry.Length>limit)throw new IOException("Недопустимый размер записи "+path);
        using var stream=entry.Open();
        return ReadBounded(stream,limit);
    }
    static void Add(ZipArchive zip,string path,byte[] bytes)
    {
        using var stream=zip.CreateEntry(path,CompressionLevel.Fastest).Open();
        stream.Write(bytes);
    }
    public static byte[] Native(MapDocument doc,Func<MapAsset,byte[]> read)
    {
        doc.Validate();
        using var buffer=new MemoryStream();
        using(var archive=new ZipArchive(buffer,ZipArchiveMode.Create,true))
        {
            var json=JsonSerializer.SerializeToUtf8Bytes(new Envelope("VibeCoder.MindMap",1,doc),Options);
            if(json.Length>TextLimit)throw new IOException("Слишком большой документ карты.");
            Add(archive,"document.json",json);
            int total=json.Length;
            foreach(var asset in doc.Assets)
            {
                var bytes=read(asset);
                if(bytes.Length is 0 or >AssetLimit||(total+=bytes.Length)>Limit)throw new IOException("Превышен размер вложений карты.");
                Add(archive,"media/"+asset.Id,bytes);
            }
        }
        if(buffer.Length>Limit)throw new IOException("Файл карты превышает 128 МБ.");
        return buffer.ToArray();
    }
    public static MapDocument Load(byte[] bytes,string extension,out Dictionary<string,byte[]> attachments)
    {
        attachments=[];
        if(bytes.Length is 0 or >Limit)throw new IOException("Файл пуст или больше 128 МБ.");
        string format=extension.TrimStart('.').ToLowerInvariant();
        try
        {
            if(format=="mm")
            {
                if(bytes.Length>TextLimit)throw new IOException("Слишком большой XML.");
                return ReadFreeMind(bytes);
            }
            using var zip=new ZipArchive(new MemoryStream(bytes,false),ZipArchiveMode.Read);
            if(zip.Entries.Count>8192)throw new IOException("Слишком много записей в архиве карты.");
            if(format=="xmind")return ReadXMind(zip);
            if(format!="vmap")throw new IOException("Выберите .vmap, .xmind или .mm.");
            var json=Entry(zip,"document.json");
            var envelope=JsonSerializer.Deserialize<Envelope>(json,Options);
            if(envelope is not {Format:"VibeCoder.MindMap",Version:1,Document:{} doc})
                throw new IOException("Неизвестный формат или версия карты.");
            doc.Validate();
            int total=json.Length;
            foreach(var file in doc.Assets)
            {
                var data=Entry(zip,"media/"+file.Id,Math.Min(AssetLimit,Limit-total));
                attachments[file.Id]=data;total+=data.Length;
            }
            return doc;
        }
        catch(Exception e) when(e is InvalidDataException or System.Xml.XmlException or JsonException or
            InvalidOperationException or FormatException or ArgumentException or KeyNotFoundException)
        {throw new IOException("Не удалось прочитать карту. Проверьте формат и целостность файла.",e);}
    }
}
