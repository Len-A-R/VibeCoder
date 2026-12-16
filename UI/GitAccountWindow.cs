namespace VibeCoder;

internal sealed class GitAccountWindow : Window
{
    readonly GitConfig config;
    readonly string id;
    internal GitAccount? Value;
    readonly TextBox name=Box(),server=Box(),login=Box(),ca=Box(),certificate=Box(),key=Box(),sshKey=Box();
    readonly ComboBox protocol=new(){ItemsSource=new[]{"HTTPS","SSH"}};
    readonly ComboBox backend=new(){ItemsSource=new[]{"Настройки Git","Хранилище сертификатов Windows","OpenSSL  ·  файлы PEM"}};
    readonly CheckBox manager=new(){Content="Вход через Git Credential Manager",Margin=new Thickness(0,14,0,4)};
    readonly TextBlock message=Text("",12,"Muted");
    readonly Button test,save;
    readonly CancellationTokenSource closed=new();

    internal GitAccountWindow(Window owner,GitConfig config,GitAccount? account)
    {
        this.config=config;id=account?.Id??Guid.NewGuid().ToString("N");
        Owner=owner;Title=account==null?"Добавить профиль Git":"Изменить профиль Git";
        WindowStartupLocation=WindowStartupLocation.CenterOwner;ShowInTaskbar=false;
        Background=Paint("Paper");Foreground=Paint("Ink");
        Width=600;MinWidth=480;Height=720;MinHeight=365;MaxHeight=SystemParameters.WorkArea.Height*.94;
        var panel=new DockPanel();
        Content=new Border{Background=Paint("Paper"),Padding=new Thickness(20,14,20,17),Child=panel};
        var footer=new DockPanel{Margin=new Thickness(0,12,0,0)};
        save=Btn("Готово",Accept,"Solid");
        test=Btn("Проверить подключение…",Probe,"Tile");
        footer.Place(save,Dock.Right);
        footer.Place(new Button{Content="Отмена",IsCancel=true,Margin=new Thickness(0,0,6,0)},Dock.Right);
        footer.Place(test,Dock.Left);footer.Children.Add(new Border());
        panel.Place(footer,Dock.Bottom);panel.Place(message,Dock.Bottom);
        var form=new StackPanel{Margin=new Thickness(0,0,9,10)};
        panel.Children.Add(new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Content=form});
        var first=new DockPanel();
        protocol.Width=116;protocol.Margin=new Thickness(12,0,0,0);first.Place(protocol,Dock.Right);first.Children.Add(name);
        Field(form,"Имя профиля и протокол",first);
        var caption=Text("",13,"Muted",true);caption.Margin=new Thickness(1,14,0,6);
        form.Children.Add(caption);form.Children.Add(server);
        Field(form,"Логин",login);
        var web=new StackPanel();form.Children.Add(web);web.Children.Add(manager);
        web.Children.Add(Text("Вход выполняется при первом подключении. Если отключить этот флажок, Git использует свой текущий помощник учётных данных.",12,"Muted"));
        Field(web,"Проверка сертификата сервера  ·  SSL / TLS",backend);
        var pem=new StackPanel();web.Children.Add(pem);
        Field(pem,"Доверенные сертификаты CA  ·  PEM (необязательно)",GitSettingsPage.PathBox(this,ca,"Сертификаты|*.pem;*.crt;*.cer|Все файлы|*.*"));
        Field(pem,"Клиентский сертификат  ·  PEM (только для mTLS)",GitSettingsPage.PathBox(this,certificate,"Сертификаты|*.pem;*.crt;*.cer|Все файлы|*.*"));
        Field(pem,"Закрытый ключ клиента",GitSettingsPage.PathBox(this,key,"Файл ключа|*.pem;*.key|Все файлы|*.*"));
        var ssh=new StackPanel();form.Children.Add(ssh);
        Field(ssh,"Закрытый ключ SSH (необязательно)",GitSettingsPage.PathBox(this,sshKey,"Все файлы|*.*"));
        ssh.Children.Add(Text("Без файла ключа используется обычный выбор ключей OpenSSH, включая ssh-agent.",12,"Muted"));
        void Update()
        {
            bool isSsh=protocol.SelectedIndex==1;
            web.Visibility=isSsh?Visibility.Collapsed:Visibility.Visible;
            ssh.Visibility=isSsh?Visibility.Visible:Visibility.Collapsed;
            pem.Visibility=backend.SelectedIndex==2?Visibility.Visible:Visibility.Collapsed;
            caption.Text=isSsh?"Узел SSH  ·  git.example.org":"Сервер  ·  https://git.example.org";
            message.Text="";
        }
        name.Text=account?.Label??"";server.Text=account?.Server??"";login.Text=account?.Login??"";
        protocol.SelectedIndex=account?.Ssh==true?1:0;backend.SelectedIndex=(int)(account?.Tls??GitTls.Default);
        manager.IsChecked=account?.Manager??true;ca.Text=account?.Ca??"";certificate.Text=account?.Certificate??"";
        (account?.Ssh==true?sshKey:key).Text=account?.PrivateKey??"";
        protocol.SelectionChanged+=(_,_)=>Update();backend.SelectionChanged+=(_,_)=>Update();
        Update();
        Closed+=(_,_)=>{closed.Cancel();closed.Dispose();};
    }

    GitAccount Read()
    {
        bool ssh=protocol.SelectedIndex==1;
        GitTls tls=ssh?GitTls.Default:(GitTls)backend.SelectedIndex;
        var account=new GitAccount(id,name.Text.Trim(),server.Text.Trim().TrimEnd('/'),login.Text.Trim(),ssh,
            !ssh&&manager.IsChecked==true,tls,tls==GitTls.Pem?ca.Text.Trim():"",
            tls==GitTls.Pem?certificate.Text.Trim():"",ssh?sshKey.Text.Trim():tls==GitTls.Pem?key.Text.Trim():"");
        account.Validate();
        if(config.Accounts.Any(a=>a.Id!=id&&a.Label.Equals(account.Label,StringComparison.OrdinalIgnoreCase)))
            throw new IOException("Такое имя профиля уже используется.");
        return account;
    }
    void Accept()
    {
        try{Value=Read();DialogResult=true;}
        catch(Exception ex){message.Foreground=Paint("Error");message.Text=ex.Message;}
    }
    async void Probe()
    {
        try
        {
            var account=Read();
            var value=Ask(this,"Адрес тестового репозитория",account.Ssh?account.Login+"@"+account.Server+":":account.Server+"/");
            if(value==null)return;
            var url=GitSetup.Source(value);
            if(!account.Ssh&&(!url.StartsWith(account.Server+"/",StringComparison.OrdinalIgnoreCase))||
               account.Ssh&&!(url.StartsWith(account.Login+"@"+account.Server+":",StringComparison.OrdinalIgnoreCase)||
               Uri.TryCreate(url,UriKind.Absolute,out var ssh)&&ssh.Scheme=="ssh"&&ssh.Host.Equals(account.Server,StringComparison.OrdinalIgnoreCase)))
                throw new IOException("Введите адрес репозитория на сервере этого профиля.");
            var draft=config.WithAccount(id) with {Accounts=[account]};
            test.IsEnabled=save.IsEnabled=false;message.Foreground=Paint("Muted");message.Text="Чтение ссылки HEAD…";
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(closed.Token);
            timeout.CancelAfter(TimeSpan.FromMinutes(2));
            await GitSetup.TestConnection(draft,url,timeout.Token);
            message.Foreground=Paint("Green");message.Text="Репозиторий доступен для чтения.";
        }
        catch(Exception ex){message.Foreground=Paint("Error");message.Text=ex is OperationCanceledException?"Проверка прервана.":GitOperations.Error(ex).Short();}
        finally{test.IsEnabled=save.IsEnabled=true;}
    }
}
