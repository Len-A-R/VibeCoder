using System.Windows.Input;

namespace VibeCoder;

internal sealed partial class FileManagerView
{
    internal void Address(ManagerPanel panel,string input)
    {
        try
        {
            var raw=input.Trim().Trim('"');
            if(raw.Length==0)return;
            if(raw.StartsWith("ftp://",StringComparison.OrdinalIgnoreCase)||raw.StartsWith("ftps://",StringComparison.OrdinalIgnoreCase))
            {
                var location=FileLocation.Connect(raw,"","");
                if(panel.Folder.Site?.Address.Equals(location.Site!.Address,StringComparison.OrdinalIgnoreCase)==true)
                    _=panel.Navigate(location with{Site=panel.Folder.Site});
                else Connect(panel,raw);
                return;
            }
            if(raw.StartsWith("smb://",StringComparison.OrdinalIgnoreCase))raw=SharePath(raw);
            if(panel.Folder.Site!=null&&!Path.IsPathFullyQualified(raw))
            {
                var dir=raw.StartsWith('/')?panel.Folder with{Path="/"}:panel.Folder;
                foreach(var part in raw.Split('/',StringSplitOptions.RemoveEmptyEntries))
                    dir=part switch{"."=>dir,".."=>dir.Parent??dir,_=>dir.Child(part)};
                _=panel.Navigate(dir);return;
            }
            var path=Environment.ExpandEnvironmentVariables(raw);
            _=panel.Navigate(FileLocation.Local(Path.IsPathFullyQualified(path)?path:Path.GetFullPath(path,panel.Folder.Path)));
        }
        catch(Exception ex){Message(ex.Message,true);}
    }
    static string SharePath(string text)
    {
        if(!text.StartsWith("smb://",StringComparison.OrdinalIgnoreCase))return text;
        if(!Uri.TryCreate(text,UriKind.Absolute,out var uri)||uri.UserInfo!=""||uri.Host==""||uri.Port>0||uri.Query!=""||uri.Fragment!="")
            throw new IOException("Введите smb://сервер/ресурс без логина и пароля.");
        return @"\\"+uri.Host+Uri.UnescapeDataString(uri.AbsolutePath).Replace('/','\\');
    }
    internal void Connect(ManagerPanel panel,string input="")
    {
        if(Busy)return;
        var dialog=Dialog(Owner,"Сетевое подключение",495,500);
        var form=new StackPanel{Margin=new Thickness(22,4,22,18)};
        var protocol=new ComboBox{ItemsSource=new[]{"Сетевая папка · SMB","FTP","FTPS · явный TLS"},
            SelectedIndex=input==""?0:input.StartsWith("ftps:",StringComparison.OrdinalIgnoreCase)?2:1};
        var address=Box(input);
        var user=Box();
        var password=new PasswordBox{Padding=new Thickness(8,6,8,6),FontSize=14};
        var example=Text("",12,"Muted");example.Margin=new Thickness(0,5,0,0);
        var hint=Text("",12,"Muted");hint.Margin=new Thickness(0,10,0,0);
        var error=Text("",12,"Error");error.Margin=new Thickness(0,4,0,0);
        void Explain()
        {
            example.Text=protocol.SelectedIndex switch{0=>@"\\сервер\ресурс   или   smb://сервер/ресурс",
                1=>"ftp://сервер:21/папка",_=>"ftps://сервер:21/папка"};
            hint.Text=protocol.SelectedIndex switch{
                0=>"Без логина используется текущая учётная запись Windows. Для просмотра списка ресурсов достаточно имени сервера.",
                1=>"Обычный FTP передаёт пароль без шифрования. Для защищённого соединения выберите FTPS.",
                _=>"Сертификат сервера проверяется. Для анонимного доступа оставьте логин пустым."};
        }
        protocol.SelectionChanged+=(_,_)=>Explain();Explain();
        Field(form,"Подключение",protocol);Field(form,"Адрес",address);form.Children.Add(example);
        Field(form,"Пользователь",user);Field(form,"Пароль",password);form.Children.Add(hint);form.Children.Add(error);
        FileLocation? location=null;
        void Accept()
        {
            try
            {
                var raw=address.Text.Trim();
                if(raw=="")throw new IOException("Укажите адрес сервера.");
                if(protocol.SelectedIndex==0)
                {
                    raw=SharePath(raw);
                    if(!raw.StartsWith(@"\\")&&!raw.StartsWith("//"))raw=@"\\"+raw;
                    location=FileLocation.Local(raw);
                    if(!location.Network)throw new IOException("Укажите сетевую папку.");
                }
                else
                {
                    var prefix=protocol.SelectedIndex==1?"ftp://":"ftps://";
                    if(raw.Contains("://")&&!raw.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))
                        throw new IOException("Протокол и адрес не совпадают.");
                    location=FileLocation.Connect(raw.Contains("://")?raw:prefix+raw,user.Text.Trim(),password.Password);
                }
                dialog.DialogResult=true;
            }
            catch(Exception ex){error.Text=ex.Message.Short(92);}
        }
        var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,8,0,0)};
        var abort=Btn("Отмена",()=>dialog.DialogResult=false);abort.IsCancel=true;buttons.Children.Add(abort);
        var ok=Btn("Подключить",Accept,"Solid");ok.IsDefault=true;buttons.Children.Add(ok);
        form.Children.Add(buttons);dialog.Content=new ScrollViewer{Content=form,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        dialog.Loaded+=(_,_)=>address.Focus();
        if(dialog.ShowDialog()!=true||location==null)return;
        _=OpenNetwork(panel,location,user.Text.Trim(),password.Password);
    }
    async Task OpenNetwork(ManagerPanel panel,FileLocation location,string user,string password)
    {
        try
        {
            if(location.Site==null&&user!="")await Task.Run(()=>WindowsShare.Login(location,user,password));
            if(panel.IsLoaded)await panel.Navigate(location);
        }
        catch(Exception ex){Message(ex.Message,true);}
    }

    internal async void View(FileRow? row)
    {
        if(Busy||row==null||Active.Loading)return;
        if(row.Directory){Active.Open(row);return;}
        string path=row.Location.Path;
        string? temp=null;
        try
        {
            if(row.Location.Site!=null)
            {
                temp=Directory.CreateTempSubdirectory("vc-view-").FullName;
                var copy=FileLocation.Local(temp).Child(row.Name);
                await Execute("Загрузка для просмотра",io=>io.Transfer(row,copy,false),false);
                if(!File.Exists(copy.Path)||!IsLoaded)return;
                path=copy.Path;
            }
            if(!row.Location.Network&&Results.InDirectory(path,page.Folder))
            {
                host.OpenFile(path);return;
            }
            var window=Dialog(Owner,row.Name+" · Просмотр",Math.Min(1100,Owner.ActualWidth),760);
            window.Content=host.FileManagerPreview(path);
            window.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Escape){e.Handled=true;window.Close();}};
            window.ShowDialog();
        }
        catch(Exception ex){Message(ex.Message,true);}
        finally
        {
            if(temp!=null)
            {
                try
                {
                    if(Path.GetDirectoryName(path)==temp)File.Delete(path);
                    Directory.Delete(temp,false);
                }
                catch(Exception e) when(e is IOException or UnauthorizedAccessException){Message("Не удалось убрать временный файл просмотра.",true);}
            }
        }
    }
}
