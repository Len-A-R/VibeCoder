using VibeCoder.Runtime;

namespace VibeCoder;

internal static partial class SelfTest
{
    static async Task CheckDeviceApproval(MainWindow owner,CancellationToken cancel)
    {
        using var relay=new MainWindow.DeviceLink(owner,"127.0.0.1",false,false,0,confirm:true);
        await relay.Start();
        var access=relay.Devices!;
        var qr=PairingQr.Draw(relay.Code);
        var decoded=new ZXing.BarcodeReaderGeneric().Decode(qr.Pixels,qr.Size,qr.Size,ZXing.RGBLuminanceSource.BitmapFormat.BGRA32);
        var code=PairingQr.Parse(decoded.Text);
        Check(code==relay.Code,"QR round trip without clipboard or web service");
        await using var waiting=new RemoteWorkspace(code);
        var first=await waiting.Call(new("list"),cancel);
        var request=access.Review!;
        Check(first.State==null&&first.Projects==null&&first.PairingCode==request.Code&&access.Devices.Length==0,"pending client receives only a verification code");
        await using var other=new RemoteWorkspace(code);
        Check((await other.Call(new("list"),cancel)) is {State:null,PairingCode:null}&&request==access.Review,"another phone cannot replace the pending request");
        Check((await waiting.Call(new("note",Title:"x"),cancel)).Revoked,"writes denied before confirmation");
        access.Reject(request);
        Check((await waiting.Call(new("list"),cancel)).Revoked,"reject invalidates the invitation");
        await using var phone=new RemoteWorkspace(access.Invite(2,true,true));
        var reply=await phone.Pair(value=>{
            var join=access.Review!;
            Check(join.Code==value,"same confirmation code at both ends");
            access.Approve(join,0,false,false);
        },cancel);
        Check(reply.State?.Observer==true&&access.Devices.Single().Rights==new DeviceRights(0,false)&&access.Code=="","only approved rights are granted");
        Check((await phone.Call(new("list"),cancel)).State!=null&&access.Review==null,"paired phone reconnects without confirmation");
    }

    static async Task CheckSavedDevices(MainWindow owner,CancellationToken cancel)
    {
        const string address="127.0.0.1";
        var host=Path.Combine(App.DataDir,"TestHost");
        var client=Path.Combine(App.DataDir,"TestClient");
        Check(DeviceFirewall.Subnet("10.8.0.6",24)=="10.8.0.0/24"&&DeviceFirewall.Subnet("192.168.4.119",26)=="192.168.4.64/26","firewall scope respects actual network prefix");
        Check(DeviceFirewall.Subnet("0.0.0.0",0)==null&&DeviceFirewall.Subnet("172.15.0.1",24)==null&&
            DeviceFirewall.Subnet("192.168.44.2",8)==null&&DeviceFirewall.Subnet("10.0.0.1;exit",24)==null,"no public or unbounded firewall exceptions");
        await CheckDeviceApproval(owner,cancel);
        if(Environment.GetEnvironmentVariable("VIBECODER_TEST_RELAY") is {} server)
            await CheckRelay(owner,server,cancel);
        string invitation,deviceId,unused;
        int port;
        string cancelledCode;
        using(var relay=new MainWindow.DeviceLink(owner,address,true,true,0,pairing:new(host)))
        {
            await relay.Start();
            cancelledCode=relay.Code;
            port=new Uri(cancelledCode.Split('|')[0]).Port;
            Check(new DevicePairing(host).Enabled,"first invitation enables automatic restart before a phone connects");
        }
        using(var relay=new MainWindow.DeviceLink(owner,address,false,false,port,pairing:new(host),resume:true))
        {
            await relay.Start();
            Check(relay.Code==cancelledCode&&relay.Devices!.Pending==new DeviceRights(2,false),"restart preserves exact unused invitation and rights");
            relay.Devices!.Cancel();
            Check(!new DevicePairing(host).Enabled,"cancelling the only invitation persists");
            invitation=relay.Devices.Invite(2);
        }
        using(var relay=new MainWindow.DeviceLink(owner,address,false,false,port,pairing:new(host),resume:true))
        {
            await relay.Start();
            await using var cancelled=new RemoteWorkspace(cancelledCode);
            Check((await cancelled.Call(new("list"),cancel)).Revoked,"cancelled invitation cannot return after restart");
            Check(relay.Code==invitation,"replacement invitation survives restart");
            await using var phone=new RemoteWorkspace(invitation);
            var first=await phone.Call(new("list"),cancel);
            Check(first.State!=null,"first invitation connects to the desktop");
            Check(relay.Code==""&&new DevicePairing(host).Offline!.Pending==null,"first claim atomically consumes the saved invitation");
            new SavedComputers(client).Select(phone,first.State!.Project);
            var access=relay.Devices!;
            deviceId=access.Devices.Single().Id;
            access.Change(deviceId,0,false,true);
            unused=access.Invite(2,true,true);
            Check(new DevicePairing(host).Enabled,"desktop remembers enabled sharing");
            if(OperatingSystem.IsWindows())
                Check(!File.ReadAllText(Path.Combine(client,"Devices","computers.v1")).Contains(invitation),"saved client credential is protected");
        }
        var restarted=new DevicePairing(host);
        Check(restarted.Offline!.Pending==new DeviceRights(2,true,true),"additional invitation survives with existing devices");
        restarted.Pause();
        var paused=new DevicePairing(host);
        Check(!paused.Enabled&&paused.Offline!.Devices.Single().Id==deviceId,"pausing persists without deleting the device");
        var saved=new SavedComputers(client);
        await using var restored=saved.Active!;
        try{await restored.Call(new("list"),cancel);}catch(System.Net.Http.HttpRequestException){}
        Check(new SavedComputers(client).Active!=null,"offline computer remains saved");
        using(var relay=new MainWindow.DeviceLink(owner,address,false,false,port,pairing:paused,resume:true))
        {
            await relay.Start();
            var access=relay.Devices!;
            Check(access.Pending==null&&relay.Code=="","explicit pause cancels the invitation across restarts");
            var list=await restored.Call(new("list"),cancel);
            var entry=access.Devices.Single();
            Check(list.State?.Observer==true&&entry.Id==deviceId&&entry.Rights==new DeviceRights(0,false,true),
                "both sides restart with the same pinned certificate, device and rights");
            await using var replay=new RemoteWorkspace(invitation);
            await using var cancelled=new RemoteWorkspace(unused);
            Check((await replay.Call(new("list"),cancel)).Revoked&&(await cancelled.Call(new("list"),cancel)).Revoked,
                "old invitations cannot be replayed after restart");
            await using var second=new RemoteWorkspace(access.Invite(1));
            Check((await second.Call(new("list"),cancel)).State!=null,"pair another device independently");
            saved.Select(second,"Второй");saved.Select(restored);
            access.Revoke(deviceId);
            Check((await restored.Call(new("list"),cancel)).Revoked,"revocation disconnects a restored device");
        }
        using(var relay=new MainWindow.DeviceLink(owner,address,false,false,port,pairing:new(host),resume:true))
        {
            await relay.Start();
            Check((await restored.Call(new("list"),cancel)).Revoked,"revoked device cannot return after another restart");
            saved.Forget(restored);
            var reopened=new SavedComputers(client);
            await using var other=reopened.All.Single().Connection;
            Check(reopened.Active==null&&(await other.Call(new("list"),cancel)).State!=null,"forgetting one connection preserves the other");
            reopened.Forget(other);
            Check(!new SavedComputers(client).All.Any(),"forgetting survives client restart");
            relay.Devices!.Revoke(relay.Devices.Devices.Single().Id);
            Check(!new DevicePairing(host).Enabled,"revoking the final device disables automatic listening");
        }
    }
}
