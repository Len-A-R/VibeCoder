using AvalonDock.Layout;
using System.Windows.Automation;
using VibeCoder.Runtime;

namespace VibeCoder;

public partial class MainWindow
{
    internal async Task<BoardPanel?> OpenFromChat(PageState chat,string id,int placement)
    {
        var owner=chat.MainChat??chat;
        if(!SameFolder(owner.Folder,Pref.Folder))throw new IOException("Выбран другой проект.");
        if(open.ContainsKey(id))return await MapLinks.OpenBoard!(id);
        var page=LookupBoard(id)??throw new IOException("Карта удалена.");
        if(placement is 0 or 1 or 4&&open.GetValueOrDefault(owner.Id)?.Parent is LayoutDocumentPane anchor&&
            anchor.Parent is LayoutDocumentPaneGroup group)
        {
            var next=placement==4?group.Children.OfType<LayoutDocumentPane>().FirstOrDefault(p=>p!=anchor):null;
            if(next==null&&placement!=4)
            {
                var orientation=placement==1?Orientation.Vertical:Orientation.Horizontal;
                next=new LayoutDocumentPane();
                if(group.Children.Count==1||group.Orientation==orientation)
                {
                    group.Orientation=orientation;
                    group.Children.Insert(group.Children.IndexOf(anchor)+1,next);
                }
                else
                {
                    var split=new LayoutDocumentPaneGroup{Orientation=orientation};
                    group.ReplaceChild(anchor,split);split.Children.Add(anchor);split.Children.Add(next);
                }
            }
            if(next!=null)next.Children.Add(Tab(page));
        }
        Open(page);
        if(placement==3)open[id].Float();
        return open[id].Content as BoardPanel;
    }
}

internal sealed partial class ChatPane
{
    readonly WrapPanel attachedMap=new();
    MapAttachment? mapTarget;
    int mapPlacement;
    bool buildingMap;
    internal void AttachMap(MapAttachment? target)
    {
        attachedMap.Children.Clear();mapTarget=target;
        if(target==null)return;
        var chip=MenuButton("◇  "+target.Caption.Short(44),MapChoices);
        chip.Background=Paint("Tint");chip.Foreground=Paint("Brand");
        attachedMap.Children.Add(chip);
        var close=Btn("×",()=>AttachMap(null));
        AutomationProperties.SetName(close,"Отключить карту");attachedMap.Children.Add(close);
    }
    IEnumerable<(string,Action)> MapChoices()
    {
        yield return ("Создать новую карту…",()=>AttachMap(new(null)));
        var available=ProjectMaps.List(host.Db,d.Folder,true);
        if(host.MapLinks.Active is {} panel&&available.Any(b=>b.Id==panel.Info?.Id))
        {
            if(MapAttachment.Active(panel,false) is {} map)yield return ("Использовать активную карту",()=>AttachMap(map));
            if(MapAttachment.Active(panel,true) is {} branch)yield return ("Выделенная ветвь · "+branch.Branch,()=>AttachMap(branch));
        }
        foreach(var board in available)yield return ("◇  "+board.Title.Short(55),()=>AttachMap(new(board)));
        yield return ("-",()=>{});
        string[] labels=["Справа от диалога","Снизу от диалога","В новой вкладке","В отдельном окне","В соседнем контейнере"];
        foreach(int i in Enumerable.Range(0,labels.Length))yield return ((mapPlacement==i?"✓  ":"")+labels[i],()=>mapPlacement=i);
    }
    async Task SendToMap()
    {
        if(buildingMap||mapTarget is not {} target||d.ReadOnlyHistory)return;
        if(d.DraftImages.Any()){host.Info("Для построения карты отправьте текст без вложений.");return;}
        string prompt=d.Draft.Trim();
        if(prompt=="")return;
        buildingMap=true;
        try
        {
            var engine=MapEngine.For(d);
            string effort=(d.MainChat??d).Effort;
            string history=string.Join("\n",(d.MainChat?.History??[]).Concat(d.History).Where(e=>e.Role=="Вы"||e.Role==d.Agent)
                .TakeLast(12).Select(e=>e.Role+": "+e.Text.Short(1500)));
            if(target.Info==null)
            {
                var info=await MapAttachment.Create(host.BoardService(d.Folder),prompt);
                target=new(info);AttachMap(target);
            }
            var editor=await target.Open(id=>host.OpenFromChat(d,id,mapPlacement));
            d.Add("Вы",prompt);d.Draft="";host.Changed(d);
            var report=await editor.BuildFromChat(new(engine,prompt,effort,Scope:target.Scope,Context:history),d.AnalysisMode);
            d.Add(d.Agent,"**Карта · "+target.Caption+"**\n\n"+report);host.Changed(d);
            if(target.Scope>0)AttachMap(null);
        }
        catch(Exception ex){host.Info(ex.Message.Short(220));}
        finally{buildingMap=false;}
    }
}
