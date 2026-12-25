using System.Text.Json;
using System.Windows.Documents;
using System.Windows.Threading;

namespace VibeCoder;

internal static partial class SelfTest
{
    static async Task ChatReadingChecks(MainWindow w,CancellationToken cancel)
    {
        async Task Layout()
        {
            await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
            w.UpdateLayout();
        }
        var folder=Directory.CreateDirectory(Path.Combine(App.DataDir,"Отчёты отдела")).FullName;
        var file=Path.Combine(folder,"CREATE_Index7.sql");
        File.WriteAllText(file,string.Join("\r\n",Enumerable.Range(1,3150).Select(n=>"SELECT "+n+" AS Item;")));
        File.WriteAllText(Path.Combine(folder,"План работ.md"),"# План работ");
        var url=file.Replace('\\','/').Replace(" ","%20");
        const string directive=""":codex-file-citation{path="D:/test.docx" purpose="source"}""";
        Check(ChatText.Clean("Итог\n\n"+directive)=="Итог"&&ChatText.Clean("До "+directive+" после")=="До  после","citation metadata hidden");
        var sample="`"+directive+"`\n\n~~~text\n"+directive+"\n~~~";
        Check(ChatText.Clean(sample)==sample,"literal citation example remains in code");
        Check(SourceLink.Parse("file:///"+url+"#L2175-L2178","") is {First:2175,Last:2178}&&
            SourceLink.Parse("src/name.pas:42:2","") is {First:42,Last:42}&&
            SourceLink.Parse("https://example.com/a.sql#L12","")==null&&SourceLink.Parse("javascript:alert(1)","")==null,
            "link anchors, column syntax and remote URI isolation");
        Check(ChatText.TokenFraction("100 / 200 токенов")==.5&&ChatText.TokenFraction("Выход 14 ток.")==null&&
            ChatText.TokenFraction("25 / 0 токенов")==null,"token gauge handles missing context length");
        var update="Проверяю структуру таблиц и внешние ключи.";
        var answer=$"Проверка завершена.\n\n[Подробный анализ и план реализации](План%20работ.md)\n\n{directive}\n\n"+
            $"## 1. Главный вывод\n\nУникальность номера проверяется отдельно для каждого заказа.\n\n[CREATE_Index7.sql, строка 2928]({url}#L2928)\n\n"+
            $"### 2. Состав ключа\n\nПроверены поля `OrderId` и `PartId`.\n\n[CREATE_Index7.sql, строки 2175–2178]({url}#L2175)";
        var text=update+"\n\n"+answer;
        var session=Guid.NewGuid().ToString();
        var log=Directory.CreateDirectory(Path.Combine(App.DataDir,"sessions")).FullName;
        string Phase(string phase,string value)=>JsonSerializer.Serialize(new{type="event_msg",payload=new{type="item_completed",
            item=new{type="AgentMessage",phase,content=new[]{new{type="Text",text=value}}}}});
        File.WriteAllLines(Path.Combine(log,"rollout-test-"+session+".jsonl"),
            [JsonSerializer.Serialize(new{type="session_meta",payload=new{id=session}}),Phase("commentary",update),Phase("final_answer",answer)]);
        var at=DateTime.Now;
        var entry=new Entry("Codex",text,at);
        var different=new Entry("Codex","Другая запись\n\n"+answer,at);
        Check(LocalHistory.RecoverAnswers(App.DataDir,session,[entry,different],cancel)&&ChatText.Progress(entry)==update&&
            ChatText.Answer(entry).StartsWith("Проверка завершена.")&&entry.Text==text&&ChatText.Offset(different)==0,
            "legacy transcript splits only on exact public message match");
        w.Switch(folder);w.Width=1500;w.Pref.Dark=false;w.ApplyTheme();w.SetReadingWidth(false);
        var chat=w.Add(new PageState{Agent="Codex",Kind=Kind.Chat,Title="Анализ проекта",Usage="184235 / 828400 токенов",Status="Ответ готов"});
        chat.History.Add(new Entry("Вы","Проверь связи и предложи план изменений.",at.AddSeconds(-86)));
        chat.History.Add(new Entry("Команда","Просмотр структуры таблиц",at.AddSeconds(-55)));
        chat.History.Add(entry);
        w.Arrange([chat],false);await Layout();
        var pane=(ChatPane)w.Dock.ActiveContent;
        var spoiler=Descendants<Expander>(pane.ConversationScroll).Single(x=>x.Tag is Entry);
        Check(!spoiler.IsExpanded&&spoiler.Header.ToString()!.Contains("1 мин 26"),"completed work appears under one collapsed spoiler");
        var markdown=Descendants<MarkdownView>(pane).First(x=>new TextRange(x.Document.ContentStart,x.Document.ContentEnd).Text.Contains("Проверка завершена"));
        var rendered=new TextRange(markdown.Document.ContentStart,markdown.Document.ContentEnd).Text;
        Check(!rendered.Contains("codex-file-citation")&&!rendered.Contains(update),"answer omits metadata and progress");
        var links=markdown.Document.Blocks.OfType<Paragraph>().SelectMany(p=>p.Inlines.OfType<Hyperlink>()).ToArray();
        Check(links.Length==3&&links[2].Tag is SourceLink{First:2175,Last:2178},"clickable Markdown and SQL links with label range");
        Check(pane.Tokens.Fraction is >.22 and <.23&&pane.Tokens.ToolTip!.ToString()!.Contains(chat.Usage),"token tooltip contains original usage");
        var thread=(StackPanel)pane.ConversationScroll.Content;
        Check(Math.Abs(thread.ActualWidth-ChatPane.ColumnWidth)<2,"centered column width");
        for(int i=0;i<100&&!Descendants<ComboBox>(pane).Any(b=>b.ToolTip as string=="Модель"&&b.IsEnabled);i++)await Task.Delay(60,cancel);
        await Layout();
        await Capture(w,"reading-column");
        spoiler.IsExpanded=true;await Layout();Check(spoiler.IsExpanded,"expand progress");spoiler.IsExpanded=false;
        Descendants<Button>(pane).First(b=>b.ToolTip as string=="На всю ширину").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Layout();Check(thread.ActualWidth>ChatPane.ColumnWidth&&w.WideChat,"full width toggle");
        w.SetReadingWidth(false);
        for(int i=1;i<=2;i++)
        {
            links[i].RaiseEvent(new RoutedEventArgs(Hyperlink.ClickEvent));
            string expected=i==1?"SELECT 2928":"SELECT 2175";
            TextBox? hit=null;
            for(int j=0;j<90&&hit==null;j++)
            {
                await Task.Delay(35,cancel);await Layout();
                hit=pane.Workspace?.ActiveView is SideFiles viewer?Descendants<TextBox>(viewer).FirstOrDefault(t=>t.SelectedText.StartsWith(expected)):null;
            }
            Check(hit!=null&&hit.SelectedText.Split('\n').Length==(i==1?1:4)&&!w.Pages.Any(p=>p.FilePath==file)&&
                w.CurrentPage==chat&&chat.SideOpen&&chat.SideTabs.Count(x=>x.Kind==SideKind.Files)==1,
                "select source lines and reuse side tab "+i);
        }
        await Capture(w,"reading-file");
        links[0].RaiseEvent(new RoutedEventArgs(Hyperlink.ClickEvent));
        for(int i=0;i<80&&pane.Workspace?.ActiveView is SideFiles side&&!Descendants<MarkdownView>(side).Any();i++)await Task.Delay(40,cancel);
        Check(chat.SideTabs.Count==2&&pane.Workspace?.ActiveView is SideFiles notes&&Descendants<MarkdownView>(notes).Any(),
            "a different file has its own side tab and Markdown preview");
        await Capture(w,"reading-markdown");
        await LongAnswerLinks(w,folder,file,cancel);
        await CheckChatLinkMenus(w,folder,cancel);
    }

    static async Task LongAnswerLinks(MainWindow w,string folder,string sql,CancellationToken cancel)
    {
        async Task Layout()
        {
            await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
            w.UpdateLayout();
            await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
        }
        var pas=Path.Combine(folder,"RzpVarUtils.pas");
        File.WriteAllLines(pas,Enumerable.Range(1,1300).Select(n=>n==1127?"procedure TRZPVar.DoProcessing;":"// Строка "+n));
        var chat=w.Add(new PageState{Agent="Codex",Kind=Kind.Chat,Direct=true,Title="Переходы по ссылкам"});
        string paragraphs=string.Join("\n\n",Enumerable.Repeat("Проверка прокрутки в длинном ответе с автоматическим переносом текста на следующую строку.",34));
        string url=pas.Replace('\\','/').Replace(" ","%20");
        chat.Add("Вы","Проверить переходы по ссылкам");
        chat.Add("Codex",paragraphs+"\n\n[CREATE_Index7.sql, строка 2928]("+Path.GetFileName(sql)+"#L2928)\n\n"+
            $"[RzpVarUtils.pas]({url}#L1081)\n\nОсновной код находится в [RzpVarUtils.pas, DoProcessing]({url}#L1127).\n\n"+paragraphs);
        w.Width=1340;w.Arrange([chat],false);await Layout();
        var pane=(ChatPane)w.Dock.ActiveContent;
        var viewer=pane.ConversationScroll;
        var markdown=Descendants<MarkdownView>(pane).Single(m=>m.Document.Blocks.Count>60);
        var links=markdown.Document.Blocks.OfType<Paragraph>().SelectMany(p=>p.Inlines.OfType<Hyperlink>()).ToArray();
        double Top(Hyperlink link)=>markdown.TranslatePoint(link.ContentStart.GetCharacterRect(LogicalDirection.Forward).TopLeft,pane).Y;
        viewer.ScrollToVerticalOffset(viewer.VerticalOffset+Top(links[0])-viewer.TranslatePoint(new Point(),pane).Y-viewer.ViewportHeight/2);
        await Layout();
        Check(viewer.VerticalOffset>viewer.ViewportHeight,"long answer scrolled several screens before navigation");
        foreach(var link in links)
        {
            var target=(SourceLink)link.Tag;
            double y=Top(link),offset=viewer.VerticalOffset;
            // Mouse-down focuses the Hyperlink before mouse-up dispatches Click.
            // A direct Click alone misses the nested ScrollViewer regression.
            link.BringIntoView();
            await Layout();
            Check(Math.Abs(viewer.VerticalOffset-offset)<1,"link focus preserves chat position "+target.First);
            link.RaiseEvent(new RoutedEventArgs(Hyperlink.ClickEvent));
            for(int i=0;i<100;i++)
            {
                await Task.Delay(25,cancel);await Layout();
                if(pane.Workspace?.ActiveView is SideFiles files&&Descendants<TextBox>(files).Any(t=>t.SelectionLength>0))break;
            }
            Check(pane.Workspace?.Current?.FirstLine==target.First&&w.CurrentPage==chat&&Math.Abs(Top(link)-y)<3,
                "file opens at target while the link stays in place "+target.First);
        }
        Check(chat.SideTabs.Count==2&&pane.Workspace?.ActiveView is SideFiles source&&
            Descendants<TextBox>(source).Any(t=>t.SelectedText=="procedure TRZPVar.DoProcessing;"),"1081 to 1127 selects DoProcessing in the same file");
        await Capture(w,"reading-deep-link");
        await CitedCode(w,folder,cancel);
    }

    // Kimi cites code as `Source/Unit.pas:142` and then as `Unit.pas:525`, not as Markdown links.
    static async Task CitedCode(MainWindow w,string folder,CancellationToken cancel)
    {
        var supply=Directory.CreateDirectory(Path.Combine(folder,"Source","Supply")).FullName;
        File.WriteAllLines(Path.Combine(supply,"Calc.pas"),Enumerable.Range(1,700).Select(n=>n==525?"procedure DoReadParams;":"// Calc "+n));
        File.WriteAllLines(Path.Combine(supply,"Deep.pas"),Enumerable.Range(1,20).Select(n=>n==5?"procedure Deep;":"// Deep "+n));
        var chat=w.Add(new PageState{Agent="Kimi",Kind=Kind.Chat,Direct=true,Title="Ссылки Kimi"});
        chat.Add("Вы","Где расчёт?");
        chat.Add("Kimi","Расчёт сосредоточен в классе **`TRZPVar`**: `Source/Supply/Calc.pas:142`.\n\n"+
            "- `DoReadParams` — период: `Calc.pas:525`.\n- Обновление: Source/Supply/Calc.pas:610; поле `OrderId`, версия 1.2:3.\n\n"+
            "[Source/Supply/Calc.pas:7](Source/Supply/Calc.pas#L7)");
        chat.Add("Вы","А вторая процедура?");
        chat.Add("Kimi","Она в `Deep.pas:5`, а `Missing.pas:3` удалён. Модуль `Deep.pas` не вызывает `TRZPVar.Execute`.");
        w.Arrange([chat],false);
        await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
        var pane=(ChatPane)w.Dock.ActiveContent;
        static List<Hyperlink> Links(MarkdownView view)
        {
            var list=new List<Hyperlink>();
            for(var at=view.Document.ContentStart;at!=null;at=at.GetNextContextPosition(LogicalDirection.Forward))
                if(at.GetPointerContext(LogicalDirection.Forward)==TextPointerContext.ElementStart&&
                    at.GetAdjacentElement(LogicalDirection.Forward) is Hyperlink link)list.Add(link);
            return list;
        }
        var views=Descendants<MarkdownView>(pane).Where(v=>Links(v).Count>0).ToList();
        var first=Links(views.Single(v=>new TextRange(v.Document.ContentStart,v.Document.ContentEnd).Text.Contains("Расчёт сосредоточен")));
        var targets=first.Select(l=>l.Tag as SourceLink).ToList();
        Check(targets.SequenceEqual([new SourceLink("Source/Supply/Calc.pas",142,142),new SourceLink("Source/Supply/Calc.pas",525,525),
                new SourceLink("Source/Supply/Calc.pas",610,610),new SourceLink("Source/Supply/Calc.pas",7,7)])&&
            !first.Any(l=>l.Inlines.OfType<Hyperlink>().Any()||l.Parent is Hyperlink),
            "code spans and prose paths with a line become source links, a short name reuses the cited path: "+
            string.Join(", ",targets.Select(t=>t?.Path+":"+t?.First)));
        first[1].RaiseEvent(new RoutedEventArgs(Hyperlink.ClickEvent));
        await WaitForRepo(()=>pane.Workspace?.ActiveView is SideFiles files&&
            Descendants<TextBox>(files).Any(t=>t.SelectedText=="procedure DoReadParams;"),"short citation opens the cited file at its line",cancel);
        var second=Links(views.Single(v=>new TextRange(v.Document.ContentStart,v.Document.ContentEnd).Text.Contains("Deep.pas")));
        Check(second.Count==3&&second[0].Tag is SourceLink{Path:"Deep.pas",First:5,Bare:true}&&second[2].Tag is SourceLink{Path:"Deep.pas",First:0},
            "bare name without an earlier path stays bare, a file name without a line is a link and a member call is not");
        second[0].RaiseEvent(new RoutedEventArgs(Hyperlink.ClickEvent));
        await WaitForRepo(()=>pane.Workspace?.ActiveView is SideFiles files&&
            Descendants<TextBox>(files).Any(t=>t.SelectedText=="procedure Deep;")&&
            pane.Workspace.Current?.RelativeFile==Path.Combine("Source","Supply","Deep.pas"),
            "bare citation is found by name in the project",cancel);
        second[2].RaiseEvent(new RoutedEventArgs(Hyperlink.ClickEvent));
        await WaitForRepo(()=>pane.Workspace?.Current is {FirstLine:0} tab&&tab.RelativeFile==Path.Combine("Source","Supply","Deep.pas"),
            "file name without a line opens the whole file",cancel);
        await Capture(w,"reading-cited-code");
    }
}
