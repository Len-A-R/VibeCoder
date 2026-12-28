namespace VibeCoder;

// A view of a turn, not new history entries. File citations, map anchors and
// user-question navigation continue to address the original history indexes.
internal sealed class ChatTimeline
{
    internal readonly Dictionary<int,string> BeforeAction=[];
    internal readonly Dictionary<int,string> RemainingProgress=[];
    internal int LiveStart {get;private set;}

    internal static ChatTimeline Build(IReadOnlyList<Entry> history,string agent,string live,int start=0)
    {
        var result=new ChatTimeline();
        var offsets=new List<(int Index,int Offset)>();
        int Place(string text,int limit)
        {
            int from=0;
            foreach(var (index,offset) in offsets)
            {
                if(offset<=from||offset>limit)continue;
                var update=ChatText.Clean(text[from..offset].Trim());
                if(update!="")result.BeforeAction[index]=update;
                from=offset;
            }
            return from;
        }
        for(int i=start;i<history.Count;i++)
        {
            var item=history[i];
            if(item.Role is "Команда" or "Файлы")
            {
                if(item.ActionOffset>0)offsets.Add((i,item.ActionOffset));
                continue;
            }
            if(item.Role==agent&&offsets.Count!=0)
            {
                int limit=ChatText.Offset(item);
                int from=Place(item.Text,limit);
                if(from>0)result.RemainingProgress[i]=ChatText.Clean(item.Text[from..limit].Trim());
            }
            if(item.Role==agent||item.Role is "Вы" or "Система")offsets.Clear();
        }
        if(live.Length>0)result.LiveStart=Place(live,live.Length);
        return result;
    }
}
