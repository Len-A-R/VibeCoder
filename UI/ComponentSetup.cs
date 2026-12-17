using System.Runtime.InteropServices;

namespace VibeCoder;

internal static class ComponentSetup
{
    internal static void Startup()
    {
        WindowsComponents.Prepare();
        if(WindowsComponents.VersionOf(ComponentKind.Browser)==null)Show(null,ComponentKind.Browser);
    }
    internal static bool Ensure(Window owner,ComponentKind kind)
    {
        if(!WindowsComponents.Light||WindowsComponents.VersionOf(kind)!=null)return true;
        Show(owner,kind);
        return WindowsComponents.VersionOf(kind)!=null;
    }
    internal static void Show(Window? owner,ComponentKind? requested=null)
    {
        var dialog=Create(owner,requested,WindowsComponents.VersionOf,WindowsComponents.Install);
        var previous=Application.Current.ShutdownMode;
        if(owner==null)Application.Current.ShutdownMode=ShutdownMode.OnExplicitShutdown;
        try{dialog.ShowDialog();}
        finally{if(owner==null)Application.Current.ShutdownMode=previous;}
    }

    internal static Window Create(Window? owner,ComponentKind? requested,Func<ComponentKind,string?> detect,
        Func<ComponentKind,IProgress<string>,CancellationToken,Action,Task> install)
    {
        var dialog=new Window{Title="Компоненты VibeCoder",Width=540,MinWidth=480,SizeToContent=SizeToContent.Height,
            MaxHeight=SystemParameters.WorkArea.Height*.88,ResizeMode=ResizeMode.NoResize,ShowInTaskbar=owner==null,
            WindowStartupLocation=owner==null?WindowStartupLocation.CenterScreen:WindowStartupLocation.CenterOwner};
        if(owner!=null)dialog.Owner=owner;
        var body=new StackPanel{Margin=new Thickness(22)};
        dialog.Content=new ScrollViewer{Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Background=Paint("Paper")};
        var heading=Text(requested==null?"Компоненты":WindowsComponents.Source(requested.Value).Name,19,"Ink",true);
        body.Children.Add(heading);
        var hint=Text(requested==null?".NET Desktop Runtime "+RuntimeInformation.FrameworkDescription.Replace(".NET ","")+"  ·  x64":
            "Компонент не найден. Можно установить его сейчас или позже в настройках.",13,"Muted");
        hint.Margin=new Thickness(0,5,0,10);body.Children.Add(hint);
        var list=new StackPanel();body.Children.Add(list);
        var feedback=Text("",13,"Muted");feedback.Margin=new Thickness(0,9,0,0);
        feedback.Visibility=Visibility.Collapsed;body.Children.Add(feedback);
        var progress=new ProgressBar{IsIndeterminate=true,Height=4,Margin=new Thickness(0,9,0,0),Visibility=Visibility.Collapsed};
        body.Children.Add(progress);
        var actions=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,14,0,0)};
        body.Children.Add(actions);
        CancellationTokenSource? active=null;
        bool installing=false;
        var retry=Btn("Проверить снова",()=>{});
        var close=Btn(requested==null?"Закрыть":"Позже",()=>{
            if(active==null)dialog.Close();else if(!installing)active.Cancel();
        },"Tile");
        actions.Children.Add(retry);actions.Children.Add(close);
        void Report(string message,bool failed=false)
        {
            feedback.Visibility=Visibility.Visible;feedback.Text=message;feedback.Foreground=Paint(failed?"Error":"Brand");
        }
        void Draw()
        {
            list.Children.Clear();
            ComponentKind[] kinds=requested.HasValue?[requested.Value]:Enum.GetValues<ComponentKind>();
            foreach(var kind in kinds)
            {
                var package=WindowsComponents.Source(kind);
                var version=detect(kind);
                var row=new StackPanel();
                if(requested==null)row.Children.Add(Text(package.Name,14,"Ink",true));
                var purpose=Text(version==null?package.Purpose:kind switch
                {
                    ComponentKind.Browser=>"Предпросмотр, встроенный браузер и терминал",
                    ComponentKind.Git=>"Контроль версий",
                    _=>"Подключение устройств"
                },13,"Muted");
                purpose.Margin=new Thickness(0,4,0,7);row.Children.Add(purpose);
                if(version!=null)row.Children.Add(Text("Доступен  ·  "+version,13,"Brand",true));
                else
                {
                    var download=Btn("Скачать и установить",()=>{},"Solid");
                    download.HorizontalAlignment=HorizontalAlignment.Left;
                    download.ToolTip=new Uri(package.Address).Host;
                    download.Click+=async (_,_)=>await Begin(kind);
                    row.Children.Add(download);
                }
                var card=PanelBox(row,"Rail",13);card.Margin=new Thickness(0,5,0,0);list.Children.Add(card);
            }
        }
        async Task Begin(ComponentKind kind)
        {
            if(active!=null)return;
            if(detect(kind)!=null){Draw();return;}
            using var cancel=new CancellationTokenSource();
            active=cancel;list.IsEnabled=retry.IsEnabled=false;installing=false;close.Content="Отменить";
            progress.Visibility=Visibility.Visible;Report("Подключение к серверу…");
            try
            {
                var update=new Progress<string>(text=>{if(active==cancel&&!installing)Report(text);});
                await install(kind,update,cancel.Token,()=>{
                    installing=true;close.IsEnabled=false;Report("Установка компонента…");
                });
                Report("Готово. Компонент доступен.");
            }
            catch(OperationCanceledException){Report(cancel.IsCancellationRequested?"Загрузка отменена.":"Истекло время ожидания. Повторите загрузку.",true);}
            catch(Exception ex){Report("Не удалось установить компонент. "+ex.Message.Short(230),true);}
            finally
            {
                active=null;installing=false;progress.Visibility=Visibility.Collapsed;
                list.IsEnabled=retry.IsEnabled=close.IsEnabled=true;
                close.Content=requested!=null&&detect(requested.Value)==null?"Позже":"Закрыть";
                Draw();
            }
            if(requested!=null&&detect(requested.Value)!=null)dialog.Close();
        }
        retry.Click+=(_,_)=>{
            if(requested!=null&&detect(requested.Value)!=null){dialog.Close();return;}
            Draw();Report(requested==null?"Список обновлён.":"Компонент пока не найден.");
        };
        dialog.Closing+=(_,e)=>{if(active!=null){e.Cancel=true;if(!installing)active.Cancel();}};
        dialog.PreviewKeyDown+=(_,e)=>{if(e.Key==System.Windows.Input.Key.Escape){dialog.Close();e.Handled=true;}};
        Draw();return dialog;
    }
}
