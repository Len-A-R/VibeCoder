using AvalonDock.Layout;
using AvalonDock.Controls;
using System.Windows.Threading;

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
