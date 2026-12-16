using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using VibeCoder.Runtime;

namespace VibeCoder.Droid;

[Service(Exported=false,ForegroundServiceType=ForegroundService.TypeRemoteMessaging)]
public sealed class NotificationService:Service
{
    const string Connection="device-session",Events="agent-events";
    static volatile NotificationService? active;
    NotificationManager Manager=>(NotificationManager)GetSystemService(NotificationServiceName)!;
    const string NotificationServiceName="notification";
    public override IBinder? OnBind(Intent? intent)=>null;
    public override StartCommandResult OnStartCommand(Intent? intent,StartCommandFlags flags,int startId)
    {
        Manager.CreateNotificationChannel(new NotificationChannel(Connection,"Связь с компьютером",NotificationImportance.Low));
        Manager.CreateNotificationChannel(new NotificationChannel(Events,"Ответы агентов",NotificationImportance.High));
        StartForeground(120,Build(Connection,"VibeCoder","Включены уведомления диалогов",null));
        active=this;
        return StartCommandResult.NotSticky;
    }
    Notification Build(string channel,string title,string text,string? chat)
    {
        var launch=new Intent(this,typeof(MainActivity));
        launch.AddFlags(ActivityFlags.SingleTop|ActivityFlags.ClearTop);
        if(chat!=null)launch.PutExtra("conversation",chat);
        var tap=PendingIntent.GetActivity(this,chat?.GetHashCode()??0,launch,PendingIntentFlags.Immutable|PendingIntentFlags.UpdateCurrent);
        return new Notification.Builder(this,channel)
            .SetSmallIcon(global::Android.Resource.Drawable.IcDialogInfo)
            .SetContentTitle(title).SetContentText(text).SetVisibility(NotificationVisibility.Private)
            .SetOngoing(chat==null).SetAutoCancel(chat!=null).SetContentIntent(tap).Build()!;
    }
    internal static void Alert(AgentEvent item)
    {
        if(active is not {} instance)return;
        instance.Manager.Notify(item.Chat,121,instance.Build(Events,"VibeCoder · "+item.Agent,
            item.Question?"Нужен ваш ответ":"Работа завершена",item.Chat));
    }
    public override void OnDestroy(){active=null;base.OnDestroy();}
}
