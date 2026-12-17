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
            MenuChoice("Изменить группу…",()=>EditGroup(folder)),
            MenuChoice("Удалить группу…",()=>Choose("Удалить группу?",Stack(
                Text("Диалоги из группы «"+folder.Title+"» останутся в разделе «Без группы».",14,Muted),
                Click("Удалить группу",()=>_=Run(()=>ChangeChat(new("dissolve",Group:folder.Id))),true))),true));
        items.Spacing=2;Choose(folder.Title,items);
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
