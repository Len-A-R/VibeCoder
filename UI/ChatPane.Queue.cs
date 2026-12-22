using System.Windows.Automation;
using System.Windows.Input;

namespace VibeCoder;

internal sealed partial class ChatPane
{
    readonly StackPanel pendingRows=new();
    readonly ScrollViewer pendingList=new(){MaxHeight=152,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Visibility=Visibility.Collapsed};
    readonly Button stop=Btn("■",()=>{},"","Остановить текущую задачу");
    bool HasDraft=>!string.IsNullOrWhiteSpace(d.Draft)||d.Attachment!=null;

    void SetupFollowUps()
    {
        pendingList.Content=pendingRows;
        pendingList.Margin=new Thickness(0,0,0,6);
        bottom.Children.Add(pendingList);
        stop.Click+=(_,_)=>d.Stop?.Cancel();
        stop.Width=stop.Height=32;stop.Padding=new Thickness(0);stop.FontSize=14;
        AutomationProperties.SetName(stop,"Остановить текущую задачу");
    }

    void UpdateSubmit()
    {
        var queue=d.Busy&&HasDraft;
        stop.Visibility=queue?Visibility.Visible:Visibility.Collapsed;
        send.Content=d.Busy&&!queue?"■":"↑";
        send.ToolTip=d.Busy?queue?"Добавить в очередь · Enter":"Остановить":"Отправить · Enter";
        AutomationProperties.SetName(send,(string)send.ToolTip);
    }
    internal void EnqueueDraft()
    {
        if(!d.Busy||!HasDraft)return;
        var error=d.EditInputs("enqueue",text:d.Draft,images:d.DraftImages);
        if(error!=""){host.Info(error);return;}
        d.Draft="";d.SetImages([]);host.Flush();FocusInput();
        pendingList.ScrollToEnd();
    }

    void CorrectQueued(ChatInput item)
    {
        var turn=d.Steering;
        if(!d.NativeSteering&&MessageBox.Show(host,PageState.ContinueWarning,"Скорректировать задачу?",
            MessageBoxButton.OKCancel,MessageBoxImage.Question,MessageBoxResult.Cancel)!=MessageBoxResult.OK)return;
        if(turn!=d.Steering){host.Info("Задача уже сменилась. Проверьте очередь.");return;}
        var error=d.EditInputs("steer-queued",item.Id,confirmed:true);
        if(error!="")host.Info(error);else host.Flush();
    }

    void UpdateFollowUps()
    {
        draft.ToolTip=d.Busy?"Enter — в очередь, Shift+Enter — новая строка":"Enter — отправить, Shift+Enter — новая строка";
        pendingRows.Children.Clear();
        pendingList.Visibility=d.FollowUps is {Length:>0}?Visibility.Visible:Visibility.Collapsed;
        if(d.FollowUps is not {Length:>0} list)return;
        var head=new DockPanel{Margin=new Thickness(4,0,4,3)};
        if(!d.Busy&&d.PendingSurvey==null)
        {
            var start=Btn("Запустить",()=>_=host.Send(d,resumeQueue:true),"Tile");
            start.Padding=new Thickness(8,3,8,3);start.FontSize=12;
            head.Place(start,System.Windows.Controls.Dock.Right);
        }
        head.Children.Add(Text("Очередь · "+list.Length,12,"Muted",true));pendingRows.Children.Add(head);
        for(int i=0;i<list.Length;i++)
        {
            var item=list[i];
            var row=new DockPanel{Background=Brushes.Transparent,Margin=new Thickness(1,0,1,1)};
            var tools=new StackPanel{Orientation=Orientation.Horizontal};
            row.Place(tools,System.Windows.Controls.Dock.Right);
            void Command(string label,string name,string action,bool enabled=true)
            {
                var button=Btn(label,()=>{
                    var error=d.EditInputs(action,item.Id);
                    if(error!="")host.Info(error);else host.Flush();
                },"",name);
                AutomationProperties.SetName(button,name);
                button.IsEnabled=enabled;button.Padding=new Thickness(3,0,3,0);button.Width=25;button.Height=26;
                tools.Children.Add(button);
            }
            if(d.Busy&&!d.Waiting&&d.PendingSurvey==null&&d.ActiveSurvey==null)
            {
                var correct=Btn("Скорректировать",()=>CorrectQueued(item),"",
                    d.NativeSteering?"Передать в текущую задачу":PageState.ContinueWarning);
                correct.FontSize=12;correct.Padding=new Thickness(5,2,5,2);correct.Height=26;
                correct.SetResourceReference(Control.ForegroundProperty,"Brand");
                correct.IsEnabled=d.Steering?.Task.IsCompletedSuccessfully!=true;
                correct.Visibility=Visibility.Collapsed;
                AutomationProperties.SetName(correct,"Скорректировать");
                void Reveal()=>correct.Visibility=row.IsMouseOver||row.IsKeyboardFocusWithin?Visibility.Visible:Visibility.Collapsed;
                row.MouseEnter+=(_,_)=>Reveal();row.MouseLeave+=(_,_)=>Reveal();
                row.IsKeyboardFocusWithinChanged+=(_,_)=>Reveal();
                tools.Children.Add(correct);
            }
            Command("↑","Выше","up",i>0);Command("↓","Ниже","down",i+1<list.Length);Command("×","Убрать из очереди","remove");
            var title=Text((i+1)+". "+(item.Images.Length>0?"["+item.Images.Length+" изобр.] ":"")+item.Text.ReplaceLineEndings(" "),13);
            title.TextWrapping=TextWrapping.NoWrap;title.TextTrimming=TextTrimming.CharacterEllipsis;
            var expand=Btn("",()=>{
                title.TextWrapping=title.TextWrapping==TextWrapping.NoWrap?TextWrapping.Wrap:TextWrapping.NoWrap;
            },"",item.Text.Short(800));
            expand.Content=title;expand.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            expand.Padding=new Thickness(4,2,4,2);expand.MinHeight=26;
            row.Children.Add(expand);pendingRows.Children.Add(row);
        }
    }
}
