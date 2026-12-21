using System.Text;
using DiffPlex;

namespace VibeCoder;

// The file manager supplies two files, without requiring Git or a working tree.
// Both viewers already understand unified hunks.
public sealed record FileComparison(string Left,string Right)
{
    public string Patch(int? context,CancellationToken cancel,int codePage=0)
    {
        long offset=FirstDifference(cancel);
        if(offset<0)return "Файлы полностью совпадают.";
        string bytes=$"Файлы различаются. Первое отличие на смещении {offset:N0} байт.";
        string a,b;
        try
        {
            a=Platform.ReadTextFile(Left,codePage).Text;
            b=Platform.ReadTextFile(Right,codePage).Text;
        }
        catch(IOException e){return bytes+" "+e.Message;}
        cancel.ThrowIfCancellationRequested();
        if(a.Count(c=>c=='\n')+b.Count(c=>c=='\n')>120000)return bytes+" Слишком много строк для подробного сравнения.";
        var diff=new Differ().CreateLineDiffs(a,b,false,false);
        var changes=diff.DiffBlocks;
        if(changes.Count==0)return bytes+" Текст совпадает. Проверьте кодировку и окончания строк.";
        var patch=new StringBuilder();
        var margin=Math.Max(0,context??int.MaxValue);
        for(int i=0;i<changes.Count;)
        {
            cancel.ThrowIfCancellationRequested();
            var first=changes[i];
            int old=first.DeleteStartA-Math.Min(first.DeleteStartA,margin);
            int next=first.InsertStartB-Math.Min(first.InsertStartB,margin);
            var last=first;
            int end=i+1;
            while(end<changes.Count&&changes[end].DeleteStartA-last.DeleteStartA-last.DeleteCountA<=2L*margin)
                last=changes[end++];
            int oldEnd=last.DeleteStartA+last.DeleteCountA;
            int tail=Math.Min(margin,diff.PiecesOld.Count-oldEnd);
            oldEnd+=tail;
            int newEnd=last.InsertStartB+last.InsertCountB+tail;
            patch.Append($"@@ -{old+1},{oldEnd-old} +{next+1},{newEnd-next} @@\n");
            while(i<end)
            {
                var change=changes[i++];
                while(old<change.DeleteStartA)patch.Append(' ').Append(diff.PiecesOld[old++]).Append('\n');
                for(int n=0;n<change.DeleteCountA;n++)patch.Append('-').Append(diff.PiecesOld[old++]).Append('\n');
                for(int n=0;n<change.InsertCountB;n++)patch.Append('+').Append(diff.PiecesNew[change.InsertStartB+n]).Append('\n');
            }
            while(old<oldEnd)patch.Append(' ').Append(diff.PiecesOld[old++]).Append('\n');
        }
        return patch.ToString();
    }

    long FirstDifference(CancellationToken cancel)
    {
        using var a=File.OpenRead(Left);
        using var b=File.OpenRead(Right);
        byte[] left=new byte[65536],right=new byte[65536];
        long offset=0;
        while(true)
        {
            cancel.ThrowIfCancellationRequested();
            int x=a.ReadAtLeast(left,left.Length,false),y=b.ReadAtLeast(right,right.Length,false);
            int length=Math.Min(x,y);
            if(!left.AsSpan(0,length).SequenceEqual(right.AsSpan(0,length)))
                for(int i=0;i<length;i++)if(left[i]!=right[i])return offset+i;
            if(x!=y)return offset+length;
            if(x==0)return -1;
            offset+=x;
        }
    }
}
