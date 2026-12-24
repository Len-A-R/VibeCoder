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
        Select(fix);Click(Tool(view,"Связать узлы"));
        scene.Hover(245,158);await Layout();
        Check(scene.Linking&&scene.State.Links.Count==0,"follow pointer before committing the connection");
        await Capture(w,"map-drawing");
        Select(risk);
        await Layout();
        Check(scene.State.Links.Count==1&&!scene.Linking,"click on target immediately creates directed link");
        var link=scene.State.Links.Single();
        var midpoint=scene.Screen(scene.PathFor(link)!.At(.5f));
        scene.Hover(midpoint.X,midpoint.Y);
        Check(scene.HotEdge==link,"line hover follows cubic path");
        scene.Press(midpoint.X,midpoint.Y);scene.Release(midpoint.X,midpoint.Y);await Layout();
        var label=Descendants<TextBox>(view).Single();
        label.Text="устраняет";label.RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent));await Layout();
        Check(scene.State.Links.Single().Label=="устраняет","rename line directly on its midpoint");
        link=scene.State.Links.Single();
        var control=scene.Screen(scene.PathFor(link)!.B);
        scene.Press(control.X,control.Y);scene.Move(control.X+16,control.Y-28);scene.Release(control.X+16,control.Y-28);
        await Layout();link=scene.State.Links.Single();
        Check(link.Route?.First?.Y<0,"drag first control point");
        var tail=scene.Screen(scene.PathFor(link)!.D);var top=scene.PortPosition(risk,1);
        scene.Press(tail.X,tail.Y);scene.Move(top.X,top.Y);scene.Release(top.X,top.Y);
        await Layout();
        Check(scene.State.Links.Single().Route?.End==1,"reattach arrow to top port");
        await Capture(w,"map-curve");
        await scene.Undo();await scene.Undo();await Layout();
        await scene.Edit(new("link",test,fix,"проверяет"));Select(fix);await Layout();
        Check(scene.Selected==fix&&scene.Related.Count()==2,"create and select labeled links between groups");
        await Capture(w,"mind-map");
        var pos=scene.Position(risk);
        scene.Press(pos.X,pos.Y);scene.Move(pos.X+18,pos.Y-9);scene.Release(pos.X+18,pos.Y-9);
        Check(scene.State.Offsets.ContainsKey(risk),"drag moves only the chosen node");
        await scene.Edit(new("fold",Id("Риски")));await Layout();
        Check(scene.State.Folded.Contains(Id("Риски"))&&scene.State.Links.Count==2,"fold preserves connections");
        await scene.Reveal(risk);
        Check(scene.Selected==risk&&!scene.Folds.Contains(Id("Риски"))&&scene.State.Folded.Contains(Id("Риски")),"follow a link into a collapsed branch");
        await WaitForRepo(()=>!scene.Animating,"camera finishes reveal before measuring zoom",cancel);
        scene.Zoom(1.2);double scale=scene.Scale;scene.Press(0,0,pan:true);scene.Move(24,22);scene.Release(24,22);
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
        var firstMap=(AnswerMapPane)((Border)work.ActiveView!).Child;
        chat.Add("Вы","Как проверить импорт?");
        chat.Add("Codex","# Проверка импорта\n\n- Повторить загрузку заказа\n- Проверить откат");
        await Layout();
        Click(Tool(firstMap,"Выбрать ответы для общей карты"));await Layout();
        var answers=Descendants<CheckBox>(firstMap).ToArray();
        Check(answers.Length==2&&answers.Count(b=>b.IsChecked==true)==1,"choose only agent replies from this conversation");
        var other=answers.Single(b=>b.IsChecked!=true);
        other.IsChecked=true;other.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
        Click(Tool(firstMap,"Открыть карту выбранных ответов"));await Layout();
        await WaitForRepo(()=>work.ActiveView is Border {Child:AnswerMapPane p}&&p.Scene.Map.Sources.Length==2,"combine two replies",cancel);
        var shared=(AnswerMapPane)((Border)work.ActiveView!).Child;
        var both=shared.Scene;
        int from=both.Map.Nodes.Single(n=>n.Title=="Повторить загрузку заказа").Id;
        int to=both.Map.Nodes.Single(n=>n.Title=="Уникальный индекс").Id;
        Check(both.State.Links.Count==1&&both.Map.Sources[1].Index==4,"preserve individual links in group map");
        int calls=0;
        both.Select(from);await Layout();
        var aiBefore=both.State.Revision;
        int requests=0;
        void AI(string title)=>shared.AssistantActions().Single(m=>m.Title==title).Run!();
        Point Place(string name)=>Tool(shared,name).TranslatePoint(new Point(0,0),shared);
        Check(shared.ActualWidth is >400 and <770&&Math.Abs(Place("Файл").Y-Place("Найти на карте · Ctrl+F").Y)<8&&
            Place("Связать узлы").Y>Place("Файл").Y+30&&Place("Связать узлы").X<24&&Math.Abs(Place("Связать узлы").X-Place("Добавить дочерний узел").X)<1&&
            Place("Добавить дочерний узел").Y>Place("Связать узлы").Y+150&&Tool(shared,"Добавить зону").IsVisible,
            "file and view tools share one row, editing tools form a vertical strip at the left edge");
        MapEngine? asked=null;
        shared.ListModels=(engine,_)=>Task.FromResult<ModelInfo[]>(engine.Agent=="Claude"?[new("claude-deep","Глубокая",[],"")]:
            [new("model-fast","Быстрая",[],""),new("model-deep","model-deep",[],"")]);
        shared.AskAgent=(engine,q,ct)=>{
            requests++;asked=engine;
            return Task.FromResult(q.Kind=="expand"?
                new MapResponse("",[new("Проверить повторный импорт",["Сопоставить идентификаторы","Сверить количество строк"]),
                    new("Проверить журнал",["Сравнить время и результат"])]):
                new MapResponse("**Повторная загрузка** проверяет, не будет ли заказ записан дважды. Один и тот же идентификатор должен дать одну запись.",[]));
        };
        AI("Раскрыть ветку");await Layout();
        Check(requests==0&&both.State.Revision==aiBefore,"expand requires approval");
        var dialogEngine=shared.EngineNow();
        const string pickEngine="Выбрать агента и модель для запросов карты";
        Click(Tool(shared,pickEngine));await Layout();
        Click(Tool(shared,"Быстрая  ·  model-fast"));await Layout();
        Check(shared.EngineNow()==dialogEngine with{Model="model-fast"}&&
            (Tool(shared,pickEngine).Content as string)?.Contains("model-fast")==true,"pick another model right in the request dialog");
        Click(Tool(shared,pickEngine));await Layout();
        Click(Tool(shared,"Claude  ·  CLI"));await Layout();
        Check(shared.EngineNow()==new MapEngine("Claude","",false)&&Descendants<Button>(shared).Any(b=>AutomationProperties.GetName(b)=="Глубокая  ·  claude-deep"),
            "another agent is picked in the same list and offers its own models");
        await Capture(w,"map-ai-model");
        Click(Tool(shared,"Глубокая  ·  claude-deep"));await Layout();
        Click(Tool(shared,"Запросить ответ агента"));await Layout();
        Check(asked==new MapEngine("Claude","claude-deep",false),"the request goes to the chosen agent and model");
        var proposed=Descendants<CheckBox>(shared).Single(c=>AutomationProperties.GetName(c)=="Проверить журнал");
        proposed.IsChecked=false;
        Check(both.State.Revision==aiBefore,"expansion preview does not edit the map");
        await Capture(w,"map-ai-expand");
        Click(Tool(shared,"Добавить выбранные подтемы"));await Layout();
        Check(both.State.Revision==aiBefore+1&&both.Current.Parent==from&&both.Current.Children.Count==2&&
            !both.Map.Nodes.Any(n=>n.Title=="Проверить журнал"),"only selected subtrees added under the chosen topic");
        await both.Undo();both.Select(from);await Layout();
        Check(!both.Map.Nodes.Any(n=>n.Title=="Сопоставить идентификаторы"),"undo generated branches together");
        AI("Объяснить узел");await Layout();Click(Tool(shared,"Запросить ответ агента"));await Layout();
        await Capture(w,"map-ai-explain");
        Click(Tool(shared,"Сохранить объяснение в узле"));await Layout();
        Check(both.State.Styles[from].Comment.Contains("идентификатор")&&requests==2,"save Markdown explanation to comment");
        await both.Undo();both.Select(from);await Layout();
        shared.Analyze=(engine,ct)=>{
            calls++;
            return Task.FromResult<MapSuggestion[]>([new(from,to,"проверяет","Повторная загрузка позволяет проверить, что индекс блокирует дубли."),
                new(from+1,to+1,"проверяет","Откат проверяет целостность заказа при сбое.")]);
        };
        shared.AssistantActions().Single(m=>m.Title=="Найти дополнительные связи").Run!();await Layout();
        Check(calls==0,"analysis requires explicit confirmation");
        Click(Tool(shared,"Начать анализ"));await Layout();
        Check(calls==1&&both.State.Links.Count==1,"suggestions do not mutate saved map");
        await Capture(w,"map-review");
        Click(Tool(shared,"Принять предложенную связь"));await Layout();
        Click(Tool(shared,"Отклонить предложенную связь"));await Layout();
        Check(both.State.Links.Count==2&&both.State.Links.Last().Ai&&reloaded.State.Links.Count==1,
            "accept one proposal and decline another independently");
        var beforeAll=both.State;
        shared.Review([new(from+1,to+1,"пропущена","Не добавлять эту связь."),
            new(from,to+1,"дополняет","Повторная загрузка позволяет проверить обработку заказа."),
            new(from+1,to,"проверяет","Проверка отката для уникального индекса.")],0);
        await Layout();
        Click(Tool(shared,"Отклонить предложенную связь"));await Layout();
        await Capture(w,"map-review-remaining");
        Click(Tool(shared,"Принять текущую и все оставшиеся связи"));await Layout();
        var savedAll=AnswerMaps.Load(w.Db,chat.Id,both.Map.Original);
        Check(both.State.Revision==beforeAll.Revision+1&&savedAll.Links.SequenceEqual(both.State.Links)&&
            savedAll.Links.SequenceEqual(beforeAll.Links.Concat([new MapLink(from,to+1,"дополняет",true),new MapLink(from+1,to,"проверяет",true)])),
            "accept all saves current and remaining suggestions once, excluding skipped links");
        Check(!Descendants<Button>(shared).Any(b=>b.Content as string=="Принять всё"),"accept all closes the suggestion panel");
        await both.Undo();await Layout();
        Check(both.State.Links.SequenceEqual(beforeAll.Links),"one undo restores the links kept before accept all");
        both.Frame();both.Select(from);await Layout();
        await Capture(w,"combined-map");
        w.Flush();
        Check(w.Db.Load().Single(d=>d.Id==chat.Id).SideTabs.Last().MapKeys?.Length==2,"persist source keys for group map tab");
        Click(Tool(shared,"Показать в ответе"));await Layout();
        Check(Descendants<MarkdownView>(pane.ConversationScroll).Any(m=>m.Selection.Text.Contains("Повторить загрузку заказа")),
            "jump into second answer in combined map");
        AI("Автопоиск связей");await Layout();Click(Tool(shared,"Включить автопоиск связей"));await Layout();
        await WaitForRepo(()=>calls==2,"timer starts a single automatic search after enabling it",cancel);
        await Layout();await Capture(w,"map-ai-auto");
        Check(calls==2&&both.State.Links.Count==2,"automatic review never silently accepts links");
        await both.Edit(new("move",from,X:8,Y:20));
        await shared.SearchAutomatically();await Layout();
        Check(calls==2,"camera and layout edits do not send new prompts");
        await both.Edit(new("style",from,Style:new("Повторить загрузку заказа по внешнему ключу",Comment:"Сохранить вручную")));
        await shared.SearchAutomatically();await Layout();
        Check(calls==3,"automatic search follows changes in topic content");
        AI("Автопоиск связей");await Layout();
        chat.Add("Вы","Что дополнительно проверить?");
        chat.Add("Codex","# Дополнение\n\n- Внешний ключ\n- Номер документа");
        await shared.CheckUpdates(false);await Layout();await Capture(w,"map-ai-refresh");
        Click(Tool(shared,"Добавить ответы в карту"));await Layout();
        await WaitForRepo(()=>work.ActiveView is Border {Child:AnswerMapPane expanded}&&expanded.Scene.Map.Sources.Length==3,
            "refresh existing tab from later responses",cancel);
        var extended=(AnswerMapPane)((Border)work.ActiveView!).Child;
        Check(extended.Scene.State.Styles[from].Comment=="Сохранить вручную"&&extended.Scene.State.Links.Count==2&&
            extended.Scene.Map.Nodes.Any(n=>n.Title=="Внешний ключ"),"refresh preserves comments, titles and accepted links");
        chat.Add("Codex","# Следующий шаг\n\n- Проверка отката");
        extended.AssistantActions().Single(m=>m.Title=="Добавлять новые ответы").Run!();await Layout();
        Click(Tool(extended,"Включить обновление из диалога"));await Layout();
        await WaitForRepo(()=>work.ActiveView is Border {Child:AnswerMapPane updated}&&updated.Scene.Map.Sources.Length==4,
            "opt-in automatic dialogue refresh",cancel);
        work.Close(work.Current!);
        work.NewTab();Click(((SideStart)work.ActiveView!).Chat);await Layout();
        var side=pane.SidePane!;
        var inner=work.Current!.Chat!;
        inner.Add("Claude","Другой агент");
        inner.Add(inner.Agent,"## Боковой ответ\n\nУточнение условий.");
        await Layout();Click(Tool(side,"Карта ответа"));await Layout();
        await WaitForRepo(()=>work.ActiveView is Border {Child:AnswerMapPane},"side conversation has an independent answer map",cancel);
        Check(work.Current!.MapChat==inner.Id&&chat.SideTabs.Count(t=>t.Kind==SideKind.AnswerMap)==2,"side map is separate from main reply");
        await RelationChecks(w,cancel);
    }
}
