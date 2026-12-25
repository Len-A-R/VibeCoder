using ZXing;
using ZXing.QrCode;
using ZXing.QrCode.Internal;

namespace VibeCoder.Runtime;

public static class PairingQr
{
    // Never use a web URL or send an invitation to a remote image service.
    const string Prefix="VC-PAIR-1:";
    public static (int Size,byte[] Pixels) Draw(string invitation)
    {
        var fields=invitation.Split('|');
        if(fields.Length<4)throw new ArgumentException("Требуется одноразовое приглашение.");
        var payload=Prefix+fields[0]+"|"+Convert.ToBase64String(Convert.FromHexString(string.Concat(fields[1..4])))+
            (fields.Length>4?"|"+string.Join('|',fields.Skip(4)):"");
        var image=new BarcodeWriterPixelData{Format=BarcodeFormat.QR_CODE,
            Options=new QrCodeEncodingOptions{Width=480,Height=480,Margin=4,ErrorCorrection=ErrorCorrectionLevel.M}}.Write(payload);
        return (image.Width,image.Pixels);
    }

    public static string Parse(string value)
    {
        const string error="Наведите камеру на QR-код из диспетчера устройств VibeCoder.";
        if(!value.StartsWith(Prefix,StringComparison.Ordinal)||value.Length>1024)throw new System.FormatException(error);
        var parts=value[Prefix.Length..].Split('|');
        if(parts.Length is not (2 or 4)||parts[1].Length!=128)throw new System.FormatException(error);
        var hex=Convert.ToHexString(Convert.FromBase64String(parts[1]));
        if(hex.Length!=192)throw new System.FormatException(error);
        return string.Join('|',parts[0],hex[..64],hex[64..128],hex[128..])+
            (parts.Length==4?"|"+parts[2]+"|"+parts[3]:"");
    }
}
