using Microsoft.Win32;
using System.Windows.Controls.Primitives;

namespace VibeCoder;

public partial class MainWindow
{
    void InitializeGitClick(object sender,RoutedEventArgs e)=>CreateRepository(false);
    void CloneGitClick(object sender,RoutedEventArgs e)=>CreateRepository(true);
    internal void AddRepositoryCommands(ContextMenu menu)
    {
        var init=new MenuItem{Header="Создать репозиторий…",Icon=ProjectSymbol("\uE8F4")};
        init.Click+=InitializeGitClick;menu.Items.Add(init);
        var clone=new MenuItem{Header="Клонировать репозиторий…",Icon=ProjectSymbol("\uE896")};
        clone.Click+=CloneGitClick;menu.Items.Add(clone);
    }
    void GitOptionsClick(object sender,RoutedEventArgs e)
    {
        var menu=new ContextMenu{PlacementTarget=GitOptionsButton,Placement=PlacementMode.Bottom,VerticalOffset=4};
        AddRepositoryCommands(menu);
        var open=new MenuItem{Header="Открыть папку…",Icon=ProjectSymbol("\uE8E5")};
        open.Click+=AddProject;menu.Items.Add(open);
        menu.Items.Add(new Separator());
        var settings=new MenuItem{Header="Параметры Git…",Icon=ProjectSymbol("\uE713")};
        settings.Click+=(_,_)=>ShowSettings(git:true);menu.Items.Add(settings);
        menu.IsOpen=true;
    }
    async void CreateRepository(bool clone)
    {
        if(!CanChangeGit){Info("Дождитесь завершения операции Git.");return;}
        if(!ComponentSetup.Ensure(this,ComponentKind.Git))return;
        var dialog=new GitCreateWindow(this,clone);
        GitRunning=true;
        GitToolbar.IsEnabled=RepositoryButton.IsEnabled=false;
        LocalChanges?.UpdateAvailability();
        try
        {
            if(dialog.ShowDialog()!=true)return;
        }
        finally
        {
            GitRunning=false;
            GitToolbar.IsEnabled=gitStatus!=null;
            RepositoryButton.IsEnabled=true;
            LocalChanges?.UpdateAvailability();
        }
        if(stopping)return;
        try{await OpenCreatedRepository(dialog.Destination,dialog.AsProject);}
        catch(Exception ex){if(!stopping)Info(GitOperations.Error(ex));}
    }

    internal async Task OpenCreatedRepository(string path,bool asProject)
    {
        if(!asProject&&HasProject&&Results.InDirectory(path,Pref.Folder))
        {
            CancelDiscovery();
            await ResolveGitFolder(lifetime.Token);
            if(Repositories.FirstOrDefault(r=>SameFolder(r.Root,path)) is {} repo)
            {
                if(repo!=CurrentRepository)SelectRepository(repo);
                SelectCategory("git",false);RefreshGitList();LocalChanges?.Reload();
                return;
            }
        }
        var owner=session.OwnerOf(path)??this;
        if(!SameFolder(owner.Pref.Folder,path))owner.Switch(path);
        if(owner!=this)owner.ShowProjectWindow();
        owner.CancelDiscovery();
        owner.SelectCategory("git",false);
        owner.RefreshGitList();
        owner.LocalChanges?.Reload();
    }
}

internal sealed class GitCreateWindow : Window
{
    readonly MainWindow host;
    readonly bool clone;
    readonly string parent;
    string suggestion="";
    internal readonly TextBox Source=Box(),Folder=Box(),Branch=Box();
    internal readonly ComboBox Account=new();
    readonly CheckBox shallow=new(){Content="Только последний коммит"},modules=new(){Content="Загрузить подмодули"};
    readonly CheckBox separate=new(){Content="Открыть отдельной вкладкой проекта",IsChecked=true};
    readonly StackPanel form=new();
    readonly TextBlock message=Text("",13,"Muted");
    readonly ProgressBar progress=new(){Height=3,IsIndeterminate=true,Visibility=Visibility.Collapsed,Margin=new Thickness(0,7,0,3)};
    internal readonly Button Submit;
    readonly Button cancel;
    CancellationTokenSource? active;
    internal string Destination {get;private set;}="";
    internal bool AsProject=>separate.Visibility!=Visibility.Visible||separate.IsChecked==true;

    internal GitCreateWindow(MainWindow host,bool clone)
    {
        this.host=host;this.clone=clone;
        Owner=host;WindowStartupLocation=WindowStartupLocation.CenterOwner;ShowInTaskbar=false;
        Width=622;MinWidth=470;Height=clone?565:375;MinHeight=300;MaxHeight=SystemParameters.WorkArea.Height*.94;
        Title=clone?"Клонировать репозиторий":"Создать репозиторий Git";
        var body=new DockPanel();
        Background=Paint("Paper");Foreground=Paint("Ink");
        Content=new Border{Background=Paint("Paper"),Padding=new Thickness(22,16,22,18),Child=body};
        var footer=new DockPanel{Margin=new Thickness(0,12,0,0)};
        Submit=Btn(clone?"Клонировать":"Создать",Run,"Solid");
        cancel=new Button{Content="Отмена",IsCancel=true,Margin=new Thickness(0,0,7,0)};
        footer.Place(Submit,Dock.Right);footer.Place(cancel,Dock.Right);
        footer.Children.Add(new Border());
        body.Place(footer,Dock.Bottom);body.Place(progress,Dock.Bottom);body.Place(message,Dock.Bottom);
        form.Margin=new Thickness(0,0,8,7);
        body.Children.Add(new ScrollViewer{Content=form,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        var project=host.Pref.Folder;
        bool inside=host.CurrentRepository!=null&&MainWindow.SameFolder(host.CurrentRepository.Folder,project);
        parent=!Directory.Exists(project)?Environment.GetFolderPath(Environment.SpecialFolder.UserProfile):
            inside?Directory.GetParent(host.CurrentRepository!.Root)?.FullName??project:project;
        var config=GitConfig.Current;
        if(clone)
        {
            var input=new DockPanel();
            input.Place(Btn("Локальный…",()=>Browse(Source)),Dock.Right);input.Children.Add(Source);
            Field(form,"Источник  ·  HTTPS, SSH или локальная папка",input);
            Source.TextChanged+=(_,_)=>Suggest();
            Account.Items.Add("По умолчанию  ·  "+(config.Accounts.Find(a=>a.Id==config.Default.Account)?.Label??"Git"));
            Account.Items.Add("Использовать настройки Git");
            foreach(var a in config.Accounts)Account.Items.Add(a);
            Account.SelectedIndex=0;
            Field(form,"Аккаунт для клонирования и работы с копией",Account);
        }
        else
        {
            form.Children.Add(Text("Создаёт каталог .git в выбранной папке. Ваши файлы останутся на месте. Первый коммит можно сделать в «Локальных изменениях».",13,"Muted"));
            Branch.Text=config.InitialBranch;
        }
        var destination=new DockPanel();
        destination.Place(Btn("Обзор…",()=>Browse(Folder)),Dock.Right);destination.Children.Add(Folder);
        Field(form,clone?"Новая или пустая папка":"Папка репозитория",destination);
        Field(form,clone?"Ветка (пусто — основная ветка сервера)":"Начальная ветка",Branch);
        if(clone)
        {
            var row=new WrapPanel{Margin=new Thickness(0,14,0,0)};
            modules.Margin=new Thickness(16,0,0,0);row.Children.Add(shallow);row.Children.Add(modules);form.Children.Add(row);
        }
        form.Children.Add(separate);separate.Margin=new Thickness(0,12,0,0);
        Folder.TextChanged+=(_,_)=>UpdateTarget();
        if(!clone&&host.CurrentRepository==null&&Directory.Exists(project))Folder.Text=project;
        UpdateTarget();
        Loaded+=(_,_)=>(clone?Source:Folder).Focus();
        Closing+=(_,e)=>{
            if(active==null)return;
            e.Cancel=true;active.Cancel();message.Text="Остановка Git…";
        };
    }

    void Browse(TextBox box)
    {
        var picker=new OpenFolderDialog{Title=box==Source?"Исходный репозиторий":"Рабочая папка",InitialDirectory=parent};
        if(picker.ShowDialog(this)==true)box.Text=picker.FolderName;
    }
    void Suggest()
    {
        if(Folder.Text!=""&&Folder.Text!=suggestion)return;
        var source=Source.Text.Trim().TrimEnd('/','\\');
        var name=source[(source.LastIndexOfAny(['/','\\',':'])+1)..];
        if(name.EndsWith(".git",StringComparison.OrdinalIgnoreCase))name=name[..^4];
        suggestion=name is "" or "." or ".."||name.IndexOfAny(Path.GetInvalidFileNameChars())>=0?"":Path.Combine(parent,name);
        Folder.Text=suggestion;
    }
    void UpdateTarget()
    {
        separate.Visibility=Visibility.Collapsed;
        try
        {
            string path=Folder.Text.Trim();
            if(!Directory.Exists(host.Pref.Folder)||!Path.IsPathFullyQualified(path))return;
            var relative=Path.GetRelativePath(host.Pref.Folder,path);
            if(!Path.IsPathRooted(relative)&&relative is not ("." or "..")&&!relative.StartsWith(@"..\")&&
                !Path.Exists(Path.Combine(host.Pref.Folder,".git")))separate.Visibility=Visibility.Visible;
        }
        catch(ArgumentException){}
    }
    async void Run()
    {
        if(active!=null)return;
        try
        {
            var config=GitConfig.Current;
            var target=GitSetup.Target(Folder.Text.Trim(),clone);
            var branch=Branch.Text.Trim();
            if(!clone&&Directory.Exists(target)&&Directory.EnumerateFileSystemEntries(target).Any()&&
                MessageBox.Show(this,"Создать репозиторий в непустой папке?\n\n"+target+
                    "\n\nСуществующие файлы не будут автоматически добавлены в индекс.",Title,
                    MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            active=new CancellationTokenSource();
            form.IsEnabled=Submit.IsEnabled=false;
            progress.Visibility=Visibility.Visible;
            message.Foreground=Paint("Muted");message.Text=clone?"Git получает репозиторий…":"Создание репозитория…";
            if(clone)
            {
                var id=Account.SelectedItem is GitAccount account?account.Id:Account.SelectedIndex==1?"-":config.Default.Account;
                await GitSetup.Clone(config.WithAccount(id),Source.Text,target,branch,shallow.IsChecked==true,modules.IsChecked==true,active.Token);
                if(Account.SelectedIndex!=0)
                {
                    var scoped=new Dictionary<string,GitIdentity>(config.Repositories);
                    var key=GitConfig.RootKey(target);
                    scoped[key]=(scoped.GetValueOrDefault(key)??new()) with {Account=id};
                    (config with {Repositories=scoped}).Save(host.Db);
                }
            }
            else await GitSetup.Initialize(config,target,branch,active.Token);
            Destination=target;
        }
        catch(Exception ex)
        {
            message.Foreground=Paint("Error");
            message.Text=ex is OperationCanceledException?"Операция отменена. Проверьте содержимое папки перед повтором.":GitOperations.Error(ex).Short();
            message.ToolTip=GitOperations.Error(ex);return;
        }
        finally
        {
            active?.Dispose();active=null;
            form.IsEnabled=Submit.IsEnabled=true;progress.Visibility=Visibility.Collapsed;
        }
        DialogResult=true;
    }
}
