using System.Text.RegularExpressions;

namespace VibeCoder;

public static partial class ChatText
{
    public static double? TokenFraction(string usage)
    {
        var match=Regex.Match(usage,@"^\s*(\d+)\s*/\s*(\d+)\b");
        return match.Success&&long.TryParse(match.Groups[1].Value,out long count)&&
            long.TryParse(match.Groups[2].Value,out long size)&&size>0?Math.Min(1d,(double)count/size):null;
    }
}
