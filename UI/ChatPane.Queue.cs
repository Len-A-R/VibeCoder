namespace VibeCoder;

internal sealed partial class ChatPane
{
    readonly StackPanel pendingRows=new();
    readonly WrapPanel duringRun=new(){Margin=new Thickness(0,0,0,5)};
    readonly Button correct=Btn("Скорректировать",()=>{},"Tile");
    readonly Button enqueue=Btn("В очередь",()=>{},"Tile","Добавить после текущей задачи · Enter");

    void SetupFollowUps(Panel composer)
    {
        var queue=new ScrollViewer{Content=pendingRows,MaxHeight=130,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        bottom.Children.Insert(0,queue);
        correct.Click+=(_,_)=>SendFollowUp(true);
        enqueue.Click+=(_,_)=>SendFollowUp(false);
        foreach(var b in new[]{correct,enqueue})
        {
            b.Padding=new Thickness(10,5,10,5);b.Margin=new Thickness(0,0,6,2);b.FontSize=12;
            duringRun.Children.Add(b);
        }
        composer.Children.Add(duringRun);
        UpdateFollowUps();
    }

    void SendFollowUp(bool steer)
    {
        if(!d.Busy||d.Waiting||d.PendingSurvey!=null||d.ActiveSurvey!=null)return;
        var text=d.Draft;
        var images=d.DraftImages;
        if(string.IsNullOrWhiteSpace(text)&&images.Length==0){FocusInput();return;}
        var turn=d.Steering;
        if(steer&&!d.NativeSteering&&MessageBox.Show(host,PageState.ContinueWarning,"Скорректировать задачу?",
            MessageBoxButton.OKCancel,MessageBoxImage.Question,MessageBoxResult.Cancel)!=MessageBoxResult.OK)return;
        if(turn!=d.Steering){host.Info("Ход работы изменился. Проверьте сообщение.");return;}
        var error=d.EditInputs(steer?"steer":"enqueue",text:text,images:images,confirmed:true);
        if(error!=""){host.Info(error);return;}
        d.Draft="";d.SetImages([]);editor.SetMode("edit");host.Flush();FocusInput();
    }

    void UpdateFollowUps()
    {
        duringRun.Visibility=d.Busy&&!d.Waiting&&d.PendingSurvey==null&&d.ActiveSurvey==null?Visibility.Visible:Visibility.Collapsed;
        correct.IsEnabled=d.Steering?.Task.IsCompletedSuccessfully!=true;
        correct.Content=correct.IsEnabled?"Скорректировать":"Отправка…";
        correct.ToolTip=d.NativeSteering?"Передать уточнение в текущую задачу":PageState.ContinueWarning;
        draft.ToolTip=d.Busy?"Enter — в очередь, Shift+Enter — новая строка":"Enter — отправить, Shift+Enter — новая строка";
        pendingRows.Children.Clear();
        if(d.FollowUps is not {Length:>0} list)return;
        var head=new DockPanel{Margin=new Thickness(3,0,0,3)};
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
            var row=new DockPanel{Margin=new Thickness(3,0,0,2)};
            void Command(string label,string name,string action,bool enabled=true)
            {
                var button=Btn(label,()=>{
                    var error=d.EditInputs(action,item.Id);
                    if(error!="")host.Info(error);else host.Flush();
                },"",name);
                button.IsEnabled=enabled;button.Padding=new Thickness(4,1,4,1);button.Width=26;button.Height=25;
                row.Place(button,System.Windows.Controls.Dock.Right);
            }
            Command("×","Убрать из очереди","remove");Command("↓","Ниже","down",i+1<list.Length);Command("↑","Выше","up",i>0);
            var title=Text((i+1)+". "+(item.Images.Length>0?"["+item.Images.Length+" изобр.] ":"")+item.Text.ReplaceLineEndings(" "),12.5,"Ink");
            title.VerticalAlignment=VerticalAlignment.Center;title.TextWrapping=TextWrapping.NoWrap;title.TextTrimming=TextTrimming.CharacterEllipsis;
            title.ToolTip=item.Text.Short(800);row.Children.Add(title);pendingRows.Children.Add(row);
        }
    }
}
