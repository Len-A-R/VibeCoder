using System.Windows.Automation;
using System.Windows.Threading;
using VibeCoder.Runtime;

namespace VibeCoder;

internal static partial class SelfTest
{
    static async Task MapSheetChecks(MainWindow w,CancellationToken cancel)
    {
        async Task Layout(){await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);w.UpdateLayout();}
        w.Width=1290;w.Height=790;
        w.SelectCategory("maps",false);
        var map=AnswerMap.Project("Выпуск продукта",[],[]);
        var state=map.Initial();
        foreach(var title in new[]{"Импорт заказов","Проверка данных","Пробный запуск"})
            state=map.Apply(state,new("create",0,Style:new(title)));
        await w.ImportBoardDocument(w.Pref.Folder,new("Выпуск продукта",state));await Layout();
        var board=(BoardPanel)w.Dock.ActiveContent;
        var home=board.Info!.Id;
        double Gap()=>board.ActualHeight-board.Pane!.ActualHeight;
        Check(board.ActualHeight>0&&Math.Abs(Gap())<1,"no reserved notice space on the first sheet");
        Button Find(string name)=>Descendants<Button>(board).First(b=>AutomationProperties.GetName(b)==name);
        async Task Click(string name){Find(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));await Layout();}
        await board.SheetCommand("rename",home,"Обзор");await Layout();
        await Click("Добавить лист");
        await WaitForRepo(()=>board.SheetInfo?.Id!=home&&board.Tabs.Length==2,"create sheet from dock",cancel);
        var field=Descendants<TextBox>(board).First(t=>AutomationProperties.GetName(t)=="Название листа");
        field.Text="Разработка";await Click("Сохранить название листа");
        string second=board.SheetInfo!.Id;
        Check(board.Info.Id==home&&board.Tabs[1].Title=="Разработка","sheet title independent of document tab");
        var pane=board.Pane!;
        await pane.Scene.Edit(new("create",0,Style:new("Прочитать файл")));
        await pane.Scene.Edit(new("create",0,Style:new("Сопоставить поля",Details:new(Progress:50))));
        var anchor=MapBinding.NewId();
        await pane.Scene.Edit(new("anchor",2,Label:anchor));
        Check(pane.Scene.State.FindAnchor(anchor)==2,"task anchor on second sheet");
        await board.SheetCommand("new",second,"Проверка");board.Pane!.CloseOverlay();await Layout();
        await board.GoSheet(home);await Layout();
        var link=new MapBinding(MapBinding.NewId(),"map",second,"Сопоставить поля",Node:anchor);
        await board.Pane!.Scene.Edit(new("bind",1,Binding:link));await board.Pane.RefreshLinks(false);await Layout();
        Check(board.Pane.Scene.State.Bindings().Count()==1,"binding on first sheet");
        board.Pane.Scene.FitMap();await Task.Delay(500,cancel);await Layout();
        await Capture(w,"sheets-overview");
        await board.Pane.Follow(1,link);await Layout();
        Check(board.SheetInfo!.Id==second&&board.Pane==pane&&pane.Scene.Selected==2,"follow link selects task in retained editor");
        Check(Math.Abs(Gap())<1,"no reserved notice space on a nested sheet");
        await Capture(w,"sheets-task");
        var nested=Descendants<BoardPanel>(board).Single();
        nested.Copied();await Layout();
        var message=Descendants<TextBlock>(board).Single(t=>t.Text=="Ссылка скопирована");
        Check(message.IsVisible&&message.ActualHeight>0&&Math.Abs(Gap()-message.ActualHeight)<1,"one notice row shared by document and sheet");
        await WaitForRepo(()=>Math.Abs(Gap())<1,"copy confirmation releases the entire row",cancel);
        pane.FileActions().Single(a=>a.Title=="Сохранить").Run!();
        await WaitForRepo(()=>Descendants<TextBlock>(board).Any(t=>t.Text=="Карта сохранена"&&t.IsVisible),"save confirmation is visible",cancel);
        await WaitForRepo(()=>Math.Abs(Gap())<1,"save confirmation releases the entire row",cancel);
        board.Pane.Scene.Browse(-1);await Layout();
        Check(board.SheetInfo!.Id==home,"back returns to overview");
        await Click("Все листы и задачи");await Capture(w,"sheets-list");board.Pane!.CloseOverlay();
        var file=await board.CaptureBook();
        Check(file!.Sheets!.Length==3&&file.Sheets[0].State.Bindings().Any(),"save as captures every sheet and link");
        await w.ImportBoardDocument(w.Pref.Folder,file);await Layout();
        var copy=(BoardPanel)w.Dock.ActiveContent;
        Check(copy.Info!.Id!=home&&copy.Tabs.Length==3,"reopened copy does not reuse project identifiers");
        await copy.Pane!.Follow(1,copy.Pane.Scene.State.Bindings().First().Binding);await Layout();
        Check(copy.Pane!.Scene.Selected==2&&copy.SheetInfo!.Id!=second,"copy follows local target");
        await using var agent=new GateAgent();
        var original=copy.Pane;original.BuildService=agent;
        var started=original.RunBuild(new(new("Claude","",false),"Продолжить"));
        await agent.Paused.Task.WaitAsync(TimeSpan.FromSeconds(10),cancel);
        await copy.GoSheet(copy.Info.Id);await Layout();
        Check(copy.Pane!=original&&original.ActiveCount==1&&copy.Pane!.Scene.State.Parents.Count==3,"switch while worker remains on its own sheet");
        agent.Continue.TrySetResult();await started;
        Check(copy.Pane!.Scene.State.Parents.Count==3&&original.Scene.State.Parents.Count>2,"worker writes only to the initial sheet");
        await copy.GoSheet(original.BuildKey);await Layout();
        Check(copy.Pane==original&&copy.Pane.Scene.State.Links.Count==1,"return to completed background work");
    }
}
