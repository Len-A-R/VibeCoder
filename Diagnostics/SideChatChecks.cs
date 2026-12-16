using System.Windows.Threading;

namespace VibeCoder;

internal static partial class SelfTest
{
    sealed class SideProbe(Func<Turn,Task> run) : IAgent
    {
        public Task Run(Turn turn)=>run(turn);
    }
    static async Task SideChatChecks(MainWindow w,CancellationToken cancel)
    {
        var dark=w.Pref.Dark;
        var width=w.Width;
        w.Width=1550;w.Pref.Dark=true;w.ApplyTheme();
        var parent=w.Add(new PageState{Agent="Codex",Kind=Kind.Chat,Title="Интерфейс VibeCoder",
            Direct=true,Model="gpt-6.3-astra",Effort="high",Access=AgentAccess.Full,Session="main-id"});
        parent.Add("Вы","Как устроен просмотр изображений?");
        parent.Add("Codex","Миниатюры открывают галерею. В ней доступны масштаб и навигация.");
        parent.Add("Команда","git status --short");
        parent.History.Add(new Entry("Вы","Покажи варианты оформления.",DateTime.Now,true));
        var image=Path.Combine(Out,"settings-GitTab.png");
        if(!File.Exists(image))image=Path.Combine(Out,"start.png");
        parent.History.Add(new Entry("Результат","",DateTime.Now,File:new ResultFile("Вариант.png","png",image)));
        parent.Draft="Добавь поддержку горячих клавиш.";
        w.Arrange([parent],false);
        var pane=(ChatPane)w.Dock.ActiveContent;
        static void Press(Button b)=>b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        async Task Layout()
        {
            await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
            w.UpdateLayout();
        }
        await Layout();
        var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var main=w.Send(parent,new SideProbe(async turn=>{
            turn.Tool("Проверяю сочетания клавиш");
            turn.Append("Проверяю навигацию по изображениям.");
            await release.Task.WaitAsync(cancel);
        }));
        Press(pane.SideButton);await Layout();
        var workspace=pane.Workspace!;
        Check(workspace.ActiveView is SideStart,"empty launcher before starting a side chat");
        Press(((SideStart)workspace.ActiveView!).Chat);await Layout();
        var side=workspace.Current!.Chat!;
        Check(pane.SidePane is {IsVisible:true,ActualWidth:>300}&&parent.SideOpen&&side.MainChat==parent&&
            side.Folder==parent.Folder&&side.Access==AgentAccess.ReadOnly&&side.Session==""&&!w.Pages.Contains(side),
            "side pane belongs to its original conversation and has independent access");
        parent.Draft="Черновик основного сообщения";
        side.Draft="Как вернуться к переписке?";
        var finish=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var request=w.Send(side,new SideProbe(async turn=>{
            using var api=Api.Build(turn,"dummy");
            var data=await api.Content!.ReadAsStringAsync();
            using var json=System.Text.Json.JsonDocument.Parse(data);
            var prompt=string.Join("\n",json.RootElement.GetProperty("input").EnumerateArray().Select(e=>e.GetProperty("content").GetString()));
            Check(prompt.Contains("Миниатюры")&&prompt.Contains("Проверяю навигацию")&&prompt.Contains("Как вернуться")&&
                !prompt.Contains("варианты оформления")&&!prompt.Contains("git status")&&!prompt.Contains("Черновик"),"API sees main conversation and current answer without drafts or tool output");
            turn.Append("Нажмите **Esc**. Диалог останется на том же месте.");
            await finish.Task.WaitAsync(cancel);
        }));
        await WaitForRepo(()=>side.Live.Contains("Esc"),"side agent streams in parallel",cancel);
        Check(parent.Busy&&side.Busy&&side.Stop!=parent.Stop&&w.Conversations.Count(x=>x.Busy)>=2,
            "separate live requests and cancellation sources");
        Press(workspace.HideButton);await Layout();
        Check(!workspace.IsVisible&&side.Busy&&!parent.SideOpen,"hiding side panel does not cancel its agent");
        w.Open(side);await Layout();
        Check(w.Dock.ActiveContent==pane&&pane.SidePane?.DataContext==side,"opening side agent returns to correct tab");
        finish.SetResult();await request;
        Check(!side.Busy&&parent.Busy&&parent.Draft=="Черновик основного сообщения"&&parent.History.All(e=>!e.Text.Contains("Esc")),
            "side reply never enters parent conversation");
        await Capture(w,"chat-side");
        release.SetResult();await main;
        parent.Add(parent.Agent,"Итог из основного чата");
        side.Draft="Видишь обновление?";
        await w.Send(side,new SideProbe(turn=>{
            Check(turn.Context!.Entries.Last().Text=="Итог из основного чата"&&turn.Doc.Model==parent.Model&&turn.Doc.Effort==parent.Effort,
                "next side question sees latest main answers and current model");
            turn.Append("Да.");return Task.CompletedTask;
        }));
        side.Draft="Черновик справа";w.Flush();
        var reloaded=w.Db.Load().Single(p=>p.Id==parent.Id);
        Check(reloaded.SideOpen&&reloaded.SideChats.Single() is {} restored&&restored.Draft=="Черновик справа"&&restored.History.Count==4&&
            restored.MainChat==reloaded&&reloaded.Draft==parent.Draft,"side conversation round trip");
        w.Width=w.MinWidth;await Layout();
        Check(workspace.HideButton.IsVisible&&pane.SidePane!.ActualWidth>270,"narrow pane can close a side chat");
        Press(workspace.HideButton);await Layout();
        Check(pane.SideButton.IsVisible,"main chat restored in narrow window");
        w.Width=width;
        foreach(var agent in MainWindow.Agents)
        {
            var local=w.Add(new PageState{Agent=agent,Kind=Kind.Chat,Session="main-"+agent,Title="Основной чат "+agent});
            local.Add("Вы","Исходный вопрос");local.Add(agent,"Ответ основной сессии");
            var tab=new SideTab();local.SideTabs.Add(tab);var branch=w.CreateSideChat(local,tab);branch.Draft="Уточнение";
            await w.Send(branch,new SideProbe(turn=>{
                Check(turn.Doc.Session==""&&turn.Prompt.Contains("Ответ основной сессии")&&turn.Prompt.EndsWith("Уточнение")&&
                    turn.Doc.History.Single().Text=="Уточнение",agent+" independent CLI with shared context");
                turn.SaveSession("side-"+agent);turn.Append("Ответ сбоку");return Task.CompletedTask;
            }));
            local.Add(agent,"Дополнение");branch.Draft="Ещё";
            await w.Send(branch,new SideProbe(turn=>{
                Check(turn.Doc.Session=="side-"+agent&&turn.Prompt.Contains("Дополнение")&&!turn.Prompt.Contains("Исходный вопрос")&&
                    local.Session=="main-"+agent,agent+" receives only new context in resumed side session");
                turn.Append("Готово");return Task.CompletedTask;
            }));
        }
        w.Pref.Dark=dark;w.ApplyTheme();
    }
}
