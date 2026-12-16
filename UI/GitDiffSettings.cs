namespace VibeCoder;

internal sealed class GitDiffSettings
{
    const string Key="git/context-lines";
    internal const int Limit=999;
    readonly Store db;
    internal int Lines {get;private set;}=12;
    internal event Action? Changed;

    internal GitDiffSettings(Store db)
    {
        this.db=db;
        if(int.TryParse(db.Get(Key),out int saved)&&saved is >=0 and <=Limit)Lines=saved;
    }
    internal void Set(int lines)
    {
        if(lines is <0 or >Limit||lines==Lines)return;
        db.Set(Key,lines.ToString());
        Lines=lines;Changed?.Invoke();
    }
}
