using AvalonDock.Layout;
using AvalonDock.Controls;
using System.Windows.Threading;
using System.Windows.Input;
using System.Windows.Controls.Primitives;

namespace VibeCoder;

internal static partial class SelfTest
{
    static async Task TabIconChecks(MainWindow w)
    {
        var folder=Path.Combine(App.DataDir,"tabs-check");Directory.CreateDirectory(folder);
        w.Switch(folder);
        w.Pref.Dark=false;w.ApplyTheme();
        if(!w.Pref.RailHidden)w.SelectCategory(w.Pref.Category);
        PageState Create(Kind kind,string title,string agent="",string format="")=>w.Add(new PageState
        {
            Kind=kind,Title=title,Agent=agent,Direct=true,Ticket=kind==Kind.Issue?"DEMO-17":"",
            Result=kind==Kind.Result?new ResultFile(title,format):null
        });
        var note=Create(Kind.Note,"Заметка");
        var issue=Create(Kind.Issue,"Проверить фильтры");
        var pages=new List<PageState>{w.Lookup("home")!,note,issue,
            Create(Kind.Chat,"Codex","Codex"),Create(Kind.Chat,"Claude","Claude"),Create(Kind.Chat,"Kimi","Kimi"),
            Create(Kind.Result,"Снимок","", "png"),w.Lookup("git")!,w.Lookup("monitor")!,Create(Kind.Library,"Шаблоны")};
        LayoutDocument[] Tabs()=>w.Dock.Layout.Descendents().OfType<LayoutDocument>().ToArray();
        async Task Layout()
        {
            await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
            w.UpdateLayout();
        }
        w.Arrange(pages,false);
        await Layout();
        var icons=Tabs().Select(x=>x.IconSource).ToArray();
        Check(icons.Length==pages.Count&&icons.All(i=>i is {IsFrozen:true})&&icons.Distinct().Count()==pages.Count,
            "unique icons for all tab types and three agents");
        var headers=Descendants<LayoutDocumentTabItem>(w).Where(x=>x.IsVisible).ToList();
        Check(headers.Count>=3&&headers.All(h=>Descendants<Image>(h).Any(i=>i.Source==h.Model.IconSource&&i.ActualWidth>0)),
            "rendered tab headers display their icons");
        var menu=w.TabMenu();
        Check(menu.Items.Count==pages.Count&&menu.Items.OfType<MenuItem>().All(item=>item.Icon is Image img&&icons.Contains(img.Source)),
            "tab menu reuses the same icons");
        MenuChecks(w,menu,"light");
        var noteTab=Tabs().Single(x=>x.ContentId==note.Id);
        var original=noteTab.IconSource;
        note.Title="План работы";
        Check(noteTab.IconSource==original&&noteTab.ToolTip.ToString()!.Contains(note.Title),"rename retains the icon and updates tooltip");
        await Capture(w,"tab-icons-light");
        TabScrollViewer Strip()=>Descendants<TabScrollViewer>(w.Dock).Single(v=>v.IsVisible&&v.Content is DocumentPaneTabPanel);
        static RepeatButton Arrow(TabScrollViewer strip,string name)=>(RepeatButton)strip.Template.FindName(name,strip);
        static void Click(RepeatButton b)=>b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        static void Wheel(UIElement source,int delta)
        {
            var args=new MouseWheelEventArgs(Mouse.PrimaryDevice,0,delta){RoutedEvent=Mouse.PreviewMouseWheelEvent};
            source.RaiseEvent(args);
            Check(args.Handled,"wheel handled by tab headers");
        }
        var strip=Strip();
        var previous=Arrow(strip,"PreviousTab");
        var next=Arrow(strip,"NextTab");
        Check(strip.ScrollableWidth>0&&previous.IsVisible&&!previous.IsEnabled&&next.IsVisible&&next.IsEnabled,
            "overflow enables forward scrolling at the start");
        double originalWidth=w.Width;
        w.Width+=strip.ExtentWidth-strip.ActualWidth+8;
        await Layout();
        Check(!previous.IsVisible&&!next.IsVisible&&strip.ScrollableWidth<1,
            "arrows disappear as soon as the full strip fits without them");
        w.Width=originalWidth;await Layout();
        Check(previous.IsVisible&&next.IsVisible,"arrows return after narrowing the window");
        var order=Tabs();
        Click(next);await Layout();
        Check(strip.HorizontalOffset>5&&previous.IsEnabled&&w.CurrentPage==pages[0],"right arrow scrolls without activating a document");
        Wheel(headers[1],120);await Layout();
        Check(strip.HorizontalOffset<1&&!previous.IsEnabled,"wheel on a tab scrolls back to start");
        Wheel(headers[1],-120);await Layout();
        Check(strip.HorizontalOffset>5&&w.CurrentPage==pages[0],"wheel scrolls toward later tabs without selection");
        Click(previous);await Layout();
        Check(strip.HorizontalOffset<1,"left arrow returns to the start");
        w.Open(pages[^1]);await Layout();
        Check(strip.HorizontalOffset>0&&Math.Abs(strip.HorizontalOffset-strip.ScrollableWidth)<1&&!next.IsEnabled&&
            Tabs().SequenceEqual(order),"activating last document reveals it without changing tab order");
        await Capture(w,"tab-scroll-end");
        w.Open(pages[0]);await Layout();
        Check(strip.HorizontalOffset<1,"activating first document reveals it");
        var samples=Enumerable.Range(1,8).Select(i=>Create(Kind.Note,"Пример длинной вкладки "+i)).ToList();
        w.Arrange(samples,true);await Layout();
        var strips=Descendants<TabScrollViewer>(w.Dock).Where(s=>s.Content is DocumentPaneTabPanel&&s.IsVisible).ToArray();
        var longer=strips.Single(s=>s.ScrollableWidth>0);
        var shorter=strips.Single(s=>s!=longer);
        Check(!Arrow(shorter,"PreviousTab").IsVisible&&!Arrow(shorter,"NextTab").IsVisible,"no arrows when all pane tabs fit");
        Click(Arrow(longer,"NextTab"));await Layout();
        Check(longer.HorizontalOffset>0&&shorter.HorizontalOffset==0,"split panes scroll independently");
        await Capture(w,"tab-scroll-split");
        w.Arrange(pages,false);await Layout();
        w.SaveLayout("icons");
        w.Arrange([note],false);
        w.Pref.Dark=true;w.ApplyTheme();
        Check(w.Restore("icons"),"restore saved icon layout");
        await Layout();
        Check(Tabs().Length==pages.Count&&Tabs().All(x=>x.IconSource!=null)&&Tabs().Single(x=>x.ContentId==note.Id).IconSource!=original,
            "all icons restored in dark theme");
        await Capture(w,"tab-icons-dark");
        MenuChecks(w,w.TabMenu(),"dark");
        var results=new[]{"html","pdf","javascript","chart","mermaid","mp3","mp4","markdown","png","other"}
            .Select(f=>Create(Kind.Result,f,"",f)).ToList();
        w.Arrange([w.Lookup("home")!,..results],false);
        await Layout();
        Check(Tabs().Select(x=>x.IconSource).Distinct().Count()==results.Count+1,"distinct result-type icons");
        await Capture(w,"tab-icons-results");
    }
}
