using System.Text;
using SkiaSharp;

namespace VibeCoder;

internal sealed partial class AnswerMapScene
{
    internal static readonly (string Name,string Extension,string Type)[] Formats=[
        ("PNG","png","image/png"),("SVG","svg","image/svg+xml"),("PDF","pdf","application/pdf"),
        ("XMind","xmind","application/vnd.xmind.workbook"),("FreeMind","mm","application/x-freemind"),
        ("Mermaid","mmd","text/plain"),("Markdown","md","text/markdown")];

    // Render a separate, fully expanded snapshot. Neither zoom nor window clipping affects exports.
    internal static byte[] Export(AnswerMap original,MapState state,string format)
    {
        if(format=="xmind")return MapFiles.XMind(original,state);
        if(format=="mm")return MapFiles.FreeMind(original,state);
        var expanded=state.Copy();
        expanded.Folded.Clear();expanded.HideLinks=false;
        var scene=new AnswerMapScene(original.Original,expanded,false,_=>throw new NotSupportedException()){exporting=true};
        if(format is "md" or "mmd")return Encoding.UTF8.GetBytes(scene.ExportText(format=="mmd"));
        try{return scene.ExportDrawing(format);}finally{scene.ReleaseImages();}
    }

    string ExportText(bool mermaid)
    {
        var output=new StringBuilder();
        static string Md(string text)
        {
            var b=new StringBuilder();
            foreach(char c in text.ReplaceLineEndings(" "))
            {
                if("\\`*_{}[]<>()#+-.!|&~".Contains(c))b.Append('\\');
                b.Append(c);
            }
            return b.ToString();
        }
        static string Quote(string text)
        {
            var b=new StringBuilder();
            foreach(char c in text.ReplaceLineEndings(" "))
                if(char.IsLetterOrDigit(c)||c==' '||c>127&&!char.IsControl(c))b.Append(c);
                else b.Append('#').Append((int)c).Append(';');
            return b.ToString();
        }
        if(mermaid)output.AppendLine("flowchart "+(State.Orientation().Direction switch
        {MapDirection.Left=>"RL",MapDirection.Down=>"TD",MapDirection.Up=>"BT",_=>"LR"}));
        var attached=State.Summaries.Select(s=>s.Topic).ToHashSet();
        void Write(MapNode node,bool summary=false)
        {
            int id=node.Id;
            var style=State.Styles.GetValueOrDefault(id)??new();
            string prefix=style.Icon==0?"":Symbols[style.Icon]+" · ";
            string title=prefix+node.Title;
            if(style.Details is {} data)
            {
                var details=string.Join(" · ",new[]{data.Issue?.Caption??"",data.Tag,data.Progress>=0?TaskText(data):"",data.Formula,
                    data.Checklist,data.Url}.Concat(MapCard.Objects(data).Where(o=>o.Kind!="image").Select(o=>o.Value))
                    .Concat((data.Media??[]).Select(a=>a.Name)).Where(v=>v!=""));
                if(details!="")title+=" · "+details;
            }
            if(mermaid)
            {
                output.AppendLine($"  n{id}[\"{Quote(title)}\"]");
                if(!summary&&node.Parent>=0&&!State.Floating.ContainsKey(id))output.AppendLine($"  n{node.Parent} --> n{id}");
                if(style.Color>0)
                {
                    var c=customLight[style.Color-1];
                    output.AppendLine($"  style n{id} stroke:#{c.Red:X2}{c.Green:X2}{c.Blue:X2},stroke-width:3px");
                }
                if(style.Comment!="")output.AppendLine($"  n{id} -.- c{id}[\"{Quote(style.Comment)}\"]");
            }
            else
            {
                string indent=new(' ',Math.Max(0,node.Depth-1)*2);
                string markdown=node.Markup is {} rich?Md(prefix)+rich.Source+Md(title[(prefix.Length+node.Title.Length)..]):Md(title);
                if(!summary)output.AppendLine(indent+(node.Depth==0?"# ":"- ")+markdown+(style.Region==""?"":"  ·  "+Md(style.Region)));
                if(style.Comment!="")output.AppendLine(indent+"  > "+Md(style.Comment));
                if(node.Depth==0)output.AppendLine();
            }
            foreach(int child in node.Children)if(!attached.Contains(child))Write(Map.Nodes[child]);
        }
        Write(Map.Nodes[0]);
        if(!mermaid&&State.Zones.Count>0)
        {
            output.AppendLine("\n## Зоны\n");
            foreach(var zone in State.Zones)output.AppendLine("- "+Md(zone.Title));
        }
        foreach(var summary in State.Summaries)
        {
            if(mermaid)
                foreach(int member in summary.Members)output.AppendLine($"  n{member} -.- n{summary.Topic}");
            else output.AppendLine("\n**"+Md(summary.Title)+"** · "+string.Join(", ",summary.Members.Select(id=>Md(Map.Nodes[id].Title))));
            Write(Map.Nodes[summary.Topic],true);
        }
        if(mermaid)
        {
            int number=0;
            foreach(var region in State.Styles.Where(p=>!Map.Nodes[p.Key].Omitted&&p.Value.Region!="").GroupBy(p=>p.Value.Region))
            {
                output.AppendLine($"  subgraph g{++number} [\"{Quote(region.Key)}\"]");
                foreach(var item in region)output.AppendLine($"    n{item.Key}");
                output.AppendLine("  end");
            }
        }
        else if(State.Links.Count>0)output.AppendLine("\n## Связи\n");
        foreach(var edge in State.Links)
            if(mermaid)output.AppendLine($"  n{edge.From} -.->"+(edge.Label==""?"":"|\""+Quote(edge.Label)+"\"|")+$" n{edge.To}");
            else output.AppendLine($"- {Md(Map.Nodes[edge.From].Title)} → {Md(Map.Nodes[edge.To].Title)}"+
                (edge.Label==""?"":" · "+Md(edge.Label))+(edge.Ai?" (ИИ)":""));
        return output.ToString();
    }

    byte[] ExportDrawing(string format)
    {
        float x0=(float)centers.Values.Min(p=>p.X)-W/2-32,x1=(float)centers.Values.Max(p=>p.X)+W/2+96;
        float y0=(float)centers.Values.Min(p=>p.Y)-H/2-50,y1=(float)centers.Values.Max(p=>p.Y)+H/2+32;
        double left=x0,top=y0,right=x1,bottom=y1;
        DecorationBounds(ref left,ref top,ref right,ref bottom);
        x0=(float)left-20;y0=(float)top-20;x1=(float)right+20;y1=(float)bottom+20;
        var legend=new List<string>();
        foreach(var edge in State.Links)legend.Add(Map.Nodes[edge.From].Title+"  →  "+Map.Nodes[edge.To].Title+
            (edge.Label==""?"":"   ·   "+edge.Label)+(edge.Ai?" (ИИ)":""));
        foreach(var (id,style) in State.Styles)
            if(!Map.Nodes[id].Omitted&&style.Comment!="")legend.Add(Map.Nodes[id].Title+"   ·   "+style.Comment.ReplaceLineEndings(" "));
        width=Math.Max(x1-x0,legend.Count==0?0:660);height=y1-y0;tx=-x0;ty=-y0;
        using var paint=new SKPaint{IsAntialias=true,Color=new SKColor(44,59,80),Typeface=regular.Value,TextSize=14};
        var lines=new List<string>();
        foreach(var entry in legend)
        {
            var text=entry;
            while(text!="")
            {
                int n=Math.Clamp((int)paint.BreakText(text,width-70),1,text.Length);
                if(n<text.Length&&char.IsHighSurrogate(text[n-1]))n--;
                n=Math.Max(1,n);
                lines.Add(text[..n]);text=text[n..].TrimStart();
            }
        }
        float h=height+(lines.Count==0?0:lines.Count*22+54);
        float scale=format=="png"?Math.Min(2f,Math.Min(8192/Math.Max(width,h),MathF.Sqrt(15000000/(width*h)))):
            Math.Min(1,14000/Math.Max(width,h));
        int wOut=(int)Math.Ceiling(width*scale),hOut=(int)Math.Ceiling(h*scale);
        void Draw(SKCanvas page)
        {
            page.Clear(SKColors.White);
            page.Save();page.Scale(scale);
            Paint(page,1,false);
            if(lines.Count>0)
            {
                paint.Typeface=bold.Value;
                page.DrawText("Связи и комментарии",30,height+10,paint);paint.Typeface=regular.Value;
                for(int i=0;i<lines.Count;i++)page.DrawText(lines[i],30,height+38+22*i,paint);
            }
            page.Restore();page.Flush();
        }
        using var stream=new MemoryStream();
        switch(format)
        {
            case "png":
                using(var bitmap=new SKBitmap(wOut,hOut))
                using(var page=new SKCanvas(bitmap))
                {
                    Draw(page);
                    using var data=bitmap.Encode(SKEncodedImageFormat.Png,100);
                    data.SaveTo(stream);
                }
                break;
            case "svg":
                using(var page=SKSvgCanvas.Create(SKRect.Create(wOut,hOut),stream))Draw(page);
                break;
            case "pdf":
                using(var doc=SKDocument.CreatePdf(stream))
                {
                    Draw(doc.BeginPage(wOut,hOut));doc.EndPage();doc.Close();
                }
                break;
            default:throw new IOException("Неизвестный формат экспорта.");
        }
        if(stream.Length==0)throw new IOException("Не удалось сформировать файл.");
        return stream.ToArray();
    }
}
