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
            tokenIndicator=ToolButton(new Border(),"Расход токенов",()=>host.Choose("Расход токенов",Stack(Text(usageHint))));
            tokenIndicator.Padding=new Thickness(4);
            SetTokenUsage("");
            widthToggle=ToolButton(new Border(),"Ширина чата",ToggleReadingWidth);
            widthToggle.Padding=new Thickness(5);
            actions.Children.Insert(0,widthToggle);
            return Columns("Auto,Auto,*,Auto,Auto",mark,mode,details,tokenIndicator,actions);
        }
        return Columns("Auto,Auto,*,Auto",mark,mode,new Border(),actions);
    }
    readonly HashSet<(string Chat,DateTime At,string Role)> expandedSteps=[];
    readonly HashSet<(string Chat,DateTime At,int Index)> expandedTools=[];
    void RenderChatEntries(StackPanel panel,Message[] entries,string id,int view,Material[] files,string live="")
    {
        entries=entries.SelectMany(m=>m.Progress is {Length:>0} progress?
            new[]{new Message("Ход работы",progress,m.At),m}.Where(e=>e.Text!=""||e.Files?.Length>0):[m]).ToArray();
        Expander? leading=null;
        bool afterMessage=false;
        for(int i=0;i<entries.Length;i++)
        {
            var first=entries[i];
            if(first.Role is not ("Команда" or "Файлы" or "Ход работы"))
            {
                panel.Children.Add(ChatEntry(first,id,view,files));
                afterMessage=first.Role==agent&&leading==null;
                if(first.Role==agent&&leading!=null)
                {
                    panel.Children.Remove(leading);panel.Children.Add(leading);
                }
                leading=null;
                continue;
            }
            int from=i;
            while(i+1<entries.Length&&entries[i+1].Role is "Команда" or "Файлы" or "Ход работы")i++;
            int to=i;
            var key=(id,first.At,first.Role);
            string time=first.At.ToLocalTime().ToString("HH:mm");
            string last=entries[to].At.ToLocalTime().ToString("HH:mm");
            if(last!=time)time+="–"+last;
            var steps=new StackPanel{Spacing=8};
            var heading=entries[from..(to+1)].Any(m=>m.Role=="Ход работы")?"Ход работы":$"Действия агента  ·  {to-from+1}";
            var changes=new Expander{Header=Single(heading+"     "+time,12,Muted,true),
                Content=steps,HorizontalAlignment=HorizontalAlignment.Stretch,HorizontalContentAlignment=HorizontalAlignment.Stretch};
            changes.Expanding+=(_,_)=>{
                expandedSteps.Add(key);
                if(steps.Children.Count==0)
                    for(int n=from;n<=to;n++)
                    {
                        var message=entries[n];
                        if(message.Role=="Ход работы"&&from==to){steps.Children.Add(ChatEntry(message,id,view,files));continue;}
                        var toolKey=(id,message.At,n);
                        string title=message.At.ToLocalTime().ToString("HH:mm")+"   "+message.Role+"   "+ChatText.ActionTitle(message.Text);
                        if(message.Files is {Length:>0} pictures)title=$"Изображения · {pictures.Length}    "+title;
                        var item=new Expander{Header=Single(title,12,Ink),HorizontalAlignment=HorizontalAlignment.Stretch,
                            HorizontalContentAlignment=HorizontalAlignment.Stretch};
                        if(message.Role is "Команда" or "Файлы")
                        {
                            var menu=item.ContextMenu=new ContextMenu();
                            Avalonia.Input.Gestures.SetIsHoldingEnabled(item,true);
                            item.Holding+=(_,e)=>{
                                if(e.HoldingState!=Avalonia.Input.HoldingState.Started)return;
                                e.Handled=true;
                                if(!menu.IsOpen)menu.Open(item);
                            };
                            AddExplanation(menu,message);
                            LinkItem(menu,"Копировать",()=>CopyLink(message.Text));
                        }
                        item.Expanding+=(_,_)=>{
                            expandedTools.Add(toolKey);
                            item.Content??=ChatEntry(message,id,view,files);
                        };
                        item.Collapsing+=(_,_)=>expandedTools.Remove(toolKey);
                        item.IsExpanded=expandedTools.Contains(toolKey);
                        steps.Children.Add(item);
                    }
            };
            changes.Collapsing+=(_,_)=>expandedSteps.Remove(key);
            changes.IsExpanded=expandedSteps.Contains(key);
            panel.Children.Add(changes);
            leading=afterMessage?null:changes;
            afterMessage=false;
        }
        if(live!="")
        {
            panel.Children.Add(Formatted(ChatText.Clean(live),ShowReference));
            if(leading!=null){panel.Children.Remove(leading);panel.Children.Add(leading);}
        }
    }

    Control ChatEntry(Message m,string chat,int view,Material[] files)
    {
        bool me=m.Role=="Вы";
        var caption=Single(m.Role+"    ·    "+m.At.ToLocalTime().ToString("HH:mm"),12,m.Role=="Система"?Red:Muted,true);
        var entry=Stack();entry.Spacing=6;
        bool operation=m.Role is "Команда" or "Файлы";
        var heading=m.Role==agent?(Control)Row(Logo(agent.ToLowerInvariant(),18),caption):caption;
        var tools=Row();tools.Spacing=2;
        entry.Children.Add(Columns("*,Auto",heading,tools));
        var remaining=m.Files?.ToList();
        Control Preview(Material file)
        {
            remaining?.Remove(file);
            return MaterialButton(chat,file,files,view,true);
        }
        var body=new Border{Child=operation?Code(m.Text,Muted):Formatted(m.Text,ShowReference,
            pictures:m.Role==agent?m.Files:null,preview:Preview)};
        entry.Children.Add(body);
        if(remaining is {Count:>0})AddMaterials(entry,chat,remaining.ToArray(),files,view);
        var bubble=Box(entry,me?Tint:Brushes.Transparent,me?12:3,11);
        if(m.Text!="")
        {
            var menu=new ContextMenu();
            bubble.ContextMenu=menu;
            if(operation)AddExplanation(menu,m);
            void Action(string title,Action run)=>LinkItem(menu,title,()=>{run();return Task.CompletedTask;});
            LinkItem(menu,"Копировать",()=>CopyLink(m.Text));
            if(m.Role==agent&&!m.Commentary)
            {
                var button=ToolButton(Row(Glyph(2,Accent,14),Single("Карта",12,Accent,true)),"Карта ответа",
                    ()=>_=Run(()=>OpenAnswerMap(chat,m)));
                button.Padding=new Thickness(5,3);button.MinHeight=27;
                tools.Children.Add(button);
                mapBodies[(m.At,m.Text)]=body;
            }
            if(state?.Observer==false)
            {
                Action("В заметку",()=>host.NoteFrom(m.Text.Split('\n')[0].Short(64),m.Text));
                var forward=new MenuItem{Header="Передать"};menu.Items.Add(forward);
                foreach(var name in Protocol.Agents)
                    LinkItem(forward,name,()=>{host.DraftFor(name,m.Text);return Task.CompletedTask;});
            }
            if(!operation)
            {
                var formatted=body.Child;
                var source=new MenuItem{Header="Исходник"};
                source.Click+=(_,_)=>{
                    bool show=body.Child==formatted;
                    body.Child=show?Code(m.Text,Ink):formatted;
                    source.Header=show?"Просмотр":"Исходник";
                };
                menu.Items.Add(source);
            }
            Button more=null!;
            more=ToolButton(Text("⋯",18,Muted),"Меню сообщения",()=>menu.Open(more));
            more.MinHeight=27;more.Padding=new Thickness(6,0);
            tools.Children.Add(more);
        }
        bubble.Margin=new Thickness(me?(compact?12:28):0,0,me?0:6,0);
        if(me)turns.Add((m.Text.ReplaceLineEndings(" ").Short(112),bubble));
        return bubble;
    }
    static Control Formatting(TextBox text,bool singleRow=false)
    {
        Panel bar=singleRow?new StackPanel{Orientation=Orientation.Horizontal}:new WrapPanel();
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
        return singleRow?Strip(bar):bar;
    }
}
