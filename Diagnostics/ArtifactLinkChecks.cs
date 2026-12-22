using VibeCoder.Runtime;
using System.Windows.Automation;
using System.Windows.Documents;
using System.Windows.Threading;

namespace VibeCoder;

internal static partial class SelfTest
{
    static async Task ArtifactLinkChecks(MainWindow w,CancellationToken cancel)
    {
        async Task Layout(){await w.Dispatcher.InvokeAsync(w.UpdateLayout,DispatcherPriority.ApplicationIdle);}
        var root=Directory.CreateDirectory(Path.Combine(App.DataDir,"Проект")).FullName;
        var folder=Directory.CreateDirectory(Path.Combine(root,".agent-work","OKP-16110","params-panel-mockup-20261222-212015")).FullName;
        string[] names=["1-goz.png","2-calc.png","3-dates.png"];
        await Capture(w,"artifact-preview");
        foreach(var name in names)File.Copy(Path.Combine(Out,"artifact-preview.png"),Path.Combine(folder,name));
        File.WriteAllText(Path.Combine(root,names[0]),"unrelated");
        var text=$"""
            Файлы лежат в `{folder}\`:

            | Файл | Состояние |
            | --- | --- |
            | `1-goz.png` | Настройка варианта |
            | `2-calc.png` | Рассчитанный вариант |
            | `3-dates.png` | Настройка по датам |
            """;
        w.Switch(root);w.Width=1550;w.Pref.Dark=true;w.ApplyTheme();
        var chat=w.Add(new PageState{Agent="Claude",Kind=Kind.Chat,Direct=true,SideFraction=.58,Title="Макеты",Folder=root});
        chat.Add("Claude",text);w.Arrange([chat],false);await Layout();
        var pane=(ChatPane)w.Dock.ActiveContent;
        var doc=Descendants<MarkdownView>(pane).Single(v=>v.Document.Blocks.OfType<Table>().Any()).Document;
        var directory=doc.Blocks.OfType<Paragraph>().SelectMany(p=>p.Inlines).OfType<Hyperlink>().Single();
        var links=doc.Blocks.OfType<Table>().Single().RowGroups.SelectMany(g=>g.Rows).SelectMany(r=>r.Cells)
            .SelectMany(c=>c.Blocks.OfType<Paragraph>()).SelectMany(p=>p.Inlines).OfType<Hyperlink>().ToArray();
        Check(directory.Tag is SourceLink {IsFolder:true}&&links.Length==3,"folder and all three PNG names in the Markdown table are links");
        directory.RaiseEvent(new RoutedEventArgs(Hyperlink.ClickEvent));
        bool Showing(string path)=>pane.Workspace?.Current?.RelativeFile==Path.GetRelativePath(root,path);
        await WaitForRepo(()=>Showing(folder)&&pane.Workspace?.ActiveView is SideFiles files&&
            Descendants<Button>(files).Any(b=>b.ToolTip as string==Path.Combine(folder,names[0])),"folder opens in the chat sidebar",cancel);
        for(int i=0;i<links.Length;i++)
        {
            links[i].RaiseEvent(new RoutedEventArgs(Hyperlink.ClickEvent));
            await WaitForRepo(()=>Showing(Path.Combine(folder,names[i]))&&pane.Workspace?.ActiveView is SideFiles files&&
                Descendants<Image>(files).Any(x=>x.Source!=null),"side preview uses the cited directory for "+names[i],cancel);
        }
        await Capture(w,"chat-file-links");
        var mapButton=Descendants<Button>(pane).Single(b=>AutomationProperties.GetName(b)=="Карта ответа");
        mapButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await WaitForRepo(()=>pane.Workspace?.ActiveView is Border{Child:AnswerMapPane},"linked answer map opens",cancel);
        await Layout();
        var scene=((AnswerMapPane)((Border)pane.Workspace!.ActiveView!).Child).Scene;
        var targets=scene.Map.Nodes.SelectMany(n=>n.Markup?.Runs??[]).Where(r=>r.ProjectLink!=null).ToArray();
        Check(targets.Length==4&&targets[0].ProjectLink!.IsFolder&&targets.Skip(1).Select(r=>Path.GetFullPath(r.ProjectLink!.Path))
            .SequenceEqual(names.Select(name=>Path.Combine(folder,name))),"map retains all table references and their base directory");
        var illustrated=scene.Map.Nodes.Where(n=>n.Markup?.Runs.Any(r=>r.ProjectLink is {IsFolder:false})==true).ToArray();
        Check(illustrated.Length==3&&illustrated.Select((n,i)=>scene.State.Styles[n.Id].Details!.Media!.Single().Name==names[i]&&
            scene.Card(n.Id).Items.Single().Art.Kind=="image").All(ok=>ok),"each table topic contains its own editable picture");
        var stored=AnswerMaps.Load(w.Db,chat.Id,scene.Map.Original);
        var again=await MapMedia.Prepare(scene.Map.Original,stored,[new(chat.Id,null)],root,w.BoardService(root),true);
        Check(again==null&&stored.ImportedImages?.Count==3,"reopening a saved map does not duplicate its pictures");
        var removed=scene.Map.Apply(stored,new("remove-art",illustrated[0].Id,Item:0));
        Check(await MapMedia.Prepare(scene.Map.Original,removed,[new(chat.Id,null)],root,w.BoardService(root),true)==null,
            "explicit removal survives reopening");
        await Capture(w,"map-file-links");
        var node=scene.Map.Nodes.Single(n=>n.Markup?.Runs.Any(r=>r.ProjectLink?.IsFolder==true)==true);
        var box=scene.TitleBox(node.Id);var label=scene.Caption(node.Id)!;
        var rows=label.Rich!;var line=rows.Last();
        var point=scene.Screen(new(box.Left+label.Left+line[0].Width/2,box.MidY+(rows.Length-1)*label.Pitch/2-label.Footer/2));
        scene.Press(point.X,point.Y);scene.Release(point.X,point.Y);await Layout();
        Check(Showing(folder),"click on wrapped map path opens the directory");
        mapButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));await Layout();
        var id=illustrated[0].Id;
        var area=scene.InsideBox(id,scene.Card(id).Items.Single().Box);
        var hit=scene.Screen(new(area.MidX,area.MidY));
        Check(scene.PreviewImage(hit.X,hit.Y),"map picture opens on double click");
        var sample=new Entry("Kimi","## Вариант А\n\n![первый]("+Path.Combine(folder,names[0]).Replace('\\','/')+")\n\n## Вариант Б\n\n![второй]("+Path.Combine(folder,names[1]).Replace('\\','/')+")",DateTime.Now);
        var message=Materials.Messages([sample],root).Single();
        var other=new AnswerMap(message.Text,sample.At,"Kimi");
        chat.History.Add(sample);
        var linked=await MapMedia.Prepare(other,other.Initial(),[new(chat.Id,message.Files)],root,w.BoardService(root),true);
        Check(linked!=null&&other.Nodes.Where(n=>n.Title.StartsWith("Вариант")).Select(n=>linked.Styles[n.Id].Details?.Media?.Single().Name)
            .SequenceEqual(names.Take(2)),"Markdown pictures extracted into the gallery stay with their headings");
        string reverse="- **Кратко:** список справа (`1-goz.png`).\n- **Подробно:** список снизу (`2-calc.png`).\n\nМакеты здесь: `"+folder+"\\`.";
        var later=new AnswerMap(reverse,DateTime.Now,"Codex");
        var matched=await MapMedia.Prepare(later,later.Initial(),[new(chat.Id,null)],root,w.BoardService(root),true);
        Check(matched?.ImportedImages?.Count==2,"folder below the list resolves both earlier image names");
        var generated=AnswerMap.Project("Задача агента",[],[]);
        var baseline=generated.Initial();
        var built=generated.Apply(baseline,new("create",0,Style:new("Вариант `"+Path.Combine(folder,names[2])+"`")));
        var outside=await MapMedia.PrepareTask(generated,baseline,built,root,["other"],w.BoardService(root));
        Check(outside.ImportedImages==null,"agent image import respects the selected project folders");
        var inside=await MapMedia.PrepareTask(generated,baseline,built,root,[folder],w.BoardService(root));
        Check(inside.Styles[1].Details?.Media?.Single().Name==names[2],"agent-created branch automatically takes the mentioned project picture");
    }
}
