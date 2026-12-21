using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
using VibeCoder.Runtime;

namespace VibeCoder.Client;

public sealed partial class WorkspaceView
{
    bool HasPresentationControl=>service is RemoteWorkspace&&state is {Observer:false};
    void OpenPresentationRemote()
    {
        if(!HasPresentationControl||service is not RemoteWorkspace connection)return;
        var projectName=state!.Project;
        var cancel=new CancellationTokenSource();
        var poll=new DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};
        var body=Stack(Text(projectName,13,Muted));
        var error=Text("",13,Warn);
        Button retry=null!;
        var area=new Border();
        PitchStatus? current=null;
        Action<PitchStatus>? update=null;
        int revision=0;
        bool pending=false,polling=false;
        async Task Send(string operation,int step=0)
        {
            bool query=operation=="status";
            if(cancel.IsCancellationRequested||pending||query&&polling)return;
            if(disposed||service!=connection||!HasPresentationControl){poll.Stop();CloseChooser();return;}
            if(query)polling=true;
            else{pending=true;area.IsEnabled=false;}
            int generation=++revision;
            try
            {
                var response=await connection.Call(new("presentation",Pitch:new(operation,current?.Session??Guid.Empty,step)),cancel.Token);
                if(cancel.IsCancellationRequested||generation!=revision||disposed||connection!=service)return;
                if(response.Error!="")throw new IOException(response.Error);
                if(operation=="finish"){CloseChooser();return;}
                if(response.Pitch is not {} status)throw new IOException("Обновите VibeCoder на компьютере.");
                if(current==null)
                {
                    if(status.Titles==null||status.Titles.Length!=status.Count)throw new IOException("Нет списка шагов.");
                    area.Child=RemoteControls(status,(action,index)=>_=Send(action,index),out update);
                }
                current=status;update?.Invoke(status);retry.IsVisible=error.IsVisible=false;
                if(!poll.IsEnabled)poll.Start();
            }
            catch(Exception ex)
            {
                if(cancel.IsCancellationRequested||generation!=revision||disposed||service!=connection)return;
                poll.Stop();area.Child=null;current=null;update=null;
                error.Text=ex.Message.Short(240);error.IsVisible=retry.IsVisible=true;
            }
            finally
            {
                if(query)polling=false;
                else{pending=false;area.IsEnabled=true;}
            }
        }
        retry=Click("Найти показ",()=>_=Send("status"));
        body.Children.Add(error);body.Children.Add(area);body.Children.Add(retry);
        retry.IsVisible=false;error.Text="Подключение к показу…";
        poll.Tick+=(_,_)=>_=Send("status");
        body.DetachedFromVisualTree+=(_,_)=>{poll.Stop();cancel.Cancel();cancel.Dispose();};
        Choose("Пульт презентации",body);
        _=Send("status");
    }

    static StackPanel RemoteControls(PitchStatus initial,Action<string,int> send,out Action<PitchStatus> update)
    {
        var current=initial;
        var count=Text("",14,Accent,true);
        var label=Text("",21,Ink,true);
        var progress=new ProgressBar{Minimum=0,Maximum=initial.Count,Height=4,Foreground=Accent};
        var picker=Select(initial.Titles!.Select((s,i)=>$"{i+1:00}   {s.Short(42)}"),initial.Step);
        var previous=Click("◀  Назад",()=>send("previous",0));
        var next=Click("Далее  ▶",()=>send("next",0),true);
        var pause=Click("Пауза",()=>send(current.Paused?"resume":"pause",0));
        var jump=Click("Перейти",()=>{if(picker.SelectedIndex>=0)send("go",picker.SelectedIndex);});
        var confirm=new Border();
        var finish=Click("Завершить показ",()=>confirm.IsVisible=true);
        var yes=Click("Завершить",()=>send("finish",0));yes.Foreground=Red;
        var no=Click("Отмена",()=>confirm.IsVisible=false);
        confirm.Child=Stack(Text("Завершить показ на компьютере?",14,Ink,true),Columns("*,*",no,yes));
        confirm.IsVisible=false;
        foreach(var b in new[]{previous,next,pause,jump,finish,no,yes})
        {
            b.HorizontalAlignment=HorizontalAlignment.Stretch;b.MinHeight=44;
        }
        previous.MinHeight=next.MinHeight=64;
        void Sync(PitchStatus state)
        {
            if(picker.SelectedIndex==current.Step&&!picker.IsDropDownOpen)picker.SelectedIndex=state.Step;
            current=state;
            count.Text=$"Шаг {state.Step+1} из {state.Count}"+(state.Paused?"  ·  Пауза":"");
            label.Text=initial.Titles![state.Step];progress.Value=state.Step+1;
            previous.IsEnabled=state.Step>0;next.IsEnabled=state.Step+1<state.Count;
            pause.Content=state.Paused?"Продолжить":"Пауза";
        }
        update=Sync;Sync(initial);
        return Stack(count,label,progress,Columns("*,*",previous,next),pause,Text("К шагу",13,Muted),
            picker,jump,finish,confirm);
    }
}
