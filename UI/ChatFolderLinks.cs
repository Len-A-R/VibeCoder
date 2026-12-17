using System.Windows.Automation;

namespace VibeCoder;

public partial class MainWindow
{
    void SetGroupLinks(ChatFolder folder,IEnumerable<PageState> documents,bool attach)
    {
        var pages=documents.ToArray();
        if(Catalog.Find(Pref.Folder,folder.Id)!=folder||pages.Any(p=>!Pages.Contains(p)||!ChatCatalog.CanLink(p,Pref.Folder,Pref.Jira)))
        {Info("Группа или материал уже недоступны.");return;}
        foreach(var page in pages)Catalog.Link(Pref.Folder,folder.Id,page,Pref.Jira,attach);
        if(attach)folder.Collapsed=false;
        SaveCatalog();
        Info(attach?"Прикреплено к группе «"+folder.Title+"»":"Материал откреплён");
    }

    void GroupLinkMenu(ContextMenu menu,PageState page)
    {
        var groups=Catalog.In(page.Folder).ToArray();
        if(groups.Length==0||!ChatCatalog.CanLink(page,Pref.Folder,Pref.Jira))return;
        var list=new MenuItem{Header="Группы диалогов"};
        foreach(var folder in groups)
        {
            bool linked=folder.Documents.Contains(page.Id);
            var item=new MenuItem{Header=folder.Title,IsChecked=linked,ToolTip=linked?"Открепить":"Прикрепить"};
            item.Click+=(_,_)=>SetGroupLinks(folder,[page],!linked);
            list.Items.Add(item);
        }
        menu.Items.Add(list);
    }

    static string LinkTitle(PageState p)=>p.Kind==Kind.Note?p.Title:p.Ticket+"  ·  "+p.Title;
    void ShowFolderLinks(ChatFolder folder,PageState[] links,bool indent)
    {
        if(links.Length==0)return;
        int left=indent?24:5;
        Navigation.Children.Add(new Border{Height=1,Background=Paint("Edge"),Margin=new Thickness(left,4,8,4)});
        foreach(var page in links)
        {
            var row=new DockPanel{Margin=new Thickness(left-4,0,0,1),Tag=page};
            var detach=Btn("×",()=>SetGroupLinks(folder,[page],false),"","Открепить от группы");
            detach.FontSize=16;detach.Foreground=Paint("Muted");detach.Width=24;detach.Padding=new Thickness(0);
            AutomationProperties.SetName(detach,"Открепить от группы");
            row.Place(detach,System.Windows.Controls.Dock.Right);
            var title=LinkTitle(page);
            var openLink=Btn("",()=>Open(page),"",title+(page.Kind==Kind.Issue?"\n"+page.Status:""));
            openLink.Padding=new Thickness(5,6,3,6);openLink.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            AutomationProperties.SetName(openLink,title);
            var label=new DockPanel();
            var shape=Sections.First(x=>x.Id==(page.Kind==Kind.Issue?"jira":"notes")).Geometry;
            label.Place(new System.Windows.Shapes.Path{Data=Geometry.Parse(shape),Stroke=Paint(page.Kind==Kind.Issue?"Brand":"Muted"),
                Width=15,Height=15,Stretch=Stretch.Uniform,StrokeThickness=1.4,Margin=new Thickness(0,0,8,0),
                VerticalAlignment=VerticalAlignment.Center},System.Windows.Controls.Dock.Left);
            var text=Text(title,13,page==CurrentPage?"Brand":"Ink",page==CurrentPage);
            text.TextWrapping=TextWrapping.NoWrap;text.TextTrimming=TextTrimming.CharacterEllipsis;
            label.Children.Add(text);openLink.Content=label;row.Children.Add(openLink);
            Navigation.Children.Add(row);
        }
    }

    void PickGroupLinks(ChatFolder folder,Kind kind)
    {
        var notes=kind==Kind.Note;
        var dialog=Dialog(this,notes?"Прикрепить заметки":"Прикрепить задачи Jira",520,490);
        var panel=new DockPanel{Margin=new Thickness(20,14,20,18)};
        var search=Box();search.ToolTip=notes?"Найти заметку":"Поиск по ключу или названию";
        var rows=new StackPanel();
        var available=ProjectPages.Where(p=>p.Kind==kind&&ChatCatalog.CanLink(p,Pref.Folder,Pref.Jira)&&
            !folder.Documents.Contains(p.Id)).OrderByDescending(p=>p.Updated).ToArray();
        var chosen=new HashSet<PageState>();
        var save=Btn("Прикрепить",()=>dialog.DialogResult=true,"Solid");
        save.IsEnabled=false;save.IsDefault=true;
        var footer=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,12,0,0)};
        footer.Children.Add(new Button{Content="Отмена",IsCancel=true,Margin=new Thickness(0,0,10,0)});
        footer.Children.Add(save);
        panel.Place(footer,System.Windows.Controls.Dock.Bottom);
        var heading=Text("В группу «"+folder.Title+"»",16,"Ink",true);
        heading.Margin=new Thickness(0,0,0,12);panel.Place(heading);
        panel.Place(Text(notes?"Поиск по названию":"Ключ или название задачи",12,"Muted"));
        search.Margin=new Thickness(0,4,0,9);panel.Place(search);
        void Draw()
        {
            rows.Children.Clear();
            foreach(var page in available.Where(p=>LinkTitle(p).Contains(search.Text.Trim(),StringComparison.OrdinalIgnoreCase)))
            {
                var name=Text(LinkTitle(page),13,"Ink");
                var check=new CheckBox{Content=name,IsChecked=chosen.Contains(page),Margin=new Thickness(4,7,9,7),
                    VerticalContentAlignment=VerticalAlignment.Center,HorizontalContentAlignment=HorizontalAlignment.Stretch};
                check.Click+=(_,_)=>{
                    if(check.IsChecked==true)chosen.Add(page);else chosen.Remove(page);
                    save.Content=chosen.Count==0?"Прикрепить":"Прикрепить · "+chosen.Count;
                    save.IsEnabled=chosen.Count!=0;
                };
                rows.Children.Add(check);
            }
            if(rows.Children.Count==0)rows.Children.Add(Text(search.Text.Trim()!=""?"Совпадений нет":notes?
                "Нет других заметок. Создайте заметку в этом проекте.":"Нет других задач. Обновите список в разделе Jira.",13,"Muted"));
        }
        search.TextChanged+=(_,_)=>Draw();Draw();
        panel.Children.Add(new ScrollViewer{Content=rows,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        dialog.Content=panel;dialog.Loaded+=(_,_)=>search.Focus();
        if(dialog.ShowDialog()==true&&chosen.Count>0)SetGroupLinks(folder,chosen,true);
    }

    Button EmptyTrashButton(string project)
    {
        var button=Btn("Очистить…",()=>ConfirmPurge(project),"","Очистить корзину проекта");
        button.Foreground=Paint("Error");button.Padding=new Thickness(6,5,6,5);button.FontSize=12;
        AutomationProperties.SetName(button,"Очистить корзину проекта");
        return button;
    }

    void ConfirmPurge(string project,PageState? single=null)
    {
        var ids=Pages.Where(p=>p.Kind==Kind.Chat&&SameFolder(p.Folder,project)&&Catalog.Trash.Contains(p.Id)&&
            (single==null||single==p)).Select(p=>p.Id).ToArray();
        if(ids.Length==0)return;
        string title=single==null?"Очистить корзину проекта?":"Удалить диалог навсегда?";
        string scope=single==null?$"Проект «{FolderLabel(project)}». Диалогов в корзине: {ids.Length}.":"«"+single.Title+"»";
        if(MessageBox.Show(this,scope+"\n\nДиалоги и их боковые чаты будут удалены из VibeCoder без возможности восстановления. "+
            "Оригиналы у агентов сохранятся.",title,MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        try{PurgeChats(project,ids);Info("Удалено диалогов · "+ids.Length);}
        catch(Exception ex){Info("Не удалось удалить диалоги. "+ex.Message.Short());}
    }

    internal void PurgeChats(string project,string[]? ids)
    {
        Flush();
        var removed=Catalog.Purge(Db,project,Pages,ids,c=>c.SideTabs.Any(TerminalRunning)||session.Windows.Any(w=>w.open.ContainsKey(c.Id)));
        foreach(var page in removed)
        {
            foreach(var tab in page.SideTabs)EndSide(tab);
            session.Dirty.Remove(page);Pages.Remove(page);
        }
        session.DeviceRevision++;
        foreach(var window in session.Windows)window.QueueNav();
    }
}
