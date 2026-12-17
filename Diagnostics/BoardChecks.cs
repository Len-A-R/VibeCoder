using System.Windows.Automation;
using System.Windows.Threading;
using VibeCoder.Runtime;

namespace VibeCoder;

internal static partial class SelfTest
{
    static async Task BoardChecks(MainWindow w,CancellationToken cancel)
    {
        async Task Layout(){await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);w.UpdateLayout();}
        var project=Directory.CreateDirectory(Path.Combine(App.DataDir,"Orders")).FullName;
        File.WriteAllText(Path.Combine(project,"import.sql"),"SELECT COUNT(*) FROM orders;");
        w.Switch(project);w.Pref.Dark=false;w.ApplyTheme();w.Width=1440;w.Height=860;
        var folder=w.Catalog.Create(project,"Импорт заказов");
        var first=w.Add(new PageState{Agent="Codex",Kind=Kind.Chat,Title="Риски импорта",Direct=true});
        first.Add("Вы","Что проверить?");first.Add("Codex","# Риски\n\n- Дубли заказов\n- Неполный заказ");
        var second=w.Add(new PageState{Agent="Claude",Kind=Kind.Chat,Title="Защита данных",Direct=true});
        second.Add("Claude","# Решения\n\n- Уникальный индекс\n- Одна транзакция на заказ");
        var note=w.Add(new PageState{Kind=Kind.Note,Title="План проверки",Body="- Повторный импорт\n- Сбой при записи"});
        w.Pref.Jira="https://jira.invalid";
        var issue=w.Add(new PageState{Kind=Kind.Issue,Site=w.Pref.Jira,Ticket="DEMO-17",Title="Загрузка заказов",Body="Обработать повторную загрузку"});
        w.Catalog.Move(first,folder.Id);w.Catalog.Move(second,folder.Id);
        w.Catalog.Link(project,folder.Id,note,w.Pref.Jira,true);w.Catalog.Link(project,folder.Id,issue,w.Pref.Jira,true);
        w.Catalog.Save(w.Db);w.Flush();
        w.SelectCategory("maps",false);w.NewBoard(folder);await Layout();
        var board=(BoardPanel)w.Dock.ActiveContent;
        async Task Click(string label)
        {
            var b=Descendants<Button>(board).FirstOrDefault(b=>AutomationProperties.GetName(b)==label)
                ??throw new Exception("Missing button "+label);
            b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));await Layout();
        }
        async Task Pick()
        {
            var box=Descendants<CheckBox>(board).First(b=>b.IsEnabled&&b.IsChecked!=true);
            box.IsChecked=true;box.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));await Layout();
        }
        Check(Descendants<TextBox>(board).Any(b=>b.Text==folder.Title),"new map inherits group title");
        await Capture(w,"board-picker");
        await Click(first.Title);await Pick();await Click("‹ Диалоги");
        await Click(second.Title);await Pick();await Click("Заметки");await Pick();
        await Click("Создать карту");
        Check(board.Info?.Count==3&&board.Pane!=null,"build a project map with two agents and a note");
        var scene=board.Pane!.Scene;
        int Node(string name)=>scene.Map.Nodes.Single(n=>n.Title==name).Id;
        int fix=Node("Уникальный индекс"),risk=Node("Дубли заказов");
        await scene.Edit(new("link",fix,risk,"устраняет"));
        await scene.Edit(new("link",Node("Повторный импорт"),fix,"проверяет"));
        await scene.Edit(new("move",fix,X:14,Y:0));
        await Click("Добавить источники");await Click("Jira");await Pick();
        await Click("Файлы");await WaitForRepo(()=>Descendants<CheckBox>(board).Any(b=>AutomationProperties.GetName(b)=="import.sql"),"select project file",cancel);
        await Pick();await Click("Добавить");await Click("Закрепить");
        scene=board.Pane!.Scene;
        Check(board.Info is {Pinned:true,Count:5}&&scene.State.Links.Count==2&&scene.State.Offsets[fix].X==14,
            "append linked Jira issue and file without losing positions or links");
        scene.Select(fix);await Layout();await Capture(w,"project-map");
        TextBox Input(string caption)=>Descendants<TextBox>(board).First(t=>AutomationProperties.GetName(t)==caption);
        await Click("Добавить дочерний узел");
        Input("Название узла").Text="Проверить повторную загрузку";
        Input("Комментарий").Text="Повторить запрос после сбоя сети.";
        Input("Область").Text="Контроль качества";
        await Click("Зелёный");await Click("Готово");await Capture(w,"node-editor");
        await Click("Сохранить узел");
        int manual=scene.Selected;
        Check(scene.Map.Custom(manual)&&scene.State.Styles[manual] is {Icon:1,Color:2,Region:"Контроль качества"},
            "create user node with comment, icon, colour and area");
        await Click("Изменить узел");Input("Название узла").Text="Проверить повтор";await Click("Сохранить узел");
        await Click("Отменить действие · Ctrl+Z");
        Check(scene.Current.Title=="Проверить повторную загрузку","undo rename");
        await Click("Повторить действие · Ctrl+Y");
        Check(scene.Current.Title=="Проверить повтор","redo rename");
        await Click("Изменить узел");await Click("Удалить ветку");await Click("Подтвердить удаление ветки");
        Check(scene.State.Parents.Count==0&&scene.Selected==fix,"delete only manual nodes");
        await scene.Undo();await Layout();
        Check(scene.Current.Id==manual&&scene.State.Styles[manual].Comment.Contains("сети"),"undo deletion with metadata");
        await scene.Edit(new("style",fix,Style:new("Защита от дублей",Color:2,Icon:4,Region:"Контроль качества")));
        await scene.Edit(new("fold",fix));
        await Click("Найти на карте · Ctrl+F");
        Input("Поиск по узлам, комментариям и связям").Text="СБОЯ СЕТИ";await Layout();
        Check(scene.Selected==manual&&scene.Search("Уникальный индекс").Contains(fix),"search hidden comment and original text");
        await Click("Закрыть поиск");
        Check(scene.State.Folded.Contains(fix)&&scene.Selected==fix,"search preserves folded branches");
        await scene.Edit(new("fold",fix));scene.Select(manual);
        await Click("Раскладка и мини-карта");await Click("Сверху вниз");
        Check(scene.State.Arrangement=="vertical"&&scene.State.Offsets.Count==0,"switch to vertical layout");
        await Capture(w,"map-vertical");await scene.Undo();await Layout();
        Check(scene.State.Offsets[fix].X==14&&scene.State.Arrangement=="auto","undo layout restores offsets");
        await Click("Раскладка и мини-карта");await Click("Мини-карта");
        scene.Frame();await Layout();await Capture(w,"map-editor");
        Check(scene.Overview,"show overview navigator");
        foreach(var format in AnswerMapScene.Formats)
        {
            var bytes=AnswerMapScene.Export(scene.Map,scene.State,format.Extension);
            bool valid=format.Extension switch{
                "png"=>bytes[0]==137,"pdf"=>bytes.AsSpan().StartsWith("%PDF"u8),
                "svg"=>System.Xml.Linq.XDocument.Parse(System.Text.Encoding.UTF8.GetString(bytes)).Root?.Name.LocalName=="svg",
                _=>System.Text.Encoding.UTF8.GetString(bytes).Contains("Проверить повтор")};
            Check(valid,"export "+format.Name);
            File.WriteAllBytes(Path.Combine(Out,"map-export."+format.Extension),bytes);
        }
        scene.Select(fix);await Layout();
        w.SaveLayout("board-test");
        var id=board.Info!.Id;
        Check(w.Lookup(id)?.Title==folder.Title&&w.Navigation.Children.Count==1,"named map in project sidebar and document registry");
        await Click("Открыть источник");await Layout();await Layout();
        Check(w.Dock.ActiveContent is ChatPane pane&&Descendants<MarkdownView>(pane.ConversationScroll).Any(m=>m.Selection.Text.Contains("Уникальный индекс")),
            "jump from board to correct Claude answer");
        Check(w.Restore("board-test"),"restore saved project map layout");await Layout();
        Check(w.Dock.ActiveContent is BoardPanel {Info.Count:5},"restore project map tab");
        Check(((BoardPanel)w.Dock.ActiveContent).Pane!.Scene.Map.Nodes[manual].Title=="Проверить повтор","restore custom nodes after closing layout");
        if(File.Exists(Path.Combine(Out,"Server","VibeCoder.Server.exe")))
        {
            using var relay=w.link=new MainWindow.DeviceLink(w,"127.0.0.1",true,true,0,files:true);
            await relay.Start();
            await using var phone=new RemoteWorkspace(relay.Code);
            var snapshot=(await phone.Call(new("list"),cancel)).State!;
            var loaded=await phone.Call(new("board-open",BoardId:id),cancel);
            Check(snapshot.Boards?.Single().Id==id&&loaded.Board?.Parts.Length==5,"load named Windows board from a linked client");
            var remote=await phone.Call(new("board-edit",BoardId:id,Text:loaded.Board!.Stamp,Version:loaded.Board.Info.Version,
                Map:new("move",risk,X:30,Y:12)),cancel);
            Check(remote.Map?.Offsets[risk].Y==12&&((BoardPanel)w.Dock.ActiveContent).Pane!.Scene.State.Offsets[risk].Y==12,"live Windows board receives device changes");
        }
    }
}
