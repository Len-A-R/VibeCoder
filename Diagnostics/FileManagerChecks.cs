using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Threading;

namespace VibeCoder;

internal static partial class SelfTest
{
    static async Task CheckFileManager(MainWindow w,CancellationToken cancel)
    {
        async Task Layout(){await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);w.UpdateLayout();}
        string root=Directory.CreateDirectory(Path.Combine(App.DataDir,"VibeCoder")).FullName;
        string folder=Directory.CreateDirectory(Path.Combine(root,"Source")).FullName;
        string target=Directory.CreateDirectory(Path.Combine(root,"Сборки")).FullName;
        foreach(var name in new[]{"Assets","Core","Modules","Packages","UI","Tests","Services","Resources","Documentation"})
            Directory.CreateDirectory(Path.Combine(folder,name));
        foreach(var name in new[]{"Windows","Linux","Android","macOS","iOS","Логи"})
            Directory.CreateDirectory(Path.Combine(target,name));
        foreach(var name in new[]{"App.xaml","MainWindow.xaml","MainWindow.xaml.cs","VibeCoder.csproj","README.md","Init.sql"})
            File.WriteAllText(Path.Combine(folder,name),name=="Init.sql"?"select 42;":"Временный файл для проверки интерфейса.");
        File.WriteAllText(Path.Combine(target,"Версии.md"),"# История изменений");
        w.Width=1380;w.Height=820;
        w.Switch(root);await Layout();
        w.FilesButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));await Layout();
        var manager=(FileManagerView)w.Dock.ActiveContent;
        var left=manager.Left;var right=manager.Right;
        Check(w.AgentTools.Children.OfType<Button>().All(b=>b.ToolTip!=null&&!Descendants<TextBlock>(b).Any(t=>t.Text=="Codex")),"icon toolbar with hints");
        await left.Navigate(FileLocation.Local(folder));await right.Navigate(FileLocation.Local(target));await Layout();
        Check(left.Folder.Path==folder&&right.Folder.Path==target&&left.Listing.Items.Count==16,"different panels, isolated directories");
        Check(Descendants<Button>(left.Crumbs).Last().ToolTip?.ToString()==folder,"breadcrumb retains absolute path");
        left.NewTab(manager.Home);
        await WaitForRepo(()=>!left.Loading,"new panel tab ready",cancel);
        Check(left.TabCount==2&&right.TabCount==1&&left.Folder==manager.Home,"independent inner tabs");
        left.SwitchTab(0);await WaitForRepo(()=>!left.Loading,"return to first tab",cancel);
        right.NewTab(FileLocation.Local(folder));
        await WaitForRepo(()=>!right.Loading,"right tab ready",cancel);
        right.SwitchTab(0);await WaitForRepo(()=>!right.Loading,"right folder restored",cancel);
        left.ToggleFilter();left.Filter.Text="Init";
        Check(left.Listing.Items.Count==2,"name filter plus parent row");
        left.ToggleFilter();
        left.History(-1);await WaitForRepo(()=>!left.Loading&&left.Folder==manager.Home,"tab-local back",cancel);
        left.History(1);await WaitForRepo(()=>!left.Loading&&left.Folder.Path==folder,"tab-local forward",cancel);
        manager.Activate(left);w.Activate();
        bool Focused(ManagerPanel panel,string name)=>panel.Listing.SelectedItem is FileRow row&&row.Name==name&&
            ReferenceEquals(panel.Listing.CurrentItem,row)&&Keyboard.FocusedElement is DataGridCell cell&&ReferenceEquals(cell.DataContext,row)&&panel.Listing.IsKeyboardFocusWithin;
        void Press(Key key)
        {
            var target=(UIElement)Keyboard.FocusedElement;
            var input=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(w),0,key){RoutedEvent=Keyboard.PreviewKeyDownEvent};
            target.RaiseEvent(input);
            if(!input.Handled){input.RoutedEvent=Keyboard.KeyDownEvent;target.RaiseEvent(input);}
        }
        var nested=Path.Combine(folder,"Core");
        Directory.CreateDirectory(Path.Combine(nested,"Level"));
        Directory.CreateDirectory(Path.Combine(nested,"Other"));
        var core=left.Listing.Items.Cast<FileRow>().Single(r=>r.Name=="Core");
        left.Listing.SelectedItem=core;left.Listing.CurrentCell=new DataGridCellInfo(core,left.Listing.Columns[0]);
        await Layout();
        Descendants<DataGridCell>(left.Listing).First(c=>ReferenceEquals(c.DataContext,core)).Focus();
        Check(Focused(left,"Core"),"start keyboard navigation on Core");
        Press(Key.Enter);await WaitForRepo(()=>!left.Loading&&left.Folder.Path==nested,"enter opens folder",cancel);await Layout();
        Check(Focused(left,"Level"),"new directory gives focus to the first child");
        Press(Key.Down);await Layout();Check(Focused(left,"Other"),"arrow immediately selects another child");
        Press(Key.Enter);await WaitForRepo(()=>!left.Loading,"enter empty folder",cancel);await Layout();
        Check(Focused(left,".."),"empty folder focuses parent entry");
        Press(Key.Back);await WaitForRepo(()=>!left.Loading,"back to containing folder",cancel);await Layout();
        Check(Focused(left,"Other"),"backspace focuses the folder just left");
        Press(Key.Back);await WaitForRepo(()=>!left.Loading,"back to Source",cancel);await Layout();
        Check(Focused(left,"Core"),"two consecutive backspaces retain keyboard focus");
        Press(Key.Tab);await Layout();Check(manager.Active==right&&right.Listing.IsKeyboardFocusWithin,"tab focuses opposite listing");
        await left.Reload();await Layout();Check(right.Listing.IsKeyboardFocusWithin,"background reload does not steal focus");
        Press(Key.Tab);await Layout();Check(Focused(left,"Core"),"tab restores the active row");
        left.SwitchTab(1);await WaitForRepo(()=>!left.Loading,"switch tab with keyboard focus",cancel);await Layout();
        left.SwitchTab(0);await WaitForRepo(()=>!left.Loading,"restore active tab",cancel);await Layout();
        Check(Focused(left,"Core"),"panel tab restores previous focused entry");
        left.ToggleFilter();left.Filter.Text="Init";await Layout();
        Check(left.Filter.IsKeyboardFocusWithin,"filter retains input focus while typing");
        Press(Key.Enter);await Layout();Check(Focused(left,"Init.sql"),"enter in the filter returns to visible result");
        left.ToggleFilter();await Layout();
        await Capture(w,"files-manager");
        var many=Directory.CreateDirectory(Path.Combine(root,"Many")).FullName;
        for(int i=0;i<120;i++)Directory.CreateDirectory(Path.Combine(many,"Row"+i.ToString("000")));
        await left.Navigate(FileLocation.Local(Path.Combine(many,"Row119")));await Layout();
        Press(Key.Back);await WaitForRepo(()=>!left.Loading,"up into long listing",cancel);await Layout();
        Check(Focused(left,"Row119"),"virtualized entry scrolled into view and focused");
        Press(Key.Up);await Layout();Check(Focused(left,"Row118"),"keyboard navigation continues in long listing");
        await left.Navigate(FileLocation.Local(folder));await Layout();
        Check(w.FileManagerPreview(Path.Combine(folder,"Init.sql")) is DockPanel,"shared project viewer");
        var first=(PageState)manager.DataContext;
        Check(first.Kind==Kind.FileManager&&first.Body.Contains("Source"),"local panel locations stored");
        w.FilesButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));await Layout();
        var other=(FileManagerView)w.Dock.ActiveContent;
        Check(other!=manager&&other.Left.TabCount==1&&((PageState)other.DataContext).Id!=first.Id,"multiple file manager documents");
        w.Open(first);await Layout();
        await WaitForRepo(()=>!left.Loading&&!right.Loading,"return to manager document",cancel);
        Check(left.Folder.Path==folder&&right.Folder.Path==target,"document kept both paths");
        w.Width=w.MinWidth;w.Pref.Dark=true;w.ApplyTheme();await Layout();
        await Capture(w,"files-manager-dark");await Layout();
        Check(left.Listing.Columns[0].ActualWidth>left.ActualWidth*.5&&left.Listing.Columns[2].ActualWidth>=70,
            "narrow panel allocates space to name and size "+string.Join(" ",left.Listing.Columns.Select(col=>col.Header+":"+col.Visibility+":"+col.ActualWidth)));
        Check(left.ActualWidth>200&&right.ActualWidth>200&&w.FilesButton.IsVisible,"minimum window width retains panels and launcher");
        w.Switch(Directory.CreateDirectory(Path.Combine(App.DataDir,"Other")).FullName);await Layout();
        w.Switch(root);await Layout();
        await WaitForRepo(()=>w.Dock.ActiveContent is FileManagerView restored&&restored.Left.TabCount==2&&
            restored.Right.TabCount==2&&restored.Right.Folder.Path==target,"project switch restores both sets of tabs",cancel);
    }
}
