using AvalonDock.Controls;
using AvalonDock.Layout;
using System.Windows.Threading;

namespace VibeCoder;

internal static partial class SelfTest
{
    static async Task FrameChecks(MainWindow w)
    {
        w.Switch(Directory.CreateDirectory(Path.Combine(App.DataDir,"VibeCoder")).FullName);
        w.SelectCategory("notes",false);
        var note=w.Note("## План работы\n\n- Подготовить интерфейс\n- Проверить обе темы\n- Сохранить расположение вкладок","","План работы");
        var chat=w.Add(new PageState{Agent="Codex",Kind=Kind.Chat,Title="Интерфейс",Direct=true});
        chat.Add("Вы","Как лучше расположить окна?");
        chat.Add("Codex","Откройте заметку слева, а диалог справа.");
        var extra=w.Add(new PageState{Kind=Kind.Note,Title="Заметка"});
        bool Framed(Border frame)=>frame.IsVisible&&frame.BorderThickness==new Thickness(1)&&
            frame.BorderBrush==Paint("PaneEdge")&&frame.CornerRadius.TopLeft>0&&frame.SnapsToDevicePixels;
        async Task Layout()
        {
            await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
            w.UpdateLayout();
        }
        Button[] MaximizeButtons()=>Descendants<Button>(w.Dock).Where(button=>button.Tag is LayoutDocumentPane).ToArray();
        async Task Verify(int count)
        {
            await Layout();
            var panes=Descendants<LayoutDocumentPaneControl>(w.Dock).Where(x=>x.IsVisible).ToArray();
            Check(panes.Length==count&&panes.All(p=>p.Template.FindName("PaneFrame",p) is Border frame&&Framed(frame)&&
                frame.Child?.Clip is RectangleGeometry geometry&&geometry.RadiusX==frame.CornerRadius.TopLeft-1&&
                geometry.Rect.Size==frame.Child.RenderSize),
                $"one themed outline per document group ({count})");
            Check(Framed(w.ActivityFrame)&&(w.Pref.RailHidden?!w.SidebarBody.IsVisible:Framed(w.SidebarBody)),
                "activity bar and sidebar keep independent frames");
            Check(panes.All(p=>Descendants<TabItem>(p).Any(t=>t.IsVisible&&t.IsSelected&&
                t.Template.FindName("Tab",t) is Border b&&b.BorderThickness==new Thickness(1,1,1,0)&&
                b.BorderBrush==Paint("Edge")&&b.Background==Paint("Paper"))),"selected tab joins the document");
        }

        w.Pref.Dark=false;w.ApplyTheme();
        w.Arrange([note,chat,extra],true);
        await Verify(2);await Capture(w,"frames-light");
        var paneButtons=MaximizeButtons();
        Check(paneButtons.Length==2&&paneButtons.All(button=>button.IsVisible),"maximize buttons appear only with several document containers");
        Check(paneButtons.All(button=>button.Content is System.Windows.Shapes.Path{StrokeStartLineCap:PenLineCap.Round,
            StrokeEndLineCap:PenLineCap.Round,StrokeLineJoin:PenLineJoin.Round,SnapsToDevicePixels:false}),
            "maximize icons use smooth rounded vector strokes");
        var expand=paneButtons.Single(button=>button.Tag is LayoutDocumentPane pane&&pane.Children.Any(content=>content.ContentId==chat.Id));
        expand.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Verify(1);
        w.SaveLayout("maximized-test");await Verify(1);
        var restore=MaximizeButtons().Single(button=>button.Tag==expand.Tag);
        Check(((LayoutDocumentPane)expand.Tag).IsVisible&&restore.IsVisible&&restore.ToolTip.ToString()=="Вернуть все контейнеры"&&
            Descendants<LayoutDocumentPaneControl>(w.Dock).Single(pane=>pane.IsVisible).Model==expand.Tag,
            "selected document container fills the workspace");
        await Capture(w,"frames-maximized");
        restore.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Verify(2);
        Check(MaximizeButtons().All(button=>button.IsVisible&&((LayoutDocumentPane)button.Tag).IsVisible),"restore both document containers");
        var original=w.ActivityFrame.BorderBrush;
        w.Pref.Dark=true;w.ApplyTheme();
        await Verify(2);
        Check(w.ActivityFrame.BorderBrush!=original,"existing frame follows theme changes");
        w.Arrange([extra,chat,note],true);w.Open(note);
        await Verify(2);await Capture(w,"frames-dark");
        w.Arrange([note,chat,extra],true,true,3);
        await Verify(3);
        Check(MaximizeButtons().Length==3&&MaximizeButtons().All(button=>button.IsVisible),"all three containers offer maximize");
        await Capture(w,"frames-stacked");
        w.SelectCategory("notes");
        w.Arrange([chat],false);
        var view=(ChatPane)w.Dock.ActiveContent;
        view.ToggleSide();
        await Verify(1);
        Check(MaximizeButtons().All(button=>!button.IsVisible),"single container hides maximize button");
        Check(view.Workspace?.IsVisible==true&&view.Children.OfType<Border>().Any(line=>line.IsVisible&&
            line.Width==1&&!line.IsHitTestVisible&&line.Background==Paint("PaneEdge")),"side panel divider leaves resizing available");
        await Capture(w,"frames-side");
        view.ToggleSide();await Layout();
        Check(!view.Children.OfType<Border>().Any(line=>line.IsVisible&&line.Background==Paint("PaneEdge")),"closed side panel has no divider");
    }
}
