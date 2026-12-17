using System.Text.Json;

namespace VibeCoder.Runtime;

public static class AnswerMaps
{
    static string Key(string chat,AnswerMap map)=>"answer-map/"+chat+"/"+map.Key;

    public static MapState Load(Store db,string chat,AnswerMap map)
    {
        var saved=db.Get(Key(chat,map));
        if(saved==null)return map.Initial();
        return JsonSerializer.Deserialize<MapState>(saved)??map.Initial();
    }

    public static MapState Save(Store db,string chat,AnswerMap map,MapEdit edit)
    {
        var next=map.Apply(Load(db,chat,map),edit);
        db.Set(Key(chat,map),JsonSerializer.Serialize(next));
        return next;
    }

    // The host resolves the original answer in this project's visible messages.
    // Clients cannot supply source text, a different chat ID, or a storage key.
    public static Reply Handle(Store db,PageState chat,Entry[] history,Request request,bool observer)
    {
        bool write=request.Action=="map-edit";
        if(write&&(observer||request.Map==null))return new(Error:"Изменение карты недоступно.");
        if(request.Text is not {Length:64})return new(Error:"Некорректная ссылка на ответ.");
        var message=Materials.Messages(history,chat.Folder).LastOrDefault(m=>
            m.Role==chat.Agent&&m.Text.Length>0&&AnswerMap.KeyFor(m.At,m.Text)==request.Text);
        if(message==null)return new(Error:"Ответ больше недоступен. Откройте диалог заново.");
        try
        {
            var map=new AnswerMap(message.Text,message.At,chat.Agent);
            return new(Map:write?Save(db,chat.Id,map,request.Map!):Load(db,chat.Id,map));
        }
        catch(IOException ex){return new(Error:ex.Message);}
    }
}
