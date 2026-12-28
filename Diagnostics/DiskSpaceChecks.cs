using System.Windows.Threading;

namespace VibeCoder;

internal static partial class SelfTest
{
    static async Task DiskSpaceChecks(MainWindow w)
    {
        const long gib=1073741824L;
        w.Switch(Directory.CreateDirectory(Path.Combine(App.DataDir,"VibeCoder")).FullName);
        w.FilesButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
        var manager=(FileManagerView)w.Dock.ActiveContent;
        var panel=manager.Left;
        Check(panel.Nav.Children.IndexOf(panel.DiskSpacePanel)==1&&ReferenceEquals(panel.DiskSpacePanel.Parent,panel.Nav),
            "free-space indicator next to the drive selector");
        panel.RenderDiskSpace(100*gib,25*gib,@"D:\");
        await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
        w.UpdateLayout();
        string tip=panel.DiskSpacePanel.ToolTip.ToString()!;
        Check(panel.DiskSpacePanel.IsVisible&&panel.DiskSpacePercent.Text=="25%"&&panel.DiskSpaceRing.Data is StreamGeometry,
            "partial free-space ring and percent");
        Check(tip.Contains("Объем диска: 100 ГБ")&&tip.Contains("Занято: 75 ГБ")&&tip.Contains("Осталось: 25 ГБ"),
            "disk capacity, used and free space in tooltip");
        Check(panel.DiskSpaceRing.ToolTip?.ToString()==tip&&panel.DiskSpacePercent.ToolTip?.ToString()==tip&&
            ((FrameworkElement)panel.DiskSpacePanel.Children[0]).ToolTip?.ToString()==tip,
            "same detailed tooltip over ring, frame and percentage");
        Check(ManagerPanel.DiskArc(1) is EllipseGeometry&&ManagerPanel.DiskArc(0).ToString()==""&&ManagerPanel.DiskArc(.25) is StreamGeometry,
            "full, empty and partial vector arcs");
        panel.RenderDiskSpace(100*gib,100*gib,@"D:\");
        Check(panel.DiskSpacePercent.Text=="100%"&&panel.DiskSpaceRing.Data is EllipseGeometry,"full disk ring");
        panel.RenderDiskSpace(100*gib,0,@"D:\");
        Check(panel.DiskSpacePercent.Text=="0%"&&panel.DiskSpaceRing.Data.ToString()=="","empty disk ring");
        panel.UpdateDiskSpace();
        Check(panel.DiskSpacePanel.IsVisible&&panel.DiskSpacePanel.ToolTip.ToString()!.Contains("Объем диска:")&&
            manager.Right.DiskSpacePanel.ToolTip.ToString()!.Contains("Объем диска:"),
            "read free space for both file panels");
        await Capture(w,"disk-space");
    }
}
