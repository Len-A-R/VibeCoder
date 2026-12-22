using System.Windows.Documents;
using System.Windows.Input;

namespace VibeCoder;

internal static partial class SelfTest
{
    static async Task ComposerChecks(MainWindow w)
    {
        var chat=w.Chat("Claude",direct:true);
        var input=((ChatPane)w.Dock.ActiveContent).Input;
        await w.Dispatcher.InvokeAsync(w.UpdateLayout,System.Windows.Threading.DispatcherPriority.ContextIdle);
        input.Focus();
        IEnumerable<Inline> Parts()=>input.Document.Blocks.OfType<Paragraph>().SelectMany(p=>p.Inlines);
        string Visible()=>string.Concat(Parts().OfType<Run>().Select(r=>r.Text));
        string[] Bullets()=>Parts().OfType<InlineUIContainer>().Select(c=>c.Child).OfType<TextBlock>().Select(t=>t.Text).ToArray();
        async Task Type(string text)
        {
            foreach(char c in text)
            {
                var before=input.Markdown;
                var composition=new TextComposition(InputManager.Current,input,c.ToString());
                input.RaiseEvent(new TextCompositionEventArgs(Keyboard.PrimaryDevice,composition){RoutedEvent=TextCompositionManager.TextInputEvent});
                await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
                if(input.Markdown!=before+c||chat.Draft!=input.Markdown)
                    throw new Exception($"input after '{before}' + '{c}' was '{input.Markdown}' draft '{chat.Draft}'");
            }
        }
        await Type("-");
        Check(Bullets().SequenceEqual(["•"]),"dash renders a bullet immediately");
        await Type(" Текст **важно** и *курсив*, ~~старое~~ и `код`.");
        Check(Visible()=="Текст важно и курсив, старое и код."&&Parts().OfType<Run>().Any(r=>r.Text=="важно"&&r.FontWeight==FontWeights.Bold)
            &&Parts().OfType<Run>().Any(r=>r.Text=="курсив"&&r.FontStyle==FontStyles.Italic)
            &&Parts().OfType<Run>().Any(r=>r.Text=="старое"&&r.TextDecorations==TextDecorations.Strikethrough),"inline punctuation hidden while typing");
        input.ContinueLine();
        Check(input.Markdown.EndsWith("\n- ")&&Bullets().Length==2,"list continues");
        input.ContinueLine();
        Check(input.Markdown.EndsWith(".\n")&&Bullets().Length==1,"empty item exits list");
        await Type("Дефис-в-слове [ссылка](https://example.org)!");
        Check(Visible().EndsWith("Дефис-в-слове ссылка!"),"links keep text and omit destination");
        input.SelectAllText();input.InsertText("Проверить");input.SelectAllText();input.Format("link");
        Check(input.Selection.Text=="https://","link command selects URL");
        input.InsertText("https://example.org");
        input.CaretPosition=input.Document.ContentEnd;
        await w.Dispatcher.InvokeAsync(w.UpdateLayout,System.Windows.Threading.DispatcherPriority.ContextIdle);
        Check(input.Markdown=="[Проверить](https://example.org)"&&Visible()=="Проверить","link hides after editing");
        EditingCommands.Backspace.Execute(null,input);
        Check(input.Markdown=="[Проверит](https://example.org)","backspace keeps the link destination");
        input.SelectAllText();input.InsertText("");input.Format("strike");input.InsertText("слово");
        Check(input.Markdown=="~~слово~~"&&Visible()=="слово","strike command preserves insertion point");
        input.SelectAllText();input.InsertText("9. План");input.ContinueLine();
        Check(input.Markdown=="9. План\n10. ","ordered list continues");
        ApplicationCommands.Undo.Execute(null,input);
        Check(input.Markdown=="9. План","undo restores formatted line");
        ApplicationCommands.Redo.Execute(null,input);
        Check(input.Markdown=="9. План\n10. ","redo restores formatted line");
        input.SelectAllText();input.InsertText("- [x] Готово");input.ContinueLine();
        Check(input.Markdown=="- [x] Готово\n- [ ] "&&Bullets().SequenceEqual(["☑","☐"]),"task restarts unchecked");
        input.SelectAllText();input.InsertText("");input.Format("bold");input.InsertText("слово");
        Check(input.Markdown=="**слово**"&&Visible()=="слово","empty bold command preserves insertion point");
        input.SelectAllText();input.InsertText("```sql\n- **literal**\n```");
        Check(Visible()=="sql- **literal**","code fences preserve literal markers");
        const string example="# Проверка перед выпуском\n- Сравнить **обе версии** и проверить `git status`.\n- Посмотреть [описание задачи](https://example.org) и *комментарии*.\n- [x] Собрать приложение\n- [ ] Запустить тесты\n> Сохранить отчёт о проверке.";
        input.SelectAllText();input.InsertText(example);
        Check(chat.Draft==example&&input.Markdown==example&&Visible().StartsWith("Проверка")&&input.Document.Blocks.FirstBlock!.FontSize>18,
            "draft round-trips heading, lists, link, quote and emphasis");
        await Capture(w,"chat-live-markdown");
    }
}
