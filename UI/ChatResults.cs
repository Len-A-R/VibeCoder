namespace VibeCoder;

public partial class MainWindow
{
    internal ContextMenu MaterialMenu(PageState page,Action close)
    {
        var menu=new ContextMenu();
        void Item(string label,Action action)
        {
            var item=new MenuItem{Header=label,HeaderTemplate=MenuLabel};
            item.Click+=(_,_)=>{close();action();};
            menu.Items.Add(item);
        }
        Item("Открыть во вкладке",()=>Open(page));
        Item(page.Pinned?"Убрать из избранного":"В избранное",()=>page.Pinned=!page.Pinned);
        Item("Переименовать…",()=>Rename(page));
        return menu;
    }

    internal PageState NewChatResult(PageState chat,string title,string format,string content)
    {
        var result=new ResultFile(title,format,Source:content);
        var page=Add(new PageState{Kind=Kind.Result,Title=title,Body=content,Result=result,
            ParentChat=chat.Id,Folder=chat.Folder,Ticket=chat.Ticket});
        Open(page);
        if(open.GetValueOrDefault(page.Id)?.Content is ResultPane pane)pane.Edit(true);
        Flush();
        return page;
    }
}

internal sealed partial class ChatPane
{
    void CreateResult()
    {
        var dialog=Dialog(Window.GetWindow(this),"Создать результат",472,298);
        var form=new StackPanel{Margin=new Thickness(22,5,22,18)};
        var name=Box("Новый результат");
        var choices=new (string Title,string Format,string Template)[]{
            ("Документ Markdown","markdown",""),
            ("Обычный текст","text",""),
            ("Макет HTML","html","<!doctype html>\n<html lang=\"ru\">\n<head><meta charset=\"utf-8\"></head>\n<body>\n\n</body>\n</html>"),
            ("Изображение SVG","svg","<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 640 360\">\n\n</svg>"),
            ("Диаграмма Mermaid","mermaid","flowchart LR\n    A --> B"),
            ("График Chart.js","chart","{\"type\":\"bar\",\"data\":{\"labels\":[],\"datasets\":[]}}")
        };
        var type=new ComboBox{ItemsSource=choices.Select(t=>t.Title),SelectedIndex=0};
        Field(form,"Название",name);Field(form,"Формат",type);
        var footer=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,20,0,0)};
        footer.Children.Add(new Button{Content="Отмена",IsCancel=true,Margin=new Thickness(0,0,8,0)});
        var save=Btn("Создать",()=>dialog.DialogResult=true,"Solid");
        save.IsDefault=true;
        name.TextChanged+=(_,_)=>save.IsEnabled=!string.IsNullOrWhiteSpace(name.Text);
        footer.Children.Add(save);
        form.Children.Add(footer);dialog.Content=form;
        dialog.Loaded+=(_,_)=>{name.Focus();name.SelectAll();};
        if(dialog.ShowDialog()!=true)return;
        var selected=choices[type.SelectedIndex];
        host.NewChatResult(d,name.Text.Trim(),selected.Format,selected.Template);
    }
}
