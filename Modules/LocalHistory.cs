using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.Json;
using ZstdSharp;

namespace VibeCoder;

// Only public conversational messages are copied. Source files are opened read-only and may be in use.
public sealed record HistoryReport(List<PageState> Chats,int Existing,int Empty,int Errors,int SkippedLines)
{
    public string Summary=>string.Join("  ·  ",Chats.GroupBy(p=>p.Agent).OrderBy(g=>g.Key).Select(g=>g.Key+" "+g.Count()))+
        $"  ·  Было {Existing}, пустых {Empty}, ошибок {Errors}, пропусков {SkippedLines}";
}

public static class LocalHistory
{
    sealed class Transcript
    {
        public string Folder="",Id="",Title="";
        public bool Archived;
        public List<(Entry Line,string Id)> Entries=[];
        public int BadLines;
        public void Add(string role,string text,DateTime at,string id="",List<ResultFile>? pictures=null,bool commentary=false)
        {
            if(pictures?.Count>0&&string.IsNullOrWhiteSpace(text))text="[Изображение]";
            if(string.IsNullOrWhiteSpace(text))return;
            Entries.Add((new Entry(role,text,at){ImportedPictures=pictures?.Count>0?pictures.ToArray():null,Commentary=commentary},id));
        }
        public void AddContent(string role,JsonElement content,DateTime at,string id,bool commentary=false)
        {
            var message=ParseContent(content,Folder);
            Add(role,message.Text,at,id,message.Images,commentary);
        }
    }

    static string Field(this JsonElement value,string key)=>
        value.ValueKind==JsonValueKind.Object&&value.TryGetProperty(key,out var p)&&p.ValueKind==JsonValueKind.String
            ?p.GetString()??"":"";
    static JsonElement Child(this JsonElement value,string key)=>
        value.ValueKind==JsonValueKind.Object&&value.TryGetProperty(key,out var p)?p:default;
    static DateTime Time(JsonElement value,DateTime fallback)
    {
        if(value.ValueKind==JsonValueKind.Number&&value.TryGetInt64(out long ms)&&ms is >0 and <253402300800000)
            return DateTimeOffset.FromUnixTimeMilliseconds(ms).LocalDateTime;
        if(value.ValueKind==JsonValueKind.String&&DateTimeOffset.TryParse(value.GetString(),CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal,out var stamp))return stamp.LocalDateTime;
        return fallback;
    }
    static bool ImagePart(JsonElement part,string folder,List<ResultFile> pictures)
    {
        var source=part.Child("source");
        if(source.ValueKind!=JsonValueKind.Object)source=part;
        var data=source.Field("data");
        var mime=source.Field("media_type");
        if(mime=="")mime=source.Field("mimeType");
        var path=part.ValueKind==JsonValueKind.String?part.GetString()??"":source.Field("path");
        if(path=="")path=source.Field("url");
        if(path=="")path=source.Field("image_url");
        if(path=="")path=source.Child("image_url").Field("url");
        ResultFile? file=null;
        if(data!=""&&mime.StartsWith("image/",StringComparison.OrdinalIgnoreCase))file=Results.Binary(mime,data);
        else if(path.StartsWith("data:image/",StringComparison.OrdinalIgnoreCase))file=Results.FromDataUri(path);
        else if(path.Length is >0 and <32768&&Path.IsPathFullyQualified(folder))file=Results.Local(path,folder);
        if(file?.Picture!=true)return false;
        if(!pictures.Any(p=>p.Location.Equals(file.Location,StringComparison.OrdinalIgnoreCase)))pictures.Add(file);
        return true;
    }

    internal static (string Text,List<ResultFile> Images) ParseContent(JsonElement content,string folder)
    {
        if(content.ValueKind==JsonValueKind.String)return (content.GetString()??"",[]);
        if(content.ValueKind!=JsonValueKind.Array)return ("",[]);
        List<ResultFile> pictures=[];
        var text=new StringBuilder();
        foreach(var part in content.EnumerateArray())
        {
            var kind=part.Field("type");
            if(kind is "text" or "Text" or "input_text" or "output_text")text.Append(part.Field("text"));
            else if(kind is "image" or "input_image" or "localImage" or "image_url" or "local_image" or "Image")
                if(!ImagePart(part,folder,pictures))text.Append("[Изображение]");
        }
        return (text.ToString(),pictures);
    }

    public static string Normalize(string folder)
    {
        if(string.IsNullOrWhiteSpace(folder))return "";
        if(!OperatingSystem.IsWindows())return Path.IsPathFullyQualified(folder)?
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)):folder;
        if(folder.StartsWith(@"\\?\"))folder=folder[4..];
        if(folder.StartsWith("/mnt/")&&folder.Length>6&&char.IsAsciiLetter(folder[5])&&folder[6]=='/')
            folder=char.ToUpperInvariant(folder[5])+":"+folder[6..];
        if(folder.Length>2&&folder[1]==':')folder=char.ToUpperInvariant(folder[0])+folder[1..];
        if(!Path.IsPathFullyQualified(folder))return folder;
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
    }

    static Dictionary<string,string> CodexTitles(string root)
    {
        var path=Path.Combine(root,"session_index.jsonl");
        Dictionary<string,string> map=new(StringComparer.OrdinalIgnoreCase);
        if(!File.Exists(path))return map;
        using var reader=new StreamReader(ReadFile(path));
        while(reader.ReadLine() is {} line)
        {
            try
            {
                using var doc=JsonDocument.Parse(line);
                var r=doc.RootElement;
                if(r.Field("thread_name") is {Length:>0} name)map[r.Field("id")]=name;
            }
            catch(JsonException){}
        }
        return map;
    }

    static FileStream ReadFile(string path)=>new(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete,65536,FileOptions.SequentialScan);

    // Skip huge tool outputs and images before allocating JSON trees. Only the leading bytes
    // are inspected for envelope types. Actual message types are checked again after parsing.
    static bool Relevant(string agent,ReadOnlySpan<byte> prefix)
    {
        if(agent=="CodexActions")
        {
            if(prefix.IndexOf("\"session_meta\""u8)>=0)return true;
            if(prefix.IndexOf("\"response_item\""u8)<0||
                prefix.IndexOf("\"custom_tool_call_output\""u8)<0&&prefix.IndexOf("\"function_call_output\""u8)<0)return false;
            int output=prefix.IndexOf("\"output\""u8);
            if(output<0)return false;
            // Console output is a string. Only arrays can contain structured image blocks.
            foreach(byte c in prefix[(output+8)..])
                if(c is not (32 or 9 or 13 or 10 or 58))return c=='[';
            return true;
        }
        if(agent=="Codex")return prefix.IndexOf("\"session_meta\""u8)>=0||
            (prefix.IndexOf("\"event_msg\""u8)>=0&&(prefix.IndexOf("\"UserMessage\""u8)>=0||prefix.IndexOf("\"AgentMessage\""u8)>=0||
              prefix.IndexOf("\"user_message\""u8)>=0||prefix.IndexOf("\"agent_message\""u8)>=0||prefix.IndexOf("\"thread_rolled_back\""u8)>=0));
        if(agent=="Kimi")return prefix.IndexOf("\"turn.prompt\""u8)>=0||prefix.IndexOf("\"prompt.steered\""u8)>=0||
            (prefix.IndexOf("\"context.append_loop_event\""u8)>=0&&prefix.IndexOf("\"content.part\""u8)>=0);
        return prefix.IndexOf("\"user\""u8)>=0||prefix.IndexOf("\"assistant\""u8)>=0||prefix.IndexOf("\"ai-title\""u8)>=0||
            prefix.IndexOf("\"custom-title\""u8)>=0;
    }

    // Between public updates only consume complete records added to this verified session.
    internal sealed class ActionCursor
    {
        internal string? File;
        internal long Offset;
    }

    static void Lines(string path,string agent,Transcript output,Func<JsonElement,bool> accept,CancellationToken cancel,ActionCursor? cursor=null)
    {
        using var file=ReadFile(path);
        using var decoder=path.EndsWith(".zst",StringComparison.OrdinalIgnoreCase)?new DecompressionStream(file):null;
        Stream input=decoder is null?file:decoder;
        if(cursor!=null&&decoder==null)
        {
            if(cursor.Offset>file.Length)cursor.Offset=0;
            file.Position=cursor.Offset;
        }
        using var pending=new MemoryStream();
        var bytes=new byte[128*1024];
        bool skipping=false;
        bool Process(ReadOnlyMemory<byte> record)
        {
            if(!Relevant(agent,record.Span[..Math.Min(record.Length,2048)]))return true;
            try
            {
                using var doc=JsonDocument.Parse(record);
                return accept(doc.RootElement);
            }
            catch(JsonException){output.BadLines++;return true;}
        }
        while(true)
        {
            cancel.ThrowIfCancellationRequested();
            int n=input.Read(bytes);
            if(n==0)break;
            int start=0;
            while(start<n)
            {
                int end=Array.IndexOf(bytes,(byte)10,start,n-start);
                int length=(end<0?n:end)-start;
                if(!skipping)
                {
                    if(end>=0&&pending.Length==0)
                    {
                        if(!Process(bytes.AsMemory(start,length)))return;
                    }
                    else
                    {
                        pending.Write(bytes,start,length);
                        int size=(int)pending.Length;
                        if(size>=2048&&!Relevant(agent,pending.GetBuffer().AsSpan(0,2048)))skipping=true;
                        else if(size>64*1024*1024){skipping=true;output.BadLines++;}
                        else if(end>=0&&!Process(pending.GetBuffer().AsMemory(0,size)))return;
                    }
                }
                if(end<0)break;
                if(pending.Length!=0)pending.SetLength(0);
                skipping=false;start=end+1;
                if(cursor!=null&&decoder==null)cursor.Offset=file.Position-n+start;
            }
        }
        if((cursor==null||decoder!=null)&&!skipping&&pending.Length>0)Process(pending.GetBuffer().AsMemory(0,(int)pending.Length));
    }

    // Only actual tool outputs qualify. Never interpret a path in console text or an
    // image sent by the user as a screenshot produced by an action.
    internal static List<Entry> ActionImages(string root,string session,DateTime from,DateTime until,CancellationToken cancel,ActionCursor? cursor=null)
    {
        List<Entry> actions=[];
        if(!Guid.TryParseExact(session,"D",out _))return actions;
        try
        {
            var files=cursor?.File is {} current?new[]{current}:new[]{"sessions","archived_sessions"}
                .SelectMany(dir=>Paths(Path.Combine(root,dir),"rollout-*-"+session+".jsonl*",true));
            foreach(var file in files)
            {
                if(!file.EndsWith(".jsonl")&&!file.EndsWith(".jsonl.zst"))continue;
                bool verified=cursor?.File==file&&cursor.Offset>0&&new FileInfo(file).Length>=cursor.Offset;
                if(!verified&&cursor!=null)cursor.Offset=0;
                Lines(file,"CodexActions",new Transcript(),r=>{
                    var p=r.Child("payload");
                    if(r.Field("type")=="session_meta")return verified=p.Field("id")==session;
                    if(!verified||r.Field("type")!="response_item"||
                        p.Field("type") is not ("function_call_output" or "custom_tool_call_output")||
                        p.Child("output").ValueKind!=JsonValueKind.Array)return true;
                    var at=Time(r.Child("timestamp"),DateTime.MinValue);
                    if(at<from||at>until||at==DateTime.MinValue)return true;
                    List<ResultFile> pictures=[];
                    foreach(var part in p.Child("output").EnumerateArray())
                        if(part.Field("type")=="input_image"&&part.Field("image_url").StartsWith("data:image/"))
                            ImagePart(part,"",pictures);
                    if(pictures.Count>0)actions.Add(new Entry("Команда","Просмотр снимков",at,true){ImportedPictures=pictures.ToArray()});
                    return true;
                },cancel,cursor);
                if(verified)
                {
                    if(cursor!=null)cursor.File=file;
                    return actions;
                }
            }
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or InvalidDataException or ZstdException){}
        return actions;
    }

    internal static bool RecoverAnswers(string codex,string session,Entry[] messages,CancellationToken cancel)
    {
        if(!Guid.TryParseExact(session,"D",out _)||messages.Length==0)return false;
        bool found=false;
        try
        {
            foreach(var dir in new[]{"sessions","archived_sessions"})
            foreach(var file in Paths(Path.Combine(codex,dir),"rollout-*-"+session+".jsonl*",true))
            {
                if(!file.EndsWith(".jsonl")&&!file.EndsWith(".jsonl.zst"))continue;
                bool verified=false;
                var updates=new List<string>();
                Lines(file,"Codex",new Transcript(),r=>{
                    var p=r.Child("payload");
                    if(r.Field("type")=="session_meta")return verified=p.Field("id")==session;
                    if(!verified||r.Field("type")!="event_msg")return true;
                    var item=p.Child("item");
                    if(p.Field("type")!="item_completed")return true;
                    if(item.Field("type")=="UserMessage")updates.Clear();
                    if(item.Field("type")!="AgentMessage"||item.Child("content").ValueKind!=JsonValueKind.Array)return true;
                    var text=string.Concat(item.Child("content").EnumerateArray().Select(c=>c.Field("text")));
                    if(item.Field("phase")=="commentary"&&text.Length>0)updates.Add(text);
                    if(item.Field("phase")=="final_answer"&&text.Length>0)
                    {
                        if(updates.Count>0)
                        {
                            var all=string.Join("\n\n",updates)+"\n\n"+text;
                            foreach(var entry in messages.Where(e=>e.Text==all))
                            {
                                ChatText.Remember(entry,all.Length-text.Length);
                                found=true;
                            }
                        }
                        updates.Clear();
                    }
                    return true;
                },cancel);
                if(verified)return found;
            }
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or InvalidDataException or ZstdException){}
        return found;
    }

    static Transcript ReadCodex(string path,HashSet<string> existing,CancellationToken cancel)
    {
        var data=new Transcript();
        var modified=File.GetLastWriteTime(path);
        Lines(path,"Codex",data,r=>{
            var p=r.Child("payload");
            if(r.Field("type")=="session_meta")
            {
                if(data.Id!="")return true;
                if(p.Field("source") is not ("vscode" or "cli" or "appServer" or "app_server"))return false;
                data.Id=p.Field("id");
                data.Folder=Normalize(p.Field("cwd"));
                return data.Id!=""&&!existing.Contains("Codex/"+data.Id);
            }
            if(data.Id==""||r.Field("type")!="event_msg")return true;
            var at=Time(r.Child("timestamp"),modified);
            switch(p.Field("type"))
            {
                case "item_completed":
                    var item=p.Child("item");
                    var user=item.Field("type")=="UserMessage";
                    if(user||item.Field("type")=="AgentMessage"&&item.Field("phase")!="analysis")
                        data.AddContent(user?"Вы":"Codex",item.Child("content"),at,item.Field("id"),!user&&item.Field("phase")=="commentary");
                    break;
                case "user_message":
                    List<ResultFile> pictures=[];
                    foreach(var name in new[]{"images","local_images"})
                    {
                        var array=p.Child(name);
                        if(array.ValueKind==JsonValueKind.Array)
                            foreach(var picture in array.EnumerateArray())ImagePart(picture,data.Folder,pictures);
                    }
                    data.Add("Вы",p.Field("message"),at,pictures:pictures);break;
                case "agent_message":data.Add("Codex",p.Field("message"),at,commentary:p.Field("phase")=="commentary");break;
                case "thread_rolled_back":
                    if(p.Child("num_turns").ValueKind==JsonValueKind.Number&&p.Child("num_turns").TryGetInt32(out int count))
                        for(int i=0;i<count&&data.Entries.Count>0;i++)
                        {
                            var index=data.Entries.FindLastIndex(e=>e.Line.Role=="Вы");
                            if(index<0)break;
                            data.Entries.RemoveRange(index,data.Entries.Count-index);
                        }
                    break;
            }
            return true;
        },cancel);
        return data;
    }

    static Transcript ReadClaude(string path,CancellationToken cancel)
    {
        var data=new Transcript{Id=Path.GetFileNameWithoutExtension(path)};
        var modified=File.GetLastWriteTime(path);
        string custom="";
        Lines(path,"Claude",data,r=>{
            if(r.Child("isSidechain").ValueKind==JsonValueKind.True||r.Child("isMeta").ValueKind==JsonValueKind.True||
               r.Child("isCompactSummary").ValueKind==JsonValueKind.True)return true;
            var type=r.Field("type");
            if(type=="custom-title")custom=r.Field("customTitle");
            if(type=="ai-title")data.Title=r.Field("aiTitle");
            if(type is not ("user" or "assistant"))return true;
            if(data.Folder==""&&r.Field("cwd")!="")data.Folder=Normalize(r.Field("cwd"));
            var (body,images)=ParseContent(r.Child("message").Child("content"),data.Folder);
            if(body.StartsWith("<local-command-")||body.StartsWith("<system-reminder>")||body.StartsWith("<task-notification>"))return true;
            if(type=="user"&&body.StartsWith("<command-name>")&&body.IndexOf("</command-name>",StringComparison.Ordinal) is var end&&end>14)
                body=body[14..end];
            data.Add(type=="user"?"Вы":"Claude",body,Time(r.Child("timestamp"),modified),r.Field("uuid"),images);
            return true;
        },cancel);
        if(custom!="")data.Title=custom;
        return data;
    }

    static Transcript ReadKimi(string state,CancellationToken cancel)
    {
        using var file=ReadFile(state);
        using var doc=JsonDocument.Parse(file);
        var root=doc.RootElement;
        var data=new Transcript{Id=root.Field("id"),Folder=Normalize(root.Field("cwd")),Title=root.Field("title"),
            Archived=root.Child("archived").ValueKind==JsonValueKind.True};
        var wire=Path.Combine(Path.GetDirectoryName(state)!,"agents","main","wire.jsonl");
        var modified=File.GetLastWriteTime(state);
        if(!File.Exists(wire))return data;
        Lines(wire,"Kimi",data,r=>{
            var at=Time(r.Child("time"),modified);
            switch(r.Field("type"))
            {
                case "turn.prompt" when r.Child("origin").Field("kind")=="user":
                    data.AddContent("Вы",r.Child("input"),at,r.Field("promptId"));break;
                case "prompt.steered":
                    data.AddContent("Вы",r.Child("content"),at,r.Field("messageId"));break;
                case "context.append_loop_event":
                    var ev=r.Child("event");
                    var part=ev.Child("part");
                    if(ev.Field("type")=="content.part"&&part.Field("type")=="text")
                        data.Add("Kimi",part.Field("text"),at,ev.Field("uuid"));
                    break;
            }
            return true;
        },cancel);
        return data;
    }

    static IEnumerable<string> Paths(string directory,string pattern,bool recursive=false)
    {
        if(!Directory.Exists(directory))return [];
        return Directory.EnumerateFiles(directory,pattern,new EnumerationOptions{
            RecurseSubdirectories=recursive,IgnoreInaccessible=true,AttributesToSkip=FileAttributes.ReparsePoint});
    }

    public static HistoryReport Scan(string home,IEnumerable<string> known,CancellationToken cancel,IProgress<string>? progress=null)
    {
        var existing=known.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var found=new ConcurrentBag<(string Agent,Transcript Data)>();
        int errors=0,skipped=0,done=0;
        var codex=Path.Combine(home,".codex");
        var titles=CodexTitles(codex);
        var jobs=new List<(string Agent,string Path,bool Archived)>();
        foreach(var folder in new[]{"sessions","archived_sessions"})
            jobs.AddRange(Paths(Path.Combine(codex,folder),"rollout-*.jsonl*",true)
                .Where(x=>x.EndsWith(".jsonl")||x.EndsWith(".jsonl.zst")).Select(x=>("Codex",x,folder=="archived_sessions")));
        var claude=Path.Combine(home,".claude","projects");
        if(Directory.Exists(claude))
            foreach(var dir in Directory.EnumerateDirectories(claude))
                jobs.AddRange(Paths(dir,"*.jsonl").Where(p=>Guid.TryParse(Path.GetFileNameWithoutExtension(p),out _)).Select(x=>("Claude",x,false)));
        var kimi=Path.Combine(home,".kimi-code","sessions");
        if(Directory.Exists(kimi))
            foreach(var group in Directory.EnumerateDirectories(kimi,"wd_*"))
                foreach(var session in Directory.EnumerateDirectories(group))
                    jobs.AddRange(Paths(session,"state.json").Select(x=>("Kimi",x,false)));

        Parallel.ForEach(jobs.OrderByDescending(x=>new FileInfo(x.Path).Length),
            new ParallelOptions{MaxDegreeOfParallelism=Math.Min(4,Environment.ProcessorCount),CancellationToken=cancel},job=>{
            try
            {
                var (agent,path,archived)=job;
                var fileId=agent=="Kimi"?Path.GetFileName(Path.GetDirectoryName(path))!:Path.GetFileNameWithoutExtension(path);
                if(agent!="Codex"&&existing.Contains(agent+"/"+fileId))
                {
                    found.Add((agent,new Transcript{Id=fileId}));return;
                }
                var data=agent switch{"Codex"=>ReadCodex(path,existing,cancel),"Claude"=>ReadClaude(path,cancel),_=>ReadKimi(path,cancel)};
                data.Archived|=archived;
                if(data.Id!="")found.Add((agent,data));
                Interlocked.Add(ref skipped,data.BadLines);
            }
            catch(Exception e) when(e is IOException or UnauthorizedAccessException or JsonException or InvalidDataException
                or ArgumentException or ZstdSharp.ZstdException){Interlocked.Increment(ref errors);}
            finally{var n=Interlocked.Increment(ref done);if(n%10==0||n==jobs.Count)progress?.Report($"Файлы истории   {n} / {jobs.Count}");}
        });

        var chats=new List<PageState>();
        int already=0,empty=0;
        foreach(var group in found.GroupBy(x=>x.Agent+"/"+x.Data.Id,StringComparer.OrdinalIgnoreCase))
        {
            cancel.ThrowIfCancellationRequested();
            if(existing.Contains(group.Key)){already++;continue;}
            var agent=group.First().Agent;
            var sources=group.Select(x=>x.Data).OrderByDescending(x=>x.Entries.LastOrDefault().Line?.At).ToArray();
            var main=sources[0];
            var ids=new HashSet<(string,string,string)>();
            var lines=sources.SelectMany(s=>s.Entries).OrderBy(e=>e.Line.At)
                .Where(e=>e.Id==""||ids.Add((e.Line.Role,e.Id,e.Line.Text))).Select(e=>e.Line).ToList();
            var first=lines.FirstOrDefault(e=>e.Role=="Вы");
            if(first==null){empty++;continue;}
            if(string.IsNullOrWhiteSpace(main.Folder)){errors++;continue;}
            var name=agent=="Codex"?titles.GetValueOrDefault(main.Id,""):main.Title;
            if(string.IsNullOrWhiteSpace(name))name=first.Text;
            var archived=sources.All(x=>x.Archived);
            var missing=!Directory.Exists(main.Folder);
            chats.Add(new PageState{Agent=agent,Session=main.Id,Folder=main.Folder,Kind=Kind.Chat,
                Title=name.Trim().ReplaceLineEndings(" ").Short(110),Updated=lines.Max(x=>x.At),History=new(lines),
                Archived=archived,Imported=true,Status=archived?"Архив":missing?"Папка недоступна":"Из "+agent});
        }
        return new(chats.OrderByDescending(c=>c.Updated).ToList(),already,empty,errors,skipped);
    }
}
