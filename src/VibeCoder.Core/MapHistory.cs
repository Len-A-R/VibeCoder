using System.IO.Compression;
using System.Text;
using System.Text.Json;

namespace VibeCoder;

public sealed record MapVersionInfo(string Id,DateTime At,string Title,int Revision,string Action,bool Files=false);

public sealed partial class Store
{
    internal void SaveMap(string key,string actual,MapVersionInfo? prior,Func<string>? snapshot,MapAudit? audit=null,IReadOnlyDictionary<string,string>? related=null)
    {
        using var tx=db.BeginTransaction();
        bool checkpoint=true;
        if(audit!=null)
        {
            using var exists=Command("SELECT 1 FROM map_operations WHERE owner=$k AND task=$v LIMIT 1",key,audit.Author.TaskId);
            exists.Transaction=tx;checkpoint=exists.ExecuteScalar()==null;
            using var log=Command("INSERT INTO map_operations(owner,task,files,body) VALUES($k,$task,$files,$v)",key,JsonSerializer.Serialize(audit));
            log.Transaction=tx;log.Parameters.AddWithValue("$task",audit.Author.TaskId);
            log.Parameters.AddWithValue("$files",prior?.Files==true?1:0);log.ExecuteNonQuery();
        }
        if(checkpoint&&prior!=null&&snapshot!=null)
        {
            using var buffer=new MemoryStream();
            using(var zip=new BrotliStream(buffer,CompressionLevel.Fastest,true))zip.Write(Encoding.UTF8.GetBytes(snapshot()));
            using var insert=Command("INSERT INTO map_versions(owner,version,info,body) VALUES($k,$id,$v,$body)",key,JsonSerializer.Serialize(prior));
            insert.Transaction=tx;
            insert.Parameters.AddWithValue("$id",prior.Id);
            insert.Parameters.AddWithValue("$body",buffer.ToArray());
            insert.ExecuteNonQuery();
            using var prune=Command("""
                DELETE FROM map_versions WHERE owner=$k AND rowid IN
                    (SELECT rowid FROM map_versions WHERE owner=$k ORDER BY rowid DESC LIMIT -1 OFFSET 50)
                """,key);
            prune.Transaction=tx;prune.ExecuteNonQuery();
        }
        using var save=Command("INSERT OR REPLACE INTO prefs VALUES ($k,$v)",key,actual);
        save.Transaction=tx;save.ExecuteNonQuery();
        if(related!=null)foreach(var (id,value) in related)
        {
            using var write=Command("INSERT OR REPLACE INTO prefs VALUES ($k,$v)",id,value);
            write.Transaction=tx;write.ExecuteNonQuery();
        }
        tx.Commit();
    }

    internal MapVersionInfo[] Versions(string key,bool files=true)
    {
        using var list=Command("SELECT info FROM map_versions WHERE owner=$k ORDER BY rowid DESC",key);
        using var rows=list.ExecuteReader();
        var result=new List<MapVersionInfo>();
        while(rows.Read())
        {
            var info=JsonSerializer.Deserialize<MapVersionInfo>(rows.GetString(0));
            if(info!=null&&(files||!info.Files))result.Add(info);
        }
        return result.ToArray();
    }

    internal string VersionBody(string key,string version,bool files=true)
    {
        using var query=Command("SELECT body,info FROM map_versions WHERE owner=$k AND version=$v",key,version);
        using var row=query.ExecuteReader();
        if(!row.Read()||JsonSerializer.Deserialize<MapVersionInfo>(row.GetString(1)) is not {} info||!files&&info.Files)
            throw new IOException("Версия карты недоступна.");
        using var zip=new BrotliStream(new MemoryStream((byte[])row.GetValue(0)),CompressionMode.Decompress);
        using var reader=new StreamReader(zip);
        return reader.ReadToEnd();
    }
    internal void RemoveMap(string key,IEnumerable<string>? sheets=null)
    {
        using var tx=db.BeginTransaction();
        foreach(var id in (sheets??[]).Append(key))
        {
            using var cmd=Command("DELETE FROM map_operations WHERE owner=$k; DELETE FROM map_versions WHERE owner=$k; DELETE FROM prefs WHERE id=$k",id);
            cmd.Transaction=tx;cmd.ExecuteNonQuery();
        }
        tx.Commit();
    }
}
