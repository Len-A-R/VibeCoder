using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Windows.Threading;

namespace VibeCoder;

internal static partial class SelfTest
{
    sealed class JiraCardMock : HttpMessageHandler
    {
        public int Downloads;
        public int Thumbnails;
        public const string Body="# Воспроизведение\n\n1. Открыть список\n2. Изменить ширину";
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken cancel)
        {
            var uri=req.RequestUri!;
            if(uri.AbsolutePath.StartsWith("/secure/thumbnail/"))
            {
                Thumbnails++;
                var img=new ByteArrayContent(File.ReadAllBytes(Path.Combine(Out,"start.png")));
                img.Headers.ContentType=new("image/png");
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=img});
            }
            if(uri.AbsolutePath.StartsWith("/secure/attachment/"))
            {
                Downloads++;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(Body,Encoding.UTF8,"text/markdown")});
            }
            if(req.Method!=HttpMethod.Get)throw new Exception("Jira must be read only");
            var user=new {displayName="Тестовый пользователь"};
            var time="2026-12-15T10:24:00.000+0300";
            object comment(int i)=>new {author=user,created=time,updated=time,body="Комментарий "+i+". Проверить изменение ширины колонки и перезапуск."};
            object data;
            if(uri.AbsolutePath.EndsWith("/comment"))
            {
                if(!uri.Query.Contains("startAt=1"))throw new Exception("Incorrect Jira comments page");
                data=new {startAt=1,total=2,comments=new[]{comment(2)}};
            }
            else data=new {fields=new {
                project=new {key="DEMO",name="Демонстрационный проект"},issuetype=new {name="Ошибка"},
                summary="При возврате из карточки задачи сбрасывается фильтр исполнителей",
                description="После сохранения задачи и возврата в список фильтр теряет выбранное значение. В приложении есть снимок экрана и подробные шаги.",
                assignee=user,reporter=new {displayName="Анна Петрова"},priority=new {name="High!"},created=time,updated=time,
                status=new {name="In Development",statusCategory=new {key="indeterminate"}},
                components=new[]{new {name="Менеджер заданий"}},labels=new[]{"список","фильтр"},
                versions=new[]{new {name="9.0.1"},new {name="9.1.0"},new {name="9.0.1"}},
                fixVersions=new[]{new {name="9.2.0"},new {name="9.10.0"}},
                attachment=new[]{new {id="31",filename="Шаги проверки.md",size=Encoding.UTF8.GetByteCount(Body),author=user,created=time,
                    content="https://jira.invalid/secure/attachment/31/steps.md",mimeType="text/markdown",thumbnail=""},
                    new {id="32",filename="Форма до изменения.png",size=84730,author=user,created=time,
                    content="https://jira.invalid/secure/attachment/32/form.png",mimeType="image/png",
                    thumbnail="https://jira.invalid/secure/thumbnail/32/form.png"}},
                comment=new {startAt=0,total=2,comments=new[]{comment(1)}},
                issuelinks=new[]{new {type=new {outward="Связана с"},outwardIssue=new {key="DEMO-2",fields=new{summary="Список задач",status=new{name="Открытый"}}}}}
            }};
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {Content=new StringContent(JsonSerializer.Serialize(data),Encoding.UTF8,"application/json")});
        }
    }

    static async Task JiraChecks(MainWindow w)
    {
        var fixture=Path.Combine(App.DataDir,"jira-demo");
        Directory.CreateDirectory(fixture);
        w.Switch(fixture);
        w.Pref.Jira="https://jira.invalid";
        var transport=new JiraCardMock();
        using var http=new HttpClient(transport){BaseAddress=Jira.Site(w.Pref.Jira)};
        var details=await Jira.Details(http,"DEMO-1",CancellationToken.None);
        Check(details.Comments.Count==2&&details.Comments[1].Body.StartsWith("Комментарий 2"),"Jira comments across pages");
        Check(details.Attachments.Count==2&&transport.Downloads==0&&details.Attributes.ContainsKey("Компоненты")&&details.Links.Count==1,"issue metadata, links and lazy attachment list");
        var md=details.Attachments[0];
        var path=await Jira.Download(http,md,CancellationToken.None);
        Check(File.ReadAllText(path)==JiraCardMock.Body&&JiraCard.PreviewFormat(md.Name)=="markdown","Jira Markdown attachment");
        foreach(var url in new[]{"https://wrong.invalid/secure/attachment/31/f.md","https://jira.invalid/secure/attachment/91/f.md"})
        {
            bool refused=false;
            try{await Jira.Download(http,md with {Content=url},CancellationToken.None);}
            catch(InvalidDataException){refused=true;}
            Check(refused&&transport.Downloads==1,"block foreign attachment host or different id");
        }
        var png=details.Attachments[1];
        Check(png.IsImage&&png.Thumbnail.Contains("/secure/thumbnail/32/")&&!md.IsImage,"read Jira thumbnail and MIME");
        Check(await Jira.Thumbnail(http,md,CancellationToken.None)==null&&transport.Downloads==1,"do not load document bytes for icons");
        foreach(var url in new[]{"https://wrong.invalid/secure/thumbnail/32/f.png","https://jira.invalid/secure/thumbnail/99/f.png"})
        {
            bool refused=false;
            try{await Jira.Thumbnail(http,png with {Thumbnail=url},CancellationToken.None);}
            catch(InvalidDataException){refused=true;}
            Check(refused&&transport.Thumbnails==0,"reject unrelated thumbnail address");
        }
        Check(await Jira.Thumbnail(http,png with {Thumbnail="",Size=100_000_000},CancellationToken.None)==null&&
            transport.Downloads==1,"do not auto-download large originals");
        Check(JiraAttachmentPreview.Extension("test.tar.gz")=="GZ"&&JiraAttachmentPreview.Extension("REPORT.Xlsx")=="XLSX"
            &&JiraAttachmentPreview.Extension("файл")=="FILE","extension labels");
        var a=new PageState{Kind=Kind.Issue,Site=w.Pref.Jira,Ticket="DEMO-1",Folder=fixture};
        Jira.ApplyFields(a,details.Fields);w.Add(a);
        Check(a.JiraInfo is {Versions:["9.0.1","9.1.0"],FixVersions:["9.2.0","9.10.0"]},"distinct versions from issue fields");
        using var search=new HttpClient(new JiraMock()){BaseAddress=new Uri("https://jira.invalid/")};
        var snapshot=await Jira.Search(search,w.Pref,CancellationToken.None);
        Check(snapshot.Count==2&&snapshot.All(x=>x.JiraInfo is {Versions:["9.0.1"],FixVersions:["9.2.0"]}),
            "version fields received on all search pages");
        PageState New(string key,string title,string status,string type="Задача",string pr="Medium!")
        {
            var p=new PageState{Kind=Kind.Issue,Ticket=key,Title=title,Status=status,Folder=fixture,Site=w.Pref.Jira,
                JiraInfo=new(key.Split('-')[0],type,pr,"Тестовый пользователь","","")};
            return w.Add(p);
        }
        var b=New("DEMO-2","Список задач","In Development");
        var other=New("OTHER-1","Расчёт потребности","Waiting for Development","Ошибка","High!");
        b.JiraInfo=b.JiraInfo! with {Versions=["9.2.0"],FixVersions=[]};
        other.JiraInfo=other.JiraInfo! with {Versions=[],FixVersions=["8.1.1","4.2.53","4.2.57"]};
        var old=New("DEMO-3","Заметки к выпуску","Готово");
        old.JiraInfo=null;old.Usage="Исполнитель: Тест    ·    Приоритет: Low!";
        Check(JiraMetadata.Of(old).Priority=="Low!"&&JiraMetadata.Of(old).Project=="DEMO","legacy Jira list cache");
        New("DEMO-4","Задача вне фильтра JQL","Backlog");
        w.Db.Set("issues/"+fixture+"|"+w.Pref.Jira,JsonSerializer.Serialize(new[]{b.Ticket,a.Ticket,other.Ticket,old.Ticket}));
        w.SelectCategory("jira",false);
        w.Arrange([a],false);
        await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
        w.UpdateLayout();
        var card=Descendants<JiraCard>(w).First(x=>x.IsVisible);
        card.LoadThumbnail=(file,cancel)=>Jira.Thumbnail(http,file,cancel);
        card.ShowDetails(details);
        await Capture(w,"jira");
        var tiles=Descendants<JiraAttachmentPreview>(card).ToArray();
        await Task.WhenAll(tiles.Select(x=>x.Loading));
        Check(tiles.Length==2&&tiles[1].Thumbnail is {IsFrozen:true,PixelWidth:<=260}&&tiles[1].Content is Image,
            "image thumbnail decoded and shown");
        Check(tiles[0].Thumbnail==null&&Descendants<TextBlock>(tiles[0]).Any(x=>x.Text=="MD"),
            "Markdown icon has extension");
        Check(transport.Thumbnails==1&&transport.Downloads==1,"automatic loading requests only the preview");
        List<Button> Rows()=>w.Navigation.Children.OfType<Button>().Where(x=>x.Tag is PageState).ToList();
        List<Button> Groups()=>w.Navigation.Children.OfType<Button>().Where(x=>x.Tag is string).ToList();
        void Press(Button button)=>button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(Groups().Count==3&&w.JiraCount.Text=="4","status groups respect last JQL snapshot");
        var menu=w.CreateFilterMenu();
        menu.Child.Measure(new Size(380,650));
        menu.Child.Arrange(new Rect(menu.Child.DesiredSize));
        menu.Child.UpdateLayout();
        var otherBox=Descendants<CheckBox>(menu.Child).First(x=>System.Windows.Automation.AutomationProperties.GetName(x)=="OTHER");
        otherBox.IsChecked=true;otherBox.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(Rows().Single().Tag==other&&w.JiraCount.Text=="1 из 4","interactive project filter checkbox");
        Press(w.JiraReset);
        menu=w.CreateFilterMenu();
        menu.Child.Measure(new Size(380,650));
        menu.Child.Arrange(new Rect(menu.Child.DesiredSize));
        menu.Child.UpdateLayout();
        void ExpandField(string field)
        {
            Press(Descendants<Button>(menu.Child).First(x=>System.Windows.Automation.AutomationProperties.GetName(x)==field));
            menu.Child.Measure(new Size(380,650));
            menu.Child.Arrange(new Rect(menu.Child.DesiredSize));menu.Child.UpdateLayout();
        }
        ExpandField(JiraRow.Affected);
        ExpandField(JiraRow.Fixed);
        CheckBox[] Choices(string field)=>Descendants<StackPanel>(menu.Child).Single(x=>x.Tag as string==field)
            .Children.OfType<CheckBox>().ToArray();
        string Label(DependencyObject option)=>System.Windows.Automation.AutomationProperties.GetName(option);
        void Select(string field,string value)
        {
            var box=Choices(field).Single(x=>Label(x)==value);
            box.IsChecked=true;box.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        Check(Choices(JiraRow.Fixed).Select(x=>Label(x)).Take(2).SequenceEqual(["9.10.0","9.2.0"]),"numeric version order");
        var lookup=Descendants<TextBox>(menu.Child).Single(x=>Label(x).EndsWith(JiraRow.Fixed));
        lookup.Text="4.2";
        Check(Choices(JiraRow.Fixed).Count(x=>x.Visibility==Visibility.Visible)==2&&w.JiraState.Count==0,
            "find versions without changing selected filters");
        lookup.Clear();
        Select(JiraRow.Affected,"9.2.0");
        Check(Rows().Single().Tag==b,"affected versions are independent of fixes");
        menu.Child.UpdateLayout();
        CaptureElement((FrameworkElement)menu.Child,"jira-versions");
        Select(JiraRow.Affected,"9.0.1");
        Select(JiraRow.Affected,"9.1.0");
        Check(Rows().Count==2,"match any selected version once per issue");
        Select(JiraRow.Fixed,"9.2.0");
        Check(Rows().Single().Tag==a,"intersect affected and fixed versions");
        w.JiraState.Filters["Проект"]=["OTHER"];w.ApplyJiraFilters();
        Check(Rows().Count==0,"project and version filters intersect");
        Press(w.JiraReset);
        Check(w.JiraState.Count==0&&w.JiraCount.Text=="4","reset version selections");
        w.JiraState.Filters[JiraRow.Affected]=[""];w.ApplyJiraFilters();
        Check(Rows().Single().Tag==other,"unversioned issues exclude unloaded legacy cache");
        w.JiraState.Reset();w.JiraState.Filters[JiraRow.Fixed]=[""];w.ApplyJiraFilters();
        Check(Rows().Single().Tag==b,"no fix version");
        var saved=w.Db.Get("jira-view/"+fixture.ToUpperInvariant()+"|"+w.Pref.Jira+"|"+w.Pref.User);
        Check(JsonSerializer.Deserialize<JiraListState>(saved!)!.Filters[JiraRow.Fixed].Contains(""),"persist version filter");
        Press(w.JiraReset);
        Press(w.JiraGroups);
        if(Rows().Count!=4)Press(w.JiraGroups);
        Check(Rows().Count==4&&Rows()[0].Tag==b&&Rows()[1].Tag==a,"expand groups and keep JQL order");
        Press(Groups().First());
        Check(Rows().Count==2,"single status collapse");
        w.JiraState.Filters["Проект"]=["DEMO"];
        w.JiraState.Filters["Приоритет"]=["High!","Low!"];
        w.ApplyJiraFilters();
        Check(Rows().Count==2&&Rows().Any(x=>x.Tag==a)&&Rows().Any(x=>x.Tag==old),"multiple priorities with project filter");
        w.JiraState.Filters["Тип"]=["Ошибка"];
        w.JiraState.Filters["Статус"]=["In Development"];
        w.ApplyJiraFilters();
        Check(Rows().Single().Tag==a,"type and status intersect");
        w.Search.Text="other-1";
        await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
        Check(Rows().Count==0&&w.JiraCount.Text=="0 из 4","search inside filtered results");
        Press(w.JiraReset);
        Check(w.Search.Text==""&&w.JiraState.Count==0&&w.JiraCount.Text=="4","reset search and filters");
        w.JiraState.Pinned=true;a.Pinned=true;w.ApplyJiraFilters();
        Check(Rows().Single().Tag==a,"Jira favorites filter");
        var pref=w.Db.Get("jira-view/"+fixture.ToUpperInvariant()+"|"+w.Pref.Jira+"|"+w.Pref.User);
        Check(JsonSerializer.Deserialize<JiraListState>(pref!)?.Pinned==true,"Jira view state persisted");
        w.SelectCategory("chats",false);
        Check(w.JiraBar.Visibility==Visibility.Collapsed,"filters do not affect other categories");
        w.SelectCategory("jira",false);Press(w.JiraReset);
        card.Jump(Descendants<TextBlock>(card).First(x=>x.Text.StartsWith("Вложения   ·")));
        await Capture(w,"jira-files");
        var oldWidth=card.Width;
        card.Width=404;
        w.UpdateLayout();
        card.Jump(Descendants<TextBlock>(card).First(x=>x.Text.StartsWith("Вложения   ·")));
        await Capture(w,"jira-files-narrow");
        Check(tiles.All(x=>x.Width==70)&&tiles[1].Thumbnail!=null&&transport.Thumbnails==1,
            "compact attachment row retains thumbnail on resize");
        card.Width=oldWidth;
        card.LoadThumbnail=(_,_)=>Task.FromResult<byte[]?>([1,2,3]);
        card.ShowDetails(details);
        await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
        var broken=Descendants<JiraAttachmentPreview>(card).Last();
        await broken.Loading;
        card.UpdateLayout();
        Check(broken.IsEnabled&&broken.Thumbnail==null&&Descendants<TextBlock>(broken).Any(x=>x.Text=="PNG"),
            "invalid thumbnail retains file icon and actions");
        var result=w.ResultTab(new ResultFile(md.Name,"markdown",path),a);
        await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
        Check(Descendants<MarkdownView>(w).Any(x=>x.IsVisible&&x.DataContext==result),"attachment rendered as Markdown");
        w.Flush();
        Check(w.Db.Load().Single(x=>x.Id==a.Id).JiraInfo?.Type=="Ошибка","persist structured Jira metadata");
        Check(w.Db.Load().Single(x=>x.Id==a.Id).JiraInfo is {Versions:["9.0.1","9.1.0"],FixVersions:["9.2.0","9.10.0"]},
            "cache both version collections");
    }
}
