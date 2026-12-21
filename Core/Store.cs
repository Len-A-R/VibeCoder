using Microsoft.Data.Sqlite;
using System.Text.Json;
using System.IO;

namespace VibeCoder;

public sealed partial class Store : IDisposable
{
    readonly SqliteConnection db;
    public Store(string folder)
    {
        Directory.CreateDirectory(folder);
        db = new(new SqliteConnectionStringBuilder { DataSource = Path.Combine(folder,"workspace.db"), Pooling = false }.ToString());
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            PRAGMA journal_mode=WAL;
            PRAGMA busy_timeout=5000;
            CREATE TABLE IF NOT EXISTS docs(id TEXT PRIMARY KEY, data TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS prefs(id TEXT PRIMARY KEY, data TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS map_operations(owner TEXT NOT NULL, task TEXT NOT NULL, files INTEGER NOT NULL, body TEXT NOT NULL);
            CREATE INDEX IF NOT EXISTS map_operations_task ON map_operations(owner,task);
            CREATE TABLE IF NOT EXISTS map_versions(
                owner TEXT NOT NULL, version TEXT NOT NULL, info TEXT NOT NULL, body BLOB NOT NULL,
                PRIMARY KEY(owner,version));
            CREATE VIRTUAL TABLE IF NOT EXISTS idx USING fts5(id UNINDEXED, text, tokenize='unicode61');
            """;
        cmd.ExecuteNonQuery();
    }

    SqliteCommand Command(string sql, string key = "", string data = "")
    {
        var cmd = db.CreateCommand();
        cmd.CommandText = sql;
        cmd.Parameters.AddWithValue("$k", key);
        cmd.Parameters.AddWithValue("$v", data);
        return cmd;
    }
    public List<PageState> Load()
    {
        using var cmd = Command("SELECT data FROM docs");
        using var reader = cmd.ExecuteReader();
        var rows = new List<PageState>();
        while (reader.Read())
        {
            var d = JsonSerializer.Deserialize<PageState>(reader.GetString(0))!;
            if (d.Kind == Kind.Chat && d.Status == "Работает") d.Status = "Прерван";
            d.RestoreSides();
            AsyncQuestions.Restore(d);
            foreach(var side in d.SideChats)AsyncQuestions.Restore(side);
            rows.Add(d);
        }
        return rows;
    }
    public void Save(PageState d)=>SaveBatch([d]);
    internal void DeleteChats(string[] ids,IEnumerable<string> bookmarks,string catalogKey,string catalog)
    {
        using var tx=db.BeginTransaction();
        void Execute(string sql,string key,string data="")
        {
            using var cmd=Command(sql,key,data);
            cmd.Transaction=tx;
            cmd.ExecuteNonQuery();
        }
        foreach(var id in ids)Execute("DELETE FROM idx WHERE id=$k; DELETE FROM docs WHERE id=$k",id);
        foreach(var id in bookmarks)
        {
            Execute("DELETE FROM prefs WHERE id=$k","question-bookmarks/"+id);
            Execute("DELETE FROM prefs WHERE instr(id,$k)=1; DELETE FROM map_operations WHERE instr(owner,$k)=1; DELETE FROM map_versions WHERE instr(owner,$k)=1","answer-map/"+id+"/");
        }
        Execute("INSERT OR REPLACE INTO prefs VALUES ($k,$v)",catalogKey,catalog);
        tx.Commit();
    }
    public void SaveBatch(IEnumerable<PageState> documents)
    {
        using var tx = db.BeginTransaction();
        foreach(var d in documents)Write(d,tx);
        tx.Commit();
    }

    void Write(PageState d,SqliteTransaction tx)
    {
        using var doc = Command("INSERT OR REPLACE INTO docs VALUES($k,$v)", d.Id, JsonSerializer.Serialize(d));
        doc.Transaction = tx;
        doc.ExecuteNonQuery();
        var terms = string.Join('\n',new[]{d.Title,d.Ticket,d.Agent,d.Body,d.Folder}.Concat(d.History.Select(x=>x.Text)));
        using var idx = Command("DELETE FROM idx WHERE id=$k; INSERT INTO idx VALUES ($k,$v)",d.Id,terms);
        idx.Transaction = tx;
        idx.ExecuteNonQuery();
    }
    public HashSet<string> Search(string term)
    {
        var result = new HashSet<string>();
        var expression = string.Join(" AND ",term.Split(' ',StringSplitOptions.RemoveEmptyEntries)
            .Select(t => "\""+t.Replace("\"","\"\"")+"\"*"));
        if (expression.Length==0) return result;
        using var cmd = Command("SELECT id FROM idx WHERE idx MATCH $k",expression);
        using var r=cmd.ExecuteReader();
        while (r.Read()) result.Add(r.GetString(0));
        return result;
    }
    public string? Get(string key)
    {
        using var cmd = Command("SELECT data FROM prefs WHERE id=$k",key);
        return cmd.ExecuteScalar() as string;
    }
    public void Set(string key, string value)
    {
        using var cmd = Command("INSERT OR REPLACE INTO prefs VALUES ($k,$v)",key,value);
        cmd.ExecuteNonQuery();
    }
    internal void Forget(string key)
    {
        using var cmd=Command("DELETE FROM prefs WHERE id=$k",key);
        cmd.ExecuteNonQuery();
    }
    internal IEnumerable<string> MapHeaders(string prefix)
    {
        using var cmd=Command("SELECT json_extract(data,'$.Info') FROM prefs WHERE instr(id,$k)=1",prefix);
        using var rows=cmd.ExecuteReader();
        while(rows.Read())yield return rows.GetString(0);
    }
    public List<string> Layouts(string prefix)
    {
        using var cmd=Command("SELECT id FROM prefs WHERE instr(id,$k)=1 ORDER BY id",prefix);
        using var reader=cmd.ExecuteReader();
        List<string> names=[];
        while(reader.Read())names.Add(reader.GetString(0)[prefix.Length..]);
        return names;
    }
    public void Dispose()=>db.Dispose();
}
