using System.Windows.Input;
using System.Windows.Threading;

namespace VibeCoder;

internal static partial class SelfTest
{
    static async Task QuestionRailChecks(MainWindow w)
    {
        async Task Layout()
        {
            await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
            w.UpdateLayout();
            await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
        }
        var original=w.Pref.Dark;
        w.Pref.Dark=true;w.ApplyTheme();
        var chat=new PageState{Agent="Codex",Kind=Kind.Chat,Title="Интерфейс VibeCoder",Direct=true};
        for(int i=0;i<62;i++)
        {
            chat.Add("Вы","Вопрос "+i);
            chat.Add("Codex","Ответ "+i);
        }
        chat.Add("Вы","Закоммить их тоже");
        chat.Add("Команда","Служебное сообщение");
        chat.Add("Codex","Закоммитил изменения акцентного цвета.\n\n**3feb176** — Добавить выбор и предпросмотр акцентного цвета в настройках оформления.");
        chat.Add("Вы","Добавь в контроль версий кнопки Fetch, Pull, Push и Stash.");
        chat.Add("Codex","Добавил четыре команды. При отправке можно выбрать удалённую ветку.");
        chat.Add("Вы","Показывай в графе коммитов значок удалённой ветки.");
        chat.Add("Codex","Облако отмечает удалённую ветку, а галочка — текущую локальную. Если обе указывают на один коммит, значки стоят рядом.");
        w.Add(chat);w.Arrange([chat],false);
        await Layout();
        var pane=(ChatPane)w.Dock.ActiveContent;
        var rail=pane.Questions;
        ScrollViewer Viewer()=>pane.ConversationScroll;
        async Task KeyPress(Key key)
        {
            // The hidden test window shares the desktop's physical modifier keys.
            for(int i=0;i<100&&Keyboard.Modifiers!=ModifierKeys.None;i++)await Task.Delay(50);
            Check(Keyboard.Modifiers==ModifierKeys.None,"unmodified navigation key "+key);
            rail.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(w),0,key)
                {RoutedEvent=Keyboard.KeyDownEvent});
        }
        bool HasQuestion(string text)=>Descendants<MarkdownView>(pane).Any(v=>
            new System.Windows.Documents.TextRange(v.Document.ContentStart,v.Document.ContentEnd).Text.Trim()==text);
        Check(rail.Count==65&&rail.ActiveEntry==129,"one navigation mark per user prompt across all pages");
        Check(rail.InputHitTest(new Point(14,rail.ActualHeight/2))==rail,"ruler hit area includes gaps between ticks");
        Check(!Descendants<Button>(pane).Any(b=>b.Content as string is "‹ Ранее" or "Позже ›")&&!HasQuestion("Вопрос 0"),"history starts at the latest batch without page buttons");
        Viewer().ScrollToTop();await Layout();
        Check(HasQuestion("Вопрос 30")&&Viewer().VerticalOffset>100&&HasQuestion("Вопрос 61"),"scrolling up prepends history and preserves the viewport");
        Viewer().ScrollToEnd();await Layout();
        rail.Preview(62);
        await Layout();
        Check(rail.Card.IsVisible&&rail.PreviewEntry==124&&rail.PreviewText.StartsWith("Закоммитил")&&!rail.PreviewText.Contains("Служебное"),
            "question preview skips command output");
        Check(rail.Bookmark.InputHitTest(new Point(10,8))!=null&&rail.PreviewText.Contains("\n\n"),"interactive bookmark and paragraph preview");
        await Capture(w,"questions-dark");
        rail.Bookmark.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(rail.IsMarked(124)&&rail.ActiveEntry==129,"bookmark does not navigate");
        rail.Go();
        await Layout();
        Check(rail.ActiveEntry==124&&Viewer().VerticalOffset<Viewer().ScrollableHeight&&HasQuestion("Закоммить их тоже"),
            "click jumps to visible prompt and closes preview");
        var viewer=Viewer();
        var point=rail.TranslatePoint(new Point(rail.ActualWidth*.5,rail.ActualHeight*.5),pane);
        Check(pane.InputHitTest(point)!=rail,"rail does not intercept chat selection");
        await KeyPress(Key.Home);await KeyPress(Key.Enter);
        await Layout();
        Check(rail.ActiveEntry==0&&HasQuestion("Вопрос 0")&&!HasQuestion("Вопрос 61")&&viewer.VerticalOffset<100,
            $"first question opens the oldest page ({rail.ActiveEntry}, {HasQuestion("Вопрос 0")}, {HasQuestion("Вопрос 61")}, {viewer.VerticalOffset})");
        Viewer().ScrollToEnd();await Layout();
        Check(HasQuestion("Вопрос 30")&&HasQuestion("Вопрос 0")&&Viewer().VerticalOffset<Viewer().ScrollableHeight-100,
            "scrolling down after a jump appends the next batch without skipping it");
        rail.Preview(19);rail.Go();await Layout();
        Check(rail.ActiveEntry==38&&HasQuestion("Ответ 19"),"navigate to the end of an old page");
        rail.Preview(28);rail.Go();await Layout();
        Check(rail.ActiveEntry==56&&HasQuestion("Вопрос 28")&&HasQuestion("Ответ 28"),"jump to another page");
        var initialHeight=w.Height;
        w.Height=w.MinHeight;await Layout();
        await Capture(w,"questions-small");
        rail.Preview(63);await Layout();
        Check(rail.Card.IsVisible&&Canvas.GetTop(rail.Card)+rail.Card.ActualHeight<=rail.ActualHeight,
            $"preview fits after shrinking long chat ({rail.Card.IsVisible}, {Canvas.GetTop(rail.Card)} + {rail.Card.ActualHeight} / {rail.ActualHeight})");
        w.Height=initialHeight;await Layout();
        chat.Busy=true;
        chat.Live="Текущий ответ";
        chat.Add("Codex","Продолжение");
        chat.Live="";chat.Busy=false;
        await Layout();
        Check(rail.ActiveEntry==56&&HasQuestion("Вопрос 28"),"receiving an answer keeps the selected older question");
        chat.Add("Вы","Проверка нового сообщения");
        chat.Busy=true;
        chat.Live="Ответ ещё формируется";await Layout();
        Check(pane.Working.IsVisible&&pane.Working.Animating==SystemParameters.ClientAreaAnimation,"activity indicator follows streaming and Windows motion preference");
        chat.Waiting=true;await Layout();
        Check(pane.Working.IsVisible&&!pane.Working.Animating&&Descendants<TextBlock>(pane.Working).Any(t=>t.Text=="Нужен ваш ответ"),
            "agent question pauses the animation");
        chat.Waiting=false;await Layout();
        Check(pane.Working.Animating==SystemParameters.ClientAreaAnimation,"agent activity resumes");
        rail.Preview(65);
        Check(rail.Count==66&&rail.PreviewText==chat.Live,"preview includes current streaming answer");
        chat.Live="";chat.Add("Codex","Готово");chat.Busy=false;await Layout();
        Check(!pane.Working.IsVisible&&!pane.Working.Animating,"activity animation disposed at end of turn");
        await KeyPress(Key.End);await KeyPress(Key.Enter);await Layout();
        Check(rail.ActiveEntry==132&&HasQuestion("Проверка нового сообщения"),"End reaches latest question");
        viewer.ScrollToTop();await Layout();
        Check(rail.ActiveEntry!=132,"manual scroll updates active tick");
        w.Pref.Dark=false;w.ApplyTheme();
        w.Arrange([chat],false);await Layout();
        pane=(ChatPane)w.Dock.ActiveContent;rail=pane.Questions;
        Check(rail.IsMarked(124)&&rail.Count==66,"bookmark survives tab recreation");
        rail.Preview(62);await Layout();
        await Capture(w,"questions-light");
        rail.Preview(62);await KeyPress(Key.Space);
        Check(!rail.IsMarked(124),"keyboard bookmark toggle");
        await KeyPress(Key.Escape);
        Check(!rail.Card.IsVisible,"escape closes preview");
        var history=w.Add(new PageState{Agent="Claude",Title="Архив",Kind=Kind.Chat,Imported=true,Archived=true});
        history.Add("Вы","Тот же вопрос");history.Add("Система","Ошибка");
        history.Add("Вы","Тот же вопрос");history.Add("Claude","Другой ответ");
        w.Arrange([history],false);await Layout();
        pane=(ChatPane)w.Dock.ActiveContent;rail=pane.Questions;
        rail.Preview(0);
        Check(rail.PreviewText=="Нет текстового ответа","unanswered question never borrows the next reply");
        rail.Preview(1);rail.Go();await Layout();
        Check(rail.Count==2&&rail.ActiveEntry==2&&history.Archived&&!history.Busy,"duplicate prompts remain distinct in imported archive");
        w.Pref.Dark=original;w.ApplyTheme();
    }
}
