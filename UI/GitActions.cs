namespace VibeCoder;

public partial class MainWindow
{
    internal bool GitRunning {get;private set;}
    GitPanel? LocalChanges=>open.GetValueOrDefault("git")?.Content as GitPanel;

    void GitActionClick(object sender,RoutedEventArgs e)=>RunGitAction((string)((Button)sender).Content);

    void RunGitAction(string action,GitTarget? stash=null)=>RunRepository(action,null,stash);

    async void RunRepository(string action,Func<string,CancellationToken,Task<bool>>? operation,
        GitTarget? stash=null,bool background=false,bool changes=true,bool fromGraph=false)
    {
        if(GitRunning||(!background&&!fromGraph&&gitStatus==null)||stopping)return;
        if(LocalChanges?.IsBusy==true){Info("Дождитесь завершения операции с индексом.");return;}
        string folder=GitScope;
        bool refresh=false;
        GitRunning=true;
        GitToolbar.IsEnabled=false;
        RepositoryButton.IsEnabled=false;
        LocalChanges?.UpdateAvailability();
        var token=lifetime.Token;
        try
        {
            Info(action+"…");
            if(await ResolveGitFolder(token)!=folder||CurrentRepository==null)return;
            var root=(await GitRead(folder,token,"rev-parse","--show-toplevel")).TrimEnd('\r','\n');
            if(folder!=GitScope||stopping)return;
            if(!SameFolder(root,CurrentRepository.Root))throw new IOException("Репозиторий изменился. Обновите список.");
            var result=action+" выполнен";
            if(operation!=null)
            {
                refresh=changes;
                if(!await operation(root,token)){refresh=false;Info(action+" отменено");return;}
                result=action+" · готово";
            }
            else switch(action)
            {
                case "Fetch":
                    refresh=true;
                    await GitOperations.Fetch(root,token);
                    result="Fetch · удалённые ветки обновлены";
                    break;
                case "Push":
                case "Pull":
                    var branch=await GitOperations.Current(root,token);
                    if(folder!=GitScope||stopping)return;
                    bool push=action=="Push";
                    var options=TransferDialog(branch,push);
                    if(options==null){Info(action+" отменён");return;}
                    var (server,target,track)=options.Value;
                    refresh=true;Info(action+" · "+server+"/"+target+"…");
                    await GitOperations.Transfer(root,branch,push,server,target,track,token);
                    result=action+" · "+(push?branch.Local+" → "+server+"/"+target:server+"/"+target+" → "+branch.Local);
                    break;
                case "Stash":
                    var choice=StashDialog(root);
                    if(choice==null){Info("Stash отменён");return;}
                    refresh=true;
                    result=await GitOperations.Stash(root,choice.Value.Message,choice.Value.Untracked,token)
                        ?"Изменения сохранены в разделе «Отложенные»":"Нет изменений для сохранения";
                    break;
                case "Apply" when stash!=null:
                    if(MessageBox.Show(this,"Применить к рабочей папке и оставить в списке?\n\n"+stash.Name,
                        "Применить Stash",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)
                    {Info("Применение отменено");return;}
                    refresh=true;
                    await GitOperations.Apply(root,stash,token);
                    result="Отложенные изменения применены";
                    break;
            }
            if(!stopping)Info(new DirectoryInfo(folder).Name+" · "+result);
        }
        catch(Exception ex)
        {
            if(stopping)return;
            var error=GitOperations.Error(ex);
            Info(action+" · "+error.Short());
            if(!background)MessageBox.Show(this,error,action+" · "+new DirectoryInfo(folder).Name,MessageBoxButton.OK,MessageBoxImage.Warning);
        }
        finally
        {
            GitRunning=false;
            if(!stopping)
            {
                LocalChanges?.UpdateAvailability();
                GitToolbar.IsEnabled=gitStatus!=null;
                RepositoryButton.IsEnabled=true;
                if(refresh&&folder==GitScope)
                {
                    if(Pref.Category=="git"&&!Pref.RailHidden)RefreshGitList();
                    else Graph?.Reload();
                    if(!background)LocalChanges?.Reload();
                }
            }
        }
    }

    Window GitDialog(string action,int height,out StackPanel body)
    {
        var dialog=Dialog(this,action+" · "+(RepositoryLabel==""?FolderLabel(GitScope):RepositoryLabel),480,height);
        var root=new DockPanel{Margin=new Thickness(22,16,22,18)};
        var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,12,0,0)};
        buttons.Children.Add(new Button{Content="Отмена",IsCancel=true,Margin=new Thickness(0,0,8,0)});
        buttons.Children.Add(Btn(action,()=>dialog.DialogResult=true,"Solid"));
        root.Place(buttons,System.Windows.Controls.Dock.Bottom);
        body=new StackPanel{Margin=new Thickness(0,0,6,0)};
        root.Children.Add(new ScrollViewer{Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        dialog.Content=root;
        return dialog;
    }

    (string Server,string Target,bool Track)? TransferDialog(GitOperations.Branch branch,bool push)
    {
        var dialog=GitDialog(push?"Push":"Pull",392,out var body);
        body.Children.Add(Text((push?"Отправить из ветки ":"Обновить ветку ")+branch.Local,17,"Ink",true));
        var server=new ComboBox{ItemsSource=branch.Servers};
        var selected=new[]{push?branch.PushRemote:"",branch.Remote,"origin"}.FirstOrDefault(branch.Servers.Contains);
        server.SelectedItem=selected??branch.Servers.First();
        Field(body,"Удалённый репозиторий",server);
        var target=Box((string)server.SelectedItem==branch.Remote?branch.Upstream:branch.Local);
        Field(body,"Удалённая ветка",target);
        var link=new CheckBox{Content="Настроить отслеживание этой ветки",Margin=new Thickness(0,12,0,0),
            IsChecked=branch.Remote==""};
        if(push)body.Children.Add(link);
        var hint=Text(push?"Будут отправлены коммиты только выбранной ветки, без принудительной перезаписи.":
            "Только fast-forward. Если история разошлась, Git остановится без слияния и перебазирования.",13,"Muted");
        hint.Margin=new Thickness(0,12,0,0);body.Children.Add(hint);
        return dialog.ShowDialog()==true?((string)server.SelectedItem,target.Text.Trim(),push&&link.IsChecked==true):null;
    }

    (string Message,bool Untracked)? StashDialog(string root)
    {
        var dialog=GitDialog("Stash",305,out var body);
        body.Children.Add(Text("Отложить локальные изменения",17,"Ink",true));
        body.Children.Add(Text("Git сохранит и уберёт из рабочей папки и индекса изменения всего репозитория.",13,"Muted"));
        var message=Box();
        Field(body,"Описание (необязательно)",message);
        var include=new CheckBox{Content="Включить неотслеживаемые файлы",Margin=new Thickness(0,12,0,0)};
        body.Children.Add(include);
        dialog.Title="Stash · "+root;
        dialog.Loaded+=(_,_)=>message.Focus();
        return dialog.ShowDialog()==true?(message.Text,include.IsChecked==true):null;
    }
}
