using System.Text.Json;
using System.Windows.Threading;

namespace VibeCoder;

public partial class MainWindow
{
    readonly DispatcherTimer autoFetch=new(){Interval=TimeSpan.FromMinutes(10)};
    HashSet<string> fetchServers=[];
    string AutoFetchKey=>"git-auto-fetch/"+Pref.Folder.ToUpperInvariant();

    void ConfigureAutoFetch()
    {
        autoFetch.Stop();autoFetch.Tick-=FetchTick;
        fetchServers=JsonSerializer.Deserialize<HashSet<string>>(Db.Get(AutoFetchKey)??"[]")??[];
        autoFetch.Tick+=FetchTick;
        if(fetchServers.Count!=0&&!testing)autoFetch.Start();
    }
    void SetAutoFetch(string server,bool enabled)
    {
        if(enabled)fetchServers.Add(server);else fetchServers.Remove(server);
        Db.Set(AutoFetchKey,JsonSerializer.Serialize(fetchServers));
        autoFetch.Stop();
        if(fetchServers.Count!=0&&!testing)autoFetch.Start();
    }
    void FetchTick(object? sender,EventArgs e)
    {
        if(stopping||GitRunning||LocalChanges?.IsBusy==true||fetchServers.Count==0)return;
        var servers=fetchServers.ToArray();
        RunRepository("Автоматический Fetch",async (root,cancel)=>{
            foreach(var server in servers)await GitOperations.FetchOne(root,server,cancel,true);
            return true;
        },background:true);
    }

    void RemoteMenu(TreeMenu menu,string? server)
    {
        if(server!=null)
        {
            menu.Command($"Fetch «{server}»",async (root,cancel)=>{
                await GitOperations.FetchOne(root,server,cancel);return true;
            },shortcut:"Ctrl+Shift+F");
            menu.Command($"Изменить «{server}»…",(root,cancel)=>EditRemote(root,server,cancel));
            menu.Command($"Удалить «{server}»…",async (root,cancel)=>{
                if(!GitConfirm("Удаление сервера",$"Удалить «{server}» из настроек репозитория и убрать его ветки отслеживания? Ветки на сервере сохранятся."))return false;
                var folder=Pref.Folder;
                await GitRead(root,cancel,"remote","remove","--",server);
                if(!stopping&&folder==Pref.Folder)SetAutoFetch(server,false);
                return true;
            });
            menu.Line();
            menu.Entry("Автоматический Fetch каждые 10 мин",()=>SetAutoFetch(server,!fetchServers.Contains(server)),
                check:fetchServers.Contains(server));
            menu.Line();
        }
        menu.Command("Добавить удалённый репозиторий…",(root,cancel)=>EditRemote(root,null,cancel));
        if(server!=null)menu.Command("Копировать адрес сервера",async (root,cancel)=>{
            var url=await GitOperations.RemoteAddress(root,server,cancel);
            Clipboard.SetText(url);return true;
        },changes:false);
    }

    async Task<bool> EditRemote(string root,string? server,CancellationToken cancel)
    {
        var folder=Pref.Folder;
        var address=server==null?"":await GitOperations.RemoteAddress(root,server,cancel);
        if(stopping||folder!=Pref.Folder)return false;
        var dialog=GitDialog(server==null?"Добавить":"Сохранить",318,out var body);
        var name=Box(server??"origin");
        var url=Box(address);
        Field(body,"Имя сервера",name);Field(body,"Адрес репозитория",url);
        body.Children.Add(Text("Используйте HTTPS или SSH. Для входа используйте диспетчер учётных данных Git.",12,"Muted"));
        if(dialog.ShowDialog()!=true)return false;
        var next=name.Text.Trim();
        await GitOperations.SetRemote(root,server,next,url.Text.Trim(),address,cancel);
        if(folder==Pref.Folder&&!stopping&&server!=null&&next!=server&&fetchServers.Contains(server))
        {
            SetAutoFetch(server,false);
            SetAutoFetch(next,true);
        }
        return true;
    }
}
