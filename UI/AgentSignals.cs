using System.Media;
using System.Windows.Automation;

namespace VibeCoder;

public partial class MainWindow
{
    internal enum SignalEvent { Finished, Question }
    internal event Action<SignalEvent,SignalChannels>? SignalSent;

    internal void Signal(SignalEvent kind,PageState? page,SignalChannels? sample=null)
    {
        if(stopping)return;
        var channels=sample??(kind==SignalEvent.Question?Pref.OnQuestion:Pref.OnFinished);
        if(channels==SignalChannels.Off)return;
        SignalSent?.Invoke(kind,channels);
        if(testing)return;
        var question=kind==SignalEvent.Question;
        try
        {
            if(channels.HasFlag(SignalChannels.Sound))
                (question?SystemSounds.Exclamation:SystemSounds.Asterisk).Play();
            if(channels.HasFlag(SignalChannels.Windows))
            {
                var title=(page?.Agent??"VibeCoder")+" · "+(question?"Нужен ваш ответ":"Работа завершена");
                // Do not display prompt text, command details or model responses on the lock screen.
                var info=page==null?"Проверка уведомления":FolderLabel(page.Folder)+(page.Ticket==""?"":" · "+page.Ticket);
                TrayIcon?.Notify(title,info,()=> {
                    if(page==null||stopping)return;
                    if(!page.Folder.Equals(Pref.Folder,StringComparison.OrdinalIgnoreCase))
                    {
                        if(!Directory.Exists(page.Folder)){Info("Папка недоступна: "+page.Folder);return;}
                        Switch(page.Folder);
                    }
                    Open(page);
                });
            }
        }
        catch(Exception ex) when(ex is InvalidOperationException or ArgumentException or System.ComponentModel.Win32Exception
            or IOException or System.Runtime.InteropServices.COMException or NotSupportedException)
        {Info("Не удалось показать уведомление. "+ex.Message.Short());}
    }

    internal T AwaitUser<T>(PageState d,Func<T> prompt)
    {
        d.Waiting=true;d.Refresh();UpdateNav();
        try
        {
            Signal(SignalEvent.Question,d);
            return prompt();
        }
        finally{d.Waiting=false;d.Refresh();QueueNav();}
    }

    internal Func<SignalChannels> SignalRow(Panel parent,string title,SignalEvent kind,SignalChannels saved)
    {
        var row=new Grid{Margin=new Thickness(0,6,0,6)};
        row.ColumnDefinitions.Add(new ColumnDefinition());
        foreach(var width in new[]{72,90,88})row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(width)});
        row.Children.Add(Text(title,13));
        CheckBox Option(string label,int column,SignalChannels channel)
        {
            var box=new CheckBox{Content=label,IsChecked=saved.HasFlag(channel),VerticalAlignment=VerticalAlignment.Center,FontSize=13};
            AutomationProperties.SetName(box,title+" · "+label);
            Grid.SetColumn(box,column);row.Children.Add(box);return box;
        }
        var audio=Option("Звук",1,SignalChannels.Sound);
        var banner=Option("Баннер",2,SignalChannels.Windows);
        SignalChannels Read()=>(audio.IsChecked==true?SignalChannels.Sound:0)|(banner.IsChecked==true?SignalChannels.Windows:0);
        var test=Btn("Проверить",()=>Signal(kind,null,Read()),"","Проверить выбранные сигналы");
        test.Padding=new Thickness(4,5,4,5);test.Foreground=Paint("Brand");
        void Enable()=>test.IsEnabled=Read()!=SignalChannels.Off;
        audio.Click+=(_,_)=>Enable();banner.Click+=(_,_)=>Enable();Enable();
        Grid.SetColumn(test,3);row.Children.Add(test);parent.Children.Add(row);
        return Read;
    }
}
