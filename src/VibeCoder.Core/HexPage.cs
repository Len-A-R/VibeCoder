using System.Globalization;
using System.Text;

namespace VibeCoder;

public sealed record HexPage(long Start,long Length,string Text)
{
    public const int BlockSize=4096;
    public long End=>Math.Min(Start+BlockSize,Length);
    public string Caption=>Length==0?"Пустой файл":$"Байты {Start:N0}–{End-1:N0} из {Length:N0}";
    public static bool ParseOffset(string text,out long value)
    {
        text=text.Trim();
        bool hex=text.StartsWith("0x",StringComparison.OrdinalIgnoreCase);
        return long.TryParse(hex?text[2..]:text,hex?NumberStyles.HexNumber:NumberStyles.None,
            CultureInfo.InvariantCulture,out value)&&value>=0;
    }
    public static HexPage Read(string file,long offset)
    {
        using var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
        long length=stream.Length;
        if(offset<0||offset>=Math.Max(length,1))throw new IOException("Смещение вне файла.");
        long start=offset/16*16;
        stream.Position=start;
        byte[] bytes=new byte[Math.Min(BlockSize,length-start)];
        stream.ReadExactly(bytes);
        string format=length>uint.MaxValue?"X16":"X8";
        var text=new StringBuilder();
        text.Append("Адрес".PadRight(format=="X16"?16:8)).Append("   ");
        for(int i=0;i<16;i++)text.Append(i.ToString("X2")).Append(i==7?"  ":" ");
        text.Append("  ASCII");
        for(int i=0;i<bytes.Length;i+=16)
        {
            text.AppendLine().Append((start+i).ToString(format)).Append("   ");
            for(int j=0;j<16;j++)
                text.Append(i+j<bytes.Length?bytes[i+j].ToString("X2"):"  ").Append(j==7?"  ":" ");
            text.Append("  ");
            for(int j=i;j<Math.Min(i+16,bytes.Length);j++)
                text.Append(bytes[j] is >=32 and <=126?(char)bytes[j]:'.');
        }
        return new(start,length,text.ToString());
    }
}
