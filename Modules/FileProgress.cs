using System.Diagnostics;
using FluentFTP;

namespace VibeCoder;

internal readonly record struct FileProgress(long Completed,long Total,string Name,TimeSpan? Remaining,
    long Current=0,long CurrentTotal=0,int Index=0,int Count=0)
{
    internal double CurrentPercent=>CurrentTotal==0?0:100d*Current/CurrentTotal;
    internal bool Multiple=>Count>1&&Index>0;
    internal string FileCaption=>$"Файл {Index} из {Count}   ·   {(int)CurrentPercent} %   ·   {Name}";
    internal double Percent=>100d*Completed/Total;
    internal string Caption
    {
        get
        {
            if(Completed==Total)return "100 % · готово";
            string eta=Remaining switch{
                null=>"расчёт времени…",
                {TotalSeconds:<1}=>"< 1 с",
                {TotalHours:>=1} t=>$"{(int)t.TotalHours} ч {t.Minutes} мин",
                {TotalMinutes:>=1} t=>$"{(int)t.TotalMinutes} мин {t.Seconds} с",
                {} t=>$"{(int)Math.Ceiling(t.TotalSeconds)} с"};
            return $"{(int)Percent} % · осталось {eta}";
        }
    }
}

internal sealed class FileMeter(IProgress<FileProgress>? target,long total,int fileCount=0)
{
    readonly Stopwatch clock=Stopwatch.StartNew();
    long done,last=-100,fileUnits;
    int index;
    internal void BeginFile(string name,long units)
    {
        index++;fileUnits=units;
        Update(name,0,index==1||fileUnits>=1024*1024);
    }
    internal void Update(string name,long current=0,bool force=false)
    {
        if(target==null)return;
        long now=clock.ElapsedMilliseconds;
        if(!force&&now-last<80&&done<total)return;
        last=now;
        var completed=Math.Min(done+current,total);
        double seconds=completed==0?0:clock.Elapsed.TotalSeconds*(total-completed)/completed;
        target.Report(new(completed,total,name,completed==0?null:TimeSpan.FromSeconds(Math.Min(seconds,TimeSpan.MaxValue.TotalSeconds/2)),
            Math.Min(current,fileUnits),fileUnits,fileUnits==0?0:index,fileCount));
    }
    internal void Finish(string name,long units)
    {
        if(fileUnits>0)
        {
            Update(name,units,index==fileCount||fileUnits>=1024*1024);
            fileUnits=0;done+=units;
        }
        else {done+=units;Update(name);}
    }
    internal static long Weight(FileRow row,FileLocation target)=>row.Directory?1:
        1+Math.Max(row.Size,0)*(row.Location.Site!=null&&target.Site!=null?2:1);

    internal sealed class FtpBytes(FileMeter meter,FileRow row,long offset):IProgress<FtpProgress>
    {
        public void Report(FtpProgress value)=>meter.Update(row.Name,offset+Math.Clamp(value.TransferredBytes,0,Math.Max(0,row.Size)));
    }
}
