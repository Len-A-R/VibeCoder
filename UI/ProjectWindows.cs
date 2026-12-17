using System.Windows.Input;

namespace VibeCoder;

public partial class MainWindow
{
    internal void ShowProjectWindow()
    {
        if(stopping)return;
        if(!IsVisible)Show();
        if(WindowState==WindowState.Minimized)WindowState=WindowState.Normal;
        if(!testing)Activate();
    }

    void FinishWindow(bool last)
    {
        boardJobs.Dispose();
        if(last)link?.Dispose();
        session.Windows.Remove(this);
        if(last)
        {
            session.AgentsLifetime.Cancel();
            foreach(var view in session.SideViews.Values.OfType<IDisposable>())view.Dispose();
            session.SideViews.Clear();
            Db.Dispose();
            return;
        }
        var main=session.Main;
        main.ownedProjects.UnionWith(ownedProjects);
        if(Application.Current.MainWindow==this)
        {
            TrayIcon?.Dispose();TrayIcon=null;
            Application.Current.MainWindow=main;
            main.InitializeTray();
        }
        if(!main.HasProject&&main.WindowProjects.FirstOrDefault() is {} available)main.Switch(available);
        else main.RenderProjects();
        main.Flush();
        if(!main.IsVisible)main.ShowProjectWindow();
    }

    internal void ExitSession()
    {
        if(Conversations.Any(d=>d.Busy)&&!ConfirmAgentShutdown())return;
        foreach(var window in session.Windows.Skip(1).ToArray())
        {
            window.Close();
            if(!window.stopping)return;
        }
        exitConfirmed=true;
        Close();
        exitConfirmed=false;
    }
    bool exitConfirmed;
    bool ConfirmAgentShutdown()=>MessageBox.Show(this,"Остановить работающих агентов и выйти?","VibeCoder",
        MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes;
    internal IEnumerable<MainWindow> ProjectWindows=>session.Windows;

    // Release the old workspace before restoring it in another window. Only one
    // window ever owns a particular project, including its floating documents.
    void ReleaseProject(string path,bool close)
    {
        var before=WindowProjects.ToList();
        int index=before.FindIndex(p=>SameFolder(p,path));
        if(index<0)return;
        bool current=SameFolder(Pref.Folder,path);
        if(current)SaveProject();
        ownedProjects.Remove(path);
        if(close)
        {
            link?.Forget(path);
            Pref.OpenProjects.RemoveAll(p=>SameFolder(p,path));
            Pref.PinnedProjects.RemoveAll(p=>SameFolder(p,path));
        }
        if(current)
        {
            before.RemoveAt(index);
            Pref.Folder=before.Count==0?"":before[Math.Min(index,before.Count-1)];
            LoadProject();
        }
        else RenderProjects();
    }

    internal MainWindow DetachProject(string path,Point? drop=null)
    {
        if(!ownedProjects.Contains(path)||!Directory.Exists(path)){Info("Папка недоступна: "+path);return this;}
        var child=new MainWindow(path,testing,session)
        {
            Width=Math.Clamp(RestoreBounds.Width,MinWidth,1320),
            Height=Math.Clamp(RestoreBounds.Height,MinHeight,840),
            WindowStartupLocation=WindowStartupLocation.Manual,
            Left=testing?-12000:RestoreBounds.Left+36,Top=testing?-12000:RestoreBounds.Top+36,
            ShowInTaskbar=!testing
        };
        try
        {
            ReleaseProject(path,false);
            child.ownedProjects.Add(path);
            child.Show();
            if(!testing)
            {
                var screen=drop??PointToScreen(new Point(295,66));
                var bounds=System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point((int)screen.X,(int)screen.Y)).WorkingArea;
                var scale=PresentationSource.FromVisual(child).CompositionTarget.TransformFromDevice;
                var pt=scale.Transform(screen);
                var first=scale.Transform(new Point(bounds.Left,bounds.Top));
                var end=scale.Transform(new Point(bounds.Right,bounds.Bottom));
                child.Left=Math.Clamp(pt.X-260,first.X,Math.Max(first.X,end.X-child.Width));
                child.Top=Math.Clamp(pt.Y-28,first.Y,Math.Max(first.Y,end.Y-child.Height));
                child.FitToMonitor();
            }
            Flush();
            return child;
        }
        catch(Exception ex)
        {
            child.ownedProjects.Clear();
            child.Pref.Folder="";
            child.Close();
            ownedProjects.Add(path);
            if(!HasProject)Switch(path);else RenderProjects();
            Info("Не удалось отделить проект. "+ex.Message.Short());
            return this;
        }
    }

    internal void TransferProject(string path,MainWindow destination)
    {
        if(destination==this||destination.session!=session||!ownedProjects.Contains(path)||!Directory.Exists(path))return;
        ReleaseProject(path,false);
        destination.Switch(path);
        destination.ShowProjectWindow();
        if(!HasProject&&this!=session.Main)Close();
    }

    const string ProjectFormat="VibeCoder.ProjectTab";
    sealed class ProjectDrag
    {
        internal MainWindow? Destination;
        internal string? Neighbor;
        internal bool After;
    }
    void EnableProjectDrop(FrameworkElement area,string? neighbor=null)
    {
        area.AllowDrop=true;
        area.DragOver+=(_,e)=>{
            if(session.Drag==null||!e.Data.GetDataPresent(ProjectFormat))return;
            e.Effects=DragDropEffects.Move;e.Handled=true;
            if(area is Border border)border.BorderBrush=Paint("Brand");
        };
        area.DragLeave+=(_,_)=>{
            if(area is Border border&&neighbor!=null)RestoreTabBorder(border,neighbor);
        };
        area.Drop+=(_,e)=>{
            if(session.Drag is not {} drag||!e.Data.GetDataPresent(ProjectFormat))return;
            e.Handled=true;e.Effects=DragDropEffects.Move;
            drag.Destination=this;
            drag.Neighbor=neighbor;
            drag.After=e.GetPosition(area).X>area.ActualWidth/2;
        };
    }

    void DragProject(Border tab,string path)
    {
        if(session.Drag!=null)return;
        var drag=new ProjectDrag();
        session.Drag=drag;
        bool cancelled=false;
        void Query(object sender,QueryContinueDragEventArgs e){if(e.EscapePressed)cancelled=true;}
        tab.QueryContinueDrag+=Query;
        DragDropEffects result;
        try{result=DragDrop.DoDragDrop(tab,new DataObject(ProjectFormat,"project"),DragDropEffects.Move);}
        finally
        {
            tab.QueryContinueDrag-=Query;session.Drag=null;
            RestoreTabBorder(tab,path);
        }
        if(cancelled||stopping)return;
        if(result==DragDropEffects.Move&&drag.Destination is {} target)
        {
            if(target!=this)TransferProject(path,target);
            if(drag.Neighbor!=null)target.MoveProject(path,drag.Neighbor,drag.After);
            return;
        }
        var mouse=System.Windows.Forms.Cursor.Position;
        var screen=new Point(mouse.X,mouse.Y);
        // Dragging down into the workspace also works on a maximized single-monitor window.
        if(result==DragDropEffects.None&&session.Windows.All(w=>!w.IsVisible||
            !new Rect(w.RenderSize).Contains(w.PointFromScreen(screen))||
            w==this&&w.PointFromScreen(screen).Y>WindowBar.ActualHeight+28))DetachProject(path,screen);
    }
}
