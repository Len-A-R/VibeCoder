using System.Windows.Automation;
using System.Windows.Threading;
using VibeCoder.Runtime;

namespace VibeCoder;

internal static partial class SelfTest
{
    static async Task MapChecks(MainWindow w,CancellationToken cancel)
    {
        async Task Layout(){await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);w.UpdateLayout();}
        static void Click(Button b)=>b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Button Tool(FrameworkElement view,string name)=>Descendants<Button>(view).First(b=>AutomationProperties.GetName(b)==name);
        const string answer="""
            # Импорт заказов

            ## Риски

            - Дубли заказов
            - Неполный заказ

            ## Решения

            - Уникальный индекс
            - Одна транзакция на заказ

            ## Проверки

            - Повторный импорт
            - Сбой при записи
            """;
        w.Width=1580;w.Height=900;w.Pref.Dark=false;w.ApplyTheme();
        var chat=w.Add(new PageState{Agent="Codex",Kind=Kind.Chat,Direct=true,Title="Импорт заказов",Status="Ответ готов",SideFraction=.56});
        chat.Add("Вы","Как исключить дубли и неполные заказы при повторном импорте?");
        chat.Add("Команда","Чтение проекта");chat.Add("Codex",answer);
        chat.Draft="Черновик";
        w.Arrange([chat],false);await Layout();
        var pane=(ChatPane)w.Dock.ActiveContent;
        var buttons=Descendants<Button>(pane).Where(b=>AutomationProperties.GetName(b)=="Карта ответа").ToArray();
        Check(buttons.Length==1,"only the assistant answer gets a map button");
        Click(buttons.Single());await Layout();
        var work=pane.Workspace!;
        await WaitForRepo(()=>work.ActiveView is Border {Child:AnswerMapPane},"right pane opens an answer map",cancel);
        var view=(AnswerMapPane)((Border)work.ActiveView!).Child;
        var scene=view.Scene;
        int Id(string name)=>scene.Map.Nodes.Single(n=>n.Title==name).Id;
        int risk=Id("Дубли заказов"),fix=Id("Уникальный индекс"),test=Id("Повторный импорт");
        void Select(int id)
        {
            var p=scene.Position(id);
            scene.Press(p.X,p.Y);scene.Release(p.X,p.Y);
        }
        Check(scene.Map.Nodes.Count==10&&scene.Map.Source==answer,"live Markdown structure is mapped exactly");
        Select(fix);Click(Tool(view,"Выбрать второй узел для связи"));Select(risk);
        await Layout();
        Descendants<TextBox>(view).Single().Text="устраняет";
        Click(Tool(view,"Создать связь"));await Layout();
        await scene.Edit(new("link",test,fix,"проверяет"));Select(fix);await Layout();
        Check(scene.Selected==fix&&scene.Related.Count()==2,"create and select labeled links between groups");
        await Capture(w,"mind-map");
        var pos=scene.Position(risk);
        scene.Press(pos.X,pos.Y);scene.Move(pos.X+18,pos.Y-9);scene.Release(pos.X+18,pos.Y-9);
        Check(scene.State.Offsets.ContainsKey(risk),"drag moves only the chosen node");
        await scene.Edit(new("fold",Id("Риски")));await Layout();
        Check(scene.State.Folded.Contains(Id("Риски"))&&scene.State.Links.Count==2,"fold preserves connections");
        await scene.Reveal(risk);
        Check(scene.Selected==risk&&scene.State.Folded.Count==0,"follow a link into a collapsed branch");
        scene.Zoom(1.2);double scale=scene.Scale;scene.Press(0,0);scene.Move(24,22);scene.Release(24,22);
        Check(scale>1,"zoom and pan");
        scene.Frame();Select(fix);await Layout();
        Click(Tool(view,"Показать в ответе"));await Layout();
        Check(Descendants<MarkdownView>(pane.ConversationScroll).Any(m=>m.Selection.Text.Contains("Уникальный индекс")),"jump to original Markdown list item");
        Click(Tool(view,"Добавить фрагмент к черновику вопроса"));await Layout();
        Check(chat.Draft.StartsWith("Черновик")&&chat.Draft.Contains("Уникальный индекс")&&chat.History.Count==3,"question is drafted locally without sending");
        Click(Tool(pane,"Карта ответа"));await Layout();
        Check(chat.SideTabs.Count==1,"reopen same map without duplicate side tab");
        work.ToggleMaximize();await Layout();Check(work.Expanded,"maximize map");await Capture(w,"mind-map-full");work.ToggleMaximize();
        var mapTab=work.Current!;w.Flush();
        Check(w.Db.Load().Single(d=>d.Id==chat.Id).SideTabs.Single().MapKey==scene.Map.Key,"map tab persisted");
        work.Close(mapTab);Click(Tool(pane,"Карта ответа"));await Layout();
        await WaitForRepo(()=>work.ActiveView is Border {Child:AnswerMapPane},"reopen a closed map",cancel);
        var reloaded=((AnswerMapPane)((Border)work.ActiveView!).Child).Scene;
        Check(reloaded.State.Links.Count==2&&reloaded.State.Offsets.ContainsKey(risk),"positions and links survive reopening");
        await reloaded.Edit(new("unlink",test,fix));
        Check(AnswerMaps.Load(w.Db,chat.Id,reloaded.Map).Links.Count==1,"detach one relation without changing the source");
        if(File.Exists(Path.Combine(Out,"Server","VibeCoder.Server.exe")))
        {
            using var relay=w.link=new MainWindow.DeviceLink(w,"127.0.0.1",true,true,0);
            await relay.Start();
            await using var phone=new RemoteWorkspace(relay.Code);
            var before=(await phone.Call(new("list"),cancel)).State!;
            var reply=await phone.Call(new("map-edit",Id:chat.Id,Text:scene.Map.Key,Map:new("link",test,fix,"с телефона")),cancel);
            Check(reply.Map?.Links.Count==2&&reloaded.State.Links.Any(e=>e.Label=="с телефона"),"device edit updates the open Windows map");
            await reloaded.Edit(new("unlink",test,fix));
            Check((await phone.Call(new("list",Version:before.Version),cancel)).State!=null&&
                (await phone.Call(new("map",Id:chat.Id,Text:scene.Map.Key),cancel)).Map?.Links.Count==1,
                "Windows edit invalidates connected device snapshot");
        }
        work.NewTab();Click(((SideStart)work.ActiveView!).Chat);await Layout();
        var side=pane.SidePane!;
        var inner=work.Current!.Chat!;
        inner.Add("Claude","Другой агент");
        inner.Add(inner.Agent,"## Боковой ответ\n\nУточнение условий.");
        await Layout();Click(Tool(side,"Карта ответа"));await Layout();
        await WaitForRepo(()=>work.ActiveView is Border {Child:AnswerMapPane},"side conversation has an independent answer map",cancel);
        Check(work.Current!.MapChat==inner.Id&&chat.SideTabs.Count(t=>t.Kind==SideKind.AnswerMap)==2,"side map is separate from main reply");
    }
}
