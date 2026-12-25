using static VibeCoder.MainWindow;

namespace VibeCoder;

internal partial class GitPanel
{
    string amendHead="";
    (string Subject,string Description) draft;
    GitClient.MergeMessage? mergeDraft;
    internal sealed record DraftState(string Subject,string Description,string Filter,GitChange? File,bool Whole,GitClient.MergeMessage? Merge=null);

    void UpdateMergeDraft(GitClient.MergeMessage? next)
    {
        if(mergeDraft==next)return;
        // Update only fields still owned by Git. User edits (including clearing a
        // field) survive index refreshes and switching repositories.
        bool untouched=mergeDraft==null?Subject.Text==""&&Description.Text=="":
            Subject.Text==mergeDraft.Subject&&Description.Text.ReplaceLineEndings("\n")==mergeDraft.Body;
        if(untouched||mergeDraft!=null&&Subject.Text==mergeDraft.Subject)Subject.Text=next?.Subject??"";
        if(untouched||mergeDraft!=null&&Description.Text.ReplaceLineEndings("\n")==mergeDraft.Body)
            Description.Text=next?.Body.ReplaceLineEndings(Environment.NewLine)??"";
        mergeDraft=next;
    }
    internal DraftState CaptureDraft()
    {
        var text=Amend.IsChecked==true?draft:(Subject.Text,Description.Text);
        return new(text.Item1,text.Item2,Filter.Text,requested??Selection,Diff.Whole,mergeDraft);
    }
    internal void RestoreDraftState(DraftState saved)
    {
        mergeDraft=saved.Merge;
        Subject.Text=saved.Subject;Description.Text=saved.Description;Filter.Text=saved.Filter;
        Diff.Whole=saved.Whole;
        requested=saved.File;
        if(IsLoaded&&loading==null)Reload();
    }

    void Warn(string message)
    {
        Alert.Text=message;
        Alert.Visibility=message==""?Visibility.Collapsed:Visibility.Visible;
    }
    void UpdateButtons()
    {
        if(!IsInitialized)return;
        bool ready=status!=null&&!busy&&loading==null&&!host.GitRunning;
        bool full=ready&&status!.Truncated==false;
        RefreshButton.IsEnabled=!busy;
        Stage.IsEnabled=ready&&Working.SelectedItem!=null;
        Unstage.IsEnabled=ready&&Staged.SelectedItem!=null;
        StageAll.IsEnabled=full&&Working.HasItems;
        UnstageAll.IsEnabled=full&&Staged.HasItems;
        Subject.IsEnabled=Description.IsEnabled=!busy;
        Amend.IsEnabled=full&&status!.Head!=""&&status.Merge==null;
        Commit.Content=Amend.IsChecked==true?"Изменить коммит":"Коммит";
        Commit.IsEnabled=full&&!string.IsNullOrWhiteSpace(Subject.Text)&&
            !status!.Changes.Any(c=>c.Group==GitGroup.Conflict)&&
            (Amend.IsChecked==true?amendHead==status.Head:status.Merge!=null||status.Changes.Any(c=>c.Group==GitGroup.Staged));
    }

    void SubjectChanged(object sender,TextChangedEventArgs e)
    {
        if(!IsInitialized)return;
        SubjectHint.Visibility=Subject.Text.Length==0?Visibility.Visible:Visibility.Collapsed;
        DescriptionHint.Visibility=Description.Text.Length==0?Visibility.Visible:Visibility.Collapsed;
        UpdateButtons();
    }
    void StageClick(object sender,RoutedEventArgs e)
    {
        bool undo=sender==Unstage||sender==UnstageAll;
        var tree=undo?Staged:Working;
        List<GitChange> files=[];
        if(sender==StageAll||sender==UnstageAll)
            files=nodes.Keys.Where(f=>(f.Group==GitGroup.Staged)==undo).ToList();
        else if(tree.SelectedItem is TreeViewItem node)
            files=node.Tag switch{GitChange file=>[file],List<GitChange> group=>group,_=>[]};
        ChangeIndex(files,undo);
    }

    async void ChangeIndex(List<GitChange> files,bool undo)
    {
        if(busy||host.GitRunning||loading!=null||files.Count==0)return;
        if(!IsCurrentRepository())return;
        if(files.Any(f=>f.Group==GitGroup.Conflict)&&MessageBox.Show(host,
            "В списке есть конфликты. Отметить их решёнными и добавить файлы в индекс?",
            "Конфликты Git",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        var paths=files.SelectMany(f=>f.Code=='R'&&f.From!=null?new[]{f.From,f.Path}:new[]{f.Path})
            .Distinct(StringComparer.Ordinal).ToList();
        var input=string.Join('\0',paths)+"\0";
        busy=true;UpdateButtons();Warn("");
        try
        {
            // Pass only the displayed paths, even for folders and filtered batches.
            await GitRun(root,CancellationToken.None,input,false,"--literal-pathspecs",undo?"reset":"add",
                undo?"-q":"-A","--pathspec-from-file=-","--pathspec-file-nul");
            var file=files[0];
            requested=file with {Group=undo?GitGroup.Working:GitGroup.Staged};
            Changed?.Invoke();
        }
        catch(Exception ex){Warn(ex.Message.Trim());return;}
        finally{busy=false;UpdateButtons();}
        Reload();
    }

    void RestoreDraft()
    {
        Amend.IsChecked=false;
        amendHead="";
        Warn("");
        Subject.Text=draft.Subject;Description.Text=draft.Description;
        UpdateButtons();
    }
    async void AmendClick(object sender,RoutedEventArgs e)
    {
        if(Amend.IsChecked!=true){RestoreDraft();return;}
        if(status==null||status.Head==""){Amend.IsChecked=false;return;}
        draft=(Subject.Text,Description.Text);
        busy=true;UpdateButtons();
        try
        {
            var text=await GitRead(root,lifetime,"log","-1","--format=%s%x00%b","--no-show-signature",status.Head,"--");
            var parts=text.Split('\0',2);
            amendHead=status.Head;
            Subject.Text=parts[0];Description.Text=parts.Length==2?parts[1].TrimEnd():"";
            Warn("Amend заменит последний коммит "+amendHead[..8]+".");
        }
        catch(Exception ex){RestoreDraft();Warn(ex.Message.Trim());}
        finally{busy=false;UpdateButtons();}
    }

    async void CommitClick(object sender,RoutedEventArgs e)
    {
        if(!Commit.IsEnabled||status==null)return;
        bool amend=Amend.IsChecked==true;
        int hidden=status.Changes.Count(f=>f.Group==GitGroup.Staged&&!nodes.ContainsKey(f));
        if(amend||hidden>0)
        {
            string prompt=amend?"Заменить последний коммит "+amendHead[..8]+" в ветке "+status.Branch+"?":"Создать коммит?";
            if(hidden>0)prompt+=$"\nВ него также войдут файлы индекса, скрытые фильтром ({hidden}).";
            if(MessageBox.Show(host,prompt,"Локальные изменения",MessageBoxButton.YesNo,MessageBoxImage.Warning,
                MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        }
        await CommitIndex(amend);
    }

    internal async Task CommitIndex(bool amend)
    {
        if(busy||status==null||!Commit.IsEnabled||amend!=(Amend.IsChecked==true))return;
        if(!IsCurrentRepository())return;
        busy=true;UpdateButtons();
        Warn("Создание коммита…");
        try
        {
            var current=await ReadGitStatus(root,lifetime,gitDir);
            if(current.Truncated||current.Merge!=status.Merge||current.Index!=status.Index||current.Head!=status.Head||current.Branch!=status.Branch||
               current.Changes.Any(f=>f.Group==GitGroup.Conflict))
            {
                Warn("Ветка или индекс изменились. Обновите список и проверьте файлы перед коммитом.");
                return;
            }
            var message=Subject.Text.Trim();
            if(!string.IsNullOrWhiteSpace(Description.Text))message+="\n\n"+Description.Text.Trim().ReplaceLineEndings("\n");
            List<string> args=["commit","--file=-"];
            if(amend)args.Add("--amend");
            if(current.Merge!=null)args.Add("--cleanup=strip");
            var result=await GitRun(root,CancellationToken.None,message+"\n",false,args.ToArray());
            if(amend)RestoreDraft();
            else {Subject.Clear();Description.Clear();}
            if(!lifetime.IsCancellationRequested)host.Info(result.Split('\n')[0]);
            Changed?.Invoke();
        }
        catch(Exception ex){Warn(ex.Message.Trim());return;}
        finally{busy=false;UpdateButtons();}
        Reload();
    }

    bool IsCurrentRepository()
    {
        if(host.CurrentRepository is {} repo&&SameFolder(repo.Root,root)&&Path.Exists(Path.Combine(root,".git")))return true;
        Warn("Рабочая папка изменилась. Обновите список репозиториев.");
        return false;
    }
}
