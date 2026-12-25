using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using VibeCoder.Runtime;

namespace VibeCoder.Client;

public sealed partial class WorkspaceView
{
    readonly Dictionary<string,WorkspaceService> folders=new(OperatingSystem.IsWindows()?StringComparer.OrdinalIgnoreCase:StringComparer.Ordinal);
    ProjectDirectory? sharedProjects;
    readonly Dictionary<IWorkspace,Parked> parked=[];
    sealed record Parked(Control[] Extra,Control Primary,Control? Secondary,int Tab,string Selected,bool Detail,string Query);
    static IWorkspace Computer(IWorkspace item)=>item is RemoteWorkspace remote?remote.Connection:item;
    int useVersion;
    bool switching;
    ProjectChoice[] displayedProjects=[];
    bool showPicker;
    void ChooseProject()
    {
        var choices=new StackPanel{Spacing=4};
        void Pick(IWorkspace target)
        {
            CloseChooser();showPicker=false;
            if(service!=target)_=Run(()=>Use(target));
        }
        showPicker=true;
        if(service is RemoteWorkspace remote)
        {
            foreach(var entry in remote.Projects??[])
                choices.Children.Add(Item(entry.Name,entry.Id==remote.ProjectId?"Текущий проект":"На компьютере",
                    ()=>Pick(remote.Select(entry.Id)),entry.Id==remote.ProjectId));
            if(remote.Projects is {Length:0})choices.Children.Add(Text("Откройте проект на компьютере.",14,Muted));
        }
        else
        {
            foreach(var (folder,workspace) in folders)
                choices.Children.Add(Item(Path.GetFileName(folder),folder,()=>Pick(workspace),service==workspace));
        }
        choices.Children.Add(Click("Подключения",()=>{CloseChooser();ConnectionsTab();}));
        Choose("Проекты",choices);
    }
    void Park()
    {
        CloseChooser();
        if(service==null)return;
        if(workArea.Child is Grid old)old.Children.Clear();
        foreach(var page in pages.OfType<WorkspaceView>().Where(w=>w!=this))page.timer.Stop();
        parked[service]=new(pages.Skip(1).ToArray(),primary!,secondary,tab,selected,showDetail,filter);
        pages.RemoveRange(1,pages.Count-1);primary=this;secondary=null;
    }
    void Restore()
    {
        if(service!=null&&parked.Remove(service,out var saved))
        {
            pages.AddRange(saved.Extra);primary=saved.Primary;secondary=saved.Secondary;
            foreach(var page in saved.Extra.OfType<WorkspaceView>())
            {
                page.version="";
                page.timer.Start();
            }
            if(saved.Tab is 0 or 1 or HomePage)
            {
                tab=saved.Tab;selected=saved.Selected;showDetail=saved.Detail;filter=saved.Query;
            }
            else if(saved.Tab is 2 or 3)tab=saved.Tab;
        }
        ReconcileChats(null);Compose();Mount();
    }
    void Discard(IWorkspace target)
    {
        if(parked.Remove(target,out var old))
            foreach(var page in old.Extra.OfType<IDisposable>())page.Dispose();
        chatViews.Remove(target);
        savedDrafts.Remove(target);savedEdits.Remove(target);ForgetFiles(target);
    }
    async Task RemoveComputer(IWorkspace target,string message)
    {
        if(target is RemoteWorkspace remote)
        {
            target=remote.Connection;
            if(reconnect==target)reconnect=null;
            try{computers?.Forget(remote);}
            catch(Exception){Notice("Не удалось удалить сохранённую привязку компьютера.",true);}
        }
        if(connections.RemoveAll(x=>x.Service==target)==0)return;
        useVersion++;
        if(service!=null&&Computer(service)==target)
        {
            service=null;state=null;repositoryView=null;offline=false;revision++;
            ResetTabs();StopAlerts();drafts=[];edits=[];
        }
        foreach(var key in savedDrafts.Keys.Where(x=>Computer(x)==target).ToArray())Discard(key);
        if(target is WorkspaceService localProject)
        {
            var path=folders.First(x=>x.Value==localProject).Key;
            sharedProjects?.Forget(path);folders.Remove(path);
            if(local==target)local=folders.Values.FirstOrDefault();
            if(local==null)project=settings.Folder="";
        }
        await target.DisposeAsync();
        if(service==null&&local!=null)await Use(local);
        else Navigate(4);
        Notice(message,true);
    }
    async Task<bool> UpdateProjects(RemoteWorkspace target,Reply reply)
    {
        if(switching||disposed||target!=service)return false;
        if(reply.Revoked)
        {
            await RemoveComputer(target,reply.Error);
            return false;
        }
        computers?.Refresh(target);
        if(reply.Projects is not {} choices)return true;
        if(!displayedProjects.SequenceEqual(choices))
        {
            displayedProjects=choices;
            DrawToolbar();DrawTabs();
            if(showPicker&&chooser.IsVisible)ChooseProject();
            foreach(var stale in parked.Keys.OfType<RemoteWorkspace>().Where(x=>x.Connection==target.Connection&&
                choices.All(p=>p.Id!=x.ProjectId)).ToArray())Discard(stale);
        }
        if(choices.All(x=>x.Id!=target.ProjectId)&&target.ProjectId!="")
        {
            switching=true;
            try
            {
                var replacement=target.Select(choices.FirstOrDefault()?.Id??"");
                await Use(replacement);
                if(service!=target)Discard(target);
                Notice("Проект закрыт на компьютере.",true);
            }
            finally{switching=false;}
            return false;
        }
        return true;
    }
}
