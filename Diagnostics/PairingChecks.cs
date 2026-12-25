using VibeCoder.Runtime;

namespace VibeCoder;

internal static partial class SelfTest
{
    static async Task CheckSavedDevices(MainWindow owner,CancellationToken cancel)
    {
        const string address="127.0.0.1";
        var host=Path.Combine(App.DataDir,"TestHost");
        var client=Path.Combine(App.DataDir,"TestClient");
        string invitation,deviceId,unused;
        int port;
        using(var relay=new MainWindow.DeviceLink(owner,address,true,true,0,pairing:new(host)))
        {
            await relay.Start();
            invitation=relay.Code;
            port=new Uri(invitation.Split('|')[0]).Port;
            await using var phone=new RemoteWorkspace(invitation);
            var first=await phone.Call(new("list"),cancel);
            Check(first.State!=null,"first invitation connects to the desktop");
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
            Check(access.Pending==null&&relay.Code=="","restart does not issue or restore an unused invitation");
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
