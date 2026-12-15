using Microsoft.Win32;

namespace VibeCoder;

public partial class MainWindow
{
    void NewBranchCommand(TreeMenu menu,GitTarget? source,string prefix="")
    {
        menu.Command("Новая ветка…",async (root,cancel)=>{
            var dialog=GitDialog("Создать ветку",263,out var body);
            body.Children.Add(Text("Источник  ·  "+(source?.Name??"HEAD"),14,"Ink",true));
            var name=Box(prefix);
            Field(body,"Имя новой ветки",name);
            var checkout=new CheckBox{Content="Переключиться на новую ветку",IsChecked=true,Margin=new Thickness(0,12,0,0)};
            body.Children.Add(checkout);
            dialog.Loaded+=(_,_)=>{name.Focus();name.CaretIndex=name.Text.Length;};
            if(dialog.ShowDialog()!=true)return false;
            await GitOperations.CreateBranch(root,name.Text.Trim(),source?.Revision??"HEAD",checkout.IsChecked==true,false,cancel);
            return true;
        },source!=null||gitStatus?.Head!="","Ctrl+Shift+B");
    }

    void BranchGroupMenu(TreeMenu menu)
    {
        ProgressMenu(menu);
        NewBranchCommand(menu,null);
        TagCommand(menu,null);
    }

    void BranchMenu(TreeMenu menu,GitTarget target,GitRefs refs,GitStatus status)
    {
        bool remote=target.Revision.StartsWith("refs/remotes/");
        var server=remote?refs.Servers.Where(r=>target.Name.StartsWith(r+"/",StringComparison.Ordinal)).MaxBy(r=>r.Length):null;
        var name=server==null?target.Name:target.Name[(server.Length+1)..];
        bool current=!remote&&status.Branch==name;
        bool attached=refs.Branches.Any(b=>b.Name==status.Branch);
        var upstream=refs.Upstreams.GetValueOrDefault(name);
        string tracking=upstream?.Replace("refs/remotes/","").Replace("refs/heads/","")??"";
        var existing=refs.Upstreams.FirstOrDefault(b=>b.Value==target.Revision).Key;

        menu.Command("Переключиться…",async (root,cancel)=>{
            if(remote&&existing==null)
            {
                var local=GitInput("Переключиться","Локальное имя ветки",name,"Новая ветка будет отслеживать "+target.Name);
                if(local==null)return false;
                await GitOperations.CreateBranch(root,local,target.Revision,true,true,cancel);
            }
            else
            {
                var local=remote?existing!:name;
                if(!GitConfirm("Переключение ветки",$"Переключить рабочую папку на «{local}»?"))return false;
                await GitOperations.Checkout(root,local,cancel);
            }
            return true;
        },!current&&(!remote||existing!=status.Branch));
        menu.Command("Открыть в новом рабочем дереве…",(root,cancel)=>CreateWorktree(root,target,remote?name:null,cancel),!current);
        menu.Line();

        if(remote)
        {
            menu.Command($"Pull в «{status.Branch}»…",async (root,cancel)=>{
                if(!GitConfirm("Pull",$"Обновить «{status.Branch}» из «{target.Name}» только в режиме fast-forward?"))return false;
                await GitOperations.RequireHead(root,status.Branch,status.Head,cancel);
                var branch=await GitOperations.Current(root,cancel);
                await GitOperations.Transfer(root,branch,false,server!,name,false,cancel);
                return true;
            },attached&&server!=null,"Ctrl+Shift+L");
        }
        else
        {
            menu.Command(upstream==null?"Fast-forward":$"Fast-forward до «{tracking}»",async (root,cancel)=>{
                if(!GitConfirm("Fast-forward",$"Продвинуть «{name}» до локальной ссылки «{tracking}»?"))return false;
                if(current)await GitOperations.RequireHead(root,name,status.Head,cancel);
                await GitOperations.FastForward(root,name,upstream!,current,cancel);
                return true;
            },upstream!=null);
            bool servers=refs.Servers.Length!=0;
            menu.Command(upstream==null?"Pull…":$"Pull из «{tracking}»…",(root,cancel)=>BranchTransfer(root,name,false,cancel),servers,"Ctrl+Shift+L");
            menu.Command("Push…",(root,cancel)=>BranchTransfer(root,name,true,cancel),servers);
        }
        menu.Line();
        menu.Command($"Слить с «{status.Branch}»…",async (root,cancel)=>{
            if(!GitConfirm("Слияние",$"Влить «{target.Name}» в текущую ветку «{status.Branch}»?"))return false;
            await GitOperations.RequireHead(root,status.Branch,status.Head,cancel);
            await GitRead(root,cancel,"merge","--no-edit","--",target.Revision);
            return true;
        },attached&&!current&&!refs.Rebasing&&!refs.Merging);
        RebaseMenu(menu,target,status,current,attached&&!refs.Rebasing&&!refs.Merging);
        menu.Line();
        NewBranchCommand(menu,target);
        TagCommand(menu,target);
        if(!remote)
        {
            menu.Line();
            menu.Command("Изменить отслеживаемую ветку…",async (root,cancel)=>{
                var dialog=GitDialog("Сохранить",241,out var body);
                var choices=refs.Remotes.Concat(refs.Branches.Where(b=>b.Name!=name)).OrderBy(b=>b.Name).ToList();
                var picker=new ComboBox{IsTextSearchEnabled=true};
                picker.Items.Add("Не отслеживать");
                foreach(var c in choices)picker.Items.Add(c.Revision.StartsWith("refs/heads/")?"Локальная · "+c.Name:c.Name);
                picker.SelectedIndex=choices.FindIndex(c=>c.Revision==upstream)+1;
                Field(body,"Отслеживаемая ветка для «"+name+"»",picker);
                if(dialog.ShowDialog()!=true)return false;
                var choice=picker.SelectedIndex<=0?null:choices[picker.SelectedIndex-1].Revision;
                if(choice!=upstream)await GitOperations.Track(root,name,choice,cancel);
                return true;
            },upstream!=null||refs.Remotes.Count>0||refs.Branches.Count>1);
            menu.Command("Переименовать ветку…",async (root,cancel)=>{
                var next=GitInput("Переименовать","Новое имя ветки",name);
                if(next==null||next==name)return false;
                await GitOperations.RenameBranch(root,name,next,cancel);
                return true;
            },shortcut:"F2");
        }
        menu.Command(remote?"Удалить ветку с сервера…":"Удалить локальную ветку…",async (root,cancel)=>{
            if(!GitConfirm("Удаление ветки",remote
                ?$"Удалить «{name}» на сервере «{server}»? Это изменение затронет всех участников проекта."
                :$"Удалить локальную ветку «{name}»? Неслитые изменения принудительно удаляться не будут."))return false;
            await GitOperations.DeleteBranch(root,name,server,cancel);
            return true;
        },!current&&(!remote||server!=null),"Delete");
        menu.Line();
        menu.Entry("Копировать имя ветки",()=>Clipboard.SetText(target.Name),shortcut:"Ctrl+C");
    }

    async Task<bool> BranchTransfer(string root,string local,bool push,CancellationToken cancel)
    {
        var folder=Pref.Folder;
        var branch=await GitOperations.Current(root,cancel,local);
        if(stopping||folder!=Pref.Folder)return false;
        var options=TransferDialog(branch,push);
        if(options==null)return false;
        var (server,target,track)=options.Value;
        await GitOperations.Transfer(root,branch,push,server,target,track,cancel);
        return true;
    }

    async Task<bool> CreateWorktree(string root,GitTarget source,string? local,CancellationToken cancel)
    {
        var dialog=GitDialog("Создать рабочее дерево",local==null?240:317,out var body);
        var row=new DockPanel();
        var path=Box();
        row.Place(Btn("Обзор…",()=>{
            var picker=new OpenFolderDialog{Title="Новая или пустая папка для рабочей копии"};
            if(picker.ShowDialog(dialog)==true)path.Text=picker.FolderName;
        }),System.Windows.Controls.Dock.Right);
        row.Children.Add(path);
        Field(body,"Папка для «"+source.Name+"»",row);
        var branch=Box(local??"");
        if(local!=null)Field(body,"Имя новой локальной ветки",branch);
        if(dialog.ShowDialog()!=true)return false;
        await GitOperations.Worktree(root,path.Text.Trim(),source,local==null?null:branch.Text.Trim(),cancel);
        return true;
    }
}
