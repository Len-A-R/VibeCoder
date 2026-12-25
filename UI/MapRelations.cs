#if WINDOWS
using Shapes=System.Windows.Shapes;
#else
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Shapes=Avalonia.Controls.Shapes;
#endif

namespace VibeCoder;

internal enum RelationView { All, Selected, Hidden }
internal enum RelationFlow { Both, Incoming, Outgoing }
internal enum RelationOrigin { All, Manual, Agent }
internal enum RelationRouting { Auto, Rounded, Curves }

// These controls change the local view only. They are never written to the shared document.
internal sealed partial class AnswerMapScene
{
    RelationView? relationView;
    internal RelationView Relations=>relationView??(State.HideLinks?RelationView.Hidden:RelationView.Selected);
    internal RelationFlow Flow {get;private set;}
    internal RelationOrigin Origin {get;private set;}
    internal RelationRouting Routing {get;private set;}
    internal string? RelationKind {get;private set;}
    internal bool Filtered=>Flow!=RelationFlow.Both||Origin!=RelationOrigin.All||RelationKind!=null;

    internal void SetRelations(RelationView? view=null,RelationFlow? flow=null,RelationOrigin? origin=null,
        RelationRouting? routing=null,string? kind=null,bool reset=false)
    {
        if(Saving||preview!=null)return;
        if(view!=null)relationView=view;
        if(reset){Flow=0;Origin=0;RelationKind=null;}
        if(flow!=null)Flow=flow.Value;
        if(origin!=null)Origin=origin.Value;
        if(routing!=null)Routing=routing.Value;
        if(kind!=null)RelationKind=kind;
        if(EdgeSelection!=null)ResetTarget(true);
        ClearEdge();Linking=false;ClearPicks();hints.Clear();
        Notify();
    }
    internal void ClearRelationKind(){RelationKind=null;SetRelations();}
    internal bool MatchesFilter(MapLink link,int node)=>
        (Flow==RelationFlow.Both||(Flow==RelationFlow.Incoming?link.To==node:link.From==node))&&
        (Origin==RelationOrigin.All||link.Ai==(Origin==RelationOrigin.Agent))&&
        (RelationKind==null||string.Equals(link.Label,RelationKind,StringComparison.OrdinalIgnoreCase));
    internal bool ShowRelation(MapLink link)
    {
        if(exporting)return true;
        if(Transient)return !State.HideLinks;
        if(Relations==RelationView.Hidden)return false;
        if(link==EdgeSelection||pickedLinks.Contains(new(link.From,link.To)))return true;
        if(!MatchesFilter(link,Selected))return false;
        if(Relations==RelationView.All&&Flow==RelationFlow.Both)return true;
        return (HasTopic||EdgeSelection!=null)&&(link.From==Selected||link.To==Selected||
            others.Contains(link.From)||others.Contains(link.To));
    }
    internal IEnumerable<MapLink> ShownLinks=>State.Links.Where(ShowRelation);
    internal IEnumerable<MapLink> Neighbors(int node)=>State.Links.Where(l=>(l.From==node||l.To==node)&&MatchesFilter(l,node));
    internal string DescribeLink(MapLink link)=>Map.Nodes[link.From].Title+"  →  "+
        (string.IsNullOrEmpty(link.Label)?"":link.Label+"  →  ")+Map.Nodes[link.To].Title;
}

internal sealed partial class AnswerMapPane
{
    readonly List<Button> relationModes=[];
    Button relationFocus=null!;
    void InstallRelations()
    {
        void Mode(string path,string title,RelationView mode)
        {
            var b=IconButton(path,title,()=>{if(!Blocked)Scene.SetRelations(view:mode);});
            relationModes.Add(b);bar.Children.Add(b);
        }
        Mode("M4 5L19 12L4 19M4 5V19 M1 2H7V8H1Z M16 9H22V15H16Z M1 16H7V22H1Z","Все связи",RelationView.All);
        Mode("M3 4L9 10 M15 10L21 4 M15 14L21 20 M3 20L9 14 M8 8H16V16H8Z M1 2H5V6H1Z M19 2H23V6H19Z M1 18H5V22H1Z M19 18H23V22H19Z","Связи выбранного узла",RelationView.Selected);
        Mode("M3 3L21 21 M10 5C16 3 21 9 23 12L20 16 M4 8L1 12Q8 22 17 18 M9 10Q7 17 14 15","Скрыть связи",RelationView.Hidden);
        bar.Children.Add(relationFocus=IconButton("M2 8V2H8 M16 2H22V8 M22 16V22H16 M8 22H2V16 M5 12H9 M15 12H19 M9 9H15V15H9Z",
            "Фокус на связях узла",()=>FocusRelations(Scene.Selected)));
    }
    void RefreshRelations()
    {
        for(int i=0;i<relationModes.Count;i++)
        {
            var b=relationModes[i];
            bool current=i==(int)Scene.Relations;
            b.Background=current?color("Tint"):Brushes.Transparent;
            ((Shapes.Path)b.Content!).Stroke=color(current?"Brand":"Muted");
        }
        relationFocus.IsEnabled=Scene.HasTopic&&Scene.Neighbors(Scene.Selected).Any()&&!reviewing;
    }

    void RelationPanel(StackPanel form)
    {
        Section(form,"Отображение связей");
        Row(form,"Показать",SelectValue("Показывать связи",["Все","Выбранный узел","Скрыть"],(int)Scene.Relations,
            i=>Scene.SetRelations(view:(RelationView)i)));
        Row(form,"Линии",SelectValue("Прокладка связей",["Авто","Скруглённые","Кривые"],(int)Scene.Routing,
            i=>Scene.SetRelations(routing:(RelationRouting)i)));
        Row(form,"У края",SelectValue("Подсказки у края карты",["Авто","При наведении","Скрыть"],(int)Scene.Options.EdgeHints,i=>{
            Scene.Options.EdgeHints=(MapEdgeHints)i;Scene.Options.Save();
            Scene.PointerGone();UpdateInspector(true);
        }));
        Section(form,"Фильтры");
        Row(form,"Направление",SelectValue("Направление относительно выбранного узла",["Оба направления","Входящие","Исходящие"],(int)Scene.Flow,
            i=>Scene.SetRelations(flow:(RelationFlow)i)));
        Row(form,"Автор",SelectValue("Автор связи",["Все","Вручную","ИИ"],(int)Scene.Origin,
            i=>Scene.SetRelations(origin:(RelationOrigin)i)));
        var kinds=Scene.State.Links.Select(l=>l.Label).Distinct(StringComparer.OrdinalIgnoreCase).Order().ToList();
        if(Scene.RelationKind is {} current&&!kinds.Contains(current))kinds.Add(current);
        Row(form,"Тип",SelectValue("Тип связи",["Все типы",..kinds.Select(s=>s==""?"Без подписи":s)],
            Scene.RelationKind==null?0:kinds.IndexOf(Scene.RelationKind)+1,i=>{
                if(i==0)Scene.ClearRelationKind();else Scene.SetRelations(kind:kinds[i-1]);
            }));
        var reset=Tool("Сбросить фильтры","Сбросить фильтры связей",()=>Scene.SetRelations(reset:true));
        reset.IsEnabled=Scene.Filtered;form.Children.Add(reset);
        Section(form,"Связи узла");
        if(!Scene.HasTopic){form.Children.Add(Label("Выберите узел на карте."));return;}
        int node=Scene.Selected;
        form.Children.Add(Label(Scene.Current.Title,"Ink",true));
        var nearby=Scene.Neighbors(node).ToArray();
        if(nearby.Length==0){form.Children.Add(Label(Scene.Filtered?"По этим фильтрам связей нет.":"У узла нет дополнительных связей."));return;}
        form.Children.Add(Tool("Фокус на связях","Открыть схему связей узла",()=>FocusRelations(node),true));
        foreach(bool incoming in new[]{true,false})
        {
            var group=nearby.Where(l=>(l.To==node)==incoming).ToArray();
            if(group.Length==0)continue;
            Section(form,(incoming?"Входящие":"Исходящие")+" · "+group.Length);
            foreach(var edge in group)
            {
                int other=incoming?edge.From:edge.To;
                var b=Tool("",Scene.DescribeLink(edge),()=>{if(floatingInspector)HideView();_=Scene.Reveal(other);});
                var line=new StackPanel();
                line.Children.Add(Label((incoming?"←  ":"→  ")+Scene.Map.Nodes[other].Title,"Ink",true));
                line.Children.Add(Label((edge.Label==""?"Без подписи":edge.Label)+(edge.Ai?"  ·  ИИ":"  ·  Вручную")));
                b.Content=line;b.HorizontalContentAlignment=HorizontalAlignment.Stretch;b.HorizontalAlignment=HorizontalAlignment.Stretch;
                form.Children.Add(b);
            }
        }
    }
}
