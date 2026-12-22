using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using VibeCoder.Runtime;

namespace VibeCoder.Client;

public sealed partial class WorkspaceView
{
    StackPanel? inputPanel;
    InputList? displayedInputs;
    bool inputsBusy;

    async Task EditInput(string action,string item="",bool confirmed=false)
    {
        var chat=state?.Chats.FirstOrDefault(c=>c.Id==selected);
        if(chat==null||message==null||service==null||sending||displayedInputs==null)return;
        bool submitText=action is "enqueue" or "steer";
        var key=(service,chat.Id);
        var files=attachments.GetValueOrDefault(key);
        var images=submitText?files?.ToArray():null;
        var text=submitText?message.Text??"":"";
        if(submitText&&string.IsNullOrWhiteSpace(text)&&images is not {Length:>0}){message.Focus();return;}
        if(action is "steer" or "steer-queued"&&(chat.Direct||chat.Agent!="Codex")&&!confirmed)
        {
            host.Choose("Скорректировать задачу?",Stack(Text(InputList.ContinueWarning,14,Muted),
                Click("Остановить и продолжить",()=>{
                    host.CloseChooser();
                    if(!disposed&&selected==chat.Id&&key.Item1==service)_=Run(()=>EditInput(action,item,confirmed:true));
                },true),Click("Отмена",host.CloseChooser)));
            return;
        }
        var editor=message;
        sending=true;
        try
        {
            var reply=await Call(new("input",Id:chat.Id,Text:text,Images:images,Accept:confirmed,Input:new(action,item)));
            if(reply==null||editor!=message||selected!=chat.Id)return;
            if(submitText)
            {
                if(editor.Text==text)editor.Text="";
                if(images is {Length:>0}&&files!=null)
                {
                    foreach(var image in images)files.Remove(image);
                    Chat();return;
                }
            }
            if(reply.Inputs!=null)ShowInputs(chat,reply.Inputs);
            await Refresh();
        }
        finally{sending=false;}
    }

    void ShowInputs(Conversation chat,InputList? inputs)
    {
        if(inputPanel==null||state?.Observer==true)return;
        if(inputs==null){displayedInputs=null;inputPanel.IsVisible=false;return;}
        if(displayedInputs is {} old&&inputsBusy==chat.Busy&&old.Sending==inputs.Sending&&old.Items.SequenceEqual(inputs.Items))return;
        displayedInputs=inputs;inputsBusy=chat.Busy;
        var panel=inputPanel;
        panel.Children.Clear();panel.IsVisible=inputs.Items.Length!=0;
        if(inputs.Items.Length>0)
        {
            var title=Single("Очередь · "+inputs.Items.Length,12,Muted,true);
            if(chat.Busy)panel.Children.Add(title);
            else panel.Children.Add(Columns("*,Auto",title,Mini("Запустить",()=>_=Run(()=>EditInput("resume")))));
            var list=new StackPanel{Spacing=2};
            for(int i=0;i<inputs.Items.Length;i++)
            {
                var input=inputs.Items[i];
                var caption=(i+1)+". "+(input.Images>0?"["+input.Images+" изобр.] ":"")+input.Text.ReplaceLineEndings(" ");
                Button Command(string label,string name,string command,bool enabled=true)
                {
                    var b=ToolButton(Text(label,16,Muted),name,()=>_=Run(()=>EditInput(command,input.Id)));
                    b.IsEnabled=enabled;b.MinWidth=b.MinHeight=compact?33:27;b.Padding=new Thickness(4,1);
                    return b;
                }
                var tools=Row(Command("↑","Выше","up",i>0),Command("↓","Ниже","down",i+1<inputs.Items.Length),Command("×","Убрать","remove"));
                tools.Spacing=0;
                var label=Single(caption,13,Ink);
                ToolTip.SetTip(label,input.Text.Short(800));
                var row=Columns("*,Auto",label,tools);
                if(chat.Busy&&chat.Prompt==null)
                {
                    var correct=compact||phone?Command("↗","Скорректировать","steer-queued"):
                        Mini("Скорректировать",()=>_=Run(()=>EditInput("steer-queued",input.Id)));
                    correct.IsEnabled=!inputs.Sending;correct.IsVisible=compact||phone;
                    tools.Children.Insert(0,correct);
                    row.Background=Brushes.Transparent;
                    row.PointerEntered+=(_,_)=>correct.IsVisible=true;
                    row.PointerExited+=(_,_)=>correct.IsVisible=compact||phone;
                }
                list.Children.Add(row);
            }
            var scroll=Scroll(list);scroll.MaxHeight=compact?85:125;panel.Children.Add(scroll);
        }
    }
}
