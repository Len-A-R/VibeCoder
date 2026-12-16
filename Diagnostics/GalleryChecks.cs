using System.Windows.Input;

namespace VibeCoder;

internal static partial class SelfTest
{
    static async Task GalleryChecks(MainWindow w,CancellationToken cancel)
    {
        var dark=w.Pref.Dark;
        w.Pref.Dark=true;w.ApplyTheme();
        var folder=Directory.CreateDirectory(Path.Combine(App.DataDir,"Gallery")).FullName;
        var chat=new PageState{Agent="Codex",Kind=Kind.Chat,Title="Интерфейс VibeCoder",Direct=true,Folder=folder};
        ResultFile Photo(string name,string sample)
        {
            var path=Path.Combine(folder,name);
            File.Copy(Path.Combine(Out,sample+".png"),path,true);
            return Results.Local(path,folder)!;
        }
        var a=Photo("Главная.png","start");
        var b=Photo("Сравнение.png",File.Exists(Path.Combine(Out,"git-commit-dark.png"))?"git-commit-dark":"start");
        var c=Photo("Параметры.png",File.Exists(Path.Combine(Out,"settings-GitTab.png"))?"settings-GitTab":"start");
        var gone=new ResultFile("Исчез.png","png",Path.Combine(folder,"gone.png"));
        chat.History.Add(new Entry("Вы","Первый вариант",DateTime.Now,File:a));
        for(int i=0;i<24;i++){chat.Add("Вы","Вопрос "+i);chat.Add(chat.Agent,"Ответ "+i);}
        chat.Add("Вы","Покажи обновлённый интерфейс.");
        chat.Add(chat.Agent,"Изменения в графе коммитов и настройках.\n\n![Граф](Сравнение.png) ![Настройки](Параметры.png)");
        chat.History.Add(new Entry("Результат","",DateTime.Now,File:c));
        chat.History.Add(new Entry("Вы","Проверь этот скриншот",DateTime.Now,File:gone));
        chat.Busy=true;
        w.Add(chat);w.Arrange([chat],false);
        var pane=(ChatPane)w.Dock.ActiveContent;
        static void Press(Button b)=>b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        ChatThumbnail[] Photos()=>Descendants<ChatThumbnail>(pane).ToArray();
        await WaitForRepo(()=>Photos().Count(t=>t.Decoded)==2,"thumbnail decoding and deduplication",cancel);
        Check(Photos().Length==3&&Photos().All(t=>t.ActualWidth<=106),"compact chat thumbnails with missing-file placeholder");
        await Capture(w,"chat-thumbnails");
        var scroll=Descendants<ScrollViewer>(pane).First(v=>v.Content is StackPanel);
        var offset=scroll.VerticalOffset;
        Press(Photos()[0]);
        await WaitForRepo(()=>pane.Gallery is {LoadedImage:true,Count:4},"gallery spans older chat pages",cancel);
        var gallery=pane.Gallery!;
        Check(gallery.FileShown==b&&gallery.Position.Text=="2 / 4"&&gallery.ActualWidth>=w.Workspace.ActualWidth-10,
            "gallery opens clicked thumbnail across the window");
        await Capture(w,"chat-gallery");
        var scale=gallery.Scale;Press(gallery.Plus);Check(gallery.Scale>scale,"gallery zoom");
        Press(gallery.Fit);Check(Math.Abs(scale-gallery.Scale)<.001,"fit restores original scale");
        Press(gallery.Previous);
        await WaitForRepo(()=>gallery.LoadedImage&&gallery.FileShown==a&&!gallery.Previous.IsVisible,"previous image across page boundary",cancel);
        Press(gallery.Next);Press(gallery.Next);
        await WaitForRepo(()=>gallery.FileShown==c&&gallery.LoadedImage,"latest image wins on rapid navigation",cancel);
        void KeyPress(Key key)=>gallery.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(w),0,key)
            {RoutedEvent=Keyboard.PreviewKeyDownEvent});
        KeyPress(Key.Right);
        await WaitForRepo(()=>!gallery.Next.IsVisible&&gallery.Feedback.Text.Contains("недоступен"),"recoverable error at missing last image",cancel);
        KeyPress(Key.Left);
        await WaitForRepo(()=>gallery.LoadedImage&&gallery.FileShown==c,"keyboard navigation recovers",cancel);
        KeyPress(Key.Escape);
        Check(pane.Gallery==null&&Math.Abs(offset-scroll.VerticalOffset)<1,"escape preserves the chat scroll position");
        chat.Busy=false;chat.Attachment=a;
        await WaitForRepo(()=>Photos().Length==4,"draft attachment thumbnail",cancel);
        Press(Photos().Single(t=>t.Picture.Index==-1));
        await WaitForRepo(()=>pane.Gallery is {Count:1,LoadedImage:true},"draft opens an isolated image",cancel);
        Press(pane.Gallery!.DismissButton);
        Check(chat.Attachment==a&&pane.Gallery==null,"viewing draft does not remove attachment");
        chat.Attachment=null;
        foreach(var (format,encoded) in new[]{
            ("webp","UklGRh4AAABXRUJQVlA4TBEAAAAvD0ACAAfQzt50sv+BiOh/AAA="),
            ("gif","R0lGODlhEAAKAIEAADedkwAAAAAAAAAAACH/C05FVFNDQVBFMi4wAwEAAAAh+QQACwAAACwAAAAAEAAKAAAIFwABCBxIsKDBgwgTKlzIsKHDhxAjHgwIACH5BAELAAEALAAAAAAQAAoAgcyZZgAAAAAAAAAAAAgXAAEIHEiwoMGDCBMqXMiwocOHECMeDAgAOw==")})
        {
            chat.Attachment=Results.Binary("image/"+format,encoded);
            await WaitForRepo(()=>Photos().Any(t=>t.Picture.Index==-1&&t.Decoded),format+" draft thumbnail",cancel);
            Press(Photos().Single(t=>t.Picture.Index==-1));
            await WaitForRepo(()=>pane.Gallery is {LoadedImage:true} opened&&Descendants<ResultBrowser>(opened).Any()&&
                opened.Dimensions.Text.Contains("16 × 10"),format+" full gallery with playback",cancel);
            pane.Gallery!.Close();chat.Attachment=null;
        }
        chat.Draft="Сообщение с картинками";
        Check(!pane.PasteImages(new DataObject(DataFormats.UnicodeText,"text")),"normal paste stays with the text editor");
        var bitmap=new DataObject(DataFormats.Bitmap,await ChatPicture.Read(a,true,cancel));
        var png=new DataObject("PNG",new MemoryStream(File.ReadAllBytes(c.Location)));
        Check(pane.PasteImages(bitmap)&&pane.PasteImages(png)&&chat.DraftImages.Length==2,"bitmap and PNG paste append independently");
        Check(pane.PasteImages(new DataObject(DataFormats.FileDrop,new[]{a.Location,b.Location}))&&chat.DraftImages.Length==4,
            "multiple copied picture files");
        var first=chat.Attachment;var removed=chat.DraftImages[1];
        Press(Descendants<Button>(pane.Attached.Children[1]).Single(x=>x.ToolTip as string=="Убрать вложение"));
        Check(chat.DraftImages.SequenceEqual([first!,a,b])&&chat.Draft=="Сообщение с картинками"&&File.Exists(removed.Location),
            "remove one attachment without deleting source or text");
        w.Flush();
        Check(w.Db.Load().Single(x=>x.Id==chat.Id).DraftImages.Length==3,"multiple attachments in saved draft");
        Press(Photos().Single(t=>t.Picture.Index==-3));
        Check(pane.Gallery is {Count:3}&&pane.Gallery.FileShown==b,"draft gallery opens selected attachment");
        pane.Gallery!.Close();
        chat.History.RemoveAt(chat.History.Count-1); // The earlier deleted-file fixture cannot be sent to an API.
        var probe=new SideProbe(async turn=>{
            Check(turn.Content().Length==4,"CLI receives all images");
            using var api=Api.Build(turn,"dummy");
            using var json=System.Text.Json.JsonDocument.Parse(await api.Content!.ReadAsStringAsync());
            Check(json.RootElement.GetProperty("input").EnumerateArray().Last().GetProperty("content").GetArrayLength()==4,
                "API receives all images");
            turn.Append("Готово");
        });
        await w.Send(chat,probe);
        Check(chat.DraftImages.Length==0&&chat.History[^2].Images.Count()==3&&chat.History[^1].Text=="Готово",
            "sent attachments move from draft to history");
        w.Pref.Dark=dark;w.ApplyTheme();
    }
}
