using System.Text;

namespace VibeCoder;

internal enum MergeChoice { Pending, Ours, Theirs, Both, Manual }

internal sealed class MergeBlock(string ours,string theirs,int start,int length,int leftLine,int rightLine)
{
    internal string Ours=>ours;
    internal string Theirs=>theirs;
    internal int Start=start,Length=length;
    internal int End=>Start+Length;
    internal int LeftLine=>leftLine;
    internal int RightLine=>rightLine;
    internal MergeChoice Choice;
    internal static int Rows(string text)=>text.Count(c=>c=='\n')+(text.Length>0&&!text.EndsWith('\n')?1:0);
}

internal sealed class MergeDocument
{
    internal string Left {get;}
    internal string Right {get;}
    internal bool LeftDeleted {get;}
    internal bool RightDeleted {get;}
    internal List<MergeBlock> Blocks {get;}=[];
    internal string Result {get;private set;}
    internal bool Dirty {get;private set;}
    internal bool WholeFile {get;}
    internal bool Delete=>WholeFile&&(LeftDeleted&&Blocks[0].Choice==MergeChoice.Ours||RightDeleted&&Blocks[0].Choice==MergeChoice.Theirs);
    internal int Pending=>Blocks.Count(b=>b.Choice==MergeChoice.Pending);
    readonly Encoding encoding;
    readonly bool bom;
    readonly int markerSize;
    readonly string newline;
    readonly List<string> endings=[];

    static string Editor(string text)=>text.ReplaceLineEndings("\r\n");
    static bool Marker(string line,char kind,int count)
    {
        if(line.Length<count||line[0]!=kind)return false;
        int n=0;
        while(n<line.Length&&line[n]==kind)n++;
        return n==count&&(n==line.Length||line[n]==' '||line[n]=='\t');
    }

    internal MergeDocument(string? left,string? right,string working,int size,Encoding encoding,bool bom)
    {
        this.encoding=encoding;this.bom=bom;markerSize=size;
        LeftDeleted=left==null;RightDeleted=right==null;
        Left=Editor(left??"");Right=Editor(right??"");
        newline=working.Contains("\r\n")?"\r\n":"\n";
        var buffer=new StringBuilder();
        void Append(string raw)
        {
            for(int i=0;i<raw.Length;i++)
                if(raw[i]=='\n')endings.Add(i>0&&raw[i-1]=='\r'?"\r\n":"\n");
            buffer.Append(Editor(raw));
        }
        // The working copy is authoritative for already merged lines and manual edits.
        int pos=0,common=0,ours=-1,baseAt=-1,split=-1,theirs=-1,leftPos=0,rightPos=0,preceding=0;
        while(pos<working.Length&&!LeftDeleted&&!RightDeleted)
        {
            int start=pos;
            int lf=working.IndexOf('\n',pos);
            pos=lf<0?working.Length:lf+1;
            var line=working[start..(lf<0?working.Length:lf)].TrimEnd('\r');
            if(Marker(line,'<',size))
            {
                if(ours>=0)throw InvalidMarkers();
                int previous=buffer.Length;
                Append(working[common..start]);
                preceding=buffer.Length-previous;
                ours=pos;
            }
            else if(Marker(line,'>',size))
            {
                if(theirs<0)throw InvalidMarkers();
                var a=Editor(working[ours..(baseAt<0?split:baseAt)]).TrimStart('\uFEFF');
                var b=Editor(working[theirs..start]).TrimStart('\uFEFF');
                // Git inserts a newline before the separator even if the original lacked one.
                if(pos==working.Length)
                {
                    if(!Left.EndsWith('\n')&&a.EndsWith("\r\n"))a=a[..^2];
                    if(!Right.EndsWith('\n')&&b.EndsWith("\r\n"))b=b[..^2];
                }
                int leftLine=Locate(Left,a,ref leftPos);
                int rightLine=Locate(Right,b,ref rightPos);
                Blocks.Add(new(a,b,buffer.Length,a.Length,leftLine,rightLine));
                Append(a.ReplaceLineEndings(newline));
                common=pos;ours=baseAt=split=theirs=-1;
            }
            else if(ours>=0&&Marker(line,'|',size))
            {
                if(baseAt>=0||split>=0)throw InvalidMarkers();
                baseAt=start;
            }
            else if(ours>=0&&Marker(line,'=',size))
            {
                if(split>=0)throw InvalidMarkers();
                split=start;theirs=pos;
            }
            int Locate(string source,string part,ref int cursor)
            {
                int guess=Math.Min(source.Length,cursor+preceding);
                int index=part==""?guess:source.IndexOf(part,cursor,StringComparison.Ordinal);
                if(index<0)index=guess;
                else if(index<guess&&part.Length>0)
                {
                    int next=source.IndexOf(part,guess,StringComparison.Ordinal);
                    if(next>=0&&next-guess<guess-index)index=next;
                }
                cursor=Math.Min(source.Length,index+part.Length);
                return source.AsSpan(0,index).Count('\n');
            }
        }
        if(ours>=0)throw InvalidMarkers();
        Append(working[common..]);
        Result=buffer.ToString();
        if(Blocks.Count==0)
        {
            WholeFile=true;
            Blocks.Add(new(Left,Right,0,Result.Length,0,0));
        }
    }

    static IOException InvalidMarkers()=>new("Маркеры конфликта неполные или вложенные. Проверьте рабочий файл во внешнем редакторе.");

    internal void Choose(int index,MergeChoice choice)
    {
        var block=Blocks[index];
        string both=block.Ours;
        if(both!=""&&!both.EndsWith('\n')&&block.Theirs!="")both+="\r\n";
        var text=choice switch
        {
            MergeChoice.Ours=>block.Ours,
            MergeChoice.Theirs=>block.Theirs,
            MergeChoice.Both when !LeftDeleted&&!RightDeleted=>both+block.Theirs,
            MergeChoice.Manual=>Result.Substring(block.Start,block.Length),
            _=>throw new ArgumentException("Выберите вариант разрешения конфликта.")
        };
        if(choice!=MergeChoice.Manual)Replace(block.Start,block.Length,text,index);
        block.Choice=choice;Dirty=true;
    }

    internal void Edit(int offset,int removed,string inserted,int current)
    {
        int end=offset+removed;
        var active=Blocks[current];
        int target=offset>=active.Start&&end<=active.End?current:
            Blocks.FindIndex(b=>offset>=b.Start&&end<=b.End&&(removed!=0||offset<b.End));
        if(target<0&&Blocks.Any(b=>offset<b.End&&end>b.Start))
            throw new InvalidOperationException("Правьте соседние блоки по отдельности, чтобы сохранить их границы.");
        Replace(offset,removed,inserted,target);
        if(target>=0)Blocks[target].Choice=MergeChoice.Pending;
        Dirty=true;
    }

    void Replace(int offset,int removed,string inserted,int target)
    {
        var start=Result.AsSpan(0,offset).Count('\n');
        int oldRows=Result.AsSpan(offset,removed).Count('\n');
        int newRows=inserted.Count(c=>c=='\n');
        endings.RemoveRange(start,oldRows);
        endings.InsertRange(start,Enumerable.Repeat(newline,newRows));
        Result=Result.Remove(offset,removed).Insert(offset,inserted);
        int delta=inserted.Length-removed;
        for(int i=0;i<Blocks.Count;i++)
        {
            if(i==target)Blocks[i].Length+=delta;
            else if(target>=0?i>target:Blocks[i].Start>=offset+removed)Blocks[i].Start+=delta;
        }
    }

    internal byte[]? Encode()
    {
        if(Pending!=0)throw new IOException("Остались нерешённые конфликты.");
        if(Delete)return null;
        var lines=Result.Split('\n');
        var result=new StringBuilder(Result.Length);
        for(int i=0;i<lines.Length;i++)
        {
            var line=lines[i].TrimEnd('\r');
            if(Marker(line,'<',markerSize)||Marker(line,'>',markerSize)||Marker(line,'|',markerSize))
                throw new IOException("В результате остались маркеры конфликта. Проверьте строку "+(i+1)+".");
            result.Append(line);
            if(i<endings.Count)result.Append(endings[i]);
        }
        var bytes=encoding.GetBytes(result.ToString());
        return bom?[..Encoding.UTF8.Preamble,..bytes]:bytes;
    }
}
