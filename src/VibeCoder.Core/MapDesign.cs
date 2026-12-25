namespace VibeCoder;

// Empty colours and fonts inherit the theme. Presets never rewrite the source Markdown.
public sealed record MapDesign(string Theme="VibeCoder",string Palette="",int Variant=0,string Background="",
    string Font="",string Cjk="",int Thickness=0,bool Colored=true,string BranchColor="",bool Balance=true,
    bool Compact=false,bool Uniform=false,bool Notes=false,bool AutoFloat=true,bool ThemedLinks=false,
    bool Free=false,bool Flexible=true,bool Overlap=true,int Order=0,bool AutoSize=true,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    MapDirection Direction=MapDirection.Auto);

public sealed record MapText(string Font="",int Size=0,int Weight=0,bool Italic=false,bool Strike=false,
    bool Underline=false,int Case=0,int Align=0,string Color="")
{
    public string Transform(string text)=>Case switch{
        1=>text.ToUpperInvariant(),2=>text.ToLowerInvariant(),
        3=>System.Globalization.CultureInfo.CurrentCulture.TextInfo.ToTitleCase(text.ToLowerInvariant()),_=>text};
}
public sealed record MapStroke(int Shape=0,int Dash=0,int Start=0,int End=0,int Width=0,string Color="",bool Taper=false);
public sealed record LinkDesign(MapStroke Stroke,MapText Text)
{
    public static readonly LinkDesign Default=new(new(Dash:1,Start:1,End:2),new(Align:2));
}
public sealed record TopicDesign(int Shape=0,int Fill=0,string FillColor="",int Border=0,string BorderColor="",
    int BorderWidth=0,int Width=0,MapText? Text=null,MapStroke? Branch=null,int Structure=0,int Numbering=0,int Preset=0,MapStroke? Brace=null)
{
    // Older maps store explicit shapes as 0..3, including 0 for a curve.
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool InheritBranchShape {get;init;}
}

public sealed partial class MapState
{
    public TopicDesign Format(int id)=>Styles.GetValueOrDefault(id)?.Design??new();
    public MapStroke? ResolveBranch(int id,IReadOnlyList<MapNode> nodes)
    {
        var local=Styles.GetValueOrDefault(id)?.Design;
        if(local is {Branch:{} own,InheritBranchShape:false})return own;
        // Only shape follows the current parent chain. Other properties retain
        // their local values, or the existing map-wide defaults.
        var stroke=local?.Branch;
        if(stroke==null&&id!=0&&Styles.GetValueOrDefault(0)?.Design?.Branch is {} root)
            stroke=root with{Taper=false};
        for(int p=id;p>0;)
        {
            p=nodes[p].Parent;
            if(Styles.GetValueOrDefault(p)?.Design is {Branch:{} source,InheritBranchShape:false})
                return (stroke??new()) with{Shape=source.Shape};
        }
        return stroke==null?null:stroke with{Shape=0};
    }
    public int BranchStructure(int parent,IReadOnlyList<MapNode> nodes)
    {
        for(int p=parent;p>0;p=nodes[p].Parent)
            if(Styles.GetValueOrDefault(p)?.Design is {Structure:>0} style)return style.Structure;
        return 0;
    }
    public int FontSize(MapNode n)
    {
        int value=Format(n.Id).Text?.Size??0;
        if(value!=0)return value;
        if(Design.Variant==0)return n.Id==0?14:13;
        return n.Id==0?24:n.Depth==1?16:13;
    }
    public string Number(MapNode n,List<MapNode> nodes)
    {
        int type=Format(n.Id).Numbering;
        if(type==0||n.Parent<0)return "";
        int Index(MapNode item)
        {
            if(item.Parent!=0)return nodes[item.Parent].Children.IndexOf(item.Id)+1;
            var detached=Summaries.Select(s=>s.Topic).Concat(Floating.Keys).ToHashSet();
            return nodes[0].Children.TakeWhile(id=>id!=item.Id).Count(id=>!detached.Contains(id))+1;
        }
        int pos=Index(n);
        if(type==3)
        {
            string code="";
            for(int i=pos;i>0;i=(i-1)/26)code=(char)('A'+(i-1)%26)+code;
            return code+". ";
        }
        if(type==4)
        {
            var path=new Stack<int>();
            for(var p=n;p.Parent>=0&&!Summaries.Any(s=>s.Topic==p.Id);p=nodes[p.Parent])path.Push(Index(p));
            return string.Join(".",path)+" ";
        }
        return type==1?pos+". ":pos+") ";
    }
}

public sealed partial class AnswerMap
{
    static bool ColorValue(string? s)=>s==""||s is {Length:7}&&s[0]=='#'&&s.Skip(1).All(Uri.IsHexDigit);
    static bool Family(string? s)=>Line(s,120)&&s!.IndexOfAny(['/','\\',':','#',';'])<0;
    static bool TextValid(MapText t)=>t!=null&&Family(t.Font)&&ColorValue(t.Color)&&
        (t.Size==0||t.Size is >=8 and <=72)&&t.Weight is >=0 and <=3&&t.Case is >=0 and <=3&&t.Align is >=0 and <=3;
    static bool StrokeValid(MapStroke p,bool edge=false)=>p!=null&&p.Shape>=0&&p.Shape<=(edge?4:3)&&p.Dash is >=0 and <=3&&
        p.Start is >=0 and <=4&&p.End is >=0 and <=4&&p.Width is >=0 and <=10&&ColorValue(p.Color);
    public static bool ThemeValid(MapDesign d)=>d!=null&&Line(d.Theme,60)&&Family(d.Font)&&Family(d.Cjk)&&
        d.Variant is >=0 and <6&&ColorValue(d.Background)&&ColorValue(d.BranchColor)&&d.Thickness is >=0 and <=10&&
        Enum.IsDefined(d.Direction)&&d.Order is >=0 and <=2&&(d.Palette==""||d.Palette is {Length:47}&&d.Palette.Split(',') is {Length:6} colors&&
            colors.All(c=>c.Length==7&&ColorValue(c)));

    void ValidateDesign(MapState s)
    {
        if(!ThemeValid(s.Design)||s.Floating==null||s.Floating.Any(p=>p.Key<=0||p.Key<Nodes.Count&&s.ParentOverrides.GetValueOrDefault(p.Key,-1)!=0||p.Key>=Nodes.Count+s.Parents.Count||
            !double.IsFinite(p.Value.X)||!double.IsFinite(p.Value.Y)||Math.Abs(p.Value.X)>500000||Math.Abs(p.Value.Y)>500000))
            throw new IOException("Недопустимые параметры карты.");
        if(s.Regions==null||s.Regions.Count>Limit||s.Regions.Any(e=>!Line(e.Key,48)||e.Value==null))
            throw new IOException("Недопустимый стиль группы.");
        foreach(var fmt in s.Styles.Values.Select(x=>x?.Design).Concat(s.Regions.Values)
            .Concat(s.Zones.Select(z=>z.Design)))
            if(fmt is {} t&&(t.Shape is <0 or >6||t.Fill is <0 or >3||t.Border is <0 or >4||
                t.Width!=0&&t.Width is <48 or >800||t.BorderWidth is <0 or >10||t.Preset is <0 or >5||
                t.Structure is <0 or >6||t.Numbering is <0 or >4||!ColorValue(t.FillColor)||!ColorValue(t.BorderColor)||
                t.Text!=null&&!TextValid(t.Text)||t.Branch!=null&&!StrokeValid(t.Branch)||t.Brace!=null&&!StrokeValid(t.Brace)))
                throw new IOException("Недопустимый стиль узла.");
        if(s.Links.Any(l=>l?.Design is {} e&&(!TextValid(e.Text)||!StrokeValid(e.Stroke,true))))
            throw new IOException("Недопустимый стиль связи.");
    }

    static void EditDesign(MapState state,List<MapNode> nodes,MapEdit edit)
    {
        if(edit.Action is "appearance" or "theme")
        {
            state.Design=edit.Design??throw new IOException("Укажите параметры карты.");
            if(edit.Action=="theme")
            {
                var root=state.Styles.GetValueOrDefault(0)??new();
                state.Styles[0]=root with{Design=edit.Topic,Color=0};
            }
            return;
        }
        if(edit.Action=="link-format")
        {
            int index=state.Links.FindIndex(x=>x.From==edit.Node&&x.To==edit.Target);
            if(index<0)throw new IOException("Связь уже удалена.");
            state.Links[index]=state.Links[index] with{Design=edit.Link};return;
        }
        if(edit.Action=="region-format")
        {
            if(!state.Styles.Values.Any(s=>s.Region==edit.Label)||string.IsNullOrWhiteSpace(edit.Label))
                throw new IOException("Группа недоступна.");
            if(edit.Topic==null)state.Regions.Remove(edit.Label);
            else state.Regions[edit.Label]=edit.Topic;
            return;
        }
        int[] selected=edit.Selection??[edit.Node];
        if(selected.Length is 0 or >Limit||selected.Any(i=>(uint)i>=nodes.Count||nodes[i].Omitted))
            throw new IOException("Недоступный узел.");
        if(edit.Action=="branch-shape"&&edit.Target is < -1 or >3)
            throw new IOException("Недопустимая форма ответвлений.");
        var seed=state.Styles.GetValueOrDefault(edit.Node)??new();
        if(edit.Action=="format-level")selected=nodes.Where(n=>n.Depth==nodes[edit.Node].Depth&&!n.Omitted).Select(n=>n.Id).ToArray();
        foreach(int id in selected)
        {
            var style=state.Styles.GetValueOrDefault(id)??new();
            if(edit.Action=="branch-shape")
            {
                var design=style.Design??new();
                var stroke=design.Branch??state.ResolveBranch(id,nodes)??new(Taper:id==0);
                state.Styles[id]=style with{Design=design with{
                    InheritBranchShape=edit.Target==-1,Branch=stroke with{Shape=Math.Max(0,edit.Target)}}};
                continue;
            }
            state.Styles[id]=edit.Action switch
            {
                "reset-style"=>style with{Design=null,Color=0},
                "format-level"=>style with{Design=seed.Design,Color=seed.Color},
                _=>style with{Design=edit.Topic}
            };
        }
    }

}
