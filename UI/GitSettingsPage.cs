using Microsoft.Win32;
using System.Text.Json;
using System.Windows.Controls.Primitives;

namespace VibeCoder;

internal sealed class GitSettingsPage : StackPanel
{
    readonly SettingsWindow owner;
    readonly GitConfig original=GitConfig.Current;
    readonly string? root;
    readonly List<GitAccount> accounts;
    readonly Dictionary<string,GitIdentity> identities;
    GitIdentity defaults;
    readonly Button[] sections;
    readonly StackPanel[] pages=[new(),new(),new(),new()];
    internal readonly TextBox Exe=Box(),Initial=Box(),Author=Box(),Email=Box();
    internal readonly ComboBox Scope=new(),Account=new();
    readonly StackPanel cards=new();
    readonly TextBlock detected=Text("",12,"Muted");
    readonly TextBlock identityPreview=Text("",13,"Muted");
    int identityRevision;
    readonly ToolFields diff=new(false),merge=new(true);
    bool local;
    int page;
    internal GitSettingsPage(SettingsWindow owner,string? root)
    {
        this.owner=owner;this.root=root==null?null:GitConfig.RootKey(root);
        accounts=[..original.Accounts];identities=new(original.Repositories);
        defaults=original.Default;
        var strip=new UniformGrid{Rows=1};
        sections=new[]{"Основные","Автор","Аккаунты и SSL","Инструменты"}.Select((name,i)=>Btn(name,()=>Open(i))).ToArray();
        foreach(var b in sections)strip.Children.Add(b);
        var frame=PanelBox(strip,"Rail",3);frame.Margin=new Thickness(0,0,0,16);Children.Add(frame);
        foreach(var p in pages)Children.Add(p);
        BuildGeneral();BuildAuthor();BuildAccounts();
        Heading(pages[3],"Внешние инструменты","Выберите программы, которые завершают работу после закрытия сравнения или сохранения результата слияния.");
        diff.Build(owner,pages[3],original.Diff);merge.Build(owner,pages[3],original.Merge);
        Open(0);
    }
    internal void Open(int tab)
    {
        page=tab;
        for(int i=0;i<sections.Length;i++)
        {
            sections[i].Background=i==tab?Paint("Tint"):Brushes.Transparent;
            sections[i].Foreground=Paint(i==tab?"Brand":"Muted");
            pages[i].Visibility=i==tab?Visibility.Visible:Visibility.Collapsed;
        }
        owner.GitScroll.ScrollToTop();
    }
    static void Heading(Panel panel,string title,string hint)
    {
        panel.Children.Add(Text(title,18,"Ink",true));
        var note=Text(hint,13,"Muted");note.Margin=new Thickness(0,5,0,3);panel.Children.Add(note);
    }
    internal static DockPanel PathBox(Window owner,TextBox box,string filter)
    {
        var row=new DockPanel();
        row.Place(Btn("Обзор…",()=>{
            var picker=new OpenFileDialog{Filter=filter};
            if(picker.ShowDialog(owner)==true)box.Text=picker.FileName;
        }),Dock.Right);
        row.Children.Add(box);
        return row;
    }
    void BuildGeneral()
    {
        var panel=pages[0];
        Heading(panel,"Экземпляр Git","Оставьте путь пустым для автоматического поиска. Выбор действует во всех окнах VibeCoder.");
        Exe.Text=original.Executable;Initial.Text=original.InitialBranch;
        Field(panel,"Исполняемый файл",PathBox(owner,Exe,"Git|git.exe"));
        var tools=new DockPanel{Margin=new Thickness(0,6,0,0)};
        detected.Margin=new Thickness(8,0,4,0);
        tools.Place(Btn("Проверить",async ()=>{
            detected.Text="Проверка…";
            try
            {
                using var cancel=new CancellationTokenSource(TimeSpan.FromSeconds(10));
                detected.Text=await Candidate().WithAccount("-").Verify(cancel.Token);
            }
            catch(Exception ex){detected.Text=GitOperations.Error(ex);}
        },"Tile"),Dock.Right);
        tools.Place(MenuButton("Выбрать установленный",()=>new (string,Action)[]{("Автоматически",()=>Exe.Clear())}
            .Concat(GitConfig.Installations().Select(path=>(path,(Action)(()=>Exe.Text=path))))),Dock.Left);
        tools.Children.Add(detected);panel.Children.Add(tools);
        void UpdatePath()=>detected.Text=Exe.Text.Trim()==""?GitConfig.Installations().FirstOrDefault()??"Git не найден":"";
        Exe.TextChanged+=(_,_)=>UpdatePath();UpdatePath();
        Field(panel,"Начальная ветка при создании репозитория",Initial);
        var hint=Text("Эти параметры не меняют глобальную конфигурацию Git и настройки других приложений.",13,"Muted");
        hint.Margin=new Thickness(0,15,0,0);panel.Children.Add(hint);
    }
    GitConfig Candidate()=>original with {Executable=Exe.Text.Trim().Trim('"'),InitialBranch=Initial.Text.Trim(),
        Accounts=accounts,Default=defaults,Repositories=identities,Diff=diff.Value,Merge=merge.Value};

    void BuildAuthor()
    {
        var panel=pages[1];
        Heading(panel,"Автор коммитов","Имя и почта попадут в новые коммиты. Пустая пара полей наследует общие значения и настройки самого Git.");
        Scope.Items.Add("Все репозитории VibeCoder");
        if(root!=null)Scope.Items.Add("Только этот репозиторий  ·  "+owner.GitRoot);
        local=root!=null;
        Scope.SelectedIndex=local?1:0;
        Scope.SelectionChanged+=(_,_)=>{Remember();local=Scope.SelectedIndex==1;ReadIdentity();};
        Field(panel,"Область действия",Scope);
        var columns=new UniformGrid{Columns=2};
        var name=new StackPanel{Margin=new Thickness(0,0,8,0)};
        var mail=new StackPanel{Margin=new Thickness(8,0,0,0)};
        Field(name,"Имя",Author);Field(mail,"Электронная почта",Email);
        columns.Children.Add(name);columns.Children.Add(mail);panel.Children.Add(columns);
        var row=new DockPanel();row.Place(Btn("Управление…",()=>Open(2)),Dock.Right);row.Children.Add(Account);
        Field(panel,"Профиль подключения",row);
        var preview=new DockPanel{Margin=new Thickness(0,12,0,0)};
        preview.Place(Btn("Проверить автора",PreviewIdentity,"Tile"),Dock.Left);
        identityPreview.Margin=new Thickness(10,0,0,0);
        preview.Children.Add(identityPreview);panel.Children.Add(preview);
        Author.TextChanged+=(_,_)=>ClearPreview();
        Email.TextChanged+=(_,_)=>ClearPreview();
        Exe.TextChanged+=(_,_)=>ClearPreview();
        ReadIdentity();
    }
    void ClearPreview(){identityRevision++;identityPreview.Text="";}
    async void PreviewIdentity()
    {
        int revision=++identityRevision;
        try
        {
            Remember();
            var config=Candidate();
            var folder=local?owner.GitRoot!:App.DataDir;
            config.For(folder).Validate();
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await config.WithAccount("-").Verify(timeout.Token);
            var author=await GitSetup.Author(config,folder,timeout.Token);
            if(revision==identityRevision)identityPreview.Text=author;
        }
        catch(Exception ex){if(revision==identityRevision)identityPreview.Text=GitOperations.Error(ex).Short();}
    }
    void Remember()
    {
        string id=Account.SelectedItem is GitAccount account?account.Id:Account.SelectedIndex==1&&local?"-":"";
        var value=new GitIdentity(Author.Text.Trim(),Email.Text.Trim(),id);
        if(!local)defaults=value;
        else if(value==new GitIdentity())identities.Remove(root!);
        else identities[root!]=value;
    }
    void ReadIdentity()
    {
        ClearPreview();
        var identity=local?identities.GetValueOrDefault(root!)??new():defaults;
        Author.Text=identity.Name;Email.Text=identity.Email;
        Account.Items.Clear();
        if(local)Account.Items.Add("Общие настройки  ·  "+(accounts.Find(a=>a.Id==defaults.Account)?.Label??"Git"));
        Account.Items.Add("Использовать настройки Git");
        foreach(var a in accounts)Account.Items.Add(a);
        Account.SelectedIndex=local&&identity.Account=="-"?1:0;
        if(accounts.Find(a=>a.Id==identity.Account) is {} selected)Account.SelectedItem=selected;
    }

    void BuildAccounts()
    {
        var title=new DockPanel();
        title.Place(Btn("+  Добавить",()=>Edit(null),"Tile"),Dock.Right);
        title.Children.Add(Text("Профили подключения",18,"Ink",true));
        pages[2].Children.Add(title);
        var note=Text("Создайте профиль HTTPS или SSH и выберите его на вкладке «Автор» или при клонировании. Пароли и токены обрабатывает Git.",13,"Muted");
        note.Margin=new Thickness(0,6,0,10);pages[2].Children.Add(note);pages[2].Children.Add(cards);
        RefreshCards();
    }
    void RefreshCards()
    {
        cards.Children.Clear();
        if(accounts.Count==0)cards.Children.Add(PanelBox(Text("Профилей пока нет. Действуют настройки подключения вашего Git.",13,"Muted"),"Rail"));
        foreach(var account in accounts)
        {
            var row=new DockPanel();
            row.Place(Btn("Удалить",()=>Remove(account)),Dock.Right);
            row.Place(Btn("Изменить…",()=>Edit(account)),Dock.Right);
            var label=new StackPanel();
            label.Children.Add(Text(account.Label,14,"Ink",true));
            label.Children.Add(Text((account.Ssh?"SSH  ·  ":"")+account.Server+"   "+account.Login,12,"Muted"));
            row.Children.Add(label);
            var card=PanelBox(row,"Rail",12);card.Margin=new Thickness(0,0,0,8);cards.Children.Add(card);
        }
    }
    void Edit(GitAccount? old)
    {
        var dialog=new GitAccountWindow(owner,Candidate(),old);
        if(dialog.ShowDialog()!=true)return;
        Remember();
        var value=dialog.Value!;
        if(old==null)accounts.Add(value);
        else accounts[accounts.IndexOf(old)]=value;
        ReadIdentity();RefreshCards();
        if(old==null){Account.SelectedItem=value;Open(1);}
    }
    void Remove(GitAccount account)
    {
        if(MessageBox.Show(owner,"Удалить профиль «"+account.Label+"» и его привязки в VibeCoder? Учётные данные Git останутся на компьютере.",
            "Профили Git",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        Remember();
        accounts.Remove(account);
        if(defaults.Account==account.Id)defaults=defaults with {Account=""};
        foreach(var pair in identities.Where(p=>p.Value.Account==account.Id).ToArray())
            identities[pair.Key]=pair.Value with {Account="-"};
        ReadIdentity();RefreshCards();
    }
    internal async Task<GitConfig?> ChangedOptions()
    {
        Remember();
        var next=Candidate();
        if(JsonSerializer.Serialize(next)==JsonSerializer.Serialize(original))return null;
        int previous=page;
        try
        {
            defaults.Validate();
            if(root!=null&&identities.TryGetValue(root,out var identity))identity.Validate();
        }
        catch{Open(1);throw;}
        try
        {
            if(next.Diff.Path!="")next.Diff.Command(false);
            if(next.Merge.Path!="")next.Merge.Command(true);
        }
        catch{Open(3);throw;}
        if(next.Executable!=original.Executable||next.InitialBranch!=original.InitialBranch)
        {
            try
            {
                using var cancel=new CancellationTokenSource(TimeSpan.FromSeconds(10));
                var check=next.WithAccount("-");
                await check.Verify(cancel.Token);
                await GitSetup.CheckBranch(check,next.InitialBranch,cancel.Token);
            }
            catch{Open(0);throw;}
        }
        Open(previous);
        return next;
    }

    sealed class ToolFields(bool merge)
    {
        readonly TextBox file=Box(),args=Box();
        internal GitTool Value=>file.Text.Trim()==""?new():new(file.Text.Trim().Trim('"'),args.Text.Trim());
        internal void Build(Window window,Panel panel,GitTool value)
        {
            string template=merge?"$LOCAL $REMOTE $BASE $MERGED":"$LOCAL $REMOTE";
            file.Text=value.Path;args.Text=value.Arguments==""?template:value.Arguments;
            var fields=new StackPanel();
            fields.Children.Add(PathBox(window,file,"Программы|*.exe"));
            var row=new DockPanel{Margin=new Thickness(0,4,0,0)};
            row.Place(MenuButton("Шаблон",()=>new (string,Action)[]{
                ("По умолчанию",()=>args.Text=template),
                ("Visual Studio Code",()=>args.Text=merge?"--wait --merge $LOCAL $REMOTE $BASE $MERGED":"--wait --diff $LOCAL $REMOTE"),
                ("KDiff3",()=>args.Text=merge?"$BASE $LOCAL $REMOTE -o $MERGED":template),
                ("Meld",()=>args.Text=merge?"$LOCAL $BASE $REMOTE --output $MERGED":template),
                ("Beyond Compare",()=>args.Text=merge?"$LOCAL $REMOTE $BASE $MERGED /solo":template+" /solo")
            }),Dock.Right);
            row.Children.Add(args);fields.Children.Add(row);
            Field(panel,merge?"Программа слияния":"Программа сравнения",fields);
            args.ToolTip="Аргументы через пробел. Каждая переменная заменяется отдельным путём.";
        }
    }
}
