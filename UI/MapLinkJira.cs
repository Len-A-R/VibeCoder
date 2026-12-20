using VibeCoder.Runtime;
#if WINDOWS
using System.Windows.Input;
using Element=System.Windows.FrameworkElement;
#else
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Controls.Primitives;
using Element=Avalonia.Controls.Control;
#endif

namespace VibeCoder;

// Jira forms of a map. Requests go to the computer that owns the project and use its Jira connection.
// Nothing here changes an issue without a button pressed by the user.
internal sealed partial class AnswerMapPane
{
    static string lastProject="",lastType="";

    ComboBox Choice(string title,IEnumerable<string> items,int selected)
    {
        var list=new ComboBox{ItemsSource=items.ToArray(),SelectedIndex=selected,FontSize=12.5,MinHeight=31,
            HorizontalAlignment=HorizontalAlignment.Stretch,Margin=new Thickness(3,2,3,6),MaxDropDownHeight=300};
#if WINDOWS
        System.Windows.Automation.AutomationProperties.SetName(list,title);
#else
        Avalonia.Automation.AutomationProperties.SetName(list,title);
#endif
        return list;
    }
    TextBox Area(string title,string value,int max,double height)
    {
        var box=Input(title,value,max);
        box.AcceptsReturn=true;box.TextWrapping=TextWrapping.Wrap;box.Height=height;box.VerticalContentAlignment=VerticalAlignment.Top;
#if WINDOWS
        box.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;
#endif
        return box;
    }

    // Returns a reader of the entered value. A required field that the form cannot edit is reported, not guessed.
    Func<JiraValue?> FieldEditor(StackPanel form,JiraField field)
    {
        form.Children.Add(Label(field.Name+(field.Required?" *":"")));
        switch(field.Kind)
        {
            case "option" or "options" or "cascade" when field.Options is {Length:>0} options:
                var list=Choice(field.Name,options.Select(o=>o.Name),-1);form.Children.Add(list);
                return ()=>list.SelectedIndex<0?null:new(field.Id,field.Kind,options[list.SelectedIndex].Id);
            case "text":
                var area=Area(field.Name,"",32000,70);form.Children.Add(area);
                return ()=>string.IsNullOrWhiteSpace(area.Text)?null:new(field.Id,field.Kind,area.Text);
            case "string" or "number" or "date" or "datetime" or "labels" or "user" or "users" or "group" or "groups" or "issue":
                string hint=field.Kind switch{"date"=>"ГГГГ-ММ-ДД","datetime"=>"ГГГГ-ММ-ДД ЧЧ:ММ","user" or "users"=>"Имя пользователя Jira",
                    "labels"=>"Метки через пробел","group"=>"Название группы Jira","groups"=>"Группы Jira через запятую","issue"=>"Ключ задачи, например OKP-1",_=>""};
                var input=Input(hint==""?field.Name:field.Name+" ("+hint+")","",2000);
#if !WINDOWS
                input.Watermark=hint;
#endif
                form.Children.Add(input);
                return ()=>string.IsNullOrWhiteSpace(input.Text)?null:new(field.Id,field.Kind,input.Text.Trim());
            default:
                // A type the form does not know. The value goes to Jira exactly as typed, in the format of its REST API.
                form.Children.Add(Label("Тип поля не поддерживается формой. Введите значение в формате JSON REST API Jira, например {\"id\":\"10001\"} или \"текст\"."));
                var raw=Area(field.Name+" (JSON)","",8000,52);form.Children.Add(raw);
                return ()=>string.IsNullOrWhiteSpace(raw.Text)?null:new(field.Id,"json",raw.Text.Trim());
        }
    }

    string IssueDescription(int node)
    {
        var item=Scene.Map.Nodes[node];
        var style=Scene.State.Styles.GetValueOrDefault(node);
        var parts=new List<string>();
        if(style?.Comment is {Length:>0} note)parts.Add(note.Trim());
        string content=Scene.Map.Excerpt(item).Trim();
        if(content!=""&&content!=item.Title.Trim()&&content!=item.EditTitle.Trim())parts.Add(content);
        var children=item.Children.Where(c=>!Scene.Map.Nodes[c].Omitted).Select(c=>"* "+Scene.Map.Nodes[c].Title.ReplaceLineEndings(" ").Trim()).ToArray();
        if(children.Length>0)parts.Add(string.Join("\n",children));
        return string.Join("\n\n",parts).Short(8000);
    }

    internal void CreateIssue(int node)
    {
        if(Blocked||Links==null||!Scene.Writable)return;
        var form=Sheet("Создать задачу Jira",560);
        var dialog=overlay;
        form.Children.Add(Label("Узел: "+Scene.Map.Nodes[node].Title.Short(70)));
        var status=Label("Загрузка проектов Jira…");form.Children.Add(status);
        var summary=Input("Название задачи",Scene.Map.Nodes[node].Title.ReplaceLineEndings(" ").Trim().Short(255),255);
        var description=Area("Описание",IssueDescription(node),32000,110);
        var body=new StackPanel();form.Children.Add(body);
        var error=Label("","Error");form.Children.Add(error);
        // One token for the whole form. A second click or a retry after a lost reply cannot create a second issue.
        string token=Guid.NewGuid().ToString("N");
        JiraForm? meta=null;
        ComboBox? priority=null,version=null;
        string assignee="";
        var custom=new List<(JiraField Field,Func<JiraValue?> Read)>();
        string created="";
        int request=0;
        Button create=null!,anew=null!;
        create=Tool("Создать","Создать задачу в Jira и привязать её к узлу",()=>_=Submit(),true);
        // Shown only when Jira did not confirm the creation. A new token is a new request: the user decides it, never a retry.
        anew=Tool("Создать заново","Отправить в Jira новую задачу. Сначала убедитесь, что прежняя попытка её не создала",()=>{
            token=Guid.NewGuid().ToString("N");
            create.Content="Создать";
            _=Submit();
        });
        Show(anew,false);
        var row=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right};
        row.Children.Add(Tool("Отмена","Закрыть без создания задачи",CloseOverlay));row.Children.Add(anew);row.Children.Add(create);
        form.Children.Add(row);
        create.IsEnabled=false;

        async Task Load(string project,string type)
        {
            int turn=++request;
            create.IsEnabled=false;error.Text="";status.Text="Загрузка полей задачи…";
            try
            {
                var loaded=(await LinkCall(new("link-jira-form",Link:new(Project:project,Type:type)))).Link?.Form
                    ??throw new IOException("Компьютер не вернул сведения о проектах Jira.");
                if(turn!=request||dialog!=overlay)return;
                if(loaded.Project==""&&project==""&&loaded.Projects.Length>0)
                {
                    await Load(loaded.Projects.Any(p=>p.Id==lastProject)?lastProject:loaded.Projects[0].Id,lastType);return;
                }
                meta=loaded;Build();
                status.Text=loaded.Projects.Length==0?"В Jira нет проектов, доступных для создания задач.":"";
                create.IsEnabled=loaded.Project!="";
            }
            catch(Exception ex) when(Expected(ex)){if(turn==request&&dialog==overlay){status.Text="";error.Text=ex.Message.Short(260);}}
        }
        void Build()
        {
            body.Children.Clear();custom.Clear();priority=version=null;assignee="";
            var f=meta!;
            var projects=Choice("Проект",f.Projects.Select(p=>p.Id+" · "+p.Name),Array.FindIndex(f.Projects,p=>p.Id==f.Project));
            projects.SelectionChanged+=(_,_)=>{
                if(projects.SelectedIndex>=0&&f.Projects[projects.SelectedIndex].Id!=f.Project)_=Load(f.Projects[projects.SelectedIndex].Id,"");
            };
            var types=Choice("Тип задачи",f.Types.Select(t=>t.Name),Array.FindIndex(f.Types,t=>t.Id==f.Type));
            types.SelectionChanged+=(_,_)=>{
                if(types.SelectedIndex>=0&&f.Types[types.SelectedIndex].Id!=f.Type)_=Load(f.Project,f.Types[types.SelectedIndex].Id);
            };
            var projectColumn=new StackPanel();projectColumn.Children.Add(Label("Проект"));projectColumn.Children.Add(projects);
            var typeColumn=new StackPanel();typeColumn.Children.Add(Label("Тип"));typeColumn.Children.Add(types);
            body.Children.Add(Columns((projectColumn,1.4),(typeColumn,1)));
            body.Children.Add(Label("Название *"));body.Children.Add(summary);
            body.Children.Add(Label("Описание"));body.Children.Add(description);
            var left=new StackPanel();var right=new StackPanel();
            if(f.Screen.Contains("priority")&&f.Priorities.Length>0)
            {
                left.Children.Add(Label("Приоритет"));
                left.Children.Add(priority=Choice("Приоритет",f.Priorities.Select(p=>p.Name).Prepend("По умолчанию"),0));
            }
            if(f.Screen.Contains("fixVersions")&&f.Versions.Length>0)
            {
                right.Children.Add(Label("Версия"));
                right.Children.Add(version=Choice("Версия",f.Versions.Select(v=>v.Name).Prepend("Не указана"),0));
            }
            if(left.Children.Count+right.Children.Count>0)body.Children.Add(Columns((left,1),(right,1)));
            if(f.Screen.Contains("assignee"))
            {
                body.Children.Add(Label("Исполнитель"));
                var person=Input("Имя исполнителя для поиска","",100);
#if !WINDOWS
                person.Watermark="Начните вводить имя. Пусто — по правилам проекта";
#endif
                var people=new WrapPanel();
                body.Children.Add(person);body.Children.Add(people);
                bool chosen=false;
                var find=Debounce(async ()=>{
                    string text=person.Text?.Trim()??"";
                    if(chosen||dialog!=overlay)return;
                    people.Children.Clear();
                    if(text.Length<2)return;
                    try
                    {
                        var users=(await LinkCall(new("link-jira-users",Link:new(Project:f.Project,Text:text)))).Link?.Users??[];
                        if(dialog!=overlay||text!=(person.Text?.Trim()??""))return;
                        foreach(var user in users.Take(8))
                            people.Children.Add(Tool(user.Name,user.Detail==""?user.Name:user.Detail,()=>{
                                chosen=true;assignee=user.Id;person.Text=user.Name;people.Children.Clear();chosen=false;
                            }));
                        if(users.Length==0)people.Children.Add(Label("Исполнители не найдены."));
                    }
                    catch(Exception ex) when(Expected(ex)){people.Children.Add(Label(ex.Message.Short(160),"Error"));}
                });
                person.TextChanged+=(_,_)=>{if(!chosen){assignee="";find();}};
            }
            foreach(var field in f.Fields)custom.Add((field,FieldEditor(body,field)));
        }
        async Task Submit()
        {
            if(editorBusy||meta==null)return;
            error.Text="";
            if(created!=""){await Attach();return;}
            string title=summary.Text?.ReplaceLineEndings(" ").Trim()??"";
            if(title==""){error.Text="Введите название задачи.";summary.Focus();return;}
            var values=new List<JiraValue>();
            foreach(var (field,read) in custom)
            {
                var value=read();
                if(value==null&&field.Required){error.Text="Заполните поле «"+field.Name+"».";return;}
                if(value!=null)values.Add(value);
            }
            var draft=new JiraDraft(meta.Project,meta.Type,title,description.Text??"",
                priority is {SelectedIndex:>0}?meta.Priorities[priority.SelectedIndex-1].Id:"",assignee,
                version is {SelectedIndex:>0}?[meta.Versions[version.SelectedIndex-1].Id]:null,values.ToArray());
            editorBusy=true;create.IsEnabled=anew.IsEnabled=false;status.Text="Создание задачи…";
            try
            {
                var reply=(await LinkCall(new("link-jira-create",Accept:true,Link:new(Token:token,Draft:draft)))).Link;
                if(reply is {Conflict:true,Issue:null})
                {
                    status.Text="";error.Text=reply.Notice.Short(400);
                    create.Content="Проверить ещё раз";Show(anew,true);
                    return;
                }
                var issue=reply?.Issue??throw new IOException("Компьютер не подтвердил создание задачи.");
                created=issue.Key;lastProject=meta.Project;lastType=meta.Type;
                status.Text="Создана задача "+created+".";Show(anew,false);
            }
            catch(Exception ex) when(Expected(ex)){status.Text="";error.Text=ex.Message.Short(320);return;}
            finally{editorBusy=false;create.IsEnabled=anew.IsEnabled=true;}
            await Attach();
        }
        async Task Attach()
        {
            string title=summary.Text?.ReplaceLineEndings(" ").Trim().Short(120)??"";
            if(await Bind(node,new(MapBinding.NewId(),"jira",created,title),null,error)){_=RefreshLinks(false);return;}
            // The issue exists. Only the binding is retried, never the creation.
            error.Text="Задача "+created+" создана, но привязать её не удалось: "+error.Text;
            create.Content="Привязать "+created;
            body.IsEnabled=false;
        }
        _=Load(lastProject,lastType);
    }

    // How long ago Jira saw a change: «5 мин назад», «вчера», «12.03.2026».
    static string Ago(string updated)
    {
        var text=System.Text.RegularExpressions.Regex.Replace(updated??"",@"([+-]\d{2})(\d{2})$","$1:$2");
        if(!DateTimeOffset.TryParse(text,System.Globalization.CultureInfo.InvariantCulture,System.Globalization.DateTimeStyles.None,out var at))return "";
        var span=DateTimeOffset.Now-at;
        if(span.TotalMinutes<1)return "только что";
        if(span.TotalHours<1)return (int)span.TotalMinutes+" мин назад";
        if(span.TotalDays<1)return (int)span.TotalHours+" ч назад";
        if(at.LocalDateTime.Date==DateTime.Today.AddDays(-1))return "вчера";
        if(span.TotalDays<7)return (int)Math.Ceiling(span.TotalDays)+" дн. назад";
        return at.LocalDateTime.ToString("dd.MM.yyyy");
    }
    // Issue types look like in Jira: a red bug, a blue task, a green story, a purple epic.
    static Element IssueTypeIcon(string type)
    {
        string kind=type.ToLowerInvariant();
        var (tone,mark)=kind switch{
            _ when kind.Contains("ошиб")||kind.Contains("bug")||kind.Contains("дефект")=>("#E5484D","M8,5.2 A2.8,2.8 0 1 1 7.99,5.2 Z"),
            _ when kind.Contains("подзад")||kind.Contains("sub")=>("#0090FF","M4.5,4.5 H8.5 V8.5 H4.5 Z M7.5,7.5 H11.5 V11.5 H7.5 Z"),
            _ when kind.Contains("истор")||kind.Contains("story")=>("#30A46C","M5,4 H11 V12.5 L8,10 L5,12.5 Z"),
            _ when kind.Contains("эпик")||kind.Contains("epic")=>("#8E4EC6","M9,3 L5,9 H8 L7,13 L11,7 H8 Z"),
            _ when kind.Contains("задач")||kind.Contains("task")=>("#3E63DD","M4.6,8.2 L7,10.6 L11.4,5.6"),
            _=>("#7C8A96","M5,8 H11")};
        var icon=new Grid{Width=16,Height=16};
        icon.Children.Add(Shape("M3,1.5 H13 A1.5,1.5 0 0 1 14.5,3 V13 A1.5,1.5 0 0 1 13,14.5 H3 A1.5,1.5 0 0 1 1.5,13 V3 A1.5,1.5 0 0 1 3,1.5 Z",Tone(tone),null));
        bool filled=mark.EndsWith('Z');
        icon.Children.Add(Shape(mark,filled?Tone("#FFFFFF"):null,Tone("#FFFFFF"),filled?.6:1.6));
#if WINDOWS
        System.Windows.Controls.ToolTipService.SetToolTip(icon,type==""?"Задача":type);
#else
        ToolTip.SetTip(icon,type==""?"Задача":type);
#endif
        return icon;
    }
    // A status lozenge coloured by its Jira category: grey to do, blue in progress, green done.
    Border StatusPill(string status,string category)
    {
        string tone=category switch{"indeterminate"=>"#3E63DD","done"=>"#30A46C",_=>"#687076"};
        var text=new TextBlock{Text=status.ToUpperInvariant(),FontSize=10.5,Foreground=Tone(tone),TextWrapping=TextWrapping.NoWrap,
#if WINDOWS
            FontWeight=FontWeights.SemiBold
#else
            FontWeight=FontWeight.SemiBold
#endif
        };
        return new Border{Child=text,Background=Tone(tone,34),CornerRadius=new CornerRadius(4),Padding=new Thickness(6,1,6,1),
            Margin=new Thickness(8,0,0,0),VerticalAlignment=VerticalAlignment.Center};
    }
    Button IssueRow(IssueLink issue,bool bound,Action pick)
    {
        var grid=new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
        var icon=IssueTypeIcon(issue.Type);icon.VerticalAlignment=VerticalAlignment.Top;icon.Margin=new Thickness(0,2,9,0);
        grid.Children.Add(icon);
        var body=new StackPanel();SetColumn(body,1);grid.Children.Add(body);
        var head=new Grid();
        head.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        head.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
        head.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        var line=new StackPanel{Orientation=Orientation.Horizontal};
        var key=Label(issue.Key,"Brand",true);key.Margin=new Thickness(0);key.TextWrapping=TextWrapping.NoWrap;key.VerticalAlignment=VerticalAlignment.Center;
        line.Children.Add(key);
        if(issue.Status!="")line.Children.Add(StatusPill(issue.Status,issue.Category));
        if(bound)
        {
            var mark=Label("✓ уже привязана","Brand");mark.Margin=new Thickness(8,0,0,0);mark.FontSize=11.5;mark.VerticalAlignment=VerticalAlignment.Center;
            line.Children.Add(mark);
        }
        head.Children.Add(line);
        string when=Ago(issue.Updated);
        var meta=Label(string.Join("  ·  ",new[]{issue.Assignee,when}.Where(t=>t!="")));
        meta.Margin=new Thickness(10,0,0,0);meta.FontSize=11.5;meta.TextWrapping=TextWrapping.NoWrap;meta.TextTrimming=TextTrimming.CharacterEllipsis;
        meta.VerticalAlignment=VerticalAlignment.Center;meta.HorizontalAlignment=HorizontalAlignment.Right;
        SetColumn(meta,2);head.Children.Add(meta);
        body.Children.Add(head);
        var title=Label(issue.Title.ReplaceLineEndings(" "),"Ink");title.FontSize=13;title.Margin=new Thickness(0,3,0,0);
        title.TextTrimming=TextTrimming.CharacterEllipsis;
#if WINDOWS
        title.MaxHeight=38;
#else
        title.MaxLines=2;
#endif
        body.Children.Add(title);
        var row=Tool("",issue.Key+"  ·  "+issue.Title.Short(200)+(bound?"  ·  уже привязана":""),pick);
        row.Content=grid;row.HorizontalAlignment=HorizontalAlignment.Stretch;row.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        row.Padding=new Thickness(10,7,10,7);row.Margin=new Thickness(0,1,6,1);
        row.IsEnabled=!bound;
        return row;
    }

    internal void IssuePicker(int node,MapBinding? replace=null)
    {
        if(Blocked||Links==null||!Scene.Writable)return;
        var form=Sheet("Привязать задачу Jira к узлу «"+Scene.Map.Nodes[node].Title.Short(40)+"»",620);
        var dialog=overlay;
        var search=Input("Ключ задачи или текст","",200);
        form.Children.Add(SearchBox(search,"Ключ задачи или слова из названия, например OKP-14598"));
        bool scoped=true;
        Action<bool>? onScope=null;
        var mine=Tool("По фильтру из настроек","Искать только среди задач фильтра JQL из настроек",()=>onScope?.Invoke(true),true);
        var all=Tool("Во всём Jira","Искать среди всех доступных задач",()=>onScope?.Invoke(false));
        var status=Label("Загрузка задач…");status.VerticalAlignment=VerticalAlignment.Center;status.Margin=new Thickness(0,3,3,3);
        var scopes=new StackPanel{Orientation=Orientation.Horizontal};scopes.Children.Add(mine);scopes.Children.Add(all);
        var bar=Columns((status,1),(scopes,0));bar.Margin=new Thickness(0,0,0,4);
        form.Children.Add(bar);
        var rows=new StackPanel();
        form.Children.Add(Scroller(rows,Math.Clamp(Scene.ViewHeight-300,180,420)));
        var error=Label("","Error");form.Children.Add(error);
        int request=0;
        void Scope(bool only)
        {
            if(scoped==only)return;
            scoped=only;
            mine.Background=color(only?"Tint":"Paper");mine.Foreground=color(only?"Brand":"Ink");
            all.Background=color(only?"Paper":"Tint");all.Foreground=color(only?"Ink":"Brand");
            _=Load();
        }
        async Task Load()
        {
            int turn=++request;
            string text=search.Text?.Trim()??"";
            status.Text="Поиск…";error.Text="";
            try
            {
                var found=(await LinkCall(new("link-issues",Link:new(Text:text,Scoped:scoped)))).Link?.Issues??[];
                if(turn!=request||dialog!=overlay)return;
                rows.Children.Clear();
                foreach(var issue in found)
                {
                    bool bound=BindingsOf(node).Any(b=>b.Kind=="jira"&&b.Target.Equals(issue.Key,StringComparison.OrdinalIgnoreCase)&&b.Id!=replace?.Id);
                    rows.Children.Add(IssueRow(issue,bound,()=>_=Bind(node,new(MapBinding.NewId(),"jira",issue.Key,issue.Title.ReplaceLineEndings(" ").Short(120)),replace,error)));
                }
                status.Text=found.Length==0?(text==""?"Задач нет.":"Ничего не найдено. Попробуйте ключ задачи или другие слова."+(scoped?" Или ищите во всём Jira.":"")):
                    (text==""?"Недавно обновлённые":"Найдено")+" · "+found.Length;
            }
            catch(Exception ex) when(Expected(ex)){if(turn==request&&dialog==overlay){status.Text="";rows.Children.Clear();error.Text=ex.Message.Short(260);}}
        }
        onScope=Scope;
        var find=Debounce(Load,380);
        search.TextChanged+=(_,_)=>find();
        search.KeyDown+=(_,e)=>{
            if(e.Key==Key.Enter){e.Handled=true;_=Load();}
            // Down moves into the list, so a found issue is bound with the keyboard alone.
            else if(e.Key==Key.Down&&rows.Children.OfType<Button>().FirstOrDefault(b=>b.IsEnabled) is {} first){e.Handled=true;first.Focus();}
        };
        search.Focus();
        _=Load();
    }

    // The list of actions is read from the issue's own workflow every time. Nothing is assumed about statuses.
    internal void MoveIssue(MapBinding binding)
    {
        if(Blocked||Links==null||!Scene.Writable)return;
        var form=Sheet("Изменить статус · "+binding.Target,460);
        var dialog=overlay;
        var status=Label("Запрос доступных переходов…");form.Children.Add(status);
        var body=new StackPanel();form.Children.Add(body);
        var error=Label("","Error");form.Children.Add(error);
        IssueLink? issue=null;
        void List(JiraMove[] moves)
        {
            body.Children.Clear();
            status.Text=issue!.Title.Short(90)+"\nТекущий статус: "+issue.Status;
            if(moves.Length==0)body.Children.Add(Label("Для этой задачи нет доступных вам переходов."));
            foreach(var move in moves)
                body.Children.Add(ListRow(move.Name,"→ "+move.Status+(move.Fields.Length>0?"  ·  потребуются поля":""),()=>{
                    if(move.Fields.Length==0)_=Run(move,[]);else Fields(move);
                }));
        }
        void Fields(JiraMove move)
        {
            body.Children.Clear();
            status.Text=move.Name+" → "+move.Status;
            var readers=move.Fields.Select(f=>(Field:f,Read:FieldEditor(body,f))).ToArray();
            var row=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right};
            row.Children.Add(Tool("Назад","Вернуться к списку переходов",()=>_=Load()));
            row.Children.Add(Tool("Выполнить","Изменить статус задачи в Jira",()=>{
                var values=new List<JiraValue>();
                foreach(var (field,read) in readers)
                {
                    var value=read();
                    if(value==null&&field.Required){error.Text="Заполните поле «"+field.Name+"».";return;}
                    if(value!=null)values.Add(value);
                }
                _=Run(move,values.ToArray());
            },true));
            body.Children.Add(row);
        }
        async Task Run(JiraMove move,JiraValue[] values)
        {
            if(editorBusy||issue==null)return;
            editorBusy=true;body.IsEnabled=false;error.Text="";
            try
            {
                var reply=(await LinkCall(new("link-jira-move",Accept:true,Link:new(Key:binding.Target,Move:move.Id,Expected:issue.Status,Fields:values)))).Link;
                if(dialog!=overlay)return;
                if(reply?.Issue!=null)issue=reply.Issue;
                _=RefreshLinks(false);
                if(reply?.Conflict==true)
                {
                    // Someone changed the issue first. Show the fresh state and let the user decide again.
                    error.Text=reply.Notice;
                    editorBusy=false;body.IsEnabled=true;
                    if(reply.Moves!=null)List(reply.Moves);else await Load();
                    return;
                }
                editorBusy=false;
                CloseOverlay();
            }
            catch(Exception ex) when(Expected(ex)){error.Text=ex.Message.Short(320);}
            finally{editorBusy=false;body.IsEnabled=true;}
        }
        async Task Load()
        {
            try
            {
                string kept=error.Text??"";
                error.Text=kept.StartsWith("Статус задачи уже")||kept.StartsWith("Этот переход")?kept:"";
                var reply=(await LinkCall(new("link-jira-moves",Link:new(Key:binding.Target)))).Link;
                if(dialog!=overlay||reply?.Issue==null)return;
                issue=reply.Issue;List(reply.Moves??[]);
                _=RefreshLinks(false);
            }
            catch(Exception ex) when(Expected(ex)){if(dialog==overlay){status.Text="";error.Text=ex.Message.Short(320);}}
        }
        _=Load();
    }

    void RefreshPeriod()
    {
        if(Blocked||Links==null)return;
        var form=Sheet("Автообновление сведений",400);
        form.Children.Add(Label("Как часто запрашивать у Jira статус, название, исполнителя, приоритет и версию привязанных задач. Сведения также обновляются при открытии карты и по команде «Обновить сведения»."));
        foreach(int minutes in MapLinkSettings.Choices)
        {
            var row=Tool((MapLinkSettings.Period==minutes?"✓  ":"")+MapLinkSettings.Name(minutes),MapLinkSettings.Name(minutes),()=>{
                MapLinkSettings.Period=minutes;CloseOverlay();
            });
            row.HorizontalAlignment=HorizontalAlignment.Stretch;row.HorizontalContentAlignment=HorizontalAlignment.Left;
            form.Children.Add(row);
        }
    }
}
