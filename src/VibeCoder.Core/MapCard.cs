namespace VibeCoder;

public sealed record MapZone(string Id,string Title,double X,double Y,double Width,double Height,TopicDesign? Design=null);
public sealed record MapArt(string Kind,string Value,double Size,int Side=0,string Color="");
public readonly record struct CardBox(double X,double Y,double Width,double Height)
{
    public double Right=>X+Width;
    public double Bottom=>Y+Height;
    public bool Contains(double x,double y)=>x>=X&&x<=Right&&y>=Y&&y<=Bottom;
}
public sealed record CardItem(int Index,MapArt Art,CardBox Box);
public sealed record CardButton(string Kind,int Index,CardBox Box);
public sealed record CardTask(int Line,string Text,bool Checked,CardBox Box);
// Binding is null for the "Ещё N" chip. Index then holds the number of hidden bindings.
public sealed record CardChip(int Index,MapBinding? Binding,CardBox Box);

// Geometry is shared by the canvas, export, the native title editor and input handling.
// All rectangles are relative to the upper left corner of one topic.
public sealed class MapCard
{
    const double W=AnswerMap.Width,H=AnswerMap.Height;
    public double Width {get;private set;}=W;
    public double Height {get;private set;}=H;
    public CardBox Title {get;private set;}=new(0,0,W,H);
    public List<CardItem> Items {get;}=[];
    public List<CardButton> Buttons {get;}=[];
    public List<CardTask> Tasks {get;}=[];
    public List<CardChip> Chips {get;}=[];
    public const double ChipHeight=20,ChipLimit=250;
    // Issues come first because their status is the most volatile fact on a card.
    public static MapBinding[] Ordered(MapBinding[]? bindings)=>bindings==null?[]:bindings.OrderBy(b=>b.Kind=="jira"?0:1).ToArray();
    public static double ChipWidth(MapBinding binding)=>Math.Min(ChipLimit,28+binding.Caption.Length*6.6+(binding.Kind=="jira"?64:0));
    public CardBox? Note {get;private set;}
    public static double TextWidth(MapNode node,MapState state)
    {
        var fmt=state.Format(node.Id);
        if(fmt.Width!=0)return fmt.Width;
        if(state.Summaries.Any(s=>s.Topic==node.Id))
            return Math.Clamp(node.Title.Length*state.FontSize(node)*.68+38+(node.Children.Count>0?24:0),84,410);
        if(state.Design.AutoSize)
        {
            double natural=Math.Ceiling(state.FontSize(node)*.58*node.Title.Length)+54;
            return Math.Clamp(natural,W,Math.Max(360,state.FontSize(node)*12));
        }
        if(node.Id==0&&state.Design.Variant!=0)return 284;
        if(fmt.Text?.Size>0)return Math.Clamp(state.FontSize(node)*9+32,W,620);
        return W;
    }
    public static double UniformWidth(List<MapNode> nodes,MapState state)=>
        state.Design.Uniform?nodes.Where(n=>n.Id>0&&!n.Omitted).Select(n=>TextWidth(n,state)).DefaultIfEmpty(W).Max():0;
    public static MapCard For(MapNode node,MapState state,double uniform,Func<MapBinding,double>? chip=null)
    {
        var style=state.Styles.GetValueOrDefault(node.Id);
        double width=node.Id>0&&uniform>0?uniform:TextWidth(node,state);
        int size=state.FontSize(node);
        var mode=style?.Design?.Shape??0;
        double height=Math.Max(H,Math.Ceiling(size*2.35+18));
        if(state.Summaries.Any(s=>s.Topic==node.Id)&&style?.Details==null)height=Math.Max(size*1.65+12,32);
        if(mode==4)height=Math.Max(height,76);
        if(mode==5)height=Math.Max(height,96);
        if(state.Design.AutoSize)
        {
            double lines=Math.Ceiling(node.Title.Length*size*.58/Math.Max(size,width-50));
            height=Math.Max(height,Math.Ceiling(lines*size*1.35+18));
        }
        if(width==W&&height==H&&style==null)return Plain;
        return new MapCard(style,width,height,state.Design.Notes,null,chip);
    }
    // Headless callers have no native font service. The editor and export provide
    // exact measured cards to Layout so hit testing and rendering share one geometry.
    public static MapCard[] Measure(List<MapNode> nodes,MapState state,Func<MapBinding,double>? chip=null)
    {
        double uniform=UniformWidth(nodes,state);
        return nodes.Select(n=>For(n,state,uniform,chip)).ToArray();
    }
    public static readonly MapCard Plain=new(null);

    public static MapArt[] Objects(MapDetails data)
    {
        var list=data.Art?.ToList()??[];
        if(data.Art==null)
        {
            if(data.Sticker!="")list.Add(new("sticker",data.Sticker,42));
            if(data.Illustration!="")list.Add(new("illustration",data.Illustration,96));
        }
        foreach(var file in data.Media??[])
            if(file.Kind=="image"&&!list.Any(a=>a.Kind=="image"&&a.Value==file.Id))
                list.Add(new("image",file.Id,146));
        return list.ToArray();
    }
    public static MapDetails WithObjects(MapDetails data,IEnumerable<MapArt> objects)=>data with{
        Art=objects.ToArray(),Sticker="",Illustration=""};
    public static (double W,double H) SizeOf(MapArt art,MapDetails data)
    {
        double ratio=art.Kind switch{
            "image"=>data.Media?.FirstOrDefault(f=>f.Id==art.Value)?.Aspect??1,
            "illustration"=>1.2,_=>1};
        ratio=Math.Clamp(ratio,.12,8);
        return (art.Size*Math.Min(1,ratio),art.Size/Math.Max(1,ratio));
    }

    public MapCard(MapStyle? style,double requestedWidth=W,double titleHeight=H,bool showNotes=false,Func<string,double,int>? lineCount=null,
        Func<MapBinding,double>? chipWidth=null)
    {
        Width=requestedWidth;Height=titleHeight;
        Title=new(0,0,Width,Height);
        if(style==null)return;
        var data=style.Details??new();
        var objects=Objects(data);
        var lines=data.Checklist.ReplaceLineEndings("\n").Split('\n');
        var icons=new List<(string Kind,int Index)>();
        if(style.Comment!="")icons.Add(("note",0));
        if(data.Url!=""||data.PendingUrl||data.Reference!=null)icons.Add(("url",0));
        for(int i=0;i<(data.Media?.Length??0);i++)
            if(data.Media![i].Kind!="image")icons.Add((data.Media[i].Kind,i));
        var bound=Ordered(data.Bindings);
        if(objects.Length==0&&icons.Count==0&&string.IsNullOrWhiteSpace(data.Checklist)&&bound.Length==0)return;
        int shown=bound.Length>MapBinding.Visible?MapBinding.Visible-1:bound.Length;
        var chips=bound.Take(shown).Select(b=>Math.Clamp(chipWidth?.Invoke(b)??ChipWidth(b),34,ChipLimit)).ToList();
        if(shown<bound.Length)chips.Add(58+(bound.Length-shown).ToString().Length*7);

        const double gap=8;
        var sizes=objects.Select(o=>SizeOf(o,data)).ToArray();
        int[][] lanes=Enumerable.Range(0,4).Select(side=>Enumerable.Range(0,objects.Length).Where(i=>objects[i].Side==side).ToArray()).ToArray();
        double Across(int s)=>lanes[s].Sum(i=>sizes[i].W+gap);
        double Down(int s)=>lanes[s].Sum(i=>sizes[i].H+gap);
        double Strip(int s)=>lanes[s].Length==0?0:lanes[s].Max(i=>sizes[i].H)+gap;
        double Rail(int s)=>lanes[s].Length==0?0:lanes[s].Max(i=>sizes[i].W)+gap;
        double textWidth=Math.Max(requestedWidth,Math.Min(345,lines.Max(x=>x.Length)*7.5+48));
        if(chips.Count>0)textWidth=Math.Max(textWidth,chips.Max()+18);
        int perLine=(int)((textWidth-16)/26);
        double iconHeight=icons.Count==0?0:Math.Ceiling((double)icons.Count/perLine)*26+4;
        double middle=textWidth+Rail(3)+Rail(1);
        Width=Math.Max(middle,Math.Max(Across(0),Across(2))+gap);
        double above=Strip(0);
        double centerHeight=Math.Max(titleHeight+iconHeight,Math.Max(Down(1),Down(3))+gap);
        double startX=(Width-middle)/2+Rail(3);
        double startY=above+(centerHeight-titleHeight-iconHeight)/2;
        Title=new(startX,startY,textWidth,titleHeight);
        for(int i=0;i<icons.Count;i++)
            Buttons.Add(new(icons[i].Kind,icons[i].Index,new(startX+10+i%perLine*26,Title.Bottom-3+i/perLine*26,24,24)));
        for(int side=0;side<4;side++)
        {
            double x=(Width-Across(side)+gap)/2,y=above+(centerHeight-Down(side)+gap)/2;
            foreach(int i in lanes[side])
            {
                var size=sizes[i];
                CardBox box;
                if(side%2==0)
                {
                    box=new(x,side==0?above-size.H:above+centerHeight,size.W,size.H);
                    x+=size.W+gap;
                }
                else
                {
                    box=new(side==3?startX-size.W:startX+textWidth,y,size.W,size.H);
                    y+=size.H+gap;
                }
                Items.Add(new(i,objects[i],box));
            }
        }
        Height=above+centerHeight+Strip(2);
        if(chips.Count>0)
        {
            // Chips wrap like words. A row never runs past the card, so neighbours keep their distance.
            double x=9,y=Height+1;
            for(int i=0;i<chips.Count;i++)
            {
                if(x>9&&x+chips[i]>Width-9){x=9;y+=ChipHeight+4;}
                Chips.Add(i<shown?new(i,bound[i],new(x,y,chips[i],ChipHeight)):new(bound.Length-shown,null,new(x,y,chips[i],ChipHeight)));
                x+=chips[i]+5;
            }
            Height=y+ChipHeight+7;
        }
        for(int i=0;i<lines.Length;i++)
        {
            var line=lines[i].Trim();
            if(line=="")continue;
            bool marked=line.StartsWith("[x] ",StringComparison.OrdinalIgnoreCase);
            var text=marked||line.StartsWith("[ ] ")?line[4..]:line;
            int count=lineCount?.Invoke(text,Width-44)??Math.Max(1,(int)Math.Ceiling(text.Length*7.9/(Width-42)));
            double height=Math.Max(25,count*16+8);
            Tasks.Add(new(i,text,marked,new(9,Height,Width-18,height)));
            Height+=height;
        }
        if(Tasks.Count>0)Height+=7;
        if(showNotes&&style.Comment.Length!=0)
        {
            int rows=style.Comment.ReplaceLineEndings("\n").Split('\n').Sum(line=>lineCount?.Invoke(line,Width-30)??Math.Max(1,(int)Math.Ceiling(line.Length*8/(Width-30))));
            Note=new(8,Height,Width-16,rows*17+14);
            Height+=Note.Value.Height+8;
        }
    }

    // Expand only occupied rows/columns, preserving offsets in map units.
    internal static Dictionary<int,MapPoint> Space(Dictionary<int,MapPoint> points,MapState state,MapCard[] cards,List<MapNode> nodes,bool outline)
    {
        var rich=points.Keys.Select(id=>(id,card:cards[id])).Where(t=>t.card.Width!=W||t.card.Height!=H)
            .ToDictionary(t=>t.id,t=>t.card);
        if(rich.Count==0)return points;
        var nominal=new Dictionary<int,MapPoint>(points);
        void Stretch(bool horizontal)
        {
            double Axis(int id)
            {
                var p=points[id];var offset=state.Offsets.GetValueOrDefault(id);
                return horizontal?p.X-offset.X:p.Y-offset.Y;
            }
            double Extra(int id)=>!rich.TryGetValue(id,out var c)?0:horizontal?c.Width-W:c.Height-H;
            double shift=0;
            var ordered=points.Keys.GroupBy(Axis).OrderBy(g=>g.Key).ToArray();
            foreach(var group in ordered)
            {
                double extra=group.Max(Extra);
                foreach(int id in group)
                {
                    var p=points[id];double delta=shift+extra/2;
                    if(id!=0)
                    {
                        int parent=nodes[id].Parent;
                        int local=state.BranchStructure(parent,nodes);
                        bool vertical=local is 3 or 4||local==0&&(outline?state.Orientation(true).Swap:state.Orientation().Vertical);
                        bool tree=local!=0||outline||state.Arrangement is "tree" or "mind" or "auto" or "vertical" or "table"||
                            parent!=0&&state.Arrangement is "grid" or "timeline";
                        // Expand the column by its widest card, then pin each incoming
                        // edge to the same boundary. Manual offsets are kept verbatim.
                        if(tree&&horizontal!=vertical&&nominal.TryGetValue(parent,out var from))
                        {
                            var d=state.Offsets.GetValueOrDefault(parent);
                            double direction=group.Key-(horizontal?from.X-d.X:from.Y-d.Y);
                            delta-=Math.Sign(direction)*(extra-Extra(id))/2;
                        }
                    }
                    points[id]=horizontal?p with{X=p.X+delta}:p with{Y=p.Y+delta};
                }
                shift+=extra;
            }
        }
        var origin=points[0];
        Stretch(true);Stretch(false);
        var root=points[0];
        double dx=root.X-origin.X,dy=root.Y-origin.Y;
        foreach(var id in points.Keys.ToArray())points[id]=new(points[id].X-dx,points[id].Y-dy);
        return points;
    }
}
