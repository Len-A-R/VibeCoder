using System.Text.Json;

namespace VibeCoder;

public sealed record MapAuthor(string TaskId,string Session,string Agent,string Model,string Title,string Tool);
public sealed record MapAudit(MapAuthor Author,DateTime At,int Revision,MapPatch Patch)
{
    public static MapAudit Capture(AnswerMap original,MapEdit edit,MapState before,MapState after)
    {
        var author=edit.Author??new MapAuthor(Guid.NewGuid().ToString("N"),"","Пользователь","",edit.Action,edit.Action);
        if(author.TaskId==null||!Guid.TryParseExact(author.TaskId,"N",out _)||author.Agent is not {Length:<=64}||
            author.Model is not {Length:<=120}||author.Session is not {Length:<=80}||author.Title is not {Length:<=180}||
            author.Tool is not {Length:<=100})throw new IOException("Проверьте сведения о задаче.");
        return new(author,DateTime.UtcNow,after.Revision,MapPatch.Between(original,before,after));
    }
}

public sealed partial class Store
{
    internal MapAudit[] Operations(string key,bool files=true)
    {
        using var list=Command("SELECT body FROM map_operations WHERE owner=$k AND (files=0 OR $allow=1) ORDER BY rowid DESC LIMIT 4096",key);
        list.Parameters.AddWithValue("$allow",files?1:0);
        using var rows=list.ExecuteReader();
        var result=new List<MapAudit>();
        int bytes=0;
        while(rows.Read())
        {
            string body=rows.GetString(0);
            bytes+=body.Length;
            if(result.Count>0&&bytes>4_000_000)break;
            if(JsonSerializer.Deserialize<MapAudit>(body) is {} item)result.Add(item);
        }
        return result.ToArray();
    }
}
