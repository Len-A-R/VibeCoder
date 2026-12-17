using System.Text;

namespace VibeCoder;

// Only the host chooses a data directory and secret store. Never serialize secret values in Preferences.
public static class Platform
{
    public const string DefaultAccent="#226F66";
    public static string DataDirectory {get;set;}=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"VibeCoder");
    public static Func<string,string> ReadSecret {get;set;}=_=>"";
    public static string JiraKey(Preferences p)=>"Jira/"+p.Jira.TrimEnd('/')+"/"+p.JiraAuth+"/"+p.User;

    internal static string ReadTextFile(string path)=>ReadTextFile(path,0).Text;

    internal static (string Text,int CodePage) ReadTextFile(string path,int codePage)
    {
        using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
        if(stream.Length>8*1024*1024)throw new IOException("Файл больше 8 МБ. Используйте внешний редактор.");
        var bytes=new byte[(int)stream.Length];stream.ReadExactly(bytes);
        if(codePage==0)
        {
            if(bytes.AsSpan().StartsWith(Encoding.Unicode.Preamble))codePage=1200;
            else if(bytes.AsSpan().StartsWith(Encoding.BigEndianUnicode.Preamble))codePage=1201;
        }
        if(codePage is not (1200 or 1201)&&bytes.Contains((byte)0))
            throw new IOException("Двоичный файл. Просмотр текста недоступен.");
        if(codePage==0)
        {
            try{return (new UTF8Encoding(false,true).GetString(bytes).TrimStart('\uFEFF'),65001);}
            catch(DecoderFallbackException){codePage=1251;}
        }
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var encoding=Encoding.GetEncoding(codePage);
        var offset=bytes.AsSpan().StartsWith(encoding.Preamble)?encoding.Preamble.Length:0;
        var text=encoding.GetString(bytes,offset,bytes.Length-offset);
        if(text.Contains('\0'))throw new IOException("Двоичный файл. Просмотр текста недоступен.");
        return (text,codePage);
    }
}
