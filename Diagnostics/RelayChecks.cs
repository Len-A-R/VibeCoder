using VibeCoder.Runtime;

namespace VibeCoder;

internal static partial class SelfTest
{
    static async Task CheckRelay(MainWindow owner,string server,CancellationToken cancel)
    {
        if(!new Uri(server).IsLoopback)throw new InvalidOperationException("Only local Relay tests are supported.");
        var host=Path.Combine(App.DataDir,"RelayHost");
        var client=Path.Combine(App.DataDir,"RelayPhone");
        var settings=new DevicePairing(host);
        string secret=Environment.GetEnvironmentVariable("VIBECODER_TEST_RELAY_SECRET")!;
        Environment.SetEnvironmentVariable("VIBECODER_TEST_RELAY_SECRET",null);
        try{settings.SetRelay("http://example.org",secret);throw new Exception("insecure relay");}
        catch(ArgumentException){Check(true,"remote Relay requires HTTPS");}
        settings.SetRelay(server,secret);
        using var relay=new MainWindow.DeviceLink(owner,"127.0.0.1",false,false,0,pairing:new(host),confirm:true);
        await relay.Start();
        async Task Ready()
        {
            for(int i=0;i<100&&relay.RelayStatus!="Подключён";i++)await Task.Delay(100,cancel);
            if(relay.RelayStatus!="Подключён")throw new IOException(relay.RelayStatus);
        }
        await Ready();
        var qr=PairingQr.Draw(relay.Code);
        var decoded=new ZXing.BarcodeReaderGeneric().Decode(qr.Pixels,qr.Size,qr.Size,ZXing.RGBLuminanceSource.BitmapFormat.BGRA32);
        var code=PairingQr.Parse(decoded.Text);
        Check(code==relay.Code&&code.Split('|').Length==6&&!code.Contains(secret),"Relay QR excludes server credential");
        var access=relay.Devices!;
        await using(var phone=new RemoteWorkspace(code))
        {
            var answer=await phone.Pair(value=>{
                var review=access.Review!;
                Check(value==review.Code,"Relay approval bound to the same device");
                access.Approve(review,0,false,false);
            },cancel);
            Check(phone.ViaRelay&&answer.State?.Observer==true,"HTTPS over Relay with desktop pin and approved rights");
            new SavedComputers(client).Select(phone,answer.State!.Project);
        }
        await Ready();
        var fields=code.Split('|');
        fields[1]=new string('0',64);
        await using(var wrong=new RemoteWorkspace(string.Join("|",fields)))
        {
            try{await wrong.Call(new("list"),cancel);throw new Exception("wrong certificate accepted");}
            catch(System.Net.Http.HttpRequestException e) when(e.HttpRequestError==System.Net.Http.HttpRequestError.SecureConnectionError)
            {Check(true,"Relay cannot substitute the pinned desktop certificate");}
        }
        await Task.Delay(250,cancel);await Ready();
        await using var saved=new SavedComputers(client).Active!;
        Check((await saved.Call(new("list"),cancel)).State!=null&&saved.ViaRelay,"saved phone resumes over Relay");
        var concurrent=await Task.WhenAll(Enumerable.Range(0,3).Select(_=>saved.Call(new("list"),cancel)));
        Check(concurrent.All(r=>r.State!=null),"parallel project requests over Relay");
        access.Revoke(access.Devices.Single().Id);
        Check((await saved.Call(new("list"),cancel)).Revoked,"revocation over Relay");
    }
}
