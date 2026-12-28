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
        Check(left.Nav.Children.OfType<Button>().All(button=>button.Content is System.Windows.Shapes.Path)&&
            Descendants<ContentControl>(left.Listing).Any(cell=>cell.Content is System.Windows.Shapes.Path),
            "file panel buttons and file rows use smooth vector icons");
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
        async Task FocusName(ManagerPanel panel,string name)
        {
            manager.Activate(panel);
            panel.Listing.SelectedItem=panel.Listing.Items.Cast<FileRow>().Single(r=>r.Name==name);
            panel.FocusListing();await Layout();
        }
        async Task CheckMarks(string theme)
        {
            DataGridRow Row(string name)=>Descendants<DataGridRow>(left.Listing).Single(r=>r.Item is FileRow f&&f.Name==name);
            await FocusName(left,"App.xaml");
            Press(Key.Space);await Layout();
            Press(Key.Space);await Layout();
            var firstMark=Row("App.xaml");var secondMark=Row("Init.sql");
            var cursor=Row("MainWindow.xaml");
            Check(cursor.IsKeyboardFocusWithin&&firstMark.Background.ToString()!=cursor.Background.ToString()&&
                firstMark.Background==secondMark.Background,"marks and ordinary selection use distinct fills · "+theme);
            Press(Key.Up);await Layout();
            Check(Math.Abs(secondMark.ActualHeight-left.Listing.RowHeight)<.5&&
                Descendants<ScrollViewer>(left.Listing).First().ScrollableWidth<1,
                "focus outline leaves row height and column widths intact · "+theme);
            Check(secondMark.IsKeyboardFocusWithin&&secondMark.BorderBrush==Paint("Brand")&&
                firstMark.BorderBrush!=secondMark.BorderBrush&&firstMark.Background==secondMark.Background,
                "focus outline on second marked file · "+theme);
            await Capture(w,"file-marks-"+theme);
            Press(Key.Up);await Layout();
            Check(firstMark.IsKeyboardFocusWithin&&firstMark.BorderBrush==Paint("Brand")&&
                secondMark.BorderBrush!=firstMark.BorderBrush&&left.Selection.Length==2,
                "outline follows cursor without clearing adjacent marks · "+theme);
            Press(Key.Escape);await Layout();
        }
        await CheckMarks("light");
        manager.ApplyOptions(manager.Options with{Mode=1});
        await Layout();await CheckMarks("compact");
        manager.ApplyOptions(manager.Options with{Mode=0});await Layout();
        await FocusName(left,"Core");
        Press(Key.Space);await Layout();
        Check(left.Selection is [{Name:"Core",Directory:true}]&&Focused(left,"Documentation"),"space marks a directory and advances");
        await FocusName(left,"Init.sql");Press(Key.Space);await Layout();
        Check(left.Selection.Length==2&&left.Selection.Any(f=>f.Name=="Init.sql"),"file and folder marks survive cursor movement");
        await Capture(w,"files-manager");
        manager.ShowProgress(new FileProgress(73,200,"Архив заказов.zip",TimeSpan.FromSeconds(31),23,100,2,4));
        await Layout();
        var meters=Descendants<ProgressBar>(manager).Where(b=>b.IsVisible&&!b.IsIndeterminate).ToArray();
        Check(meters.Length==2&&Math.Abs(meters[0].Value-23)<.01&&Math.Abs(meters[1].Value-36.5)<.01&&
              Descendants<TextBlock>(manager).Any(t=>t.Text.Contains("Архив заказов.zip"))&&
              Descendants<TextBlock>(manager).Any(t=>t.Text.Contains("осталось 31 с")),"separate current-file and overall progress with filename and ETA");
        await Capture(w,"manager-progress");
        manager.HideProgress();await Layout();
        await FocusName(left,"Core");Press(Key.Space);await Layout();
        Check(left.Selection is [{Name:"Init.sql"}],"space toggles one mark off");
        await FocusName(left,"MainWindow.xaml.cs");Press(Key.Space);await Layout();
        Check(manager.Pair() is {} pair&&pair.Left.Name=="Init.sql"&&pair.Right.Name=="MainWindow.xaml.cs","compare two marks on one side");
        Press(Key.Escape);await Layout();
        await FocusName(left,"Init.sql");await FocusName(right,"Версии.md");
        Check(manager.Pair() is {} across&&across.Left.Name=="Init.sql"&&across.Right.Name=="Версии.md","one file on each side");
        var selected=manager.Pair()!.Value;
        var compare=manager.ComparisonViewer(new FileComparison(selected.Left.Address,selected.Right.Address),selected.Left,selected.Right,cancel);
        var comparisonWindow=Dialog(w,"Сравнение",950,480);
        comparisonWindow.Content=compare;comparisonWindow.Show();
        await WaitForRepo(()=>compare.Comparison is {Added:1,Deleted:1},"standard diff viewer compares unrelated disk files",cancel);
        await Capture(comparisonWindow,"manager-compare");comparisonWindow.Close();await Layout();
        var options=Dialog(w,"Вид списка и цвета",545,580);options.Content=manager.ViewOptions(options);
        options.Show();await Layout();await Capture(options,"manager-view");options.Close();
        var settings=manager.Options;
        manager.ApplyOptions(settings with{Mode=2,Colors=false});await Layout();
        Check(left.Listing.Columns.Skip(1).All(c=>c.Visibility==Visibility.Collapsed)&&manager.Tone("A.SQL")==-1&&
            FileListOptions.Load().Mode==2,"name-only view and disabled colors persist");
        manager.ApplyOptions(settings with{Mode=1,Masks=["*.demo;README.md",..settings.Masks.Skip(1)]});
        Check(manager.Tone("a.DEMO")==0&&manager.Tone("readme.md")==0&&right.Listing.RowHeight==22,"custom masks, first match and compact mode");
        manager.ApplyOptions(settings);await Layout();
        manager.Activate(left);left.FocusListing();await Layout();
        var many=Directory.CreateDirectory(Path.Combine(root,"Many")).FullName;
        for(int i=0;i<120;i++)Directory.CreateDirectory(Path.Combine(many,"Row"+i.ToString("000")));
        await left.Navigate(FileLocation.Local(Path.Combine(many,"Row119")));await Layout();
        Press(Key.Back);await WaitForRepo(()=>!left.Loading,"up into long listing",cancel);await Layout();
        Check(Focused(left,"Row119"),"virtualized entry scrolled into view and focused");
        Press(Key.Up);await Layout();Check(Focused(left,"Row118"),"keyboard navigation continues in long listing");
        foreach(var i in Enumerable.Range(1,80))File.WriteAllText(Path.Combine(many,"Example"+i.ToString("000")+".pas"),"test");
        await left.Reload();await Layout();
        manager.ApplyOptions(settings with{Mode=3});await Layout();
        Check(left.IsBrief&&left.Current?.Name=="Row118"&&left.Brief.IsKeyboardFocusWithin,"brief view retains selection and focus");
        ListBoxItem Cell(int i)=>(ListBoxItem)left.Brief.ItemContainerGenerator.ContainerFromIndex(i);
        var start=Cell(0).TranslatePoint(new Point(),left.Brief);
        var firstBelow=Cell(1).TranslatePoint(new Point(),left.Brief);
        var end=Cell(200).TranslatePoint(new Point(),left.Brief);
        Check(firstBelow.Y>start.Y&&Math.Abs(firstBelow.X-start.X)<1&&end.X>start.X+400,"brief list flows down then across");
        Check(((FileRow)Cell(1).Content).BriefName=="[Row000]"&&((FileRow)Cell(121).Content).BriefName=="Example001"&&
            ((FileRow)Cell(121).Content).Extension=="pas","bracketed folders and separate extensions");
        Press(Key.Space);await Layout();
        Check(left.Selection is [{Name:"Row118"}]&&left.Current?.Name=="Row119","mark and advance in brief view");
        Press(Key.Right);await Layout();
        Check(left.Brief.SelectedIndex>120&&left.Brief.IsKeyboardFocusWithin,"right arrow moves to next column");
        await Capture(w,"manager-brief");
        Press(Key.Left);await Layout();
        Check(left.Current?.Name=="Row119","left arrow restores column and row");
        manager.ApplyOptions(settings);await Layout();
        await left.Navigate(FileLocation.Local(folder));await Layout();
        Check(w.FileManagerPreview(Path.Combine(folder,"Init.sql")) is DockPanel,"shared project viewer");
        var binaryPath=Path.Combine(root,"Test.bin");
        var binary=Enumerable.Range(0,4113).Select(i=>(byte)(i%256)).ToArray();
        File.WriteAllBytes(binaryPath,binary);
        var viewer=Dialog(w,"Просмотр",930,500);
        viewer.Content=w.FileManagerPreview(binaryPath);viewer.Show();
        await WaitForRepo(()=>Descendants<HexPreview>(viewer).FirstOrDefault()?.Page!=null,"F3 binary fallback loaded",cancel);
        var hex=Descendants<HexPreview>(viewer).Single();
        Check(hex.Page!.Text.Contains("00 01 02 03")&&hex.Page.Text.Contains("@ABCDEFGHIJKLMNO")&&hex.Page.End==4096,"hex and ASCII, first page only");
        await Capture(viewer,"manager-binary");
        await hex.LoadPage(hex.Page.End);
        Check(hex.Page.Start==4096&&hex.Page.End==binary.Length&&hex.Page.Text.Contains("00001010")&&
            HexPage.ParseOffset("0x1000",out var offset)&&offset==4096,"jump to final partial row");
        viewer.Close();await Layout();
        Check(File.ReadAllBytes(binaryPath).SequenceEqual(binary),"binary preview does not edit content");
        var first=(PageState)manager.DataContext;
        Check(first.Kind==Kind.FileManager&&first.Body.Contains("Source"),"local panel locations stored");
        w.FilesButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));await Layout();
        var other=(FileManagerView)w.Dock.ActiveContent;
        Check(other!=manager&&other.Left.TabCount==1&&((PageState)other.DataContext).Id!=first.Id,"multiple file manager documents");
        w.Open(first);await Layout();
        await WaitForRepo(()=>!left.Loading&&!right.Loading,"return to manager document",cancel);
        Check(left.Folder.Path==folder&&right.Folder.Path==target,"document kept both paths");
        w.Width=w.MinWidth;w.Pref.Dark=true;w.ApplyTheme();await Layout();
        await CheckMarks("dark");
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
