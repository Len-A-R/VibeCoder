using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using VibeCoder.Runtime;

namespace VibeCoder.Client;

public sealed partial class WorkspaceView
{
    readonly List<(string Title,Control Target)> turns=[];
    void JumpMenu()
    {
        var items=new StackPanel{Spacing=3};
        int number=0;
        foreach(var (title,target) in turns)
        {
            var jump=ToolButton(Single($"{++number}.  {title}",14,Ink),title,()=>{
                host.CloseChooser();
                Dispatcher.UIThread.Post(()=>target.BringIntoView(),DispatcherPriority.Background);
            });
            jump.HorizontalAlignment=jump.HorizontalContentAlignment=HorizontalAlignment.Stretch;items.Children.Add(jump);
        }
        if(turns.Count==0)items.Children.Add(Text("В этом диалоге пока нет вопросов",13,Muted));
        host.Choose("Мои вопросы",items);
    }
    void MaterialsMenu(string chat,Material[] all)
    {
        var items=new StackPanel{Spacing=3};
        foreach(var file in all)
        {
            var open=ToolButton(Row(Glyph(1,Accent),Single(file.Name)),file.Name,()=>{
                host.CloseChooser();OpenMaterial(chat,all,Array.IndexOf(all,file));
            });
            open.HorizontalAlignment=open.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            items.Children.Add(open);
        }
        if(all.Length==0)items.Children.Add(Text("Пока нет вложений или макетов",13,Muted));
        host.Choose("Материалы чата",items);
    }
    Material[] galleryItems=[];
    Control ChatHeading(Conversation? chat)
    {
        var mark=Row(Logo(agent.ToLowerInvariant(),22),Text(agent,16,Ink,true));mark.Spacing=7;
        var mode=Box(Single(direct?"API":"CLI",12,Muted,true),Raised,6,6);
        var actions=Row(ToolButton(Glyph(19),"Материалы чата",()=>MaterialsMenu(selected,galleryItems)),
            ToolButton(Glyph(8),"Мои вопросы",JumpMenu));
        actions.Spacing=2;actions.IsVisible=chat!=null;
        if(chat!=null)
        {
            var details=ToolButton(Single(chat.Model==""?"Авто":chat.Model,12,Accent),"Параметры диалога",()=>{
                var options=Stack(Text(chat.Model==""?"Модель по умолчанию":chat.Model,15,Ink,true),
                    Text(direct?"Прямой API":chat.Edit?"Правки с подтверждением":"Только чтение",13,Muted));
                if(state?.Observer==false)options.Children.Add(Click("Новый диалог с "+agent,()=>{host.CloseChooser();host.StartAgent(agent);}));
                host.Choose("Параметры диалога",options);
            });
            details.HorizontalContentAlignment=HorizontalAlignment.Left;
            return Columns("Auto,Auto,*,Auto",mark,mode,details,actions);
        }
        return Columns("Auto,Auto,*,Auto",mark,mode,new Border(),actions);
    }
    Control ChatEntry(Message m,string chat,int view,Material[] files)
    {
        bool me=m.Role=="Вы";
        var caption=Single(m.Role+"    ·    "+m.At.ToLocalTime().ToString("HH:mm"),12,m.Role=="Система"?Red:Muted,true);
        var entry=Stack();entry.Spacing=6;
        if(m.Role is "Команда" or "Файлы")
        {
            return new Expander{Header=Single(m.Role+"  ·  "+m.Text.Split('\n')[0].Short(74),12,Muted),
                Content=Code(m.Text,Muted),HorizontalAlignment=HorizontalAlignment.Stretch};
        }
        entry.Children.Add(m.Role==agent?Row(Logo(agent.ToLowerInvariant(),18),caption):caption);
        var body=new Border{Child=Formatted(m.Text)};entry.Children.Add(body);
        if(m.Files is {Length:>0} available)AddMaterials(entry,chat,available,files,view);
        if(m.Text!="")
        {
            var actions=new WrapPanel();
            void Action(string title,Action click)
            {
                var button=ToolButton(Single(title,12,Muted),title,click);
                button.Padding=new Thickness(5,3);button.MinHeight=27;actions.Children.Add(button);
            }
            Action("Копировать",()=>_=Run(async ()=>{
                if(TopLevel.GetTopLevel(this)?.Clipboard is {} clipboard){await clipboard.SetTextAsync(m.Text);Notice("Скопировано");}
            }));
            if(state?.Observer==false)
            {
                Action("В заметку",()=>host.NoteFrom(m.Text.Split('\n')[0].Short(64),m.Text));
                Action("Передать",()=>{
                    var menu=Stack();
                    foreach(var name in Protocol.Agents)
                        menu.Children.Add(ToolButton(Row(Logo(name.ToLowerInvariant(),20),Text(name)),name,
                            ()=>{host.CloseChooser();host.DraftFor(name,m.Text);}));
                    host.Choose("Передать агенту",menu);
                });
            }
            bool raw=false;
            Action("Исходник",()=>{raw=!raw;body.Child=raw?Code(m.Text,Ink):Formatted(m.Text);});
            entry.Children.Add(actions);
        }
        var bubble=Box(entry,me?Tint:Brushes.Transparent,me?12:3,11);
        bubble.Margin=new Thickness(me?(compact?12:28):0,0,me?0:6,0);
        if(me)turns.Add((m.Text.ReplaceLineEndings(" ").Short(112),bubble));
        return bubble;
    }
    static Control Formatting(TextBox text)
    {
        var bar=new WrapPanel();
        void Insert(string label,string hint,string left,string right="")
        {
            var button=ToolButton(Text(label,13,Ink,true),hint,()=>{
                int start=Math.Min(text.SelectionStart,text.SelectionEnd);
                string selection=text.SelectedText??"";
                text.SelectedText=left+selection+right;
                text.Focus();text.SelectionStart=start+left.Length;text.SelectionEnd=start+left.Length+selection.Length;
            });
            button.Padding=new Thickness(9,4);button.MinHeight=30;bar.Children.Add(button);
        }
        Insert("H","Заголовок","## ");Insert("B","Жирный","**","**");Insert("I","Курсив","*","*");
        Insert("S","Зачёркнутый","~~","~~");Insert("•","Список","- ");Insert("1.","Нумерация","1. ");
        Insert("☑","Задача","- [ ] ");Insert(">","Цитата","> ");Insert("</>","Код","~~~\n","\n~~~");
        Insert("↗","Ссылка","[","](https://)");
        return bar;
    }
}
