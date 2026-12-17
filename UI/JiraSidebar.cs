using System.Text.Json;
using System.Globalization;
using System.Windows.Automation;
using System.Windows.Controls.Primitives;

namespace VibeCoder;

internal sealed record JiraRow(PageState Page,JiraMetadata Meta)
{
    internal string Status=>string.IsNullOrWhiteSpace(Page.Status)?"Без статуса":Page.Status;
    internal int Rank=>Meta.StatusCategory=="done"||Status is "Готово" or "Closed" or "Done"?3:
        Meta.StatusCategory=="indeterminate"||Status=="In Development"?0:Status=="Backlog"?2:1;
    internal const string Affected="Затронутые версии", Fixed="Исправить в";
    internal static string Label(string value)=>value==""?"Без версии":value;
    internal string[] Values(string key)
    {
        if(key is Affected or Fixed)
        {
            var versions=key==Affected?Meta.Versions:Meta.FixVersions;
            // Null means the old local cache has never requested this field.
            return versions switch { null=>[],{Length:0}=>[""],_=>versions };
        }
        return [Value(key)];
    }
    string Value(string key)=>key switch
    {
        "Статус"=>Status,"Проект"=>Meta.Project,"Тип"=>Meta.Type,"Приоритет"=>Meta.Priority,
        "Исполнитель"=>Meta.Assignee,_=>""
    } is {Length:>0} label?label:"Не указан";
}

internal sealed class JiraListState
{
    public Dictionary<string,HashSet<string>> Filters {get;set;}=[];
    public bool Pinned {get;set;}
    public HashSet<string>? Expanded {get;set;}
    internal int Count=>Filters.Count(pair=>pair.Value.Count>0)+(Pinned?1:0);
    internal bool Accept(JiraRow row)=>(!Pinned||row.Page.Pinned)&&
        Filters.All(pair=>pair.Value.Count==0||pair.Value.Overlaps(row.Values(pair.Key)));
    internal void Reset(){Filters.Clear();Pinned=false;}
    internal string Describe()=>string.Join("\n",Filters.Where(pair=>pair.Value.Count>0)
        .Select(pair=>pair.Key+" — "+string.Join(", ",pair.Value.Select(JiraRow.Label))).Concat(Pinned?["Только избранные"]:Array.Empty<string>()));
}

public partial class MainWindow
{
    string jiraKey="";
    internal JiraListState JiraState=new();
    readonly List<JiraRow> jiraRows=[];
    string[] visibleGroups=[];
    HashSet<string>? foundGroups;
    string lastTerm="";
    HashSet<string> ExpandedGroups=>foundGroups??JiraState.Expanded!;
    string JiraViewKey=>"jira-view/"+Pref.Folder.ToUpperInvariant()+"|"+Pref.Jira+"|"+Pref.User;

    void SaveJiraView()
    {
        if(jiraKey==JiraViewKey)Db.Set(jiraKey,JsonSerializer.Serialize(JiraState));
    }
    void ShowJiraList(string term)
    {
        if(jiraKey!=JiraViewKey)
        {
            jiraKey=JiraViewKey;
            JiraState=JsonSerializer.Deserialize<JiraListState>(Db.Get(jiraKey)??"{}")??new();
            foundGroups=null;lastTerm="";
        }
        var docs=ProjectPages.Where(p=>p.Kind==Kind.Issue&&p.Site==Pref.Jira)
            .DistinctBy(x=>x.Ticket).ToDictionary(x=>x.Ticket);
        var last=Db.Get("issues/"+Pref.Folder+"|"+Pref.Jira);
        var keys=last==null?docs.Keys.ToArray():JsonSerializer.Deserialize<string[]>(last)??[];
        jiraRows.Clear();
        foreach(var key in keys.Distinct())
            if(docs.TryGetValue(key,out var page))jiraRows.Add(new(page,JiraMetadata.Of(page)));

        var filtered=jiraRows.Where(JiraState.Accept);
        if(term.Length>0)
        {
            if(dirty.Count>0)Flush();
            var ids=Db.Search(term);
            filtered=filtered.Where(row=>ids.Contains(row.Page.Id)||row.Page.Ticket.Contains(term,StringComparison.OrdinalIgnoreCase)||
                row.Page.Title.Contains(term,StringComparison.OrdinalIgnoreCase)||row.Status.Contains(term,StringComparison.OrdinalIgnoreCase));
        }
        var groups=filtered.GroupBy(r=>r.Status).OrderBy(g=>g.Min(x=>x.Rank)).ToArray();
        visibleGroups=groups.Select(g=>g.Key).ToArray();
        var count=groups.Sum(g=>g.Count());
        if(JiraState.Expanded==null&&jiraRows.Count>0)
        {
            var first=jiraRows.OrderBy(x=>x.Rank).First().Status;
            JiraState.Expanded=visibleGroups.Length==1?[first]:jiraRows.Where(r=>r.Page==CurrentPage)
                .Select(r=>r.Status).DefaultIfEmpty(first).ToHashSet();
        }
        if(term!=lastTerm){foundGroups=null;lastTerm=term;ListScroll.ScrollToHome();}
        var active=JiraState.Count>0||term.Length>0;
        if(!active)foundGroups=null;
        else if(count>0)foundGroups??=visibleGroups.ToHashSet();

        JiraFilterButton.IsEnabled=jiraRows.Count>0||active;
        JiraFilterLabel.Text=JiraState.Count>0?"Фильтры · "+JiraState.Count:"Фильтры";
        JiraFilterButton.Background=Paint(JiraState.Count>0?"Tint":"Paper");
        JiraFilterButton.Foreground=Paint(JiraState.Count>0?"Brand":"Muted");
        JiraFilterButton.ToolTip=JiraState.Count>0?JiraState.Describe():"Фильтры задач";
        JiraReset.Visibility=active?Visibility.Visible:Visibility.Collapsed;
        JiraCount.Text=active?$"{count} из {jiraRows.Count}":count.ToString();
        JiraCount.ToolTip=$"Показано задач: {count} из {jiraRows.Count}";
        JiraGroups.IsEnabled=count>0;
        var collapse=count>0&&visibleGroups.All(ExpandedGroups.Contains);
        JiraGroups.Content=collapse?"\uE74A":"\uE74B";
        JiraGroups.ToolTip=collapse?"Свернуть все статусы":"Развернуть все статусы";
        if(active&&count==0)
        {
            var hint=Text("Задач с такими условиями нет.",13,"Muted");hint.Margin=new Thickness(10);
            Navigation.Children.Add(hint);Navigation.Children.Add(Btn("Сбросить фильтры",()=>ClearJiraFilters(this,new()),"Tile"));
            return;
        }
        foreach(var group in groups)
        {
            var key=group.Key;
            bool expanded=ExpandedGroups.Contains(key);
            var header=Btn("",()=>{
                if(!ExpandedGroups.Add(key))ExpandedGroups.Remove(key);
                SaveJiraView();UpdateNav();
            });
            header.Tag=key;header.Margin=new Thickness(0,1,0,1);header.Padding=new Thickness(6,7,6,7);
            header.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            AutomationProperties.SetName(header,key+" · "+group.Count());
            var line=new DockPanel();
            var arrow=Text(expanded?"\uE70D":"\uE76C",10,"Muted");
            arrow.FontFamily=new FontFamily("Segoe Fluent Icons");arrow.Margin=new Thickness(0,0,7,0);
            line.Place(arrow,System.Windows.Controls.Dock.Left);
            var badge=PanelBox(Text(group.Count().ToString(),11.5,"Muted",true),"Paper",2);
            badge.MinWidth=25;badge.Margin=new Thickness(5,0,0,0);badge.VerticalAlignment=VerticalAlignment.Center;
            badge.BorderThickness=new Thickness(0);((TextBlock)badge.Child).TextAlignment=TextAlignment.Center;
            line.Place(badge,System.Windows.Controls.Dock.Right);
            var title=Text(key,12.5,group.First().Rank==0?"Brand":"Ink",true);title.LineHeight=17;
            line.Children.Add(title);header.Content=line;
            Navigation.Children.Add(header);
            if(expanded)foreach(var row in group)Navigation.Children.Add(JiraItem(row));
        }
    }

    Button JiraItem(JiraRow row)
    {
        var d=row.Page;
        var b=Btn("",()=>Open(d),"",d.Ticket+"   ·   "+d.Title+"\n"+d.Status+"   ·   "+d.Usage);
        b.Tag=d;b.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        b.Margin=new Thickness(2,1,2,2);b.Padding=new Thickness(10,8,7,8);
        b.Background=Paint(d==CurrentPage?"Tint":"Paper");
        AutomationProperties.SetName(b,d.Ticket+" "+d.Title);
        var panel=new StackPanel();
        var top=new DockPanel();
        var key=Text(d.Ticket,12,"Brand",true);
        key.Margin=new Thickness(0,0,6,0);top.Place(key,System.Windows.Controls.Dock.Left);
        if(d.Pinned)top.Place(Text("★",12,"Warning"),System.Windows.Controls.Dock.Right);
        var pr=row.Meta.Priority;
        var level=pr.TrimEnd('!').ToLowerInvariant();
        var label=Text(pr,11.5,level switch
        {
            "highest" or "critical" or "блокирующий"=>"Error","high" or "высокий"=>"Warning",_=>"Muted"
        });
        label.TextWrapping=TextWrapping.NoWrap;label.TextTrimming=TextTrimming.CharacterEllipsis;
        label.Margin=new Thickness(6,0,5,0);
        top.Place(label,System.Windows.Controls.Dock.Right);
        var type=Text(row.Meta.Type,11.5,"Muted");
        type.TextWrapping=TextWrapping.NoWrap;type.TextTrimming=TextTrimming.CharacterEllipsis;
        top.Children.Add(type);
        var name=Text(d.Title,13.3,"Ink",d==CurrentPage);name.LineHeight=18;name.MaxHeight=36;
        name.TextTrimming=TextTrimming.CharacterEllipsis;name.Margin=new Thickness(0,4,0,0);
        panel.Children.Add(top);panel.Children.Add(name);b.Content=panel;
        var pin=new MenuItem{Header=d.Pinned?"Убрать из избранного":"В избранное"};
        pin.Click+=(_,_)=>d.Pinned=!d.Pinned;
        b.ContextMenu=new ContextMenu();GroupLinkMenu(b.ContextMenu,d);b.ContextMenu.Items.Add(pin);
        return b;
    }

    void ToggleGroups(object sender,RoutedEventArgs e)
    {
        if(visibleGroups.Length==0)return;
        if(visibleGroups.All(ExpandedGroups.Contains))ExpandedGroups.ExceptWith(visibleGroups);
        else ExpandedGroups.UnionWith(visibleGroups);
        SaveJiraView();UpdateNav();
    }
    void ClearJiraFilters(object sender,RoutedEventArgs e)
    {
        JiraState.Reset();Search.Clear();ApplyJiraFilters();
    }
    internal void ApplyJiraFilters()
    {
        foundGroups=null;ListScroll.ScrollToHome();SaveJiraView();UpdateNav();
    }
    void OpenJiraFilters(object sender,RoutedEventArgs e)=>CreateFilterMenu().IsOpen=true;
    internal Popup CreateFilterMenu()
    {
        var panel=new DockPanel{Width=336,MaxHeight=Math.Min(620,SystemParameters.WorkArea.Height*.78)};
        var popup=new Popup{PlacementTarget=JiraFilterButton,Placement=PlacementMode.Bottom,VerticalOffset=5,
            AllowsTransparency=true,StaysOpen=false,Child=PanelBox(panel,"Paper",15)};
        popup.PreviewKeyDown+=(_,key)=>{if(key.Key==System.Windows.Input.Key.Escape)popup.IsOpen=false;};
        var top=new DockPanel();
        var clear=Btn("Сбросить",()=>{ClearJiraFilters(this,new());popup.IsOpen=false;});
        clear.Foreground=Paint("Brand");
        top.Place(clear,System.Windows.Controls.Dock.Right);top.Children.Add(Text("Фильтры Jira",17,"Ink",true));
        panel.Place(top);
        var done=Btn("Готово",()=>popup.IsOpen=false,"Solid");done.Margin=new Thickness(0,10,0,0);
        panel.Place(done,System.Windows.Controls.Dock.Bottom);
        var body=new StackPanel{Margin=new Thickness(0,0,8,0)};
        panel.Children.Add(new ScrollViewer{Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        void AddOption(Panel parent,string title,bool initial,int count,Action<bool> apply)
        {
            var box=new CheckBox{IsChecked=initial,Margin=new Thickness(0,4,0,4),HorizontalContentAlignment=HorizontalAlignment.Stretch};
            var row=new DockPanel{Width=266};
            var number=Text(count.ToString(),12,"Muted");number.Margin=new Thickness(10,0,2,0);
            row.Place(number,System.Windows.Controls.Dock.Right);row.Children.Add(Text(title,13));
            box.Content=row;AutomationProperties.SetName(box,title);
            box.Click+=(_,_)=>{apply(box.IsChecked==true);ApplyJiraFilters();done.Content="Готово  ·  "+JiraCount.Text;};
            parent.Children.Add(box);
        }
        AddOption(body,"Только избранные",JiraState.Pinned,jiraRows.Count(x=>x.Page.Pinned),v=>JiraState.Pinned=v);
        foreach(var field in new[]{"Проект",JiraRow.Affected,JiraRow.Fixed,"Тип","Приоритет","Статус","Исполнитель"})
        {
            var choices=jiraRows.SelectMany(x=>x.Values(field)).GroupBy(x=>x).ToDictionary(x=>x.Key,x=>x.Count());
            var selected=JiraState.Filters.GetValueOrDefault(field)??[];
            foreach(var value in selected)choices.TryAdd(value,0);
            if(choices.Count<2&&selected.Count==0&&field is "Исполнитель" or "Тип")continue;
            var versions=field is JiraRow.Affected or JiraRow.Fixed;
            var options=new StackPanel{Tag=field};
            Action? updateHeader=null;
            if(versions)
            {
                if(field==JiraRow.Affected&&jiraRows.Any(x=>x.Meta.Versions==null||x.Meta.FixVersions==null))
                {
                    var load=Btn("Загрузить версии из Jira",()=>{popup.IsOpen=false;SyncJira(JiraButton,new());});
                    load.Foreground=Paint("Brand");load.IsEnabled=JiraButton.IsEnabled;body.Children.Add(load);
                }
                updateHeader=VersionSection(body,options,field,selected,choices.Count);
            }
            else
            {
                var caption=Text(field,13,"Muted",true);caption.Margin=new Thickness(0,13,0,4);body.Children.Add(caption);
                body.Children.Add(options);
            }
            var ordered=versions?choices.OrderByDescending(x=>x.Key,VersionOrder):choices.OrderBy(x=>x.Key);
            foreach(var (value,count) in ordered)
                AddOption(options,JiraRow.Label(value),selected.Contains(value),count,on=>{
                    JiraState.Filters[field]=selected;
                    if(on)selected.Add(value);else selected.Remove(value);
                    updateHeader?.Invoke();
                });
        }
        return popup;
    }

    static readonly IComparer<string> VersionOrder=Comparer<string>.Create((left,right)=>
        CultureInfo.CurrentCulture.CompareInfo.Compare(left,right,CompareOptions.NumericOrdering|CompareOptions.IgnoreCase));

    static Action VersionSection(StackPanel body,StackPanel options,string field,HashSet<string> selected,int total)
    {
        var area=new StackPanel{Visibility=selected.Count>0?Visibility.Visible:Visibility.Collapsed};
        var line=new DockPanel();
        var arrow=Text("",10,"Muted");arrow.FontFamily=new FontFamily("Segoe Fluent Icons");arrow.Margin=new Thickness(0,0,8,0);
        line.Place(arrow,System.Windows.Controls.Dock.Left);
        var count=Text("",12,"Muted");line.Place(count,System.Windows.Controls.Dock.Right);
        line.Children.Add(Text(field,13,"Ink",true));
        var toggle=new Button{Content=line,Padding=new Thickness(9,7,9,7),Margin=new Thickness(0,6,0,0),
            HorizontalContentAlignment=HorizontalAlignment.Stretch,IsEnabled=total>0};
        AutomationProperties.SetName(toggle,field);
        void Update()
        {
            arrow.Text=area.Visibility==Visibility.Visible?"\uE70D":"\uE76C";
            toggle.Background=Paint(selected.Count>0?"Tint":"Quiet");
            count.Text=selected.Count>0?$"{selected.Count} из {total}":total.ToString();
            toggle.ToolTip=selected.Count>0?string.Join(", ",selected.Select(JiraRow.Label)):field;
        }
        toggle.Click+=(_,_)=>{
            area.Visibility=area.Visibility==Visibility.Visible?Visibility.Collapsed:Visibility.Visible;
            Update();
        };
        body.Children.Add(toggle);body.Children.Add(area);
        if(total>4)
        {
            var search=Box();search.FontSize=13;
            AutomationProperties.SetName(search,"Поиск версии · "+field);
            var hint=Text("Поиск версии",12,"Muted");hint.IsHitTestVisible=false;hint.Margin=new Thickness(11,0,0,0);
            var input=new Grid{Margin=new Thickness(0,7,0,4)};
            input.Children.Add(search);input.Children.Add(hint);area.Children.Add(input);
            var empty=Text("Версия не найдена",12,"Muted");empty.Visibility=Visibility.Collapsed;
            area.Children.Add(empty);
            search.TextChanged+=(_,_)=>{
                var term=search.Text.Trim();
                hint.Visibility=search.Text.Length==0?Visibility.Visible:Visibility.Collapsed;
                bool any=false;
                foreach(var option in options.Children.OfType<CheckBox>())
                {
                    bool match=AutomationProperties.GetName(option).Contains(term,StringComparison.OrdinalIgnoreCase);
                    any|=match;option.Visibility=match?Visibility.Visible:Visibility.Collapsed;
                }
                empty.Visibility=any?Visibility.Collapsed:Visibility.Visible;
            };
        }
        area.Children.Add(options);Update();return Update;
    }
}
