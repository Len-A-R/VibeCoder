using System.Windows.Automation;
using System.Windows.Threading;
using VibeCoder.Runtime;

namespace VibeCoder;

internal static partial class SelfTest
{
    static async Task BoardChecks(MainWindow w,CancellationToken cancel)
    {
        async Task Layout(){await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);w.UpdateLayout();}
        var example=new AnswerMap("# Что проверить дополнительно\n\n**Материал М2** — склад № 000001 «Склад материалов».\n\n- 2 единицы из 6 заказа А находятся в адресном резерве.\n- Свободная PN `PN14598-M2-FREE` — 10 шт.\n- Свободная SN `SN14598-M2-FREE` — 1 шт.\n- Без номерных карточек — 7 шт.\n\n**Материал М3** — проверка запаздывающей поставки и повторной закупки.\n\n- `Z14598-001` — утверждённая заявка, ожидается 6 шт.\n- `Z14598-002` — черновик на 7 шт.",DateTime.UnixEpoch,"Codex");
        var proof=example.Initial();
        Check(example.Nodes[1].Children.Count==4&&example.Nodes[6].Children.Count==2&&
            example.Nodes[3].Markup?.Runs.Any(r=>r.Mark==TopicMark.Code)==true,"M2 and M3 own four and two formatted list items");
        File.WriteAllBytes(Path.Combine(Out,"map-materials.png"),AnswerMapScene.Export(example,proof,"png"));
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
        w.SelectCategory("maps",false);await Layout();
        Check(w.NewBoardMenu.IsVisible&&w.NewBoardChoices().Select(c=>c.Label).SequenceEqual(
                ["Пустая карта","Из ответов агентов…","Из заметок, задач Jira и файлов…","Импорт XMind или FreeMind…"]),
            "the arrow next to «+» offers the other ways to start a map");
        int boardsBefore=ProjectMaps.List(w.Db,project,true).Length;
        w.NewBoard(folder);await Layout();
        var board=(BoardPanel)w.Dock.ActiveContent;
        await WaitForRepo(()=>board.Info!=null&&Descendants<Button>(board).Any(b=>AutomationProperties.GetName(b)==first.Title),"a group map is created at once and offers the group's dialogs",cancel);
        Check(board.Info is {Count:0} created&&created.Title==folder.Title&&ProjectMaps.List(w.Db,project,true).Length==boardsBefore+1&&
            !Descendants<TextBox>(board).Any(t=>AutomationProperties.GetName(t)=="Название карты"),
            "no form before the map: the group map exists and takes the group name");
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
        await Capture(w,"board-picker");
        await Click(first.Title);await Pick();await Click("‹ Диалоги");
        await Click(second.Title);await Pick();await Click("Заметки");await Pick();
        await Click("Добавить");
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
        async Task FileCommand(string title)
        {
            board.Pane!.FileActions().Single(m=>m.Title==title).Run!();await Layout();
        }
        Check(Descendants<Button>(board).Any(b=>AutomationProperties.GetName(b)=="Файл")&&
            board.Pane.FileActions().Where(m=>m.Title!="").Select(m=>m.Title).SequenceEqual(
                ["Создать карту…","Открыть карту…","Импорт…","Сохранить","Сохранить как…","Переименовать…","Экспорт…","История действий…","История версий…","Удалить карту…"]),
            "project file menu contains creation, opening, saving, renaming, export and deletion");
        var originalBoard=board;
        await FileCommand("Создать карту…");
        board=(BoardPanel)w.Dock.ActiveContent;
        Check(board!=originalBoard,"new map opens in a separate tab");
        await WaitForRepo(()=>board.Info!=null&&Descendants<TextBox>(board).Any(t=>AutomationProperties.GetName(t)=="Название на карте"&&t.IsKeyboardFocused),
            "an empty map is created at once with its central topic in edit",cancel);
        await Capture(w,"map-new");
        Check(board.Info!.Title=="Новая карта 2"||board.Info.Title=="Новая карта","a new map gets a free default name: "+board.Info.Title);
        var naming=Input("Название на карте");
        Check(naming.SelectedText==board.Info.Title,"the default name is selected for typing over it");
        naming.Text="План запуска";
        naming.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,PresentationSource.FromVisual(w),0,
            System.Windows.Input.Key.Enter){RoutedEvent=System.Windows.Input.Keyboard.KeyDownEvent});
        await WaitForRepo(()=>board.Info?.Title=="План запуска"&&!board.Pane!.Scene.Saving,"the central topic names the map",cancel);
        Check(board.Pane!.Scene.Map.Nodes[0].Title=="План запуска"&&board.Pane.BoardTitle=="План запуска"&&
            (board.DataContext as PageState)?.Title=="План запуска","tab, File menu and topic show the typed name");
        await FileCommand("Переименовать…");Input("Название карты").Text="План выпуска";await Click("Сохранить название");
        Check(board.Info.Title=="План выпуска"&&board.Pane!.Scene.Map.Nodes[0].Title=="План выпуска","File rename also renames a renamed central topic");
        await FileCommand("Переименовать…");Input("Название карты").Text="План запуска";await Click("Сохранить название");
        string scratchId=board.Info!.Id;
        var sample=board.Pane!.Scene;
        foreach(var (parent,title,structure) in new (int,string,int)[]{
            (0,"Источник",3),(0,"Проверки",1),(0,"Результат",4),
            (1,"Файлы",1),(1,"API",3),(4,"Формат",0),(4,"Кодировка",0),(5,"Ответ",0),
            (2,"Дубликаты",3),(2,"Целостность",1),(9,"Запись",0),(9,"Повтор",0),(10,"Откат",0),
            (3,"Статистика",1),(3,"Отчёт",1),(14,"Период",0),(15,"Сводка",0)})
        {
            await sample.Edit(new("create",parent,Style:new(title,Design:new(Structure:structure))));
            board.Pane.Dismiss();
        }
        await sample.Edit(new("arrange",Label:"tree"));sample.Frame();await Layout();
        await Capture(w,"map-mixed");
        Check(sample.Map.Nodes.Count==18&&sample.Error=="","mixed directions with three different parent structures");
        Check(sample.Position(4).X<sample.Position(5).X&&sample.Position(9).Y<sample.Position(10).Y,
            "mixed layouts retain sibling order after spacing");
        foreach(var n in sample.Map.Nodes.Skip(1))
        {
            var route=sample.BranchRoute(n.Id);
            Check(route!=null&&!Enumerable.Range(1,63).Select(i=>route.At(i/64f)).Any(p=>
                sample.Map.Nodes.Any(o=>o.Id!=n.Id&&o.Id!=n.Parent&&sample.Box(o.Id).Contains(p.X,p.Y))),
                "mixed connector avoids other cards · "+n.Title);
        }
        var fullTitle="Тестовые данные созданы в DVLP и прошли проверку. Сопоставьте количество строк до и после импорта, затем проверьте итоговый отчёт.";
        await sample.Edit(new("style",1,Style:sample.State.Styles[1] with{Title=fullTitle}));
        await sample.Edit(new("style",2,Style:sample.State.Styles[2] with{Title="Откройте раздел «Снабжение» и проверьте варианты заявок для выбранного подразделения.",
            Design=new(Structure:1,Width:218,Text:new(Size:15)),Details=new(Tag:"Проверка")}));
        await sample.Edit(new("style",3,Style:sample.State.Styles[3] with{Title="Рекомендую начать с варианта № 68 и сравнить результаты расчёта."}));
        sample.ClearSelection();sample.Frame();await Layout();
        Check(sample.Caption(1) is {Lines.Length:>2} lines&&string.Join(" ",lines.Lines)==fullTitle&&
            sample.Card(1).Width>AnswerMap.Width&&sample.Card(1).Height>AnswerMap.Height,"full long title wraps without ellipsis");
        Check(sample.Card(2).Title.Width==218&&sample.Card(2).Title.Height>AnswerMap.Height,"manual width wraps and grows vertically");
        Check(sample.Map.Nodes.All(a=>sample.Map.Nodes.All(b=>a.Id==b.Id||!sample.Box(a.Id).IntersectsWith(sample.Box(b.Id)))),
            "auto-sized topics do not overlap in mixed layout");
        await Capture(w,"map-auto-size");
        int draftRevision=sample.State.Revision;
        var beforeWidth=sample.Card(4).Width;
        sample.QuickTitle(4);await Layout();
        Input("Название на карте").Text=fullTitle;await Layout();
        Check(sample.Card(4).Width>beforeWidth&&sample.Card(4).Height>AnswerMap.Height&&sample.State.Revision==draftRevision,
            "typing grows a topic on the canvas without saving partial edits");
        board.Pane.Dismiss();sample.ClearSelection();await Layout();
        Check(sample.Card(4).Width==beforeWidth&&sample.Map.Nodes[4].Title=="Файлы","cancel restores the original size");
        await Click("Раскладка и мини-карта");
        await Click("Подгонять узлы под текст");
        Check(!sample.State.Design.AutoSize&&sample.Caption(1)==null&&sample.Current.Id==0,"switch to compact captions");
        await Click("Подгонять узлы под текст");
        Check(sample.State.Design.AutoSize&&sample.Caption(1) is {} restored&&string.Join(" ",restored.Lines)==fullTitle,
            "restoring automatic size reveals the original text");
        await Capture(w,"map-auto-setting");
        await Click("Скрыть панель карты");
        var raw=new AnswerMap("# Тест\n\n- "+new string('Ж',340)+"🧭",DateTime.UnixEpoch,"Codex");
        var longScene=new AnswerMapScene(raw,new(),false,_=>throw new NotSupportedException());
        Check(string.Concat(longScene.Caption(1)!.Lines)==raw.Nodes[1].Title&&longScene.Caption(1)!.Lines.All(line=>!char.IsHighSurrogate(line[^1])),
            "long unbroken identifiers and emoji survive wrapping");
        Check(System.Text.Encoding.UTF8.GetString(AnswerMapScene.Export(sample.Map,sample.State,"md")).Contains("итоговый отчёт"),
            "full title reaches map export");
        var md="**Материал М2** — склад № 000001 «Склад материалов»";
        await sample.Edit(new("style",1,Style:sample.State.Styles[1] with{Title=md}));
        await sample.Edit(new("style",4,Style:sample.State.Styles[4] with{Title="Свободная PN `PN14598-M2-FREE` — 10 шт."}));
        await sample.Edit(new("style",5,Style:sample.State.Styles[5] with{Title="*Проверить* [заявку](https://example.org)"}));
        sample.ClearSelection();sample.Frame();await Layout();
        Check(sample.Caption(1)?.Rich?.First().First().Run.Mark==TopicMark.Bold&&
            sample.Caption(4)!.Rich!.SelectMany(r=>r).Any(p=>p.Run.Mark==TopicMark.Code)&&
            sample.Caption(5)!.Rich!.SelectMany(r=>r).Any(p=>p.Run.Url=="https://example.org"),
            "formatted text uses measured bold, code and link runs");
        Check(System.Text.Encoding.UTF8.GetString(AnswerMapScene.Export(sample.Map,sample.State,"md")).Contains(md),"Markdown survives export");
        await Capture(w,"map-markdown");
        sample.QuickTitle(1);await Layout();
        Check(Input("Название на карте").Text==md,"rename preserves editable Markdown syntax");
        board.Pane.Dismiss();
        async Task DragBranch(int topic,int target,float height,string? screenshot=null)
        {
            var a=sample.Position(topic);
            var box=sample.Box(target);
            var b=sample.Screen(new(box.MidX,box.Top+height*box.Height));
            sample.Press(a.X,a.Y);sample.Move(b.X,b.Y);
            if(screenshot!=null)await Capture(w,screenshot);
            sample.Release(b.X,b.Y);await Layout();
        }
        var floatStart=sample.Position(8);
        var floatEnd=sample.Screen(new((float)sample.Box(0).Left-200,sample.Box(0).MidY-120));
        sample.Press(floatStart.X,floatStart.Y);sample.Move(floatEnd.X,floatEnd.Y);
        Check(sample.Position(8)==floatStart,"drag preview leaves original topic in place");
        sample.Release(floatEnd.X,floatEnd.Y);await Layout();
        Check(sample.State.Floating.ContainsKey(8)&&sample.Current.Parent==0,"drop on empty canvas detaches topic");
        await DragBranch(8,5,.5f);
        Check(!sample.State.Floating.ContainsKey(8)&&sample.Current.Parent==5,"reattach a floating topic");
        await DragBranch(4,10,.5f,"map-drop");
        Check(sample.Map.Nodes[4].Parent==10&&sample.Map.Nodes[6].Parent==4&&sample.Selected==4,"drag to reparent with children");
        await DragBranch(4,13,.1f);
        Check(sample.Map.Nodes[10].Children.SequenceEqual([4,13]),"drop near edge to reorder");
        await sample.Reorder(1);
        Check(sample.Map.Nodes[10].Children.SequenceEqual([13,4]),"reorder selected branch");
        await sample.CopySelection(false);sample.Select(3);await sample.PasteSelection();await Layout();
        Check(sample.Current.Parent==3&&sample.Current.Children.Count==2&&sample.Map.Nodes.Count==21,"clipboard copies an intact branch");
        await sample.CopySelection(true);await Layout();
        Check(sample.Map.Nodes.Count==18,"cut removes subtree in one step");
        sample.Select(5);await sample.PasteSelection();await Layout();
        Check(sample.Current.Parent==5&&sample.Current.Children.Count==2,"paste cut under new parent");
        await sample.Undo();await sample.Undo();await Layout();
        Check(sample.Map.Nodes.Count==21&&sample.Map.Nodes[18].Parent==3,"undo cut and paste");
        sample.Choose([6,7,8]);await sample.ArrangeSelection("left");
        Check(Math.Abs(sample.Box(6).Left-sample.Box(8).Left)<.01,"align left edges of different branches");
        await sample.ArrangeSelection("vertical");
        var aligned=new[]{6,7,8}.Select(sample.Box).OrderBy(b=>b.Top).ToArray();
        Check(Math.Abs((aligned[1].Top-aligned[0].Bottom)-(aligned[2].Top-aligned[1].Bottom))<.01,"space topics by equal clear gaps");
        await sample.Undo();await sample.Undo();await Layout();
        var areaId=Guid.NewGuid().ToString("N");
        await sample.Edit(new("draw-zone",Zone:new(areaId,"Тестовая зона",-380,-115,167,90)));
        board.Pane.Dismiss();
        await sample.Edit(new("metadata",5,Style:new(Details:new(Sticker:"★"))));
        await sample.Edit(new("link",1,3,"Проверить",Route:new(4,4,new(-450,-350),new(-450,200))));
        sample.SetRelations(view:RelationView.All);
        sample.Frame();sample.Select(6);await Layout();
        void AddPart(SkiaSharp.SKPoint point)
        {
            var p=sample.Screen(point);sample.Press(p.X,p.Y,true);sample.Release(p.X,p.Y);
        }
        var zoneBox=AnswerMapScene.ZoneCaption(sample.State.Zones.Single());
        AddPart(new(zoneBox.MidX,zoneBox.MidY));
        Check(sample.AlignCount==2&&sample.Mixed&&sample.PickedObjects().Zones.Single()==areaId,"Ctrl selects topic and zone");
        var originalTopic=sample.Box(6);var originalZone=sample.State.Zones.Single();
        var pickPoint=sample.Screen(new(originalTopic.MidX,originalTopic.MidY));
        sample.Press(pickPoint.X,pickPoint.Y);sample.Move(pickPoint.X+25,pickPoint.Y-12);
        sample.Release(pickPoint.X+25,pickPoint.Y-12);await Layout();
        Check(Math.Abs((sample.State.Zones.Single().X-originalZone.X)-(sample.Box(6).Left-originalTopic.Left))<.01&&
            sample.State.Zones.Single().X>originalZone.X,"drag mixed topics and zones together");
        await sample.Undo();sample.Select(6);AddPart(new(zoneBox.MidX,zoneBox.MidY));
        await sample.ArrangeSelection("top");
        Check(Math.Abs(sample.State.Zones.Single().Y-sample.Box(6).Top)<.01,"align a zone and a topic");
        await sample.Undo();sample.Select(6);AddPart(new(zoneBox.MidX,zoneBox.MidY));
        // Direct manipulation of stickers is available at the detailed scale.
        sample.Travel(sample.Viewport with{Zoom=1},animate:false);
        var star=sample.InsideBox(5,sample.Card(5).Items.First().Box);
        AddPart(new(star.MidX,star.MidY));
        var edge=sample.State.Links.Single();
        var edgeLabel=sample.LinkLabel(sample.PathFor(edge)!,edge.Label);
        AddPart(new(edgeLabel.MidX,edgeLabel.MidY));await Layout();
        Check(sample.ObjectCount==4&&sample.PickedObjects() is {Links.Length:1,Art.Length:1,Zones.Length:1},
            "mixed selection of a topic, zone, sticker and relation");
        await Capture(w,"map-heterogeneous");
        await Click("Удалить выделенные ветки");await Click("Подтвердить удаление выделения");
        Check(sample.State.Zones.Count==0&&sample.State.Links.Count==0&&sample.Card(5).Items.Count==0&&sample.Map.Nodes.Count==20,
            "delete heterogeneous selection atomically");
        await sample.Undo();await Layout();
        Check(sample.State.Zones.Count==1&&sample.State.Links.Count==1&&sample.Card(5).Items.Count==1&&sample.Map.Nodes.Count==21,
            "single undo restores heterogeneous objects");
        var copyBytes=board.Pane.DocumentBytes();
        var copyDocument=MapFiles.Load(copyBytes,"vmap",out _);
        Check(copyDocument.Root().Edited(copyDocument.State).Nodes.Count==21&&copyDocument.State.Zones.Count==1,
            "native editable copy of rearranged branches");
        await sample.Edit(new("style",6,Style:sample.State.Styles[6] with{Title="До восстановления"}));
        await FileCommand("История версий…");await Capture(w,"map-versions");
        var restoreButton=Descendants<Button>(board).First(b=>AutomationProperties.GetName(b).StartsWith("Версия "));
        restoreButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));await Layout();
        await Click("Подтвердить восстановление");
        Check(board.Pane!.Scene.Map.Nodes[6].Title!="До восстановления"&&board.Pane.Scene.State.Zones.Count==1,"restore an earlier map from version dialog");
        await FileCommand("Открыть карту…");
        Input("Поиск по названию карты").Text="заказов";await Layout();await Capture(w,"map-open");
        await Click(folder.Title);
        Check(w.Dock.ActiveContent==originalBoard,"open existing map tab by title");
        w.Open(w.Lookup(scratchId)!);await Layout();
        await FileCommand("Удалить карту…");await Click("Оставить карту");
        Check(w.Lookup(scratchId)!=null,"cancel deletion keeps map");
        await FileCommand("Удалить карту…");await Click("Подтвердить удаление карты");
        Check(w.Lookup(scratchId)==null,"delete only the confirmed map");
        board=originalBoard;w.Open(w.Lookup(board.Info!.Id)!);await Layout();
        await FileCommand("Экспорт…");
        Check(AnswerMapScene.Formats.All(f=>Descendants<Button>(board).Any(b=>AutomationProperties.GetName(b)=="Сохранить "+f.Name)),
            "all export formats available from File");
        await Click("Закрыть");
        async Task EndName(string label="Название на карте")
        {
            var input=Input(label);
            Check(input.SelectedText==input.Text&&input.Text.Length>0,"new caption selected in editor · "+label);
            input.RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent));await Layout();
        }
        await Click("Добавить дочерний узел");
        Check(scene.Current.Title=="Новый узел 1"&&scene.Current.Parent==fix&&scene.EditingNode==scene.Selected,
            "plus creates a named child immediately");
        int fresh=scene.Selected;await EndName();
        var version=board.Info!.Version;
        await FileCommand("Сохранить");
        Check(board.Info!.Version!=version&&scene.Selected==fresh&&scene.CanUndo,"save preserves selection and undo history");
        await FileCommand("Переименовать…");
        var rename=Input("Название карты");
        Check(rename.ActualWidth<368&&rename.SelectedText==folder.Title&&!board.Pane!.CanvasView.IsEnabled,
            "compact rename modal selects current title and blocks canvas");
        await Capture(w,"map-rename-board");
        rename.Text="   ";await Click("Сохранить название");
        Check(board.Info.Title==folder.Title&&!board.Pane!.CanvasView.IsEnabled,"empty rename stays in dialog");
        rename.Text="Проверка импорта";await Click("Сохранить название");
        Check(board.Info.Title=="Проверка импорта"&&scene.Map.Nodes[0].Title==board.Info.Title&&scene.Selected==fresh&&scene.CanUndo,
            "rename preserves active scene and undo history");
        await FileCommand("Переименовать…");Input("Название карты").Text=folder.Title;await Click("Сохранить название");
        Check(board.Pane!.CanvasView.IsEnabled&&scene.Map.Nodes[0].Title==folder.Title,"rename restores keyboard access");
        board.Pane.Inline(fresh,true,true);await Layout();
        Check(scene.Current.Title=="Новый узел 2"&&scene.Current.Parent==fix&&scene.Map.Nodes[fix].Children.Last()==scene.Selected,
            "sibling appears immediately after the selected topic");
        await EndName();
        await scene.Undo();await Layout();
        board.Pane.NodeEditor(false);await Layout();
        Input("Название узла").Text="Проверить повторную загрузку";
        Input("Комментарий").Text="Повторить запрос после сбоя сети.";
        Input("Область").Text="Контроль качества";
        await Click("Зелёный");await Click("Готово");await Capture(w,"node-editor");
        await Click("Сохранить узел");
        int manual=scene.Selected;
        Check(scene.Map.Custom(manual)&&scene.State.Styles[manual] is {Icon:1,Color:2,Region:"Контроль качества"},
            "create user node with comment, icon, colour and area");
        board.Pane.NodeEditor(false);await Layout();Input("Название узла").Text="Проверить повтор";await Click("Сохранить узел");
        await Click("Отменить действие · Ctrl+Z");
        Check(scene.Current.Title=="Проверить повторную загрузку","undo rename");
        await Click("Повторить действие · Ctrl+Y");
        Check(scene.Current.Title=="Проверить повтор","redo rename");
        board.Pane.NodeEditor(false);await Layout();await Click("Удалить ветку");await Click("Подтвердить удаление ветки");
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
        bool PanelOpen()=>Descendants<Button>(board).Any(b=>AutomationProperties.GetName(b)=="Скрыть панель карты");
        Check(!PanelOpen(),"selection, search and editing never open the side panel");
        var narrowMap=new AnswerMap("# Старт\\n\\n- Первое\\n- Второе\\n- Третье\\n- Четвёртое\\n- Пятое".Replace("\\n","\n"),DateTime.Now,"Codex");
        var narrowState=narrowMap.Initial();
        var narrowScene=new AnswerMapScene(narrowMap,narrowState,true,e=>Task.FromResult(narrowState=narrowMap.Apply(narrowState,e)));
        narrowScene.Resize(340,280);await narrowScene.Edit(new("child",5));
        Check(narrowScene.Position(narrowScene.Selected).Y+27*narrowScene.Scale<=280,"new node fully visible on phone");
        narrowScene.Frame();
        Check(narrowScene.Position(narrowScene.Selected).Y+27*narrowScene.Scale<280-56,"fit avoids the floating zoom strip");
        narrowScene.EditingNode=narrowScene.Selected;
        float oldScale=narrowScene.Scale;
        narrowScene.Resize(340,132);
        Check(narrowScene.Scale==oldScale&&narrowScene.Position(narrowScene.Selected).Y+27*oldScale<=132,"keyboard keeps rename target visible without shrinking the map");
        var newModes=AnswerMapPane.Structures.Take(6).ToArray();
        await Click("Раскладка и мини-карта");
        Check(PanelOpen()&&!Descendants<Button>(board).Any(b=>b.Content as string=="Свойства"),"sidebar contains only map and style");
        var zoomControl=Descendants<Button>(board).Single(b=>AutomationProperties.GetName(b)=="Ввести масштаб");
        var beforePan=zoomControl.TranslatePoint(new Point(),board.Pane.CanvasView);
        scene.Pan(25,18);await Layout();
        Check(beforePan==zoomControl.TranslatePoint(new Point(),board.Pane.CanvasView)&&beforePan.Y>scene.ViewHeight-70&&
              beforePan.X>scene.ViewWidth-220,"zoom strip fixed at bottom right of canvas");
        scene.Pan(-25,-18);scene.Frame();await Layout();
        await Click("Виды карты");await Click("Расположение веток");
        await Option("Направление ветвей",(int)MapDirection.Left);
        Check(scene.State.Design.Direction==MapDirection.Left&&scene.State.Offsets[fix].X==14,"change direction without discarding offsets");
        await Capture(w,"map-directions");
        await scene.Undo();await Layout();
        Check(scene.State.Design.Direction==MapDirection.Auto,"undo direction change");
        foreach(var mode in newModes)
        {
            await Click(mode.Title);await Layout();
            Check(scene.State.Arrangement==mode.Key,"switch map to "+mode.Key);
            var reopened=new AnswerMapScene(scene.Map,scene.State,false,_=>throw new NotSupportedException());
            reopened.Resize(360,325);
            Check(scene.Map.Layout(scene.State,true).Keys.All(id=>{
                var p=reopened.Position(id);
                return p.X>=91*reopened.Scale&&p.X<=360-91*reopened.Scale&&p.Y>=27*reopened.Scale&&p.Y<=325-27*reopened.Scale;
            }),"saved structure fits narrow window "+mode.Key);
            await Capture(w,"map-"+mode.Key);
            var shot=AnswerMapScene.Export(scene.Map,scene.State,"png");
            File.WriteAllBytes(Path.Combine(Out,"structure-"+mode.Key+".png"),shot);
            await scene.Undo();await Layout();
        }
        await Click("Сверху вниз");
        Check(scene.State.Arrangement=="vertical"&&scene.State.Offsets.Count==0,"switch to vertical layout");
        await Capture(w,"map-vertical");await scene.Undo();await Layout();
        Check(scene.State.Offsets[fix].X==14&&scene.State.Arrangement=="auto","undo layout restores offsets");
        await Click("Интеллект-карта");await Layout();
        Check(!Descendants<Button>(board).Any(b=>b.Content as string is "+ Узел" or "Изменить" or "Выбрать группу" or "Связать" or "Удалить"),"single selection has no duplicate action row");
        scene.Select(fix);await Layout();
        var firstPoint=scene.Position(manual);
        scene.Press(firstPoint.X,firstPoint.Y,true);scene.Release(firstPoint.X,firstPoint.Y);
        await Layout();
        Check(scene.SelectionCount==2&&scene.Selection.Contains(fix),"Ctrl-click selects several cards");
        await Click("Объединить в область · Ctrl+Shift+B");await EndName("Название группы");
        Check(scene.SelectedRegion=="Группа 1"&&scene.State.Styles[manual].Region=="Группа 1"&&scene.State.Styles[fix].Region=="Группа 1",
            "one boundary edit for two selected nodes");
        await Click("Стиль выделения");await Layout();await Capture(w,"map-multi");
        var prev=scene.State;
        var point=scene.Position(fix);scene.Press(point.X,point.Y);
        scene.Move(point.X+17,point.Y+18);scene.Release(point.X+17,point.Y+18);
        await Layout();
        Check(scene.SelectionCount==2&&scene.State.Offsets[fix]==scene.State.Offsets[manual],"drag selected set in a single transaction");
        await scene.Undo();await Layout();
        Check(scene.State.Offsets.Count==prev.Offsets.Count,"undo group move in one step");
        scene.Select(fix);scene.Step(1,true);await Layout();
        Check(scene.SelectionCount==2&&scene.Selection.Contains(manual),"extend selection in visible tree order");
        await Click("Удалить выделенные ветки");await Click("Подтвердить удаление выделения");
        Check(scene.Map.Nodes[fix].Omitted&&scene.State.Parents.Count==0&&scene.State.Links.Count==0&&second.History.Single().Text.Contains("Уникальный индекс"),
            "bulk delete mixed source and custom trees without changing the chat");
        await scene.Undo();await Layout();
        Check(!scene.Map.Nodes[fix].Omitted&&scene.State.Parents.Count==1&&scene.State.Links.Count==2,"undo restores complete mixed selection");
        scene.Select(fix);await Layout();
        var p1=scene.Position(fix);var p2=scene.Position(manual);
        double x1=Math.Min(p1.X,p2.X)-110*scene.Scale,x2=Math.Max(p1.X,p2.X)+110*scene.Scale;
        double y1=Math.Min(p1.Y,p2.Y)-32*scene.Scale,y2=Math.Max(p1.Y,p2.Y)+32*scene.Scale;
        scene.Press(x1,y1,false,true);scene.Move(x2,y2);scene.Release(x2,y2);await Layout();
        Check(scene.Selection.Contains(fix)&&scene.Selection.Contains(manual),"drag rectangle around the selected cards");
        scene.ClearSelection();
        await Click("Выделить несколько узлов или протянуть рамку");
        foreach(int node in new[]{fix,manual})
        {
            var p=scene.Position(node);scene.Press(p.X,p.Y);scene.Release(p.X,p.Y);await Layout();
        }
        Check(scene.SelectionCount==2,"touch selection can pick individual nodes");
        scene.ClearSelection();scene.QuickTitle(manual);await Layout();
        var inline=Input("Название на карте");
        foreach(double scale in new[]{.78,1.15})
        {
            scene.Zoom(scale/scene.Scale);await Layout();
            var titleBox=scene.TitleBox(manual);var center=scene.Screen(new(titleBox.MidX,titleBox.MidY));
            Check(Math.Abs(inline.Width-AnswerMap.Width*scene.Scale)<.01&&Math.Abs(inline.Height-AnswerMap.Height*scene.Scale)<.01&&
                Math.Abs(Canvas.GetLeft(inline)+inline.Width/2-center.X)<.01&&Math.Abs(Canvas.GetTop(inline)+inline.Height/2-center.Y)<.01&&
                Math.Abs(inline.FontSize-13*scene.Scale)<.01&&inline.FontWeight==FontWeights.Bold,
                "inline editor preserves bounds and type at scale "+scale);
        }
        scene.Select(manual,true);await Layout();await Capture(w,"map-rename");
        inline.Text="Проверить выгрузку";inline.RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent));await Layout();
        Check(scene.Current.Title=="Проверить выгрузку","edit title directly on map");
        await scene.Undo();await Layout();await scene.Undo();await Layout();await scene.Undo();await Layout();
        await Click("Виды карты");await Click("Интеллект-карта");await Layout();
        await Click("Раскладка и мини-карта");
        Check(!PanelOpen(),"second toolbar click closes the sidebar");
        scene.Frame();await Layout();await Capture(w,"map-workspace");
        await scene.Undo();await Layout();
        scene.ClearSelection();await Click("Раскладка и мини-карта");await Click("Переключить мини-карту");
        scene.Frame();await Layout();await Capture(w,"map-editor");
        Check(scene.Overview,"show overview navigator");
        await Click("Переключить мини-карту");await Click("Скрыть панель карты");
        var selectedPair=new[]{risk,Node("Неполный заказ")};
        scene.Choose(selectedPair);await Layout();
        await Click("Сводка выбранных узлов");
        int summaryId=scene.Selected;
        Check(scene.SelectedSummary?.Title=="Сводка"&&scene.Selection.SequenceEqual([summaryId])&&!PanelOpen(),
            "summary appears as a selected node without opening a form");
        Check(scene.EditingNode==summaryId&&Input("Название на карте").SelectedText=="Сводка","automatic summary editing");
        await Capture(w,"map-summary-edit");
        var summaryTitle=Input("Название на карте");summaryTitle.Text="Риски импорта";
        summaryTitle.RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent));await Layout();
        Check(scene.SelectedSummary?.Title=="Риски импорта"&&scene.Current.Title=="Риски импорта","rename summary directly on canvas");
        var pos=scene.Position(summaryId);
        scene.Press(pos.X,pos.Y);scene.Move(pos.X+23,pos.Y+11);scene.Release(pos.X+23,pos.Y+11);await Layout();
        Check(scene.State.Offsets.ContainsKey(summaryId),"move summary like a topic");
        await scene.Undo();await Layout();
        scene.Select(summaryId);scene.StartLink();scene.Select(fix);await Layout();
        Check(scene.State.Links.Any(l=>l.From==summaryId&&l.To==fix)&&scene.EditingLink!=null,"edit a new link immediately");
        board.Pane.Dismiss();
        await scene.Undo();await Layout();
        scene.Choose([Node("Повторный импорт"),Node("Сбой при записи")]);await Layout();
        await Click("Добавить зону");
        Check(scene.ChosenZone?.Title=="Зона 1"&&!PanelOpen(),"one click inserts a selected free zone");await EndName("Название зоны");
        await scene.Undo();await Layout();
        scene.DrawZoneMode();scene.Press(160,280);scene.Move(780,450);scene.Release(780,450);await Layout();
        var zone=scene.State.Zones.Single();
        Check(zone.Title=="Зона 1","draw a named zone");await EndName("Название зоны");
        var caption=AnswerMapScene.ZoneCaption(zone);var tag=scene.Screen(new(caption.MidX,caption.MidY));
        scene.Press(tag.X,tag.Y);scene.Release(tag.X,tag.Y);await Layout();
        var zoneTitle=Input("Название зоны");zoneTitle.Text="Импорт";zoneTitle.RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent));await Layout();
        Check(scene.State.Zones.Single().Title=="Импорт","rename standalone zone by clicking its label");
        scene.Select(fix);await Layout();await Click("Ярлык узла");
        Check(scene.State.Styles[fix].Details?.Tag=="Ярлык"&&!PanelOpen(),"one click adds tag");
        Input("Ярлык").Text="Обязательно";await Click("Применить к узлам");
        await Click("Длительность и прогресс");
        Check(scene.State.Styles[fix].Details is {Minutes:60,Progress:0}&&!PanelOpen(),"one click adds task");
        Input("Длительность").Text="3";await Click("75%");
        await Capture(w,"map-duration");await Click("Применить к узлам");
        Check(scene.State.Summaries.Single().Members.Length==2&&scene.State.Styles[fix].Details is {Tag:"Обязательно",Minutes:180,Progress:75}&&
              scene.State.Zones.Single().Title=="Импорт","independent summary, zone, task and tag");
        Check(scene.State.Styles[manual].Region!=""&&scene.State.Styles[manual].Comment.Contains("сети"),"task does not replace existing annotations");
        scene.Frame();await Layout();await Capture(w,"map-topics");
        board.Pane.InsertDetail("Стикер");await Layout();
        Check(!PanelOpen()&&scene.Card(fix).Items.Count==0&&Descendants<Border>(board).Any(b=>AutomationProperties.GetName(b)=="Стикеры"),
            "sticker insertion opens the library without placing a sticker");
        Check(board.Pane.Dismiss(),"Esc closes the sticker library");
        foreach(string kind in new[]{"Заметка","Иллюстрация","Ссылка"})
        {
            board.Pane.InsertDetail(kind);await Layout();
            Check(!PanelOpen()&&kind switch{
                "Заметка"=>scene.State.Styles[fix].Comment=="Заметка",
                "Иллюстрация"=>scene.SelectedArt?.Art.Kind=="illustration",
                _=>scene.Card(fix).Buttons.Any(b=>b.Kind=="url")},"immediate insertion "+kind);
            Check(board.Pane.Dismiss(),"insertion opens editor · "+kind);
            await scene.Undo();await Layout();
        }
        board.Pane.InsertDetail("Список дел");await Layout();
        Check(scene.Card(fix).Tasks.Single().Text=="Новое дело"&&!PanelOpen(),"checklist on canvas without a form");
        Input("Список дел").Text="Собрать\nПроверить";
        await Click("Применить к узлам");
        var todo=scene.InsideBox(fix,scene.Card(fix).Tasks.First().Box);
        var pointTask=scene.Screen(new(todo.Left+8,todo.MidY));
        scene.Press(pointTask.X,pointTask.Y);scene.Release(pointTask.X,pointTask.Y);await Layout();
        Check(scene.State.Styles[fix].Details!.Checklist.StartsWith("[x] "),"checklist items toggle on the canvas");
        board.Pane.InsertDetail("Уравнение");await Layout();
        Check(scene.State.Styles[fix].Details!.Formula!=""&&!PanelOpen(),"formula added without a form");
        Input("Уравнение").Text="x² + y² = 1";await Click("Применить к узлам");
        Check(scene.State.Styles[fix].Details!.Formula.Contains("²"),"attach equation");
        board.Pane.BatchColor();await Layout();await Capture(w,"map-palette");await Click("Зелёный");
        var imageData=await File.ReadAllBytesAsync(Path.Combine(Out,"map-duration.png"),cancel);
        var media=await MapMedia.Store(new MemoryStream(imageData),"map.png","image");
        var attachment=await MapMedia.Store(new MemoryStream("README"u8.ToArray()),"plan.txt","file");
        var detail=scene.State.Styles[manual].Details??new();
        await scene.Edit(new("metadata",manual,Style:new(Details:detail with{Media=[media,attachment]})));
        Check(File.Exists(MapMedia.FilePath(media)+".png")&&File.ReadAllText(MapMedia.FilePath(attachment))=="README",
            "store local image with thumbnail and attachment separately");
        await Click("Скрыть панель карты");
        scene.Travel(scene.Viewport with{Zoom=1},animate:false);
        var noteBox=scene.InsideBox(manual,scene.Card(manual).Buttons.Single(b=>b.Kind=="note").Box);
        var noteIcon=scene.Screen(new(noteBox.MidX,noteBox.MidY));
        scene.Press(noteIcon.X,noteIcon.Y);scene.Release(noteIcon.X,noteIcon.Y);await Layout();
        await Click("Изменить заметку");await Layout();await Capture(w,"map-note");
        Check(Input("Текст заметки").Text.Contains("сети"),"note opens anchored at node");
        await Click("Сохранить заметку");
        await scene.Edit(new("route",fix,risk,Route:new(4,4,new(-80,-30),new(-74,12))));
        var imageBox=scene.InsideBox(manual,scene.Card(manual).Items.Single().Box);
        var grab=scene.Screen(new(imageBox.MidX,imageBox.MidY));
        scene.Press(grab.X,grab.Y);scene.Release(grab.X,grab.Y);await Layout();
        var corner=scene.Screen(new(imageBox.Right,imageBox.Bottom));
        scene.Press(corner.X,corner.Y);scene.Move(corner.X+36,corner.Y+26);scene.Release(corner.X+36,corner.Y+26);await Layout();
        Check(scene.SelectedArt?.Art.Size>146,"scale image by dragging its corner handle");
        board.Pane.Properties();await Layout();await Capture(w,"object-properties");
        Check(Input("Размер объекта").Text!="146","object inspector follows selected picture");
        Input("Размер объекта").Text="160";await Click("Применить к узлам");
        Check(scene.SelectedArt?.Art.Size==160,"object remains selected after inspector edit");
        void Transfer(int from,int to,int dock)
        {
            var pic=scene.InsideBox(from,scene.Card(from).Items.First().Box);
            var point=scene.Screen(new(pic.MidX,pic.MidY));
            var title=scene.TitleBox(to);
            var target=scene.Screen(new(dock==3?title.Left+4:title.MidX,dock==2?title.Bottom-4:title.MidY));
            scene.Press(point.X,point.Y);scene.Move(target.X,target.Y);scene.Release(target.X,target.Y);
        }
        Transfer(manual,manual,3);await Layout();
        Check(scene.SelectedArt?.Art.Side==3,"dock image to left of title");
        Transfer(manual,risk,2);await Layout();
        Check(scene.Card(risk).Items.Single().Art.Side==2&&scene.Card(manual).Items.Count==0,"drag picture between nodes");
        await scene.Undo();await Layout();
        Check(scene.Card(manual).Items.Count==1&&scene.Card(risk).Items.Count==0,"undo transfer from canvas");
        var original=scene.Position(risk);
        scene.Press(20,25,pan:true);scene.Move(57,41);scene.Release(57,41);
        Check(Math.Abs(scene.Position(risk).X-original.X-37)<.1,"right mouse button pans the canvas");
        scene.Pan(-37,-16);
        Check(Math.Abs(scene.Position(risk).Y-original.Y)<.1,"two-axis trackpad pan");
        await scene.Edit(new("metadata",risk,Style:new(Details:new(Sticker:"★"))));
        await scene.Edit(new("metadata",Node("Неполный заказ"),Style:new(Details:new(Illustration:"Горы"))));
        scene.Frame();await Layout();await Capture(w,"map-objects");
        scene.Travel(scene.Viewport with{Zoom=1},animate:false);
        Transfer(risk,manual,2);await Layout();
        Check(scene.Card(manual).Items.Count==2&&scene.Card(risk).Items.Count==0,"drag sticker to a picture node");
        await scene.Undo();await Layout();
        int hills=Node("Неполный заказ");
        Transfer(hills,risk,3);await Layout();
        Check(scene.Card(risk).Items.Count==2&&scene.Card(hills).Items.Count==0,"transfer illustration without replacing sticker");
        await scene.Undo();await Layout();
        var info=scene.State.Styles[manual].Details!;
        using var silent=new MemoryStream();
        using(var audio=new BinaryWriter(silent,System.Text.Encoding.ASCII,true))
        {
            audio.Write("RIFF"u8);audio.Write(32036);audio.Write("WAVEfmt "u8);audio.Write(16);audio.Write((short)1);
            audio.Write((short)1);audio.Write(8000);audio.Write(16000);audio.Write((short)2);audio.Write((short)16);
            audio.Write("data"u8);audio.Write(32000);audio.Write(new byte[32000]);
        }
        silent.Position=0;
        var recording=await MapMedia.Store(silent,"Заметка.wav","audio");
        await scene.Edit(new("metadata",manual,Style:new(Details:info with{Media=[..info.Media!,recording],Url="https://example.org/"})));
        var icons=scene.Card(manual).Buttons.Select(b=>b.Kind).ToArray();
        Check(icons.Contains("url")&&icons.Contains("audio")&&icons.Contains("note"),"independent inline note, link, and audio targets");
        scene.Frame();await Layout();await Capture(w,"map-contents");
        scene.Travel(scene.Viewport with{Zoom=1},animate:false);
        var speaker=scene.InsideBox(manual,scene.Card(manual).Buttons.Single(b=>b.Kind=="audio").Box);
        var play=scene.Screen(new(speaker.MidX,speaker.MidY));
        scene.Press(play.X,play.Y);scene.Release(play.X,play.Y);
        Check(scene.Playing==recording.Id,"tap audio icon to start playback");
        scene.Press(play.X,play.Y);scene.Release(play.X,play.Y);
        Check(scene.Playing==null,"tap audio again to stop");
        await scene.Undo();await Layout();
        scene.Select(fix);await Layout();
        async Task Option(string title,int index)
        {
            var choice=Descendants<ComboBox>(board).Single(b=>AutomationProperties.GetName(b)==title);
            choice.SelectedIndex=index;await Layout();
            Check(scene.Error=="","set "+title);
        }
        void Tap(SkiaSharp.SKPoint p){scene.Press(p.X,p.Y);scene.Release(p.X,p.Y);}
        AnswerMapPane.MapAction ActionFor(string name)=>board.Pane.ObjectActions().Single(m=>m.Title==name);
        var menuItems=board.Pane.ObjectActions().Where(m=>m.Title!=""&&m.Title!="ИИ").Select(m=>m.Title);
        Check(menuItems.Take(8).SequenceEqual(["Комментарий","Стикер","Группа","Ярлык","Прогресс задачи","Уравнение","Ссылка","Список дел"]),
            "node context menu and actions");
        Check(ActionFor("Группа").Children!.Any(c=>c.Title==scene.State.Styles[fix].Region&&c.Checked==true),"active group is checked");
        ActionFor("Комментарий").Run!();await Layout();
        Input("Текст заметки").Text="Комментарий к теме";await Click("Сохранить заметку");
        Check(scene.State.Styles[fix].Comment=="Комментарий к теме","edit comment through context menu");
        await scene.Undo();await Layout();
        MapArt[] Stickers(int n)=>[..MapCard.Objects(scene.State.Styles.GetValueOrDefault(n)?.Details??new()).Where(o=>o.Kind=="sticker")];
        var quick=ActionFor("Стикер").Children!;
        Check(quick.Any(c=>c.Title=="Звезда")&&quick.Any(c=>c.Title=="Все стикеры…")&&quick.Any(c=>c.Title=="Убрать стикер"),
            "sticker submenu offers quick stickers and the library");
        quick.Single(c=>c.Title=="Звезда").Run!();await Layout();
        Check(Stickers(fix).Single().Value=="★","quick sticker from the context menu");
        Check(ActionFor("Стикер").Children!.Single(c=>c.Title=="Звезда").Checked==true,"quick sticker shows as placed");
        ActionFor("Стикер").Children!.Single(c=>c.Title=="Все стикеры…").Run!();await Layout();
        await Click("Приоритет 1");await Click("Приоритет 2");
        Check(Stickers(fix).Select(o=>o.Value).SequenceEqual(["★","②"]),"stickers of one group replace each other");
        Check(ActionFor("Стикер").Children!.First().Title=="Приоритет 2","recent stickers lead the quick menu");
        await Click("Цвет стикера #3E63DD");await Click("Размер XL · 110");await Click("Слева от текста");
        Check(Stickers(fix)[1] is {Value:"②",Color:"#3E63DD",Size:110,Side:3},"sticker colour, size and place in the library");
        Input("Поиск стикера").Text="флажок";await Layout();
        Check(Descendants<Button>(board).Count(b=>AutomationProperties.GetName(b)?.EndsWith("флажок")==true)==6,"sticker search");
        Input("Поиск стикера").Text="";await Layout();
        await Capture(w,"map-stickers");
        await Click("Приоритет 2 · снять");
        Check(Stickers(fix).Single().Value=="★","second click takes the sticker off");
        await scene.Undo();await Layout();
        Check(Stickers(fix).Length==2,"undo restores a removed sticker");
        Check(board.Pane.Dismiss(),"close the sticker library");
        ActionFor("Стикер").Children!.Single(c=>c.Title=="Убрать стикер").Run!();await Layout();
        Check(Stickers(fix).Single().Value=="★","remove a sticker from the context menu");
        int other=Node("Повторный импорт");
        scene.Choose([fix,other]);await Layout();
        ActionFor("Стикер").Children!.Single(c=>c.Title=="Все стикеры…").Run!();await Layout();
        await Click("Зелёный флажок");
        Check(Stickers(fix).Any(o=>o.Color=="#30A46C")&&Stickers(other).Single().Color=="#30A46C","sticker for several topics at once");
        await Click("Синий флажок");
        Check(Stickers(other).Single().Color=="#3E63DD"&&Stickers(fix).Count(o=>o.Value=="⚑")==1,"flag colours replace each other");
        await Click("Убрать все стикеры у выделенных узлов");
        Check(Stickers(fix).Length==0&&Stickers(other).Length==0,"remove all stickers of the selection");
        Check(board.Pane.Dismiss(),"close the multi-topic sticker library");
        scene.Select(fix);await Layout();
        ActionFor("Ссылка").Run!();await Layout();
        ComboBox LinkChoice(string name)=>Descendants<ComboBox>(board).Single(b=>AutomationProperties.GetName(b)==name);
        Check(LinkChoice("Тип ссылки").Items.Count==5,"answer node supports five link types");
        await Option("Тип ссылки",1);
        Check(Descendants<Button>(board).Any(b=>AutomationProperties.GetName(b)=="Выбрать файл…"),"local file picker");
        await Option("Тип ссылки",2);
        Check(Descendants<Button>(board).Any(b=>AutomationProperties.GetName(b)=="Выбрать папку…"),"local folder picker");
        await Option("Тип ссылки",3);
        int targetIndex=scene.Map.Nodes.Where(n=>n.Id!=fix&&!n.Omitted).TakeWhile(n=>n.Id!=risk).Count();
        await Option("Узел назначения",targetIndex);await Capture(w,"map-node-link");
        await Click("Применить к узлам");
        var nodeLink=scene.InsideBox(fix,scene.Card(fix).Buttons.Single(b=>b.Kind=="url").Box);
        Tap(scene.Screen(new(nodeLink.MidX,nodeLink.MidY)));await Layout();
        Check(scene.Selected==risk,"follow a link to a topic");
        await scene.Undo();scene.Select(fix);await Layout();
        ActionFor("Ссылка").Run!();await Layout();await Option("Тип ссылки",4);await Click("Применить к узлам");
        Check(scene.State.Styles[fix].Details?.Reference?.Kind=="source","create source link");
        await scene.Undo();scene.Select(manual);await Layout();
        ActionFor("Ссылка").Run!();await Layout();
        Check(LinkChoice("Тип ссылки").Items.Count==4,"manually added nodes do not offer a reply source");
        await Click("Закрыть без изменений");
        scene.Select(fix);await Layout();await Click("Добавить дочерний узел");
        var addedTitle=scene.Current.Title;
        Input("Название на карте").Text="Отмена черновика";Check(board.Pane.Dismiss()&&scene.Current.Title==addedTitle,
            "escape keeps new topic with its generated name");
        await scene.Undo();scene.Frame();await Layout();
        scene.ClearSelection();await Layout();
        Check(scene.Empty&&!PanelOpen(),"empty canvas stays without an inspector");
        await Click("Раскладка и мини-карта");
        await Click("Расположение веток");
        await Option("Цветовая тема",1);await Click("Линии");
        await Click("Сохранить пользовательскую тему");Input("Название темы").Text="Пример оформления";await Click("Сохранить тему");
        await Click("Капсулы");await Click("Пользовательские темы");await Click("Применить тему Пример оформления");
        Check(scene.State.Design is {Theme:"Пример оформления",Variant:1},"reapply a saved device-local theme");
        await Capture(w,"map-design");
        scene.Select(0);await Layout();
        await Option("Размер шрифта",17);await Click("По центру");
        Check(scene.State.Format(0).Text is {Size:24,Align:2},"root typography");
        await Capture(w,"map-root-style");
        const string shapeField="Форма · Ответвления";
        Check(LinkChoice(shapeField).Items.Cast<string>().SequenceEqual(["Как у родителя","Кривая","Прямая","Ступени","Угол"]),
            "branch shape selector offers inheritance and all four explicit shapes");
        await Option(shapeField,4);
        scene.Select(risk);await Layout();
        await Option(shapeField,1);
        Check(scene.BranchStyle(risk).Shape==0&&!scene.State.Format(risk).InheritBranchShape,"choose explicit curve");
        await Option(shapeField,0);
        await Option("Толщина · Ответвления",5);
        Check(LinkChoice(shapeField).SelectedIndex==0&&scene.BranchStyle(risk) is {Shape:3,Width:5},
            "branch thickness change preserves shape inheritance");
        LinkChoice(shapeField).BringIntoView();await Layout();
        await Capture(w,"map-inherited-shape");
        await scene.Undo();await scene.Undo();await scene.Undo();await scene.Undo();await Layout();
        scene.Select(risk);await Layout();await Option("Нумерация",1);
        await Click("Применить к элементам того же уровня");
        Check(scene.State.Format(selectedPair[1]).Numbering==1,"apply numbering to same level");
        await Capture(w,"map-topic-style");
        await scene.Undo();await scene.Undo();await Layout();
        string groupName=scene.State.Styles[manual].Region;
        var groupTag=scene.RegionBounds(groupName,[manual,fix]).Tag;
        Tap(scene.Screen(new(groupTag.MidX,groupTag.MidY)));await Layout();
        Check(scene.SelectedRegion==groupName,"pick group by its label");
        await Option("Граница",4);await Capture(w,"map-group-style");
        Check(scene.State.Regions[groupName].Border==4,"group border and selection");
        scene.ClearSelection();await Layout();
        await scene.Edit(new("link-format",fix,risk,Link:LinkDesign.Default));await Layout();
        await Option("Форма · Связь",2);await Capture(w,"map-link-style");
        Check(scene.EdgeSelection?.Design?.Stroke.Shape==2,"interactive link keeps its selection while styling");
        await Option("Форма · Связь",4);
        Check(scene.EdgeSelection?.Design?.Stroke.Shape==4,"rounded step connection persists in the selected link style");
        await Option("Форма · Связь",0);
        scene.ClearSelection();scene.Frame();await Layout();
        await scene.Edit(new("child",risk));await Layout();await EndName();
        int subtopic=scene.Selected;
        scene.Frame();await Layout();
        var expanded=scene.Bracket(0)!.Value;
        Check(expanded.Box.Left>scene.Box(subtopic).Right,"summary shifts past the child of just one parent");
        await Capture(w,"map-summary-expanded");
        await scene.Edit(new("fold",risk));scene.Frame();await Layout();
        Check(scene.Bracket(0)!.Value.Box.Left<expanded.Box.Left,"summary returns after folding the parent");
        await Capture(w,"map-summary-folded");
        await scene.Undo();await scene.Undo();scene.ClearSelection();scene.Frame();await Layout();
        var bracket=scene.Bracket(0)!.Value;
        Tap(scene.Screen(new(bracket.Box.MidX,bracket.Box.MidY)));await Layout();
        Check(scene.SummaryIndex==0,"select summary on canvas");
        await Option("Толщина · Линия сводки",2);
        await Click("Цвет · Ответвления");await Click("Цвет · Ответвления #78C99E");
        Check(scene.State.Format(summaryId) is {Brace.Width:2,Branch.Color:"#78C99E"},"summary brace and branches styled independently");
        await Click("Добавить дочерний узел");int child1=scene.Selected;await EndName();
        scene.PickSummary(0);await Layout();
        bracket=scene.Bracket(0)!.Value;
        Tap(scene.Screen(new(bracket.Side>0?bracket.Box.Right+16:bracket.Box.Left-16,bracket.Box.MidY)));await Layout();
        int child2=scene.Selected;await EndName();
        board.Pane.Inline(child2,true,true);await Layout();int child3=scene.Selected;await EndName();
        await Click("Добавить дочерний узел");int grandchild=scene.Selected;await EndName();
        board.Pane.Inline(grandchild,true,true);await Layout();await EndName();
        Check(scene.Map.Nodes[summaryId].Children.SequenceEqual([child1,child2,child3])&&
            scene.Map.Nodes[child3].Children.SequenceEqual([grandchild,scene.Selected]),"three summary branches with two children");
        scene.PickSummary(0);scene.Frame();await Layout();await Capture(w,"map-summary-style");
        await Click("Скрыть панель карты");scene.Frame();await Layout();await Capture(w,"map-summary-tree");
        var native=board.Pane!.DocumentBytes();
        File.WriteAllBytes(Path.Combine(Out,"map-export.vmap"),native);
        var standalone=MapFiles.Load(native,".vmap",out var embedded);
        Check(embedded.Count==2&&standalone.State.Summaries.Count==1&&standalone.State.Links.Count==2&&
            standalone.Root().Edited(standalone.State).Nodes.Count==scene.Map.Nodes.Count,"portable map with two media files and a summary");
        foreach(var format in AnswerMapScene.Formats)
        {
            var bytes=AnswerMapScene.Export(scene.Map,scene.State,format.Extension);
            bool valid=format.Extension switch{
                "xmind" or "mm"=>MapFiles.Load(bytes,format.Extension,out _).State.Links.Count==2,
                "png"=>bytes[0]==137,"pdf"=>bytes.AsSpan().StartsWith("%PDF"u8),
                "svg"=>System.Xml.Linq.XDocument.Parse(System.Text.Encoding.UTF8.GetString(bytes)).Root?.Name.LocalName=="svg",
                _=>System.Text.Encoding.UTF8.GetString(bytes).Contains("Проверить повтор")};
            if(format.Extension=="mmd")
            {
                var text=System.Text.Encoding.UTF8.GetString(bytes);
                Check(text.Contains($"n{summaryId} --> n{child1}")&&!text.Contains($" n0 --> n{child1}")&&
                    text.Contains($"n{child3} --> n{grandchild}"),"Mermaid exports the summary as parent");
            }
            if(format.Extension=="md")
            {
                var text=System.Text.Encoding.UTF8.GetString(bytes);
                int start=text.LastIndexOf("**Риски импорта**",StringComparison.Ordinal);
                Check(start>=0&&start<text.IndexOf(scene.Map.Nodes[child1].Title,StringComparison.Ordinal),
                    "Markdown puts subtopics under their summary");
            }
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
        var saved=((BoardPanel)w.Dock.ActiveContent).Pane!.Scene;
        Check(saved.Map.Nodes[summaryId].Children.Count==3&&saved.State.Format(summaryId).Brace?.Width==2&&saved.Map.Nodes[child3].Children.Count==2,
            "restored summary keeps the style and the full hierarchy");
        Check(!Descendants<Button>((BoardPanel)w.Dock.ActiveContent).Any(b=>AutomationProperties.GetName(b)=="Скрыть панель карты"),
            "restored tab starts without side panel");
        if(File.Exists(Path.Combine(Out,"Server","VibeCoder.Server.exe")))
        {
            using var relay=w.link=new MainWindow.DeviceLink(w,"127.0.0.1",true,true,0,files:true);
            await relay.Start();
            await using var phone=new RemoteWorkspace(relay.Code);
            var snapshot=(await phone.Call(new("list"),cancel)).State!;
            var loaded=await phone.Call(new("board-open",BoardId:id),cancel);
            Check(snapshot.Boards?.Single().Id==id&&loaded.Board?.Parts.Length==5,"load named Windows board from a linked client");
            Check(loaded.Map!.Summaries.Single().Title=="Риски импорта"&&loaded.Map.Parents.Count(p=>p==summaryId)==3&&loaded.Map.Format(summaryId).Brace?.Width==2&&loaded.Map.Styles[fix].Details?.Progress==75&&
                loaded.Map.Links.Single(l=>l.From==fix).Route?.First?.X==-80&&loaded.Map.Styles[manual].Details?.Media?.Length==2,
                "linked client receives the summary, port geometry, task and media references");
            var remote=await phone.Call(new("board-edit",BoardId:id,Text:loaded.Board!.Stamp,Version:loaded.Board.Info.Version,
                Map:new("move",risk,X:30,Y:12)),cancel);
            Check(remote.Map?.Offsets[risk].Y==12&&((BoardPanel)w.Dock.ActiveContent).Pane!.Scene.State.Offsets[risk].Y==12,"live Windows board receives device changes");
        }
    }
}
