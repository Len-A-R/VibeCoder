using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Text.Json;
using System.Text.Json.Nodes;
using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace VibeCoder;

public sealed record ResultFile(string Name,string Format,string Location="",string Source="",string? ToolInput=null,string? ToolOutput=null)
{
    public bool Editable=>Format is "html" or "svg" or "mermaid" or "chart" or "javascript" or "css" or "mcp" or "markdown" or "text";
    public bool Picture=>Format is "png" or "jpg" or "bmp" or "tiff" or "webp" or "gif";
    public bool CanAttach=>Format is "png" or "jpg" or "webp" or "gif";
    internal object ImageInput(string agent,bool api)
    {
        if(!CanAttach)throw new InvalidOperationException("Формат изображения не поддерживается моделью.");
        if(new FileInfo(Location).Length>20*1024*1024)throw new IOException("Изображение больше 20 МБ.");
        if(agent=="Codex"&&!api)return new {type="localImage",path=Location};
        var data=Convert.ToBase64String(File.ReadAllBytes(Location));
        if(agent=="Claude")return new {type="image",source=new {type="base64",media_type=Mime,data}};
        if(!api)return new {type="image",mimeType=Mime,data};
        var uri="data:"+Mime+";base64,"+data;
        if(agent=="Codex")return new {type="input_image",image_url=uri};
        return new {type="image_url",image_url=new {url=uri}};
    }
    public bool Media=>Format is "mp4" or "webm" or "mov" or "mp3" or "wav" or "ogg";
    public string Extension=>Format switch {"chart"=>".chart.json","mcp"=>".html","mermaid"=>".mmd","javascript"=>".js",_=>"."+Format};
    public string Language=>Format switch{"chart"=>"json","mcp"=>"html",_=>Format};
    public string ReadSource()
    {
        if(!Editable)return "";
        if(Source!=""||Location=="")return Source;
        if(Format is "text" or "markdown")return Platform.ReadTextFile(Location);
        if(new FileInfo(Location).Length>8*1024*1024)throw new IOException("Исходник превышает 8 МБ.");
        return File.ReadAllText(Location);
    }
    public string Mime=>Format switch
    {
        "jpg"=>"image/jpeg","svg"=>"image/svg+xml","pdf"=>"application/pdf","mov"=>"video/quicktime",
        "mp3"=>"audio/mpeg","wav"=>"audio/wav","ogg"=>"audio/ogg",
        "javascript"=>"text/javascript","css"=>"text/css","html"=>"text/html",
        _=>Picture?"image/"+Format:"video/"+Format
    };
}

internal static partial class Results
{
    static readonly MarkdownPipeline Parser=new MarkdownPipelineBuilder().UsePreciseSourceLocation().DisableHtml().Build();
    internal static string? Format(string name)
    {
        if(name.EndsWith(".chart.json",StringComparison.OrdinalIgnoreCase))return "chart";
        var ext=Path.GetExtension(name).TrimStart('.').ToLowerInvariant();
        return ext switch
        {
            "htm"=>"html","mmd"=>"mermaid","js" or "mjs"=>"javascript","jpeg"=>"jpg","tif"=>"tiff",
            "html" or "css" or "svg" or "mermaid" or "pdf" or "png" or "jpg" or "bmp" or "tiff" or
            "webp" or "gif" or "mp4" or "webm" or "mov" or "mp3" or "wav" or "ogg"=>ext,
            _=>null
        };
    }

    public static bool InDirectory(string path,string directory)
    {
        if(!Path.IsPathFullyQualified(directory)||!Path.IsPathFullyQualified(path))return false;
        if(OperatingSystem.IsWindows()&&(path.StartsWith(@"\\")||path.AsSpan(2).Contains(':')))return false;
        var root=Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        var relative=Path.GetRelativePath(root,path);
        if(Path.IsPathRooted(relative)||relative==".."||relative.StartsWith(".."+Path.DirectorySeparatorChar,StringComparison.Ordinal))return false;
        var part=root;
        foreach(var segment in relative.Split(Path.DirectorySeparatorChar))
        {
            part=Path.Combine(part,segment);
            if(!Path.Exists(part)||File.GetAttributes(part).HasFlag(FileAttributes.ReparsePoint))return false;
        }
        return true;
    }

    static readonly string Home=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    public static ResultFile? Local(string? value,string folder,bool picked=false)
    {
        if(string.IsNullOrWhiteSpace(value))return null;
        try
        {
            var raw=value.Trim().Trim('<','>','"');
            if(raw.StartsWith("file:",StringComparison.OrdinalIgnoreCase))return null;
            if(raw.StartsWith("http",StringComparison.OrdinalIgnoreCase)&&raw.Contains("://"))return null;
            if(raw.StartsWith("sandbox:/",StringComparison.OrdinalIgnoreCase))raw=raw[8..];
            if(!picked)raw=Uri.UnescapeDataString(raw);
            if(OperatingSystem.IsWindows())
            {
                raw=raw.Replace('/','\\');
                if(raw.Length>3&&raw[0]=='\\'&&raw[2]==':')raw=raw[1..];
                if(raw.StartsWith(@"\\")||raw.IndexOf(':',Math.Min(2,raw.Length))>=0)return null;
            }
            var path=Path.GetFullPath(raw,folder);
            if(Format(path) is not {} format)return null;
            if(!picked&&!InDirectory(path,folder)&&!InDirectory(path,Path.Combine(Home,".codex","visualizations"))&&
               !InDirectory(path,Path.Combine(Home,".codex","generated_images"))&&!InDirectory(path,Path.Combine(Platform.DataDirectory,"Media")))return null;
            if(!File.Exists(path))return null;
            return new(Path.GetFileName(path),format,path);
        }
        catch(Exception ex) when(ex is IOException or ArgumentException or NotSupportedException or UnauthorizedAccessException){return null;}
    }

    [GeneratedRegex(@"visualize(?<json>\{[^\r\n]*\})",RegexOptions.CultureInvariant)]
    private static partial Regex Visualize();

    // Replace only recognised output spans. Copy and source actions always keep the original message.
    internal static (string Text,List<ResultFile> Files) Extract(string message,string folder,bool picturesOnly=false,Dictionary<string,int>? imageOffsets=null,Dictionary<string,int>? previewOffsets=null)
    {
        List<ResultFile> files=[];
        if(message.Length==0||message.Length>1_000_000)return (message,files);
        var remove=new List<SourceSpan>();
        var doc=Markdown.Parse(message,Parser);
        void Add(ResultFile? file,SourceSpan span)
        {
            if(file==null||picturesOnly&&!file.Picture)return;
            if(file.Location==""||!files.Any(f=>f.Location.Equals(file.Location,StringComparison.OrdinalIgnoreCase)))files.Add(file);
            if(file.Picture)imageOffsets?.TryAdd(file.Location,span.Start);
            remove.Add(span);
        }
        var fenced=doc.Descendants<FencedCodeBlock>().ToArray();
        foreach(var block in fenced)
        {
            if(picturesOnly)break;
            var tag=block.Info?.ToLowerInvariant();
            var format=tag switch
            {
                "html" or "htm" or "html5"=>"html","svg"=>"svg","mermaid" or "mmd"=>"mermaid",
                "chart" or "chartjs" or "chart.js"=>"chart","javascript" or "js"=>"javascript","css"=>"css",_=>null
            };
            if(format==null)continue;
            var source=block.Lines.ToString().TrimEnd('\r','\n');
            if(source.Length==0)continue;
            var name=format switch
            {
                "mermaid"=>"Диаграмма Mermaid","chart"=>"График","html"=>"Макет HTML","svg"=>"Рисунок SVG",
                "javascript"=>"JavaScript",_=>"CSS"
            };
            var file=new ResultFile(name,format,Source:source);
            // Code examples remain readable without executing scripts.
            if(format is "javascript" or "css")files.Add(file);
            else Add(file,block.Span);
        }
        foreach(var link in doc.Descendants<LinkInline>())
        {
            if(picturesOnly&&!link.IsImage)continue;
            var file=Local(link.Url,folder);
            if(file!=null)Add(file,link.Span);
            else if(link.IsImage&&link.Url?.StartsWith("data:image/")==true)Add(FromDataUri(link.Url),link.Span);
        }
        if(!picturesOnly)
        {
            // Short screenshot names can refer to a directory before or after a list.
            // Keep the code span intact so the file link and the map keep their anchors.
            var citations=new SourceLinkContext();
            citations.Scan(doc);
            foreach(var leaf in doc.Descendants<LeafBlock>())
            {
                if(leaf is HeadingBlock)citations.NextSection();
                if(leaf.Inline==null)continue;
                foreach(var inline in leaf.Inline.Descendants<CodeInline>())
                {
                    if(inline.Parent is LinkInline)continue;
                    var target=SourceLink.FromText(inline.Content) is {} source?citations.Resolve(source):null;
                    var file=Local(target is {IsPicture:true,First:0}?target.Path:inline.Content,folder);
                    if(file==null||files.Any(f=>f.Location==file.Location))continue;
                    files.Add(file);
                    if(file.Picture)previewOffsets?.TryAdd(file.Location,inline.Span.Start);
                }
            }
        }
        foreach(Match match in Visualize().Matches(message))
        {
            if(picturesOnly)break;
            if(fenced.Any(b=>match.Index>=b.Span.Start&&match.Index<=b.Span.End))continue;
            try
            {
                var j=JsonNode.Parse(match.Groups["json"].Value);
                Add(Local(j.Str("path"),folder),new SourceSpan(match.Index,match.Index+match.Length-1));
            }
            catch(JsonException){}
        }
        if(files.Count(f=>f.Format=="html"&&f.Source.Length>0)==1)
        {
            // A single example may be split into HTML, CSS and JavaScript fences.
            int index=files.FindIndex(f=>f.Format=="html"&&f.Source.Length>0);
            var markup=files[index].Source;
            foreach(var extra in files.Where(f=>f.Location==""&&f.Format is "javascript" or "css"))
                markup+=extra.Format=="css"?"\n<style>\n"+extra.Source+"\n</style>":"\n<script>\n"+extra.Source+"\n</script>";
            files[index]=files[index] with {Source=markup};
        }
        if(!picturesOnly&&files.Count==0&&message.Length<1024&&!message.Contains('\n')&&Local(message,folder) is {} single)
            return ("",[single]);
        var text=new StringBuilder(message);
        int right=message.Length;
        foreach(var r in remove.OrderByDescending(x=>x.Start))
        {
            if(r.Start<0||r.End>=right||r.End<r.Start)continue;
            text.Remove(r.Start,r.Length);right=r.Start;
        }
        var rendered=text.ToString();
        void Rebase(Dictionary<string,int>? offsets)
        {
            if(offsets is not {Count:>0})return;
            int leading=rendered.Length-rendered.TrimStart().Length;
            foreach(var (path,at) in offsets.ToArray())
                offsets[path]=Math.Max(0,at-leading-remove.Where(r=>r.End<at).Sum(r=>r.Length));
        }
        Rebase(imageOffsets);
        Rebase(previewOffsets);
        return (rendered.Trim(),files);
    }

    internal static ResultFile? FromDataUri(string uri)
    {
        var comma=uri.IndexOf(',');
        if(comma<0||!uri[..comma].EndsWith(";base64",StringComparison.OrdinalIgnoreCase))return null;
        return Binary(uri[5..comma].Split(';')[0],uri[(comma+1)..]);
    }
    internal static ResultFile? Binary(string mime,string data)
    {
        var ext=mime.ToLowerInvariant() switch
        {
            "image/png"=>"png","image/jpeg"=>"jpg","image/gif"=>"gif","image/webp"=>"webp","image/svg+xml"=>"svg",
            "application/pdf"=>"pdf","video/mp4"=>"mp4","video/webm"=>"webm","audio/wav"=>"wav","audio/mpeg"=>"mp3",
            "text/html"=>"html",_=>null
        };
        if(ext==null||data.Length is 0 or >90_000_000)return null;
        try
        {
            return StoreBinary(ext,Convert.FromBase64String(data));
        }
        catch(FormatException){return null;}
    }

    static ResultFile? StoreBinary(string ext,byte[] bytes)
    {
        try
        {
            var name=Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant()+"."+ext;
            var location=Path.Combine(Platform.DataDirectory,"Media",name);
            Directory.CreateDirectory(Path.GetDirectoryName(location)!);
            if(!File.Exists(location))File.WriteAllBytes(location,bytes);
            return new ResultFile("Результат "+name[..8]+"."+ext,ext,location);
        }
        catch(Exception ex) when(ex is FormatException or IOException or UnauthorizedAccessException){return null;}
    }

    internal static void Record(PageState d,ResultFile? file)
    {
        if(file==null)return;
        if(d.History.Reverse().TakeWhile(e=>e.Role!="Вы").Any(x=>x.File==file))return;
        d.History.Add(new Entry("Результат",file.Name,DateTime.Now,true,file));
    }
    internal static void Block(PageState d,JsonNode? item)=>Record(d,BlockFile(d,item));

    internal static ResultFile? BlockFile(PageState d,JsonNode? item)
    {
        if(item is not JsonObject)return null;
        var type=item.Str("type");
        if(type=="imageView")
        {
            var raw=item.Str("path");
            if(raw.StartsWith("file:",StringComparison.OrdinalIgnoreCase))
            {
                if(!Uri.TryCreate(raw,UriKind.Absolute,out var uri)||!uri.IsFile||uri.IsUnc||uri.Host!="")return null;
                raw=uri.LocalPath;
            }
            if(Local(raw,d.Folder) is not {Picture:true} image)return null;
            // Keep the frame the agent saw even if the next run overwrites the source.
            try
            {
                if(!image.CanAttach)return image;
                using var input=File.OpenRead(image.Location);
                if(input.Length>20*1024*1024)return image;
                var bytes=new byte[input.Length];input.ReadExactly(bytes);
                return StoreBinary(image.Format,bytes) is {} saved?saved with{Name=image.Name}:image;
            }
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){return null;}
        }
        if(type=="inputImage"&&item.Str("imageUrl") is {} url&&url.StartsWith("data:image/"))return FromDataUri(url);
        if(type=="imageGeneration")
        {
            return Local(item.Str("savedPath"),d.Folder);
        }
        if(type is "image" or "audio" or "document" or "video" or "resource" or "resource_link")
        {
            var src=item["source"]??item["resource"]??item;
            if(src is not JsonObject)return null;
            var mime=src.Str("mimeType") is {Length:>0} m?m:src.Str("media_type");
            var data=src.Str("data") is {Length:>0} b?b:src.Str("blob");
            if(mime.StartsWith("text/html")&&src.Str("text") is {Length:>0} html)return new("Результат HTML","html",Source:html);
            if(data!="")return Binary(mime,data);
            return Local(src.Str("path") is {Length:>0} p?p:src.Str("uri"),d.Folder);
        }
        return null;
    }
}
