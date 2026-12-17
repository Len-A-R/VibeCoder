using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using VibeCoder.Runtime;

namespace VibeCoder.Client;

public sealed partial class WorkspaceView
{
    static Button MenuChoice(string label,Action choose,bool destructive=false)
    {
        var b=ToolButton(Text(label,14,destructive?Red:Ink),label,choose);
        b.HorizontalAlignment=HorizontalAlignment.Stretch;b.HorizontalContentAlignment=HorizontalAlignment.Left;
        b.MinHeight=40;return b;
    }
    void FolderMenu(FolderInfo folder)
    {
        var items=Stack(MenuChoice("Открыть группу",()=>{CloseChooser();FocusFolder(folder.Id);}),
            MenuChoice("Новый диалог",()=>{CloseChooser();NewTab(false,0,true,groupId:folder.Id);}),
            MenuChoice("Карта группы…",()=>{CloseChooser();StartBoard(new(folder.Title,folder.Id,[]));}),
            MenuChoice("Изменить группу…",()=>EditGroup(folder)),
            MenuChoice("Удалить группу…",()=>Choose("Удалить группу?",Stack(
                Text("Диалоги из группы «"+folder.Title+"» останутся в разделе «Без группы».",14,Muted),
                Click("Удалить группу",()=>_=Run(()=>ChangeChat(new("dissolve",Group:folder.Id))),true))),true));
        if(state?.Library?.Links!=null)
        {
            items.Children.Insert(2,MenuChoice("Прикрепить заметку…",()=>_=Run(()=>PickLink(folder,Kind.Note))));
            items.Children.Insert(3,MenuChoice("Прикрепить задачу Jira…",()=>_=Run(()=>PickLink(folder,Kind.Issue))));
        }
        foreach(var board in (state?.Boards??[]).Where(b=>b.Group==folder.Id).Reverse())
            items.Children.Insert(1,MenuChoice("Открыть карту · "+board.Title,()=>{CloseChooser();OpenDocument(Maps,board.Id);}));
        items.Spacing=2;Choose(folder.Title,items);
    }

    async Task PickLink(FolderInfo folder,Kind kind)
    {
        if(state?.Library?.Links is not {} links||state.Observer)return;
        var target=service;
        bool notes=kind==Kind.Note;
        var search=Field(notes?"Название заметки":"Ключ или название задачи");
        var rows=Stack();
        var info=Text(notes?"":state.Jira?"Загрузка задач…":"Подключите Jira в настройках.",13,Muted);
        Choose(notes?"Прикрепить заметку":"Прикрепить задачу Jira",Stack(Single(folder.Title,13,Accent,true),search,info,rows));
        var owner=chooser.Child;
        var options=new List<(string Id,string Title)>();
        if(notes)options.AddRange(state.Notes.Select(n=>(n.Id,n.Title)));
        else
        {
            if(!state.Jira)return;
            Reply? result;
            try{result=await Call(new("jira"));}
            catch(Exception ex){info.Text=ex.Message;return;}
            if(owner!=chooser.Child||target!=service)return;
            if(result?.Issues==null){info.Text="Не удалось загрузить задачи Jira.";return;}
            options.AddRange(result.Issues.Select(i=>(i.Id,i.Key+" · "+i.Title)));
        }
        var existing=links.Where(l=>l.Group==folder.Id).Select(l=>l.Id).ToHashSet();
        void Draw()
        {
            rows.Children.Clear();
            foreach(var entry in options.Where(x=>x.Id!=""&&!existing.Contains(x.Id)&&
                x.Title.Contains(search.Text?.Trim()??"",StringComparison.OrdinalIgnoreCase)))
                rows.Children.Add(MenuChoice(entry.Title,()=>{
                    if(target==service)_=Run(()=>ChangeChat(new("attach",Group:folder.Id),entry.Id,error:info));
                }));
            info.Text=rows.Children.Count!=0?"":search.Text?.Trim()!=""?"Совпадений нет":notes?"Нет других заметок.":"Нет других задач.";
        }
        search.TextChanged+=(_,_)=>Draw();Draw();
    }

    void ConfirmPurge(RemovedChat[] items,bool single=false)
    {
        if(items.Length==0||state is not {Observer:false,Library.Links:not null})return;
        var target=service;
        var error=Text("",12,Red);
        var remove=Click("Удалить навсегда",()=>{});
        remove.Foreground=Red;
        remove.Click+=(_,_)=>_=Run(async ()=>{
            if(target!=service||!remove.IsEnabled)return;
            remove.IsEnabled=false;
            try{await ChangeChat(new("purge",Ids:items.Select(x=>x.Id).ToArray()),error:error);}
            finally{remove.IsEnabled=true;}
        });
        Choose(single?"Удалить диалог?":"Очистить корзину?",Stack(
            Text(single?items[0].Title:$"Проект «{state.Project}». Диалогов в корзине: {items.Length}.",15,Ink,true),
            Text("Диалоги и боковые чаты исчезнут из VibeCoder без возможности восстановления. Оригиналы у агентов сохранятся.",14,Muted),
            error,remove,Click("Отмена",CloseChooser)));
    }
    void EditGroup(FolderInfo? folder=null,string move="")
    {
        var title=Field("Название группы",folder?.Title??"");
        title.MaxLength=80;
        var ticket=Field("Ключ задачи или эпика Jira",folder?.Ticket??"");
        var selectedIcon=folder?.Icon??ChatEdit.Icons[0];
        var selectedColor=folder?.Color??Accents[0];
        var symbols=new WrapPanel();
        var palette=new WrapPanel();
        void Paint()
        {
            symbols.Children.Clear();palette.Children.Clear();
            string[] names=["Папка","Список","Задача","Код","Файл","Звезда"];
            for(int i=0;i<ChatEdit.Icons.Length;i++)
            {
                string icon=ChatEdit.Icons[i];
                var pick=ToolButton(FolderGlyph(new("","","",selectedColor,icon)),names[i],()=>{selectedIcon=icon;Paint();},icon==selectedIcon);
                pick.Margin=new Thickness(2);symbols.Children.Add(pick);
            }
            foreach(string color in Accents)
            {
                var dot=new Border{Background=Color(color),Width=23,Height=23,CornerRadius=new CornerRadius(12)};
                if(color==selectedColor)
                {
                    var check=Glyph(20,Brushes.White,13);
                    check.HorizontalAlignment=HorizontalAlignment.Center;check.VerticalAlignment=VerticalAlignment.Center;
                    dot.Child=check;
                }
                var pick=ToolButton(dot,color,()=>{selectedColor=color;Paint();});
                pick.Padding=new Thickness(5);pick.Margin=new Thickness(1);palette.Children.Add(pick);
            }
        }
        Paint();
        var feedback=Text("",12,Red);
        var save=Click(folder==null?"Создать":"Сохранить",()=>{},true);
        save.Click+=(_,_)=>_=Run(async ()=>{
            if(string.IsNullOrWhiteSpace(title.Text)){feedback.Text="Введите название группы.";return;}
            save.IsEnabled=false;
            try
            {
                await ChangeChat(new(folder==null?"create":"edit",Group:folder?.Id??"",Name:title.Text.Trim(),
                    Ticket:ticket.Text??"",Color:selectedColor,Icon:selectedIcon),after:id=>{
                        if(move!="")_=Run(()=>ChangeChat(new("move",Group:id),move));
                    },error:feedback);
            }
            finally{save.IsEnabled=true;}
        });
        Choose(folder==null?"Новая группа":"Изменить группу",Stack(title,ticket,Text("Значок",12,Muted,true),symbols,
            Text("Цвет",12,Muted,true),palette,feedback,save));
    }

    void PickFolder(string title,string current,Action<string> pick,string move="")
    {
        var options=new StackPanel{Spacing=3};
        foreach(var folder in (state?.Library?.Groups??[]).Cast<FolderInfo?>().Append(null))
        {
            var id=folder?.Id??ChatEdit.Loose;
            string name=folder?.Title??"Без группы";
            var b=ToolButton(Columns("Auto,*",FolderGlyph(folder),Single(name,14,Ink,true)),name,()=>{
                CloseChooser();pick(id);
            },id==current||current==""&&folder==null);
            b.HorizontalAlignment=b.HorizontalContentAlignment=HorizontalAlignment.Stretch;b.MinHeight=42;
            options.Children.Add(b);
        }
        if(move!="")options.Children.Add(MenuChoice("Создать группу…",()=>EditGroup(move:move)));
        Choose(title,options);
    }
    void ChatMenu(string id)
    {
        var chat=state?.Chats.FirstOrDefault(x=>x.Id==id);
        if(chat?.Info is not {Side:false} info||state?.Observer!=false)return;
        var menu=new StackPanel{Spacing=1};
        void Action(string name,Action action,bool danger=false)=>menu.Children.Add(MenuChoice(name,action,danger));
        void Send(ChatEdit edit)=>_=Run(()=>ChangeChat(edit,id));
        void Input(string name,string hint,string value,string verb)
        {
            var text=Field(hint,value);
            var error=Text("",12,Red);
            Choose(name,Stack(text,error,Click("Сохранить",()=>_=Run(()=>ChangeChat(new(verb,Name:text.Text??"",
                Ticket:verb=="ticket"?text.Text??"":""),id,error:error)),true)));
        }
        if(info.Section==ChatSection.Archive)Action("Восстановить",()=>Send(new("restore")));
        Action("Открыть",()=>{CloseChooser();OpenDocument(0,id);});
        if(wide)Action("Открыть в новом контейнере",()=>{
            CloseChooser();
            var existing=pages.OfType<WorkspaceView>().FirstOrDefault(w=>w.tab==0&&w.selected==id);
            if(existing==null)NewTab(true,0,true,document:id);
            else
            {
                if(primary==existing)Activate(this);
                Activate(existing,true);
            }
        });
        Action("Переименовать…",()=>Input("Переименовать","Название диалога",chat.Title,"rename"));
        Action(info.Pinned?"Открепить":"Закрепить",()=>Send(new("pin",Enabled:!info.Pinned)));
        bool star=info.Favorite||stars.Contains(id);
        Action(star?"Убрать из избранного":"В избранное",()=>Send(new("favorite",Enabled:!star)));
        Action("Переместить в группу…",()=>PickFolder("Переместить в группу",info.Group,
            target=>Send(new("move",Group:target)),id));
        Action(info.Ticket==""?"Привязать задачу Jira…":"Задача Jira · "+info.Ticket,()=>Input("Задача Jira",
            "Введите ключ или очистите поле",info.Ticket,"ticket"));
        if(info.Section==ChatSection.Dialogs)Action("Архивировать",()=>Send(new("archive")));
        Action("Удалить диалог",()=>Send(new("trash")),true);
        Choose(chat.Title,menu);
    }

    string? draggedChat;
    void AddChatGestures(Control row,Button open,string id)
    {
        row.ContextRequested+=(_,e)=>{e.Handled=true;ChatMenu(id);};
        row.KeyDown+=(_,e)=>{
            if(e.Key!=Key.Delete||e.KeyModifiers!=KeyModifiers.None)return;
            e.Handled=true;_=Run(()=>ChangeChat(new("trash"),id));
        };
        if(device||section!=0||ChatViewState.Focus!=""||ChatViewState.Section!=ChatSection.Dialogs)return;
        Point? start=null;
        open.AddHandler(InputElement.PointerPressedEvent,(_,e)=>{
            if(e.Pointer.Type==PointerType.Mouse&&e.GetCurrentPoint(open).Properties.IsLeftButtonPressed)start=e.GetPosition(open);
        },RoutingStrategies.Tunnel);
        open.AddHandler(InputElement.PointerReleasedEvent,(_,_)=>start=null,RoutingStrategies.Tunnel);
        open.AddHandler(InputElement.PointerMovedEvent,(_,e)=>{
            if(start is not {} point||!e.GetCurrentPoint(open).Properties.IsLeftButtonPressed||
               ((Vector)(e.GetPosition(open)-point)).Length<7)return;
            start=null;e.Handled=true;
            _=Run(async ()=>{
                draggedChat=id;
                try
                {
                    var data=new DataTransfer();
                    data.Add(DataTransferItem.CreateText("VibeCoder"));
                    await DragDrop.DoDragDropAsync(e,data,DragDropEffects.Move);
                }
                finally{draggedChat=null;}
            });
        },RoutingStrategies.Tunnel);
    }
    void EnableFolderDrop(Grid row,string group)
    {
        DragDrop.SetAllowDrop(row,true);
        DragDrop.AddDragOverHandler(row,(_,e)=>{
            row.Background=draggedChat==null?Brushes.Transparent:Tint;
            e.DragEffects=draggedChat==null?DragDropEffects.None:DragDropEffects.Move;e.Handled=true;
        });
        DragDrop.AddDragLeaveHandler(row,(_,_)=>row.Background=Brushes.Transparent);
        DragDrop.AddDropHandler(row,(_,e)=>{
            row.Background=Brushes.Transparent;
            if(draggedChat is not {} id)return;
            e.Handled=true;e.DragEffects=DragDropEffects.Move;
            _=Run(()=>ChangeChat(new("move",Group:group),id));
        });
    }
}
