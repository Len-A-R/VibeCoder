using Microsoft.Win32;

namespace VibeCoder;

public partial class MainWindow
{
    internal void CommitMenu(TreeMenu menu,GitGraph graph,GitCommit commit,GitCheckout? state)
    {
        var target=new GitTarget(commit.ShortHash+"  ·  "+commit.Subject.Short(),commit.Hash);
        var operation=state?.Operation;
        bool ready=state!=null&&operation==null;
        bool attached=ready&&state!.Branch!="";
        bool current=state?.Head==commit.Hash;
        string branch=state?.Name??"HEAD";
        string subject=target.Name;
        if(operation is "cherry-pick" or "revert")
        {
            string label=operation=="cherry-pick"?"Cherry-pick":"Revert";
            void Finish(bool abort)
            {
                menu.Command((abort?"Отменить ":"Продолжить ")+label+"…",async (root,cancel)=>{
                    if(!GitConfirm(label,abort?"Отменить операцию и потерять правки разрешения конфликтов?":
                        "Продолжить операцию с текущим состоянием индекса?"))return false;
                    await GitOperations.FinishCommit(root,state!,operation,abort,cancel);
                    return true;
                });
            }
            Finish(false);Finish(true);menu.Line();
        }
        else if(operation is "merge" or "rebase")ProgressMenu(menu,state);
        if(MapLinks.Active?.CodeTarget is {} mapNode)
        {
            menu.Entry("Привязать к узлу «"+mapNode+"»",()=>_=BindCommit(commit));menu.Line();
        }
        NewBranchCommand(menu,target);
        TagCommand(menu,target,shortcut:"Ctrl+Shift+G");
        menu.Line();
        menu.Submenu("Интерактивный Rebase",()=>{
            void Rebase(bool include)
            {
                var label=include?"Начиная с "+commit.ShortHash+"…":"После "+commit.ShortHash+"…";
                menu.Command(label,async (root,cancel)=>{
                    if(!GitConfirm("Интерактивный Rebase",$"Открыть план для «{branch}»?\n\n{label}\n{commit.Subject.Short()}\n\n"+
                        "После применения плана история ветки изменится. Коммиты слияния не сохраняются."))return false;
                    var revision=await GitOperations.RebaseBase(root,state!,commit,include,cancel);
                    await RebaseProcess(root,Pref,cancel,"--interactive","--no-autostash","--no-autosquash","--no-rebase-merges",revision);
                    return true;
                },attached&&(include||!current));
            }
            Rebase(true);Rebase(false);
        },attached);
        menu.Line();
        menu.Command($"Сбросить «{branch}» до этого коммита…",(root,cancel)=>ResetCommit(root,state!,commit,cancel),ready&&!current);
        menu.Line();
        menu.Command("Перейти на коммит…",async (root,cancel)=>{
            if(!GitConfirm("Checkout",$"Переключить рабочую папку на коммит {subject}?\n\nHEAD будет отсоединён. Ветка останется на месте."))return false;
            await GitOperations.DetachAt(root,state!,commit.Hash,cancel);
            return true;
        },ready&&(!current||attached));
        menu.Command("Применить коммит (Cherry-pick)…",(root,cancel)=>ApplyCommitDialog(root,state!,commit,false,cancel),ready&&!current);
        menu.Command("Отменить изменения (Revert)…",(root,cancel)=>ApplyCommitDialog(root,state!,commit,true,cancel),ready);
        menu.Command("Сохранить как патч…",async (root,cancel)=>{
            var save=new SaveFileDialog{Title="Сохранить патч "+commit.ShortHash,FileName=commit.ShortHash+".patch",
                DefaultExt=".patch",AddExtension=true,OverwritePrompt=true,Filter="Патч Git (*.patch)|*.patch|Все файлы (*.*)|*.*"};
            if(save.ShowDialog(this)!=true)return false;
            await GitOperations.SavePatch(root,commit.Hash,save.FileName,cancel);
            return true;
        },changes:false);
        menu.Line();
        menu.Entry("Сравнить с локальными изменениями",()=>graph.CompareWorktree(commit));
        menu.Line();
        menu.Entry("Копировать SHA коммита",()=>Clipboard.SetText(commit.Hash),shortcut:"Ctrl+C");
        menu.Command("Копировать сведения о коммите",async (root,cancel)=>{
            var info=await GitOperations.CommitInfo(root,commit.Hash,cancel);
            if(stopping||cancel.IsCancellationRequested)return false;
            Clipboard.SetText(info);
            return true;
        },shortcut:"Ctrl+Shift+C",changes:false);
    }

    async Task<bool> ResetCommit(string root,GitCheckout state,GitCommit commit,CancellationToken cancel)
    {
        var dialog=GitDialog("Сбросить",338,out var body);
        body.Children.Add(Text($"«{state.Name}»   {state.Head[..8]} → {commit.ShortHash}",16,"Ink",true));
        body.Children.Add(Text(commit.Subject.Short(),13,"Muted"));
        var modes=new ComboBox{ItemsSource=new[]{"Soft  ·  оставить изменения в индексе","Mixed  ·  убрать изменения из индекса",
            "Hard  ·  заменить файлы и индекс"},SelectedIndex=0};
        Field(body,"Режим Reset",modes);
        var hint=Text("",13,"Muted");hint.Margin=new Thickness(0,12,0,0);body.Children.Add(hint);
        void Explain()
        {
            hint.Text=modes.SelectedIndex switch
            {
                0=>"Переместится только указатель ветки или HEAD. Индекс и рабочие файлы сохранятся.",
                1=>"Индекс будет заменён версией из коммита. Файлы в рабочей папке сохранятся.",
                _=>"Несохранённые в коммите правки будут потеряны. Git может удалить мешающие неотслеживаемые файлы."
            };
            hint.Foreground=Paint(modes.SelectedIndex==2?"Error":"Muted");
        }
        modes.SelectionChanged+=(_,_)=>Explain();Explain();
        if(dialog.ShowDialog()!=true)return false;
        var mode=(GitOperations.ResetMode)modes.SelectedIndex;
        if(mode==GitOperations.ResetMode.Hard&&!GitConfirm("Hard Reset",
            $"Сбросить «{state.Name}» до {commit.ShortHash}?\n\n{root}\n\n{hint.Text}"))return false;
        await GitOperations.ResetTo(root,state,commit.Hash,mode,cancel);
        return true;
    }

    async Task<bool> ApplyCommitDialog(string root,GitCheckout state,GitCommit commit,bool revert,CancellationToken cancel)
    {
        string action=revert?"Revert":"Cherry-pick";
        var dialog=GitDialog(action,commit.IsMerge?332:253,out var body);
        body.Children.Add(Text(commit.ShortHash+"  ·  "+commit.Subject.Short(),15,"Ink",true));
        var note=Text(revert?$"В «{state.Name}» будет создан новый коммит, отменяющий эти изменения.":
            $"В «{state.Name}» будет создан новый коммит с этими изменениями.",13,"Muted");
        note.Margin=new Thickness(0,10,0,0);body.Children.Add(note);
        var parents=new ComboBox{ItemsSource=commit.Parents.Select((hash,i)=>$"{i+1}  ·  {hash[..12]}").ToArray(),SelectedIndex=0};
        if(commit.IsMerge)Field(body,"Родитель слияния для сравнения",parents);
        if(dialog.ShowDialog()!=true)return false;
        await GitOperations.ApplyCommit(root,state,commit,revert,parents.SelectedIndex+1,cancel);
        return true;
    }
}
