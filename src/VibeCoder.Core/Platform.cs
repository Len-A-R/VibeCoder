using System.Text;

namespace VibeCoder;

// Only the host chooses a data directory and secret store. Never serialize secret values in Preferences.
public static class Platform
{
    public const string DefaultAccent="#226F66";
    public static string DataDirectory {get;set;}=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"VibeCoder");
    public static Func<string,string> ReadSecret {get;set;}=_=>"";
    public static string JiraKey(Preferences p)=>"Jira/"+p.Jira.TrimEnd('/')+"/"+p.JiraAuth+"/"+p.User;

    internal static string ReadTextFile(string path)
    {
        using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
        if(stream.Length>8*1024*1024)throw new IOException("Файл больше 8 МБ. Используйте внешний редактор.");
        var bytes=new byte[(int)stream.Length];stream.ReadExactly(bytes);
        if(bytes.AsSpan().StartsWith(Encoding.Unicode.Preamble))return Encoding.Unicode.GetString(bytes,2,bytes.Length-2);
        if(bytes.AsSpan().StartsWith(Encoding.BigEndianUnicode.Preamble))return Encoding.BigEndianUnicode.GetString(bytes,2,bytes.Length-2);
        if(bytes.Contains((byte)0))throw new IOException("Двоичный файл. Просмотр текста недоступен.");
        try{return new UTF8Encoding(false,true).GetString(bytes).TrimStart('\uFEFF');}
        catch(DecoderFallbackException)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(1251).GetString(bytes);
        }
    }
}
