using System.Text;

namespace VibeCoder;

// A side session receives the visible conversation, never the main agent's session ID.
// Stateful CLI agents only need new messages after the first successful exchange.
internal sealed record SideContext(int End,List<Entry> Entries)
{
    internal static SideContext Capture(PageState side)
    {
        var main=side.MainChat!;
        int end=main.History.Count;
        int start=!side.Direct&&side.Session!=""&&side.SharedEntries<=end?Math.Max(0,side.SharedEntries):0;
        var entries=new List<Entry>();
        if(main.Busy&&main.Live.Length>0)entries.Add(new(main.Agent,main.Live,DateTime.Now));
        for(int i=end-1;i>=start;i--)
        {
            var entry=main.History[i];
            if(entry.ExcludeFromApi||entry.Role!="Вы"&&entry.Role!=main.Agent)continue;
            entries.Add(entry);
        }
        entries.Reverse();
        return new(end,entries);
    }

    internal string WithPrompt(string question)
    {
        if(Entries.Count==0)return question;
        var text=new StringBuilder("Ниже — контекст основного диалога. Предыдущие сообщения привожу для справки. Отвечай только на новый вопрос бокового чата.\n\n");
        foreach(var entry in Entries)
        {
            text.Append(entry.Role=="Вы"?"Пользователь":entry.Role).Append(": ").AppendLine(entry.Text);
            if(entry.File is {Picture:true} image)text.AppendLine("[Изображение: "+image.Location+"]");
        }
        return text.Append("\nНовый вопрос бокового чата:\n").Append(question).ToString();
    }
}
