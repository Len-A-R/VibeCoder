using System.Globalization;
using System.Windows.Automation;
using System.Windows.Threading;

namespace VibeCoder;

internal partial class ManagerPanel
{
    static readonly CultureInfo Russian=CultureInfo.GetCultureInfo("ru-RU");
    readonly DispatcherTimer diskSpaceTimer=new(){Interval=TimeSpan.FromMinutes(5)};
    internal StackPanel DiskSpacePanel=null!;
    internal TextBlock DiskSpacePercent=null!;
    internal System.Windows.Shapes.Path DiskSpaceRing=null!;
    FrameworkElement[] diskSpaceTargets=[];

    void InitializeDiskSpace()
    {
        DiskSpacePercent=Text("",11.5,"Muted");DiskSpacePercent.Margin=new Thickness(5,0,0,0);
        DiskSpaceRing=new System.Windows.Shapes.Path{StrokeThickness=2,StrokeStartLineCap=PenLineCap.Round,
            StrokeEndLineCap=PenLineCap.Round,SnapsToDevicePixels=false};
        var frame=new Grid{Width=18,Height=18};
        var track=new System.Windows.Shapes.Ellipse{StrokeThickness=2};
        track.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty,"Edge");
        frame.Children.Add(track);frame.Children.Add(DiskSpaceRing);
        DiskSpacePanel=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(3,0,0,0),Visibility=Visibility.Collapsed};
        DiskSpacePanel.Children.Add(frame);DiskSpacePanel.Children.Add(DiskSpacePercent);
        diskSpaceTargets=[DiskSpacePanel,frame,track,DiskSpaceRing,DiskSpacePercent];
        Nav.Children.Insert(1,DiskSpacePanel);
        UpdateDiskSpace();
        diskSpaceTimer.Tick+=(_,_)=>UpdateDiskSpace();
        diskSpaceTimer.Start();
    }

    internal void UpdateDiskSpace()
    {
        try
        {
            if(Folder.Network){DiskSpacePanel.Visibility=Visibility.Collapsed;return;}
            string? root=Path.GetPathRoot(Folder.Path);
            if(root==null){DiskSpacePanel.Visibility=Visibility.Collapsed;return;}
            var drive=new DriveInfo(root);
            if(!drive.IsReady){DiskSpacePanel.Visibility=Visibility.Collapsed;return;}
            RenderDiskSpace(drive.TotalSize,drive.TotalFreeSpace,drive.Name);
        }
        catch(Exception ex) when(ex is IOException or ArgumentException or NotSupportedException or UnauthorizedAccessException)
        {
            DiskSpacePanel.Visibility=Visibility.Collapsed;
        }
    }

    internal void RenderDiskSpace(long total,long free,string drive)
    {
        if(total<=0){DiskSpacePanel.Visibility=Visibility.Collapsed;return;}
        free=Math.Clamp(free,0,total);
        long used=total-free;
        double fraction=(double)free/total;
        int percent=(int)Math.Round(fraction*100,MidpointRounding.AwayFromZero);
        string tone=fraction<=.1?"Error":fraction<=.25?"Warning":"Brand";
        DiskSpacePercent.Text=percent+"%";
        DiskSpacePercent.SetResourceReference(TextBlock.ForegroundProperty,tone);
        DiskSpaceRing.SetResourceReference(System.Windows.Shapes.Path.StrokeProperty,tone);
        DiskSpaceRing.Data=DiskArc(fraction);
        string tip=$"Диск {drive}\nОбъем диска: {DiskSize(total)}\nЗанято: {DiskSize(used)}\nОсталось: {DiskSize(free)}";
        foreach(var target in diskSpaceTargets)target.ToolTip=tip;
        AutomationProperties.SetName(DiskSpacePanel,$"На диске {drive} свободно {percent}%");
        DiskSpacePanel.Visibility=Visibility.Visible;
    }

    internal static Geometry DiskArc(double fraction)
    {
        if(fraction<=0)return Geometry.Empty;
        if(fraction>=1)return new EllipseGeometry(new Point(9,9),6.5,6.5);
        var geometry=new StreamGeometry();
        using(var context=geometry.Open())
        {
            double angle=-Math.PI/2+Math.PI*2*fraction;
            context.BeginFigure(new Point(9,2.5),false,false);
            context.ArcTo(new Point(9+6.5*Math.Cos(angle),9+6.5*Math.Sin(angle)),new Size(6.5,6.5),0,
                fraction>.5,SweepDirection.Clockwise,true,true);
        }
        return geometry;
    }

    internal static string DiskSize(long bytes)
    {
        string[] units=["Б","КБ","МБ","ГБ","ТБ","ПБ"];
        double value=bytes;int unit=0;
        while(value>=1024&&unit<units.Length-1){value/=1024;unit++;}
        string format=unit==0||value>=100?"N0":value>=10?"0.#":"0.##";
        return value.ToString(format,Russian)+" "+units[unit];
    }
}
