namespace VibeCoder;

public partial class MainWindow
{
    internal static Task<string> RebaseProcess(string root,Preferences prefs,CancellationToken cancel,params string[] options)
    {
        // Git interprets editor settings through its shell. Quote only the fixed application path;
        // Git appends its own todo/message file name. Refs are separate ProcessStartInfo arguments.
        string executable="'"+Environment.ProcessPath!.Replace('\\','/').Replace("'","'\\''")+"'";
        return GitProcess(root,cancel,null,false,info=>{
            info.Environment["GIT_SEQUENCE_EDITOR"]=executable+" --git-sequence-editor";
            info.Environment["GIT_EDITOR"]=executable+" --git-message-editor";
            info.Environment["VIBECODER_GIT_DARK"]=prefs.Dark?"1":"0";
            info.Environment["VIBECODER_GIT_ACCENT"]=prefs.AccentColor;
        },["-c","rebase.abbreviateCommands=false","-c","rebase.instructionFormat=%s",
            "-c","core.commentChar=#","-c","rebase.updateRefs=false","rebase",..options]);
    }

    void RebaseMenu(TreeMenu menu,GitTarget source,GitStatus status,bool same,bool enabled)
    {
        async Task<bool> Start(string root,CancellationToken cancel,bool interactive)
        {
            var args=new List<string>{"--no-autostash","--no-rebase-merges"};
            if(interactive)args.AddRange(["--interactive","--no-autosquash"]);
            var revision=source.Revision;
            if(same)
            {
                var choice=GitInput("Интерактивный Rebase","Базовая ревизия или --root для всей истории","HEAD~1",
                    "Будут показаны коммиты текущей ветки после выбранной ревизии.");
                if(choice==null)return false;
                revision=choice;
            }
            if(same&&revision=="--root")args.Add("--root");
            else
            {
                var commit=(await GitRead(root,cancel,"rev-parse","--verify","--end-of-options",revision+"^{commit}")).Trim();
                args.Add(commit);
            }
            if(!interactive&&!GitConfirm("Rebase",$"Перенести коммиты «{status.Branch}» на «{source.Name}»? История текущей ветки изменится."))return false;
            await GitOperations.RequireHead(root,status.Branch,status.Head,cancel);
            await RebaseProcess(root,Pref,cancel,args.ToArray());
            return true;
        }
        menu.Command($"Rebase «{status.Branch}» на «{source.Name}»…",(r,c)=>Start(r,c,false),enabled&&!same);
        menu.Command(same?"Интерактивный Rebase…":$"Интерактивный Rebase на «{source.Name}»…",
            (r,c)=>Start(r,c,true),enabled);
    }

    void ProgressMenu(TreeMenu menu,GitCheckout? state=null)
    {
        if(state!=null?state.Operation=="rebase":gitRefs?.Rebasing==true)
        {
            menu.Command("Продолжить Rebase…",async (root,cancel)=>{
                if(!GitConfirm("Rebase","Продолжить перебазирование с текущим состоянием индекса?"))return false;
                if(state!=null)await state.Verify(root,cancel,"rebase");
                await RebaseProcess(root,Pref,cancel,"--continue");return true;
            });
            menu.Command("Отменить Rebase…",async (root,cancel)=>{
                if(!GitConfirm("Rebase","Отменить перебазирование и вернуться к исходной ветке? Правки разрешения конфликтов будут потеряны."))return false;
                if(state!=null)await state.Verify(root,cancel,"rebase");
                await RebaseProcess(root,Pref,cancel,"--abort");return true;
            });
            menu.Line();
        }
        if(state!=null?state.Operation=="merge":gitRefs?.Merging==true)
        {
            menu.Command("Отменить слияние…",async (root,cancel)=>{
                if(!GitConfirm("Слияние","Отменить слияние? Правки разрешения конфликтов будут потеряны."))return false;
                if(state!=null)await state.Verify(root,cancel,"merge");
                await GitRead(root,cancel,"merge","--abort");return true;
            });
            menu.Line();
        }
    }
}
