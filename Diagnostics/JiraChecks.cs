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
        public const string Body="# Воспроизведение\n\n1. Открыть список\n2. Изменить ширину";
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken cancel)
        {
            var uri=req.RequestUri!;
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
                components=new[]{new {name="Менеджер заданий"}},fixVersions=new[]{new {name="9.2.0"}},labels=new[]{"список","фильтр"},
                attachment=new[]{new {id="31",filename="Шаги проверки.md",size=Encoding.UTF8.GetByteCount(Body),author=user,created=time,
                    content="https://jira.invalid/secure/attachment/31/steps.md"},
                    new {id="32",filename="Форма до изменения.png",size=84730,author=user,created=time,
                    content="https://jira.invalid/secure/attachment/32/form.png"}},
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
        var a=new PageState{Kind=Kind.Issue,Site=w.Pref.Jira,Ticket="DEMO-1",Folder=fixture};
        Jira.ApplyFields(a,details.Fields);w.Add(a);
        PageState New(string key,string title,string status,string type="Задача",string pr="Medium!")
        {
            var p=new PageState{Kind=Kind.Issue,Ticket=key,Title=title,Status=status,Folder=fixture,Site=w.Pref.Jira,
                JiraInfo=new(key.Split('-')[0],type,pr,"Тестовый пользователь","","")};
            return w.Add(p);
        }
        var b=New("DEMO-2","Список задач","In Development");
        var other=New("OTHER-1","Расчёт потребности","Waiting for Development","Ошибка","High!");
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
        card.ShowDetails(details);
        await Capture(w,"jira");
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
        var result=w.ResultTab(new ResultFile(md.Name,"markdown",path),a);
        await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
        Check(Descendants<MarkdownView>(w).Any(x=>x.IsVisible&&x.DataContext==result),"attachment rendered as Markdown");
        w.Flush();
        Check(w.Db.Load().Single(x=>x.Id==a.Id).JiraInfo?.Type=="Ошибка","persist structured Jira metadata");
    }
}
