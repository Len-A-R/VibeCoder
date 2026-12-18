using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace VibeCoder;

public static partial class MapFiles
{
    static string Id(int i)=>"vc"+i.ToString("x16");
    static string Url(MapStyle? style,string prefix)=>style?.Details?.Reference is {Kind:"node"} link?
        prefix+Id(link.Node):style?.Details?.Url??"";
    static string Flat(string? value)=>Regex.Replace(value??"",@"\s+"," ").Trim();

    sealed class ImportTree
    {
        readonly MapState state=new(){Arrangement="mind"};
        readonly Dictionary<string,int> ids=[];
        readonly List<(string A,string B,string Label)> edges=[];
        readonly List<(int Id,string To)> references=[];
        string title="";
        public int Add(int parent,string? key,string? name,string? note,string? url,bool folded,string? tag,int depth)
        {
            if(depth>64||state.Styles.Count>=AnswerMap.Limit)throw new IOException("Слишком много уровней или узлов.");
            int id=state.Styles.Count;
            if(id!=0)state.Parents.Add(parent);
            if(!string.IsNullOrEmpty(key))ids.TryAdd(key,id);
            string text=Flat(name);
            if(text=="")text="Без названия";
            if(id==0)title=text.Short(100);
            if(folded)state.Folded.Add(id);
            if(url!=null&&url.StartsWith("xmind:#",StringComparison.OrdinalIgnoreCase))url=url[6..];
            if(url?.StartsWith('#')==true)references.Add((id,url[1..]));
            string web=Uri.TryCreate(url,UriKind.Absolute,out var uri)&&uri.Scheme is "http" or "https"?url!:"";
            var label=Flat(tag);
            state.Styles[id]=new(id==0&&title==text?"":text,note??"",Details:web==""&&label==""?null:new(Tag:label,Url:web));
            return id;
        }
        public void Connect(string? a,string? b,string? label)
        {
            if(a!=null&&b!=null&&edges.Count<AnswerMap.Limit)edges.Add((a,b,Flat(label).Short(100)));
        }
        public MapDocument Finish()
        {
            var seen=new HashSet<(int,int)>();
            foreach(var (a,b,label) in edges)
                if(ids.TryGetValue(a,out int from)&&ids.TryGetValue(b,out int to)&&from!=to&&seen.Add((Math.Min(from,to),Math.Max(from,to))))
                    state.Links.Add(new(from,to,label));
            foreach(var (id,to) in references)
                if(ids.TryGetValue(to,out int dest)&&id!=dest)
                {
                    var s=state.Styles[id];state.Styles[id]=s with{Details=(s.Details??new()) with{Reference=new("node",dest)}};
                }
            var doc=new MapDocument(title,state);doc.Validate();return doc;
        }
    }

    static XDocument Xml(byte[] data)
    {
        using var reader=XmlReader.Create(new MemoryStream(data,false),new XmlReaderSettings{
            XmlResolver=null,DtdProcessing=DtdProcessing.Prohibit,MaxCharactersInDocument=TextLimit});
        return XDocument.Load(reader);
    }
    static XElement? Child(XElement? el,string name)=>el?.Elements().FirstOrDefault(c=>c.Name.LocalName==name);
    static string? Attr(XElement el,string name)=>el.Attributes().FirstOrDefault(a=>a.Name.LocalName==name)?.Value;
    static string? HtmlText(XElement? html)
    {
        if(html==null)return null;
        var lines=html.Descendants().Where(x=>x.Name.LocalName is "p" or "li").Select(x=>x.Value).ToArray();
        return lines.Length==0?html.Value:string.Join("\n",lines);
    }
    static MapDocument ReadFreeMind(byte[] data)
    {
        var root=Child(Xml(data).Root,"node")??throw new IOException("В карте FreeMind нет корня.");
        var tree=new ImportTree();
        void Topic(XElement x,int parent,int depth)
        {
            string? Rich(string kind)=>HtmlText(x.Elements().FirstOrDefault(e=>e.Name.LocalName=="richcontent"&&Attr(e,"TYPE")==kind));
            var label=x.Elements("attribute").FirstOrDefault(a=>Attr(a,"NAME")=="Label");
            int id=tree.Add(parent,Attr(x,"ID"),Attr(x,"TEXT")??Rich("NODE"),Rich("NOTE"),Attr(x,"LINK"),
                Attr(x,"FOLDED")=="true",label==null?null:Attr(label,"VALUE"),depth);
            foreach(var a in x.Elements("arrowlink"))tree.Connect(Attr(x,"ID"),Attr(a,"DESTINATION"),Attr(a,"MIDDLE_LABEL"));
            foreach(var c in x.Elements("node"))Topic(c,id,depth+1);
        }
        Topic(root,0,0);return tree.Finish();
    }
    public static byte[] FreeMind(AnswerMap original,MapState state)
    {
        var map=original.Edited(state);
        var links=state.Links.ToLookup(e=>e.From);
        XElement Topic(int id)
        {
            var node=map.Nodes[id];
            var style=state.Styles.GetValueOrDefault(id);
            var element=new XElement("node",new XAttribute("ID",Id(id)),new XAttribute("TEXT",node.Title));
            if(state.Folded.Contains(id))element.Add(new XAttribute("FOLDED","true"));
            string url=Url(style,"#");
            if(url!="")element.Add(new XAttribute("LINK",url));
            if(style?.Comment is {Length:>0} comment)
                element.Add(new XElement("richcontent",new XAttribute("TYPE","NOTE"),new XElement("html",
                    new XElement("body",comment.ReplaceLineEndings("\n").Split('\n').Select(l=>new XElement("p",l))))));
            if(style?.Details?.Tag is {Length:>0} tag)
                element.Add(new XElement("attribute",new XAttribute("NAME","Label"),new XAttribute("VALUE",tag)));
            foreach(var edge in links[id])
                element.Add(new XElement("arrowlink",new XAttribute("DESTINATION",Id(edge.To)),
                    new XAttribute("MIDDLE_LABEL",edge.Label),new XAttribute("ENDARROW","Default")));
            foreach(int child in node.Children)element.Add(Topic(child));
            return element;
        }
        var doc=new XDocument(new XElement("map",new XAttribute("version","1.0.1"),Topic(0)));
        return Encoding.UTF8.GetBytes(doc.ToString(SaveOptions.DisableFormatting));
    }

    static MapDocument ReadXMind(ZipArchive zip)
    {
        var tree=new ImportTree();
        if(zip.GetEntry("content.json")==null)
        {
            var sheets=Xml(Entry(zip,"content.xml")).Root?.Elements().Where(e=>e.Name.LocalName=="sheet").ToArray()??[];
            if(sheets.Length>1)tree.Add(0,null,"XMind",null,null,false,null,0);
            void Topic(XElement x,int parent,int depth)
            {
                var notes=Child(x,"notes");
                int id=tree.Add(parent,Attr(x,"id"),Child(x,"title")?.Value,Child(notes,"plain")?.Value??HtmlText(Child(notes,"html")),
                    Attr(x,"href"),Attr(x,"branch")=="folded",Child(Child(x,"labels"),"label")?.Value,depth);
                if(Child(x,"children") is {} children)
                    foreach(var child in children.Elements().Where(c=>c.Name.LocalName=="topics")
                        .SelectMany(c=>c.Elements()).Where(c=>c.Name.LocalName=="topic"))Topic(child,id,depth+1);
            }
            foreach(var sheet in sheets)
            {
                if(Child(sheet,"topic") is {} root)Topic(root,0,sheets.Length>1?1:0);
                if(Child(sheet,"relationships") is {} relations)
                    foreach(var edge in relations.Elements())tree.Connect(Attr(edge,"end1"),Attr(edge,"end2"),Child(edge,"title")?.Value);
            }
        }
        else
        {
            using var doc=JsonDocument.Parse(Entry(zip,"content.json"),new JsonDocumentOptions{MaxDepth=256});
            static JsonElement Prop(JsonElement x,string name)=>x.ValueKind==JsonValueKind.Object&&x.TryGetProperty(name,out var p)?p:default;
            static string? Str(JsonElement x,string name)=>Prop(x,name) is {ValueKind:JsonValueKind.String} s?s.GetString():null;
            static IEnumerable<JsonElement> Items(JsonElement x)=>x.ValueKind==JsonValueKind.Array?x.EnumerateArray():[];
            var sheets=Items(doc.RootElement).ToArray();
            if(sheets.Length>1)tree.Add(0,null,"XMind",null,null,false,null,0);
            void Topic(JsonElement x,int parent,int depth)
            {
                var notes=Prop(Prop(x,"notes"),"plain");
                int id=tree.Add(parent,Str(x,"id"),Str(x,"title"),Str(notes,"content"),Str(x,"href"),
                    Str(x,"branch")=="folded",Items(Prop(x,"labels")).FirstOrDefault().ToString(),depth);
                var children=Prop(x,"children");
                foreach(var kind in new[]{"attached","detached","summary"})
                    foreach(var c in Items(Prop(children,kind)))Topic(c,id,depth+1);
            }
            foreach(var sheet in sheets)
            {
                if(Prop(sheet,"rootTopic") is {ValueKind:JsonValueKind.Object} root)Topic(root,0,sheets.Length>1?1:0);
                foreach(var edge in Items(Prop(sheet,"relationships")))
                    tree.Connect(Str(edge,"end1Id"),Str(edge,"end2Id"),Str(edge,"title"));
            }
        }
        return tree.Finish();
    }

    public static byte[] XMind(AnswerMap original,MapState state)
    {
        var map=original.Edited(state);
        object Topic(int id)
        {
            var node=map.Nodes[id];
            var style=state.Styles.GetValueOrDefault(id);
            var item=new Dictionary<string,object>{{"id",Id(id)},{"class","topic"},{"title",node.Title}};
            if(id==0)item["structureClass"]=state.Arrangement=="tree"?"org.xmind.ui.logic.right":"org.xmind.ui.map.clockwise";
            if(node.Children.Count>0)item["children"]=new{attached=node.Children.Select(Topic).ToArray()};
            if(state.Folded.Contains(id))item["branch"]="folded";
            if(style?.Comment is {Length:>0} comment)item["notes"]=new{plain=new{content=comment}};
            if(style?.Details?.Tag is {Length:>0} tag)item["labels"]=new[]{tag};
            string url=Url(style,"xmind:#");
            if(url!="")item["href"]=url;
            return item;
        }
        var relationships=state.Links.Select(l=>new{id=Guid.NewGuid().ToString("N"),@class="relationship",
            end1Id=Id(l.From),end2Id=Id(l.To),title=l.Label}).ToArray();
        var sheet=new{id=Guid.NewGuid().ToString("N"),@class="sheet",title=map.Nodes[0].Title,rootTopic=Topic(0),relationships};
        using var buffer=new MemoryStream();
        using(var archive=new ZipArchive(buffer,ZipArchiveMode.Create,true))
        {
            Add(archive,"content.json",JsonSerializer.SerializeToUtf8Bytes(new[]{sheet},Options));
            Add(archive,"metadata.json",JsonSerializer.SerializeToUtf8Bytes(new{creator=new{name="VibeCoder"},activeSheetId=sheet.id}));
            var entries=new Dictionary<string,object>{{"content.json",new{}},{"metadata.json",new{}}};
            var manifest=new Dictionary<string,object>{{"file-entries",entries}};
            Add(archive,"manifest.json",JsonSerializer.SerializeToUtf8Bytes(manifest));
        }
        return buffer.ToArray();
    }
}
