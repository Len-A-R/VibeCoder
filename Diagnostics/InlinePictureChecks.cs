using System.Windows.Documents;
using System.Windows.Threading;
using VibeCoder.Runtime;

namespace VibeCoder;

internal static partial class SelfTest
{
    static async Task InlinePictureChecks(MainWindow w,CancellationToken cancel)
    {
        async Task Layout(){await w.Dispatcher.InvokeAsync(w.UpdateLayout,DispatcherPriority.ApplicationIdle);}
        var root=Directory.CreateDirectory(Path.Combine(App.DataDir,"Проект")).FullName;
        var folder=Directory.CreateDirectory(Path.Combine(root,".agent-work","Макеты")).FullName;
        w.Switch(root);w.Width=1500;w.Height=940;
        var chat=new PageState{Agent="Claude",Kind=Kind.Chat,Direct=true,Title="Варианты интерфейса",Folder=root};
        chat.Add("Вы","Предложи ещё три варианта.");
        string[] names=["7-tab.png","8-window.png","9-swap.png"];
        foreach(var name in names)
        {
            w.Pref.Dark=name==names[1];w.ApplyTheme();
            w.Width+=25;
            await Capture(w,"reply-sample");
            var bytes=File.ReadAllBytes(Path.Combine(Out,"reply-sample.png"));
            File.WriteAllBytes(Path.Combine(folder,name),bytes);
            var toolFile=Results.Binary("image/png",Convert.ToBase64String(bytes))!;
            chat.History.Add(new Entry("Команда","Просмотр "+name,DateTime.Now,true){ImportedPictures=[toolFile]});
        }
        w.Pref.Dark=true;w.ApplyTheme();
        var answer=$"""
            ## Параметры варианта отдельной вкладкой
            `7-tab.png`

            - Вся область доступна для данных.

            ## Отдельное окно параметров
            `8-window.png`

            ## Переключение представления
            `9-swap.png`

            Все макеты в папке `{folder}\`.
            """;
        chat.Add(chat.Agent,answer);
        w.Add(chat);w.Arrange([chat],false);await Layout();
        var pane=(ChatPane)w.Dock.ActiveContent;
        var markdown=Descendants<MarkdownView>(pane).Single(m=>m.Document.Blocks.OfType<BlockUIContainer>().Any());
        var blocks=markdown.Document.Blocks.ToList();
        var photos=blocks.OfType<BlockUIContainer>().Select(b=>(ChatThumbnail)b.Child).ToArray();
        Check(photos.Select(p=>p.Picture.File.Name).SequenceEqual(names)&&photos.All(p=>p.InlinePreview),
            "all three named screenshots appear inline in answer order");
        foreach(var photo in photos)
        {
            int position=blocks.FindIndex(b=>b is BlockUIContainer c&&c.Child==photo);
            Check(blocks[position-1] is Paragraph label&&label.Inlines.OfType<Hyperlink>().Any(l=>
                l.Tag is SourceLink file&&Path.GetFullPath(file.Path)==photo.Picture.File.Location),"preview follows its clickable file name");
        }
        await WaitForRepo(()=>photos.All(p=>p.Decoded&&p.ActualWidth>300&&p.ActualHeight>200),"large uncropped previews decoded",cancel);
        Check(Descendants<ChatThumbnail>(pane.ConversationScroll).Count()==3,"no duplicate strip at end of answer");
        pane.ConversationScroll.ScrollToTop();await Layout();
        await Capture(w,"chat-inline-previews");
        photos[1].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await WaitForRepo(()=>pane.Gallery is {LoadedImage:true,Count:3}&&pane.Gallery.Position.Text=="2 / 3",
            "gallery selects second mockup without repeating the three tool captures",cancel);
        pane.Gallery!.Next.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await WaitForRepo(()=>pane.Gallery?.FileShown.Name==names[2],"next reaches third mockup",cancel);
        pane.Gallery!.Close();
        var menu=markdown.ContextMenu!;
        var more=Descendants<Button>(pane).Last(b=>b.ToolTip as string=="Меню сообщения");
        more.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));await Layout();
        Check(menu.IsOpen&&menu.Items.OfType<MenuItem>().Select(m=>m.Header).SequenceEqual(["Копировать","В заметку","Передать","Исходник"]),
            "message menu opens from ellipsis with copy, note, forward and source");
        var raw=menu.Items.OfType<MenuItem>().Single(b=>b.Header as string=="Исходник");
        menu.IsOpen=false;
        raw.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));await Layout();
        Check(!markdown.IsVisible&&Descendants<TextBox>(pane).Any(b=>b.IsVisible&&b.Text==answer)&&chat.History.Last().Text==answer,
            "original reply stays intact in source mode");
        var message=Materials.Messages([chat.History.Last()],root).Single();
        var leading=new Entry("Codex","![Начало](<"+Path.Combine(folder,names[0]).Replace('\\','/')+">)\n\nПодпись к изображению.",DateTime.Now);
        var previews=new ReplyPictures(0,_=>{});
        var (display,files)=ChatPicture.Parts(leading,"Codex",root,previews.Offsets,previews.References);
        previews.Files=files;
        var sample=new MarkdownView(display,true,_=>{},previews);
        Check(sample.Document.Blocks.FirstBlock is BlockUIContainer{Child:ChatThumbnail}&&sample.Document.Blocks.LastBlock is Paragraph,
            "a leading Markdown image stays above its caption");
        Check(message.Files?.Count(f=>f.PreviewOffset>=0&&f.Offset<0)==3,"linked clients receive inline positions without changing map attachments");
    }
}
