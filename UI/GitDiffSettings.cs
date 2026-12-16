using System.Text.Json;

namespace VibeCoder;

internal sealed class GitDiffSettings
{
    const string Key="git/context-lines";
    readonly Store db;
    internal DiffContext Lines {get;private set;}=DiffContext.Default;
    internal event Action? Changed;

    internal GitDiffSettings(Store db)
    {
        this.db=db;
        if(db.Get(Key) is {} saved&&JsonSerializer.Deserialize<DiffContext>(saved) is {Valid:true} context)Lines=context;
    }
    internal void Set(DiffContext lines)
    {
        if(!lines.Valid||lines==Lines)return;
        db.Set(Key,JsonSerializer.Serialize(lines));
        Lines=lines;Changed?.Invoke();
    }
}
