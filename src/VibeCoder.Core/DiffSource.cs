using System.Text;
using static VibeCoder.GitClient;

namespace VibeCoder;

internal sealed record DiffSource(string Root,string Path,string Before,string After,GitChange? Local=null,string? Commit=null,string? WorktreeBase=null)
{
    internal FileComparison? Pair {get;init;}
    internal string EncodingKey=>GitEncoding.Key(Root,Path);
}

internal sealed record GitEncoding(string Label,int CodePage)
{
    internal static readonly GitEncoding[] All=[new("UTF-8",65001),new("WIN-1251",1251),new("DOS-866",866),
        new("KOI8-R",20866),new("WIN-1252",1252),new("ISO-8859-1",28591)];
    static GitEncoding()=>Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    internal static string Key(string folder,string path)=>"git/codepage/"+folder.ToUpperInvariant()+"/"+path;
    public override string ToString()=>Label;
    internal Encoding Charset=>Encoding.GetEncoding(CodePage);

    // Git writes path metadata in UTF-8 but copies the original file bytes into each hunk.
    internal string DecodePatch(string data)
    {
        int hunk=data.IndexOf("\n@@ ",StringComparison.Ordinal);
        if(hunk<0)return Encoding.UTF8.GetString(Encoding.Latin1.GetBytes(data));
        var bytes=Encoding.Latin1.GetBytes(data);
        return Encoding.UTF8.GetString(bytes,0,hunk)+Charset.GetString(bytes,hunk,bytes.Length-hunk);
    }
}
