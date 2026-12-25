using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Threading;

namespace VibeCoder;

internal static partial class SelfTest
{
    static async Task CheckChatLinkMenus(MainWindow w,string folder,CancellationToken cancel)
    {
        var scope=Directory.CreateDirectory(Path.Combine(folder,"Планы")).FullName;
        var path=Path.Combine(scope,"График.vmap");
        var map=AnswerMap.Project("Поставки",[],[]);
        var state=map.Apply(map.Initial(),new("create",0,Style:new("График работ")));
        File.WriteAllBytes(path,MapFiles.Native(MapDocument.Capture(map,state),_=>throw new IOException()));
        var chat=w.Add(new PageState{Agent="Codex",Kind=Kind.Chat,Direct=true,Title="Меню ссылок"});
        chat.Add("Вы","Покажи результаты");
        chat.Add("Codex","- [Документ](План%20работ.md)\n- [Файл карты](Планы/График.vmap)\n"+
            "- [Папка](Планы/)\n- [Часть файла](CREATE_Index7.sql#L12-L14)\n"+
            "- [Задача](https://jira.example.org/browse/ABC-18?tab=history#notes)\n"+
            "- [Почта](mailto:qa@example.org)\n- [Лист](vibecoder://sheet/board-123/board-123)\n\n"+
            "См. \u0060Планы/График.vmap\u0060 и [сайт](https://example.org/help).");
        w.Arrange([chat],false);
        await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
        w.UpdateLayout();
        var pane=(ChatPane)w.Dock.ActiveContent;
        var md=Descendants<MarkdownView>(pane).First(m=>new TextRange(m.Document.ContentStart,m.Document.ContentEnd).Text.Contains("Файл карты"));
        var links=new List<Hyperlink>();
        for(var at=md.Document.ContentStart;at!=null;at=at.GetNextContextPosition(LogicalDirection.Forward))
            if(at.GetPointerContext(LogicalDirection.Forward)==TextPointerContext.ElementStart&&
                at.GetAdjacentElement(LogicalDirection.Forward) is Hyperlink link)links.Add(link);
        Check(links.Count==9,"file, folder, range, web, mail, sheet and code links");
        async Task<ContextMenu> Open(Hyperlink link)
        {
            var click=new MouseButtonEventArgs(Mouse.PrimaryDevice,0,MouseButton.Right)
                {RoutedEvent=ContentElement.PreviewMouseRightButtonUpEvent};
            link.RaiseEvent(click);
            await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
            if(!click.Handled||link.ContextMenu is not {IsOpen:true} menu)throw new IOException("Missing link context menu");
            return menu;
        }
        static MenuItem? Find(ItemsControl m,string caption)=>m.Items.OfType<MenuItem>().FirstOrDefault(i=>i.Header as string==caption);
        string[] wanted=["Сохранить как…","Открыть копию в редакторе карт","Открыть папку","Указанные строки",
            "Ключ задачи","Адрес почты","Открыть лист карты","Открыть копию в редакторе карт","Открыть во внешнем браузере"];
        for(int i=0;i<links.Count;i++)
        {
            var menu=await Open(links[i]);
            try
            {
                var copies=Find(menu,"Копировать")??throw new IOException("Нет подменю копирования.");
                Check(copies.HasItems&&menu.Items.OfType<MenuItem>().Count(item=>item.Header.ToString()!.StartsWith("Копировать"))==1&&
                    Find(copies,"Текст ссылки")!=null,"one copy submenu · "+i);
                Check(Find(menu,wanted[i])!=null||Find(copies,wanted[i])!=null,"link action · "+wanted[i]);
                if(i==0)
                {
                    Check(Find(menu,"Открыть с помощью")?.Items.Count>=2&&Find(copies,"Путь")!=null&&
                        Find(copies,"Содержимое файла")!=null&&Find(menu,"Открыть в Проводнике")!=null,"file actions and Open With submenu");
                    await Task.Delay(180,cancel);
                    CaptureElement(menu,"link-file-menu");
                    copies.IsSubmenuOpen=true;
                    await Task.Delay(180,cancel);
                    if(copies.Template.FindName("PART_Popup",copies) is System.Windows.Controls.Primitives.Popup {Child:FrameworkElement child})
                        CaptureElement(child,"link-copy-menu");
                    copies.IsSubmenuOpen=false;
                }
                if(i==2)Check(Find(menu,"Сохранить как…")==null,"no file-only actions for folders");
                if(i==4)Check(Find(menu,"Открыть в боковом браузере")!=null,"web destinations are explicit");
            }
            finally{menu.IsOpen=false;}
        }
        Check(!chat.SideOpen,"right click does not follow a link");
        var mapMenu=await Open(links[1]);
        var open=Find(mapMenu,"Открыть файл")!;
        mapMenu.IsOpen=false;
        open.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        await WaitForRepo(()=>pane.Workspace?.ActiveView is SideFiles view&&Descendants<AnswerMapCanvas>(view).Any(),
            "linked .vmap renders in the side pane",cancel);
        await Capture(w,"link-map-preview");
        var copy=Path.Combine(scope,"Копия.vmap");
        await ChatPane.SaveLinkedFile(path,copy);
        Check(File.ReadAllBytes(path).SequenceEqual(File.ReadAllBytes(copy)),"save as preserves original bytes");
        bool same=false;
        try{await ChatPane.SaveLinkedFile(path,path);}catch(IOException){same=true;}
        Check(same&&File.Exists(path),"save as refuses copying over the source");
        Check(SourceLink.External("javascript:void(0)")==null&&SourceLink.External("mailto:a@b.com%0D%0ABcc:x@y.com")==null&&
            SourceLink.External("https://user:pass@example.org")==null,"reject unsafe external links");
    }
}
