using AvalonDock.Layout;
using System.Windows.Automation;

namespace VibeCoder;

public partial class MainWindow
{
    LayoutDocumentPane? maximizedDocumentPane;
    ILayoutElement? maximizedParent;
    ILayoutPanelElement[] maximizedRoots=[];
    int maximizedIndex;
    LayoutPanel? watchedDocumentPanel;
    bool documentButtonsPending;

    void WatchDocumentPaneLayout()
    {
        var current=Dock.Layout.RootPanel;
        if(watchedDocumentPanel==current)return;
        if(watchedDocumentPanel!=null)watchedDocumentPanel.ChildrenTreeChanged-=DocumentPaneLayoutChanged;
        watchedDocumentPanel=current;
        if(watchedDocumentPanel!=null)watchedDocumentPanel.ChildrenTreeChanged+=DocumentPaneLayoutChanged;
        QueueDocumentPaneButtons();
    }

    void DocumentPaneLayoutChanged(object? sender,ChildrenTreeChangedEventArgs e)=>QueueDocumentPaneButtons();

    void DocumentPaneButtonLoaded(object sender,RoutedEventArgs e)=>QueueDocumentPaneButtons();

    void QueueDocumentPaneButtons()
    {
        if(documentButtonsPending)return;
        documentButtonsPending=true;
        Dispatcher.InvokeAsync(()=>{
            documentButtonsPending=false;
            if(!stopping)UpdateDocumentPaneButtons();
        },System.Windows.Threading.DispatcherPriority.Background);
    }

    void ToggleDocumentPaneMaximize(object sender,RoutedEventArgs e)
    {
        if(sender is not Button{Tag:LayoutDocumentPane target})return;
        if(maximizedDocumentPane!=null)RestoreDocumentPane();
        else MaximizeDocumentPane(target);
        UpdateDocumentPaneButtons();
    }

    static System.Windows.Shapes.Path DocumentPaneIcon(bool restore)
    {
        var icon=new System.Windows.Shapes.Path
        {
            Data=Geometry.Parse(restore?
                "M9 3 V9 H3 M21 9 H15 V3 M15 21 V15 H21 M3 15 H9 V21":
                "M3 9 V3 H9 M15 3 H21 V9 M21 15 V21 H15 M9 21 H3 V15"),
            Width=15,Height=15,Stretch=Stretch.Uniform,StrokeThickness=1.45,
            StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,StrokeLineJoin=PenLineJoin.Round,
            SnapsToDevicePixels=false
        };
        icon.SetResourceReference(System.Windows.Shapes.Path.StrokeProperty,"Muted");
        return icon;
    }

    void MaximizeDocumentPane(LayoutDocumentPane target)
    {
        if(maximizedDocumentPane!=null||target.Parent is not LayoutDocumentPaneGroup&&target.Parent is not LayoutPanel)return;
        var root=Dock.Layout.RootPanel;
        if(root==null)return;
        maximizedParent=target.Parent;
        switch(maximizedParent)
        {
            case LayoutDocumentPaneGroup group:
                maximizedIndex=group.Children.IndexOf(target);group.Children.Remove(target);break;
            case LayoutPanel panel:
                maximizedIndex=panel.Children.IndexOf(target);panel.Children.Remove(target);break;
        }
        maximizedRoots=root.Children.ToArray();
        foreach(var child in maximizedRoots)root.Children.Remove(child);
        root.Children.Add(target);
        maximizedDocumentPane=target;
    }

    void RestoreDocumentPane()
    {
        if(maximizedDocumentPane is not { } target)return;
        var root=Dock?.Layout?.RootPanel;
        if(root!=null&&root.Children.Contains(target))
        {
            root.Children.Remove(target);
            foreach(var child in maximizedRoots)root.Children.Add(child);
        }
        switch(maximizedParent)
        {
            case LayoutDocumentPaneGroup group:
                group.Children.Insert(Math.Min(maximizedIndex,group.Children.Count),target);break;
            case LayoutPanel panel:
                panel.Children.Insert(Math.Min(maximizedIndex,panel.Children.Count),target);break;
        }
        maximizedDocumentPane=null;maximizedParent=null;maximizedRoots=[];
    }

    void UpdateDocumentPaneButtons()
    {
        if(Dock?.Layout==null)return;
        bool multiple=maximizedDocumentPane!=null||Dock.Layout.Descendents().OfType<LayoutDocumentPane>().Take(2).Count()>1;
        UpdateButtons(Dock);
        void UpdateButtons(DependencyObject root)
        {
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
            {
                var child=VisualTreeHelper.GetChild(root,i);
                if(child is Button{Tag:LayoutDocumentPane pane} button)
                {
                    button.Visibility=multiple?Visibility.Visible:Visibility.Collapsed;
                    button.Content=DocumentPaneIcon(pane==maximizedDocumentPane);
                    button.ToolTip=pane==maximizedDocumentPane?"Вернуть все контейнеры":"Развернуть контейнер";
                    AutomationProperties.SetName(button,button.ToolTip.ToString()!);
                }
                UpdateButtons(child);
            }
        }
    }
}
