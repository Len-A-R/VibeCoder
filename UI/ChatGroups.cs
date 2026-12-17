using System.Windows.Automation;

namespace VibeCoder;

public partial class MainWindow
{
    static readonly StringComparer FolderComparer=StringComparer.OrdinalIgnoreCase;
    readonly Dictionary<string,bool> searchGroups=new(FolderComparer);
    string chatQuery="";
    string[] visibleChatFolders=[];

    static string FolderLabel(string path)
    {
        var name=Path.GetFileName(path);
        return name.Length==0?path:name;
    }

    // Display just enough of each parent path to distinguish projects named, for example, "src".
    static Dictionary<string,string> ParentHints(IEnumerable<string> paths)
    {
        var hints=new Dictionary<string,string>(FolderComparer);
        foreach(var names in paths.GroupBy(FolderLabel,FolderComparer).Where(g=>g.Count()>1))
        {
            var parents=names.ToDictionary(p=>p,p=>Path.GetDirectoryName(p)??p,FolderComparer);
            foreach(var (folder,parent) in parents)
            {
                var parts=parent.Split(Path.DirectorySeparatorChar,StringSplitOptions.RemoveEmptyEntries);
                for(int n=1;n<=parts.Length;n++)
                {
                    var suffix=string.Join(Path.DirectorySeparatorChar,parts[^n..]);
                    if(n<parts.Length&&parents.Values.Any(p=>!FolderComparer.Equals(p,parent)&&
                        p.EndsWith(Path.DirectorySeparatorChar+suffix,StringComparison.OrdinalIgnoreCase)))continue;
                    hints[folder]=suffix;break;
                }
            }
        }
        return hints;
    }

    bool IsChatGroupOpen(string folder)=>chatQuery!=""
        ? searchGroups.GetValueOrDefault(folder,true)
        : Pref.ChatGroups.GetValueOrDefault(folder,visibleChatFolders.Length==1||FolderComparer.Equals(folder,Pref.Folder));

    void SetChatGroups(IEnumerable<string> folders,bool expand)
    {
        var state=chatQuery==""?Pref.ChatGroups:searchGroups;
        foreach(var folder in folders)state[folder]=expand;
        if(chatQuery=="")timer.Start();
        UpdateNav();
    }

    void ToggleChatGroups(object sender,RoutedEventArgs e)
    {
        SetChatGroups(visibleChatFolders,!visibleChatFolders.All(IsChatGroupOpen));
        ListScroll.ScrollToHome();
    }

    void ShowChatGroups(List<PageState> chats,string term)
    {
        if(chatQuery!=term)
        {
            chatQuery=term;
            searchGroups.Clear();
            ListScroll.ScrollToHome();
        }
        var active=LocalHistory.Normalize(Pref.Folder);
        var groups=chats.GroupBy(d=>LocalHistory.Normalize(d.Folder),FolderComparer)
            .OrderByDescending(g=>FolderComparer.Equals(g.Key,active))
            .ThenByDescending(g=>g.Any(d=>d.Waiting))
            .ThenByDescending(g=>g.Max(d=>d.Updated))
            .ThenBy(g=>g.Key,FolderComparer).ToArray();
        visibleChatFolders=groups.Select(g=>g.Key).ToArray();
        ListTitle.Text="Вся история  ·  "+groups.Sum(g=>g.Count());
        var parentHints=ParentHints(visibleChatFolders);
        var collapse=groups.Length!=0&&visibleChatFolders.All(IsChatGroupOpen);
        ChatGroupsButton.IsEnabled=groups.Length!=0;
        ChatGroupsButton.Content=collapse?"\uE74A":"\uE74B";
        var action=collapse?"Свернуть все проекты":"Развернуть все проекты";
        ChatGroupsButton.ToolTip=action;
        AutomationProperties.SetName(ChatGroupsButton,action);

        foreach(var group in groups)
        {
            var folder=group.Key;
            var expanded=IsChatGroupOpen(folder);
            var current=FolderComparer.Equals(folder,active);
            string label=FolderLabel(current?active:folder);
            var header=Btn("",()=>SetChatGroups([folder],!expanded),"",folder);
            header.Tag=folder;
            header.Margin=new Thickness(0,1,0,1);
            header.Padding=new Thickness(5,7,6,7);
            header.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            AutomationProperties.SetName(header,$"{folder} · {group.Count()} · "+(expanded?"раскрыто":"свёрнуто"));
            var row=new DockPanel();
            var arrow=Text(expanded?"\uE70D":"\uE76C",10,"Muted");
            arrow.FontFamily=new FontFamily("Segoe Fluent Icons");arrow.Margin=new Thickness(0,0,6,0);
            row.Place(arrow,System.Windows.Controls.Dock.Left);
            var icon=new Image{Source=TabIcon(expanded?"directory":"folder"),Width=16,Height=16,Margin=new Thickness(0,0,8,0)};
            row.Place(icon,System.Windows.Controls.Dock.Left);
            var number=Text(group.Count().ToString(),11.5,current?"Brand":"Muted",true);
            number.TextAlignment=TextAlignment.Center;
            var badge=PanelBox(number,current?"Tint":"Paper",2);
            badge.MinWidth=25;badge.Margin=new Thickness(6,0,0,0);badge.VerticalAlignment=VerticalAlignment.Center;
            badge.BorderThickness=new Thickness(0);
            row.Place(badge,System.Windows.Controls.Dock.Right);
            if(!expanded&&group.Any(x=>x.Waiting||x.Busy))
            {
                bool waiting=group.Any(x=>x.Waiting);
                var state=Text(waiting?"!":"●",12,waiting?"Warning":"Green",true);
                state.ToolTip=waiting?"Агент ожидает решения":"Агент работает";
                row.Place(state,System.Windows.Controls.Dock.Right);
            }
            var names=new StackPanel();
            var title=Text(label,13.5,current?"Brand":"Ink",true);
            title.TextWrapping=TextWrapping.NoWrap;title.TextTrimming=TextTrimming.CharacterEllipsis;
            names.Children.Add(title);
            if(parentHints.TryGetValue(folder,out var hint))
            {
                var parent=Text(hint,11.5,"Muted");
                parent.TextWrapping=TextWrapping.NoWrap;parent.TextTrimming=TextTrimming.CharacterEllipsis;
                names.Children.Add(parent);
            }
            row.Children.Add(names);header.Content=row;
            Navigation.Children.Add(header);
            if(!expanded)continue;
            if(chatSection==ChatSection.Trash)Navigation.Children.Add(EmptyTrashButton(folder));
            foreach(var chat in group)
            {
                var item=DocumentRow(chat);
                item.Margin=new Thickness(13,1,0,1);
                item.Padding=new Thickness(8,6,6,6);
                Navigation.Children.Add(item);
            }
        }
    }
}
