using VibeCoder.Runtime;

namespace VibeCoder.Client;

public sealed partial class WorkspaceView
{
    // Explicit --capture smoke check, always on loopback with an ephemeral port.
    async Task CheckProjectSharing()
    {
        if(folders.Count!=1||local==null||sharing!=null||device)throw new InvalidOperationException();
        var primaryFolder=project;
        var extra=Directory.CreateDirectory(Path.Combine(data,"SecondProject")).FullName;
        await Share("127.0.0.1",2,false,0);
        var access=sharing!.Devices!;
        var remote=new RemoteWorkspace(access.Code);
        var first=await remote.Call(new("list"));
        if(first.Projects?.Length!=1)throw new IOException(first.Error);
        connections.Add((remote,"QA"));
        await Local(extra);
        var next=await remote.Call(new("list",Version:first.State!.Version));
        if(next.Projects is not {Length:2} list)throw new IOException("New folder was not shared");
        var second=remote.Select(list.Single(p=>p.Id!=remote.ProjectId).Id);
        await Use(remote);
        var note=NewTab(false,1,true);
        note.edits["note-new"]=("Тест","Черновик первого проекта","");
        note.DrawDetail();
        await Use(second);
        if(pages.Count!=1||state!.Project!="SecondProject"||edits.Count!=0)throw new IOException("Incorrect project selection");
        await Use(remote);
        if(primary!=note||note.edits["note-new"].Text!="Черновик первого проекта")throw new IOException("Draft missing");
        var deviceId=access.Devices.Single().Id;
        access.Change(deviceId,0,false);
        await note.Refresh();
        if((await remote.Call(new("note",Title:"No changes"))).Error=="")throw new IOException("Permission change ignored");
        await RemoveComputer(folders[primaryFolder],"Закрытие проекта");
        await UpdateProjects(remote,await remote.Call(new("list")));
        if(service!=second||state?.Project!="SecondProject")throw new IOException("Failed to leave closed project");
        access.Revoke(deviceId);
        // An in-flight UI refresh may process the revocation and dispose this HTTP client first.
        try{await UpdateProjects(second,await second.Call(new("list")));}
        catch(Exception ex) when((ex is TimeoutException or ObjectDisposedException)&&!connections.Any(c=>c.Service==remote)){}
        if(service!=local||connections.Any(x=>x.Service is RemoteWorkspace))throw new IOException("Revocation did not sign out");
        await Local(primaryFolder);
        if(!sharing.Running)throw new IOException("Relay stopped while switching folders");
        await using var another=new RemoteWorkspace(access.Invite(0));
        if((await another.Call(new("list"))).Projects?.Length!=2)throw new IOException("Failed to link a new device");
        connections.Add((another,"Проверка"));
        await Use(another);
        // Recreate the client from its data directory with no in-memory credentials.
        computers=null;
        await RemoveComputer(another,"Перезапуск клиента");
        nextRetry=default;
        RestoreDevices();
        for(int i=0;i<100&&restoring;i++)await Task.Delay(50);
        if(service is not RemoteWorkspace restored||restored==another||restored.Projects?.Length!=2)
            throw new IOException("Saved computer was not reopened automatically");
        await RemoveComputer(restored,"Отключение");
        if(new SavedComputers(data).All.Any())throw new IOException("Saved computer was not forgotten");
        Navigate(4);Show("share");
    }
}
