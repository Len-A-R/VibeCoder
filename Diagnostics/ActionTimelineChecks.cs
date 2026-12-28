using System.Windows.Documents;
using System.Windows.Threading;
using VibeCoder.Runtime;

namespace VibeCoder;

internal static partial class SelfTest
{
    static async Task CheckActionTimeline(MainWindow w,string folder,CancellationToken cancel)
    {
        var chat=w.Add(new PageState{Agent="Codex",Kind=Kind.Chat,Direct=true,Folder=folder,Title="Последовательность действий"});
        chat.Add("Вы","Проверь изменения и собери проект.");
        chat.Busy=true;
        var turn=new Turn(chat,w.Pref,"",cancel,_=>false,_=>{});
        turn.Append("Сначала проверю изменения.");
        turn.Tool("git status --short","a");
        w.Arrange([chat],false);
        var pane=(ChatPane)w.Dock.ActiveContent;
        var thread=(StackPanel)pane.ConversationScroll.Content;
        async Task Layout(){await w.Dispatcher.InvokeAsync(w.UpdateLayout,DispatcherPriority.ApplicationIdle);}
        Expander[] Groups()=>thread.Children.OfType<Expander>().ToArray();
        string TextOf(UIElement element)=>string.Join(" ",Descendants<MarkdownView>(element).Select(m=>
            new TextRange(m.Document.ContentStart,m.Document.ContentEnd).Text));
        bool After(Expander group,string text)
        {
            int index=thread.Children.IndexOf(group);
            return index>0&&TextOf(thread.Children[index-1]).Contains(text);
        }
        try
        {
            await Layout();
            Check(After(Groups().Single(),"Сначала проверю"),"first live command follows its message");
            Groups()[0].IsExpanded=true;
            ((StackPanel)Groups()[0].Content).Children.OfType<Expander>().Single().IsExpanded=true;
            turn.ToolDone("a",output:"M  Project.cs");
            turn.Tool("git diff --stat","b");turn.ToolDone("b",output:"1 file changed");
            turn.Append("\n\nТеперь соберу проект.");
            turn.Tool("dotnet build -c Release","c");await Layout();
            Check(Groups().Length==2&&Groups()[0].IsExpanded&&
                ((StackPanel)Groups()[0].Content).Children.OfType<Expander>().First().IsExpanded&&
                ((StackPanel)Groups()[0].Content).Children.Count==2&&After(Groups()[1],"Теперь соберу"),
                "separate live action groups preserve expanded command and tool output");
            turn.ToolDone("c","dotnet build -c Release\nКод завершения 0","Build succeeded.");
            int cut=chat.Live.Length+2;
            turn.Append("\n\nСборка прошла успешно.");
            chat.History.Add(new Entry(chat.Agent,chat.Live,DateTime.Now){AnswerStart=cut});
            chat.Live="";chat.Busy=false;await Layout();
            Check(Groups().Length==2&&After(Groups()[0],"Сначала проверю")&&After(Groups()[1],"Теперь соберу")&&
                Groups()[0].IsExpanded&&chat.History.Count==5,"final reply keeps message boundaries and original history indexes");
            var remote=Materials.Chat(chat.History.ToArray(),folder,chat.Agent,"");
            Check(remote.Entries.Select(m=>m.Role).SequenceEqual(["Вы","Codex","Команда","Команда","Codex","Команда","Codex"])&&
                remote.Entries.Count(m=>m.Commentary)==2&&remote.Entries[^1].Text=="Сборка прошла успешно."&&
                remote.Entries.All(m=>string.IsNullOrEmpty(m.Progress)),"linked chat receives same sequence without duplicate progress");
            Groups()[0].IsExpanded=false;await Layout();
            await Capture(w,"action-timeline");
            chat.Add("Вы","Ещё один запрос");
            chat.Add("Команда","git log -1");
            chat.Add("Codex","Последний коммит проверен.");
            await Layout();
            Check(After(Groups().Last(),"Последний коммит"),"legacy actions without offsets follow the reply");
        }
        finally{chat.Busy=false;}
    }
}
