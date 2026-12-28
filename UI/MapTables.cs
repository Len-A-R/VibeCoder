using SkiaSharp;

namespace VibeCoder;

internal sealed partial class AnswerMapScene
{
    internal const float CellPadding=4;
    const float CellInset=7;
    internal sealed record TableBand(int Line,int Height,float[] Edges,bool Header,bool First);

    // Allocate narrow columns first, leaving the remaining width for longer cells.
    sealed record TablePlan(TopicTable Table,float[] Preferred,float Minimum)
    {
        internal float[] Edges(float width)
        {
            int count=Preferred.Length;
            var sizes=new float[count];
            float remaining=width;
            foreach(int i in Enumerable.Range(0,count).OrderBy(i=>Preferred[i]))
            {
                sizes[i]=Math.Min(Preferred[i],remaining/count);
                count--;
                remaining-=sizes[i];
            }
            var edges=new float[sizes.Length+1];
            for(int i=0;i<sizes.Length;i++)edges[i+1]=edges[i]+sizes[i]+remaining/sizes.Length;
            return edges;
        }
    }

    TablePlan MeasureTable(MapNode node,TopicTable table,SKPaint paint)
    {
        int count=table.Rows.Max(r=>r.Cells.Length);
        float minimum=2*CellInset+State.FontSize(node)*1.5f+4;
        var preferred=Enumerable.Repeat(minimum,count).ToArray();
        var font=State.Format(node.Id).Text??new();
        foreach(var row in table.Rows)
        for(int i=0;i<row.Cells.Length;i++)
        {
            var cell=row.Cells[i];
            float line=0,longest=0;
            foreach(var run in node.Markup!.Runs.AsSpan(cell.Start,cell.Count))
            {
                RunFont(paint,node,run);
                var parts=font.Transform(run.Text).Split('\n');
                for(int p=0;p<parts.Length;p++)
                {
                    if(p>0)line=0;
                    line+=paint.MeasureText(parts[p])+(Marked(run,TopicMark.Code)?4:0);
                    longest=Math.Max(longest,line);
                }
            }
            preferred[i]=Math.Max(preferred[i],MathF.Ceiling(longest)+2*CellInset+2);
        }
        return new(table,preferred,minimum);
    }

    Piece[][] RichRows(MapNode node,SKPaint paint,float width,int max,TablePlan[]? tables,out TableBand[]? bands)
    {
        var runs=node.Markup!.Runs;
        string prefix=State.Number(node,Map.Nodes);
        bands=null;
        if(tables==null)return WrapRuns(node,paint,width,max,prefix==""?runs:runs.Prepend(new TopicRun(prefix)));

        List<Piece[]> lines=[];
        List<TableBand> stripes=[];
        int next=0;
        void TextUntil(int end)
        {
            var section=runs[next..end];
            // The grid already supplies the break after the final row.
            if(next!=0&&section.Length>0&&section[0].Text.StartsWith('\n'))
                section[0]=section[0] with{Text=section[0].Text[1..]};
            if(next==0&&prefix!="")section=[new(prefix),..section];
            lines.AddRange(WrapRuns(node,paint,width,int.MaxValue,section));
        }
        foreach(var plan in tables)
        {
            var table=plan.Table;
            TextUntil(table.Start);
            var edges=plan.Edges(width);
            foreach(var row in table.Rows)
            {
                var cells=new Piece[row.Cells.Length][][];
                int height=1;
                for(int i=0;i<cells.Length;i++)
                {
                    var cell=row.Cells[i];
                    float space=edges[i+1]-edges[i]-2*CellInset;
                    cells[i]=WrapRuns(node,paint,space,int.MaxValue,new ArraySegment<TopicRun>(runs,cell.Start,cell.Count));
                    height=Math.Max(height,cells[i].Length);
                }
                stripes.Add(new(lines.Count,height,edges,row.Header,ReferenceEquals(row,table.Rows[0])));
                for(int line=0;line<height;line++)
                {
                    List<Piece> pieces=[];
                    for(int i=0;i<cells.Length;i++)
                    {
                        if(line>=cells[i].Length||cells[i][line].Length==0)continue;
                        var parts=cells[i][line];
                        float gap=edges[i+1]-edges[i]-2*CellInset-parts.Sum(p=>p.Width);
                        float shift=table.Alignment.ElementAtOrDefault(i) switch{
                            TopicAlignment.Right=>gap,TopicAlignment.Center=>gap/2,_=>0};
                        parts[0]=parts[0] with{Offset=edges[i]+CellInset+Math.Max(0,shift)};
                        pieces.AddRange(parts);
                    }
                    lines.Add(pieces.ToArray());
                }
            }
            next=table.End;
        }
        TextUntil(runs.Length);
        bands=stripes.ToArray();
        return lines.ToArray();
    }

    static void DrawTableRow(SKCanvas canvas,TableBand row,float left,float top,float pitch,SKColor ink)
    {
        float right=left+row.Edges[^1],bottom=top+row.Height*pitch+2*CellPadding;
        using var paint=new SKPaint{IsAntialias=true,Color=ink.WithAlpha(22)};
        if(row.Header)canvas.DrawRect(new SKRect(left,top,right,bottom),paint);
        paint.Color=ink.WithAlpha(80);paint.StrokeWidth=1;
        if(row.First)canvas.DrawLine(left,top,right,top,paint);
        foreach(float edge in row.Edges)canvas.DrawLine(left+edge,top,left+edge,bottom,paint);
        canvas.DrawLine(left,bottom,right,bottom,paint);
    }
}
