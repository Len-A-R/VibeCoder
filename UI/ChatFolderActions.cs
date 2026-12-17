using System.Windows.Input;
using AvalonDock.Layout;

namespace VibeCoder;

public partial class MainWindow
{
    void EditFolder(string project,ChatFolder? existing=null,PageState? move=null)
    {
        var dialog=Dialog(this,existing==null?"Новая группа диалогов":"Изменить группу",482,440);
        var form=new StackPanel{Margin=new Thickness(22,5,22,18)};
        var name=Box(existing?.Title??"");
        name.MaxLength=80;
        Field(form,"Название группы",name);
        var ticket=new ComboBox{IsEditable=true,IsTextSearchEnabled=false,Text=existing?.Ticket??"",
            ItemsSource=Pages.Where(x=>x.Kind==Kind.Issue&&x.Site==Pref.Jira&&SameFolder(x.Folder,project))
                .Select(x=>x.Ticket).Distinct().Order().ToArray()};
        Field(form,"Задача или эпик Jira · необязательно",ticket);
        var symbols=ChatEdit.Icons;
        var labels=new[]{"Папка","Проект","Задача","Код","Ошибка","Звезда"};
        var glyph=existing?.Glyph??symbols[0];
        var color=existing?.Color??ThemeAccent.Default;
        var icons=new WrapPanel();
        var palette=new WrapPanel();
        void PaintOptions()
        {
            icons.Children.Clear();palette.Children.Clear();
            for(int i=0;i<symbols.Length;i++)
            {
                string symbol=symbols[i];
                var pick=Btn(symbol,()=>{glyph=symbol;PaintOptions();},"",labels[i]);
                pick.FontFamily=ChatSymbols;pick.FontSize=17;pick.Width=38;pick.Height=32;pick.Padding=new Thickness(0);
                pick.Foreground=ThemeAccent.Create(ThemeAccent.Parse(color),Pref.Dark).Brand;
                if(symbol==glyph)pick.Background=Paint("Tint");
                icons.Children.Add(pick);
            }
            foreach(var (hex,title) in ThemeAccent.Presets)
            {
                var pick=Btn("",()=>{color=hex;PaintOptions();},"",title);
                pick.Width=36;pick.Height=32;pick.Padding=new Thickness(0);
                pick.Content=new Border{Background=new SolidColorBrush(ThemeAccent.Parse(hex)),Width=19,Height=19,
                    CornerRadius=new CornerRadius(10),Child=hex==color?new TextBlock{Text="✓",Foreground=Brushes.White,
                    HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,FontSize=12}:null};
                palette.Children.Add(pick);
            }
        }
        PaintOptions();Field(form,"Значок",icons);Field(form,"Цвет",palette);
        var feedback=Text("",12,"Error");feedback.MinHeight=20;form.Children.Add(feedback);
        var actions=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
        actions.Children.Add(new Button{Content="Отмена",IsCancel=true,Margin=new Thickness(0,0,8,0)});
        var save=Btn(existing==null?"Создать":"Сохранить",()=>{
            if(name.Text.Trim().Equals("Без группы",StringComparison.OrdinalIgnoreCase))
            {feedback.Text="Это название уже используется для диалогов без группы.";return;}
            if(string.IsNullOrWhiteSpace(name.Text)){feedback.Text="Введите название группы.";return;}
            if(Catalog.In(project).Any(x=>x!=existing&&x.Title.Equals(name.Text.Trim(),StringComparison.OrdinalIgnoreCase)))
            {feedback.Text="В проекте уже есть группа с таким названием.";return;}
            dialog.DialogResult=true;
        },"Solid");
        save.IsDefault=true;actions.Children.Add(save);form.Children.Add(actions);
        dialog.Content=new ScrollViewer{Content=form,Background=Paint("Paper"),VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        dialog.Loaded+=(_,_)=>{name.Focus();name.SelectAll();};
        if(dialog.ShowDialog()!=true)return;
        var group=existing??Catalog.Create(project,name.Text.Trim());
        group.Title=name.Text.Trim();group.Ticket=ticket.Text.Trim().ToUpperInvariant();group.Glyph=glyph;group.Color=color;
        if(move!=null)Catalog.Move(move,group.Id);
        if(existing==null&&SameFolder(project,Pref.Folder))EnterFolder(group.Id);
        else SaveCatalog();
    }

    internal bool SetChatSection(PageState chat,ChatSection target)
    {
        if(chat.Kind!=Kind.Chat||chat.MainChat!=null||!Pages.Contains(chat))return false;
        if(target!=ChatSection.Dialogs&&(chat.Busy||chat.Waiting||chat.SideChats.Any(x=>x.Busy||x.Waiting)||
            chat.SideTabs.Any(TerminalRunning)))
        {
            Info("Сначала завершите работу агента или терминала в диалоге.");return false;
        }
        if(target!=ChatSection.Dialogs)
        {
            foreach(var window in session.Windows)
                if(window.open.TryGetValue(chat.Id,out var tab))tab.Close();
            foreach(var tab in chat.SideTabs)EndSide(tab);
        }
        Catalog.SetSection(chat,target);
        if(target==ChatSection.Dialogs)Catalog.Move(chat,Catalog.GroupOf(chat));
        Flush();SaveCatalog();
        Info(target switch {ChatSection.Archive=>"Диалог в архиве",ChatSection.Trash=>"Диалог перемещён в корзину",_=>"Диалог восстановлен"});
        return true;
    }

    void OpenChatBeside(PageState chat)
    {
        Open(chat);
        if(!open.TryGetValue(chat.Id,out var doc)||doc.IsFloating||
           doc.Parent is not LayoutDocumentPane {Parent:LayoutDocumentPaneGroup group} source||source.Children.Count<2)return;
        var pane=new LayoutDocumentPane();
        group.Children.Insert(group.Children.IndexOf(source)+1,pane);
        pane.Children.Add(doc);
        doc.IsSelected=true;doc.IsActive=true;Dock.ActiveContent=doc.Content;
    }

    void ConfigureChatRow(Button row,PageState chat)
    {
        var section=Catalog.Section(chat);
        var menu=new ContextMenu{MaxHeight=520};
        row.ContextMenu=menu;
        MenuItem Command(ItemsControl parent,string name,Action action,string shortcut="")
        {
            var item=new MenuItem{Header=name,HeaderTemplate=MenuLabel,InputGestureText=shortcut};
            item.Click+=(_,_)=>action();parent.Items.Add(item);return item;
        }
        if(section!=ChatSection.Dialogs)
            Command(menu,"Восстановить",()=>SetChatSection(chat,ChatSection.Dialogs));
        if(section==ChatSection.Trash)
        {
            Command(menu,"Удалить навсегда…",()=>ConfirmPurge(chat.Folder,chat));
            return;
        }
        Command(menu,"Открыть",()=>Open(chat));
        if(SameFolder(chat.Folder,Pref.Folder))
            Command(menu,"Открыть в новом контейнере",()=>OpenChatBeside(chat));
        menu.Items.Add(new Separator());
        Command(menu,"Переименовать…",()=>Rename(chat));
        Command(menu,Catalog.Pinned.Contains(chat.Id)?"Открепить":"Закрепить",()=>{
            if(!Catalog.Pinned.Remove(chat.Id))Catalog.Pinned.Add(chat.Id);
            SaveCatalog();
        });
        Command(menu,chat.Pinned?"Убрать из избранного":"В избранное",()=>chat.Pinned=!chat.Pinned);
        var move=new MenuItem{Header="Переместить в группу"};menu.Items.Add(move);
        void Destination(string id,string name)
        {
            var item=Command(move,name,()=>{if(Catalog.Move(chat,id))SaveCatalog();});
            item.IsChecked=Catalog.GroupOf(chat)==id;
        }
        foreach(var folder in Catalog.In(chat.Folder))Destination(folder.Id,folder.Title);
        Destination(ChatFolder.Loose,"Без группы");
        move.Items.Add(new Separator());
        Command(move,"Создать группу…",()=>EditFolder(chat.Folder,move:chat));
        var jira=new MenuItem{Header="Задача Jira"};menu.Items.Add(jira);
        Command(jira,"Ввести ключ…",()=>{
            if(Ask(this,"Ключ задачи Jira",chat.Ticket) is {Length:>0} key)chat.Ticket=key.ToUpperInvariant();
        });
        if(chat.Ticket!="")Command(jira,"Отвязать "+chat.Ticket,()=>chat.Ticket="");
        var fixedCount=jira.Items.Count;
        jira.SubmenuOpened+=(_,_)=>{
            if(jira.Items.Count!=fixedCount)return;
            foreach(var issue in Pages.Where(x=>x.Kind==Kind.Issue&&x.Site==Pref.Jira&&SameFolder(chat.Folder,x.Folder)))
                Command(jira,issue.Ticket+"  "+issue.Title.Short(48),()=>chat.Ticket=issue.Ticket);
        };
        if(chat.Busy)Command(menu,"Остановить",()=>chat.Stop?.Cancel());
        menu.Items.Add(new Separator());
        if(section==ChatSection.Dialogs)Command(menu,"Архивировать",()=>SetChatSection(chat,ChatSection.Archive));
        Command(menu,"Удалить диалог",()=>SetChatSection(chat,ChatSection.Trash),"Del");
        row.PreviewKeyDown+=(_,e)=>{
            if(e.Key!=Key.Delete||e.KeyboardDevice.Modifiers!=ModifierKeys.None)return;
            e.Handled=true;
            if(!e.IsRepeat)SetChatSection(chat,ChatSection.Trash);
        };
        if(allHistory||Pref.Category!="chats"||section!=ChatSection.Dialogs)return;
        Point? start=null;
        row.PreviewMouseLeftButtonDown+=(_,e)=>start=e.GetPosition(row);
        row.PreviewMouseLeftButtonUp+=(_,_)=>start=null;
        row.PreviewMouseMove+=(_,e)=>{
            if(start is not {} point||e.LeftButton!=MouseButtonState.Pressed)return;
            var delta=e.GetPosition(row)-point;
            if(Math.Abs(delta.X)<SystemParameters.MinimumHorizontalDragDistance&&
                Math.Abs(delta.Y)<SystemParameters.MinimumVerticalDragDistance)return;
            start=null;row.ReleaseMouseCapture();
            DragDrop.DoDragDrop(row,new DataObject(MoveChatFormat,chat.Id),DragDropEffects.Move);
        };
    }
}
