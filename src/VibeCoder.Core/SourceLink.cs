using System.Text.RegularExpressions;

namespace VibeCoder;

public sealed partial record SourceLink(string Path,int First=0,int Last=0)
{
    [GeneratedRegex(@"(?:#L(?<first>[0-9]+)(?:C[0-9]+)?(?:[-–—]L?(?<last>[0-9]+)(?:C[0-9]+)?)?|:(?<first>[0-9]+)(?::[0-9]+)?(?:[-–—](?<last>[0-9]+))?)$",RegexOptions.IgnoreCase)]
    private static partial Regex Anchor();
    [GeneratedRegex(@"(?:строк[аиуе]?|lines?|#L)\s*(?<first>[0-9]+)(?:\s*[-–—]\s*L?(?<last>[0-9]+))?",RegexOptions.IgnoreCase)]
    private static partial Regex RangeInTitle();
    public static SourceLink? Parse(string? address,string label)
    {
        if(string.IsNullOrWhiteSpace(address)||address.Length>8192)return null;
        var path=address.Trim().Replace('\\','/');
        if(path.StartsWith("file:///",StringComparison.OrdinalIgnoreCase))path=path[7..];
        else if(path.StartsWith("sandbox:/",StringComparison.OrdinalIgnoreCase))path=path[8..];
        if(path.Contains("://")||path.StartsWith('#'))return null;
        int first=0,last=0;
        var anchor=Anchor().Match(path);
        if(anchor.Success)
        {
            if(!int.TryParse(anchor.Groups["first"].Value,out first)||first==0)return null;
            if(anchor.Groups["last"].Success&&!int.TryParse(anchor.Groups["last"].Value,out last))return null;
            path=path[..anchor.Index];
        }
        if(path.Contains('#')||path.Contains('?'))return null;
        path=Uri.UnescapeDataString(path).Replace('\\','/');
        if(path.Length>3&&path[0]=='/'&&path[2]==':')path=path[1..];
        bool drive=path.Length>2&&char.IsAsciiLetter(path[0])&&path[1]==':'&&path[2]=='/';
        if(path.StartsWith("//")||path.Any(char.IsControl)||path.AsSpan(drive?2:0).Contains(':')||path.EndsWith('/'))return null;
        var caption=RangeInTitle().Match(label);
        if(caption.Success&&int.TryParse(caption.Groups["first"].Value,out int start)&&start>0&&(first==0||first==start))
        {
            first=start;
            if(last==0&&int.TryParse(caption.Groups["last"].Value,out int end))last=end;
        }
        if(path==""||last!=0&&last<first||first==0&&!System.IO.Path.HasExtension(path))return null;
        return new(path,first,Math.Max(first,last));
    }

    public string Location=>First==0?"":First==Last?"строка "+First:$"строки {First}–{Last}";
    public string Caption(string name)=>First==0||RangeInTitle().IsMatch(name)?name:name+" ("+Location+")";
    public (int Start,int Length)? Selection(string text)
    {
        if(First<1)return null;
        int start=0;
        for(int i=1;i<First;i++)
        {
            int newline=text.IndexOf('\n',start);
            if(newline<0)return null;
            start=newline+1;
        }
        int end=start;
        for(int i=First;i<=Math.Max(First,Last);i++)
        {
            end=text.IndexOf('\n',end);
            if(end<0){end=text.Length;break;}
            if(i==Last||Last==0)break;
            end++;
        }
        if(end>start&&text[end-1]=='\r')end--;
        return (start,end-start);
    }
}
