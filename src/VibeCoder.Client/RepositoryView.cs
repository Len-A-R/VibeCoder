using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using VibeCoder.Runtime;

namespace VibeCoder.Client;

public sealed partial class WorkspaceView
{
    static Button Mini(string title,Action click)
    {
        var b=Click(title,click);b.FontSize=12;b.Padding=new Thickness(9,6);b.MinHeight=33;
        b.Margin=new Thickness(0,0,4,4);return b;
    }
    static Control Code(string text,IBrush color)
    {
        return new SelectableTextBlock{Text=text,FontSize=12.5,LineHeight=18,Foreground=color,
            FontFamily=new FontFamily("Cascadia Mono, DejaVu Sans Mono, monospace"),TextWrapping=TextWrapping.Wrap};
    }
    string gitVersion="",gitQuery="";
    DateTime nextGitRefresh;
    int contextLines=5;

    sealed class LaneGraph : Control
    {
        readonly Revision commit;
        public LaneGraph(Revision value)
        {
            commit=value;
            int width=(value.Lines??[]).Select(e=>Math.Max(e.From,e.To)).Append(value.Lane).Max();
            Width=18+Math.Clamp(width,0,6)*10;ClipToBounds=true;
        }
        static readonly IBrush[] Colors=[Accent,Warn,Color("#9AABF4"),Color("#EE91BE")];
        static IBrush Paint(int index)=>Colors[Math.Abs(index%Colors.Length)];
        public override void Render(DrawingContext dc)
        {
            double mid=Bounds.Height/2;
            double X(int lane)=>8+lane*10;
            var center=new Point(X(commit.Lane),mid);
            var brush=Paint(commit.Color);
            if(commit.FromAbove)dc.DrawLine(new Pen(brush,1.6),new Point(center.X,0),center);
            foreach(var edge in commit.Lines??[])
            {
                var pen=new Pen(Paint(edge.Color),1.6);
                double x=X(edge.From),y=X(edge.To);
                var from=new Point(x,edge.FromCommit?mid:0);
                if(!edge.FromCommit)dc.DrawLine(pen,from,new Point(x,mid));
                dc.DrawLine(pen,new Point(x,mid),new Point(y,mid+11));
                dc.DrawLine(pen,new Point(y,mid+11),new Point(y,Bounds.Height));
            }
            dc.DrawEllipse(commit.Parents?.Length>1?Panel:brush,new Pen(brush,2),center,4,4);
        }
    }

    Control? overview;
    void RenderGit(StackPanel rows,Reply result)
    {
        var repo=result.Repo;
        rows.Children.Add(Single(result.Branch+(result.Repo?.Tracking==""?"":"   "+repo?.Tracking),14,Accent,true));
        var files=result.Changes??[];
        var controls=new WrapPanel{Margin=new Thickness(0,7,0,4)};
        if(repo is {CanWrite:true})
        {
            void Command(string name,string label,string field="",string hint="")=>
                controls.Children.Add(Mini(label,()=>ConfirmGit(label,new(name,repo.Version),field,hint,name=="commit"?repo.MergeMessage:"")));
            if(repo.Servers.Length!=0)
            {
                Command("fetch","Fetch");Command("pull","Pull","","Обновить из отслеживаемой ветки только в режиме fast-forward.");
                Command("push","Push","","Отправить коммиты в отслеживаемую ветку без принудительной перезаписи.");
            }
            if(files.Any(f=>f.Group=="Staged")||repo.Operation=="merge")
                Command("commit","Коммит","Сообщение коммита","В коммит войдут все подготовленные изменения.");
            if(repo.Operation is "rebase" or "cherry-pick" or "revert")Command("continue","Продолжить "+repo.Operation);
            if(repo.Operation=="")
            {
                Command("branch","+ Ветка","Имя новой ветки");
                Command("tag","+ Тег","Имя тега");
                if(files.Length>0)Command("stash","Stash","Описание","Отложить изменения отслеживаемых файлов.");
            }
        }
        else rows.Children.Add(Text("Просмотр",12,Muted));
        rows.Children.Add(controls);
        foreach(var group in files.GroupBy(f=>f.Group))
        {
            var title=group.Key switch{"Conflict"=>"Конфликты","Staged"=>"В индексе","Untracked"=>"Новые файлы",_=>"Вне индекса"};
            rows.Children.Add(Text(title+"  ·  "+group.Count(),13,Muted,true));
            foreach(var file in group)
                rows.Children.Add(Item(Path.GetFileName(file.Path),file.Path,()=>_=Run(()=>ShowPatch(file,repo))));
        }
        if(files.Length==0)rows.Children.Add(Text("Нет локальных изменений",13,Muted));
        if(repo!=null)
        {
            var refs=new StackPanel{Spacing=3};
            void Group(string label,string[] names,Action<string> choose)
            {
                if(names.Length==0)return;
                var children=new StackPanel();
                var expander=new Expander{Header=label+"  ·  "+names.Length,Content=children,HorizontalAlignment=HorizontalAlignment.Stretch};
                expander.Expanded+=(_,_)=>{
                    if(children.Children.Count!=0)return;
                    foreach(var name in names)children.Children.Add(Item(label=="Stash"?name[41..]:name,label,()=>choose(name)));
                };
                refs.Children.Add(expander);
            }
            Group("Ветки",repo.Local,name=>{
                var content=Stack(Text(name,16,Accent,true));
                if(repo.CanWrite&&result.Branch!=name)
                {
                    content.Children.Add(Click("Переключиться",()=>ConfirmGit("Переключиться",new("switch",repo.Version,Value:name))));
                    content.Children.Add(Click("Слить с "+result.Branch,()=>ConfirmGit("Слияние",new("merge",repo.Version,Value:name))));
                }
                Display("Ветка",content);
            });
            Group("Удалённые",repo.Remote,name=>Display("Удалённая ветка",Paragraph(name)));
            Group("Теги",repo.Tags,name=>Display("Тег",Paragraph(name)));
            Group("Stash",repo.Stashes,name=>{
                if(repo.CanWrite)ConfirmGit("Применить Stash",new("apply",repo.Version,Hash:name.Split(' ')[0]),"",name);
                else Display("Stash",Paragraph(name));
            });
            rows.Children.Add(refs);
        }
        rows.Children.Insert(1,ToolButton(Row(Glyph(2,Accent),Text("Все коммиты",13,Accent,true)),"Открыть граф",BackToOverview));
        var commits=result.Revisions??[];
        var filter=Field("Поиск по истории",gitQuery);
        filter.Margin=new Thickness(0,8,0,3);
        var history=Stack();history.Spacing=0;
        int search=0,load=listVersion;
        void Draw(Revision[] revisions)
        {
            history.Children.Clear();
            foreach(var rev in revisions.Take(500))
            {
                var labels=rev.Labels!=""?rev.Labels+"  ·  ":"";
                var item=Item(rev.Subject,rev.Hash+"  ·  "+labels+rev.Author,()=>_=Run(()=>CommitDetail(rev,repo)));
                item.Padding=new Thickness(7,6);
                if(!narrow)
                {
                    var subject=Stack(Single(rev.Subject,13,Ink,true),Single(labels+rev.Hash,12,rev.Labels==""?Muted:Accent));
                    subject.Spacing=3;
                    item.Content=Columns("*,128,110",subject,Single(rev.Author,12.5,Muted),Single(rev.At.ToLocalTime().ToString("dd.MM.yy  HH:mm"),12,Muted));
                }
                var graph=new LaneGraph(rev);
                Control entry=item;
                if(rev.Remote!="")
                {
                    var mark=Symbol(4,Accent);
                    mark.VerticalAlignment=VerticalAlignment.Center;
                    ToolTip.SetTip(mark,rev.Remote);
                    entry=Columns("*,Auto",item,mark);
                }
                ToolTip.SetTip(item,rev.Subject+"\n"+rev.Author+" · "+rev.At.ToLocalTime().ToString("g")+"\n"+rev.Labels);
                history.Children.Add(Columns("Auto,*",graph,entry));
            }
            if(revisions.Length>500)history.Children.Add(Text("Показано 500 совпадений. Уточните запрос.",13,Muted));
            if(history.Children.Count==0)history.Children.Add(Text("Нет совпадений",13,Muted));
        }
        async Task Search()
        {
            int current=++search;
            gitQuery=filter.Text??"";
            string term=gitQuery.Trim();
            if(term==""){Draw(commits);return;}
            await Task.Delay(360);
            if(load!=listVersion||current!=search||tab!=2)return;
            var match=await Call(new("history",Text:term));
            if(load==listVersion&&current==search&&tab==2&&match?.Revisions is {} found)Draw(found);
        }
        filter.TextChanged+=(_,_)=>{if(load==listVersion)_=Run(Search);};
        _=Run(Search);
        var heading=Columns("*,Auto",Single("Граф коммитов",18,Ink,true),ToolButton(Row(Glyph(2,Accent),Single(result.Branch,13,Accent,true)),"Ветки и изменения",()=>host.OpenSidebar(2)));
        overview=Rows("Auto,Auto,*",heading,filter,Scroll(history));
        if(repositoryView==null)RepositoryDetail();
    }
    async Task CommitDetail(Revision rev,RepoInfo? repo)
    {
        int current=++revision;
        var reply=await Call(new("commit-files",Id:rev.Full));
        if(current!=revision)return;
        var info=Stack(Text(rev.Author+"   ·   "+rev.At.ToLocalTime().ToString("g"),13,Muted),
            Code(rev.Full,Muted),Text(rev.Labels,13,Accent),Paragraph(reply?.Live??rev.Subject));
        if(repo?.CanWrite==true)
        {
            var commands=new WrapPanel();
            void Action(string operation,string label,string field="")=>commands.Children.Add(Mini(label,()=>
                ConfirmGit(label,new(operation,repo.Version,Hash:rev.Full),field,rev.Hash+"  ·  "+rev.Subject)));
            Action("branch","Новая ветка","Имя ветки");Action("tag","Новый тег","Имя тега");
            if(rev.Parents?.Length<=1){Action("cherry-pick","Cherry-pick");Action("revert","Revert");}
            info.Children.Add(commands);
        }
        foreach(var file in reply?.Changes??[])
            info.Children.Add(Item(file.Path,file.Group,()=>_=Run(()=>ShowPatch(file,repo,rev))));
        Display("Коммит "+rev.Hash,info);
    }
    void ConfirmGit(string title,GitAction action,string field="",string hint="",string initial="")
    {
        var box=action.Action=="commit"?Multiline(field,initial):Field(field);
        var body=Stack(Text(state?.Project??"",16,Accent,true),Text(hint,14,Muted),Paragraph(action.Path!=""?action.Path:action.Value));
        if(field!="")body.Children.Add(box);
        var button=Click("Подтвердить",()=>{},true);
        button.Click+=(_,_)=>_=Run(async ()=>{
            button.IsEnabled=false;
            try
            {
                var command=field==""?action:action with {Value=box.Text??""};
                int view=revision;
                var result=await Call(new("change",Git:command,Accept:true));
                if(view!=revision)return;
                if(result!=null)
                {
                    Notice(title+" · готово");repositoryView=null;Navigate(2);
                }
                else DrawRepositoryList();
            }
            finally{button.IsEnabled=true;}
        });
        body.Children.Add(Row(button,Click("Отмена",()=>Navigate(2))));
        Display(title,body);
    }
    async Task ShowPatch(Change file,RepoInfo? repo,Revision? commit=null)
    {
        int view=++revision;
        var response=await Call(new(commit==null?"diff":"commit-diff",Id:commit?.Full??"",Text:file.Path,Title:file.Group,Git:new("diff","",Context:contextLines)));
        if(view!=revision||response==null)return;
        var body=Stack(Text(file.Path,13,Muted));
        if(commit!=null)body.Children.Add(Mini("‹  "+commit.Hash,()=>_=Run(()=>CommitDetail(commit,repo))));
        else if(repo?.CanWrite==true)
        {
            bool staged=file.Group=="Staged";
            if(file.Group=="Conflict")body.Children.Add(Click("Разрешить конфликт",()=>_=Run(()=>Resolve(file,repo)),true));
            else
            {
                var caption=staged?"Убрать из индекса":"Добавить в индекс";
                body.Children.Add(Click(caption,()=>ConfirmGit(caption,new(staged?"unstage":"stage",repo.Version,file.Path,file.Group)),true));
            }
        }
        void Context(int delta)
        {
            contextLines=Math.Clamp(contextLines+delta,0,100);
            _=Run(()=>ShowPatch(file,repo,commit));
        }
        body.Children.Add(Row(Text("Контекст",13,Muted),Mini("−",()=>Context(-1)),Text(contextLines.ToString(),13,Accent),Mini("+",()=>Context(1))));
        AppendComparison(body,response.Diff,narrow);
        Display(Path.GetFileName(file.Path),body);
    }
    static void AppendComparison(StackPanel body,string value,bool narrow,string before="До",string after="После")
    {
        var patch=new StackPanel{Spacing=1};
        var rows=value.Split('\n');
        if(!narrow)body.Children.Add(Columns("*,*",Text(before,13,Muted,true),Text(after,13,Muted,true)));
        var removed=new List<string>();var added=new List<string>();
        Control Line(string line,IBrush brush,IBrush bg)=>Box(Code(line,brush),bg,3,2);
        void Flush()
        {
            for(int i=0;i<Math.Max(removed.Count,added.Count);i++)
            {
                var left=i<removed.Count?Line(removed[i],RemovedInk,Removed):new Border();
                var right=i<added.Count?Line(added[i],Accent,Tint):new Border();
                if(!narrow)patch.Children.Add(Columns("*,*",left,right));
                else
                {
                    if(i<removed.Count)patch.Children.Add(left);
                    if(i<added.Count)patch.Children.Add(right);
                }
            }
            removed.Clear();added.Clear();
        }
        bool inside=false;
        foreach(var line in rows.Take(2000))
        {
            if(line.StartsWith("@@ "))inside=true;
            if(inside&&line.StartsWith('-')){removed.Add(line);continue;}
            if(inside&&line.StartsWith('+')){added.Add(line);continue;}
            Flush();
            if(inside&&line.StartsWith(' ')&&!narrow)
                patch.Children.Add(Columns("*,*",Line(line,Ink,Panel),Line(line,Ink,Panel)));
            else if(inside||rows.Length<8||line.StartsWith("Binary"))patch.Children.Add(Line(line,Muted,Panel));
        }
        Flush();body.Children.Add(patch);
        if(rows.Length>2000)body.Children.Add(Text("Показаны первые 2 000 строк.",13,Warn));
    }
    async Task Resolve(Change file,RepoInfo repo)
    {
        int view=++revision;
        var response=await Call(new("resolve",Text:file.Path,Title:file.Group));
        if(view!=revision||response?.Conflict is not {} conflict)return;
        if(conflict.Parts.Length==0){Notice("В файле нет доступных для редактирования блоков.",true);return;}
        var answers=new string[conflict.Parts.Length];
        var edits=conflict.Parts.Select(p=>p.Draft).ToArray();
        int block=0;
        var panel=new StackPanel{Spacing=12};
        void Draw()
        {
            panel.Children.Clear();
            var part=conflict.Parts[block];
            int currentBlock=block;
            panel.Children.Add(Text(file.Path+"  ·  "+conflict.Encoding,13,Muted));
            var prev=Mini("‹",()=>{block--;Draw();});prev.IsEnabled=block>0;
            var next=Mini("›",()=>{block++;Draw();});next.IsEnabled=block+1<answers.Length;
            var progress=Text("",14,Warn,true);
            panel.Children.Add(Columns("Auto,*,Auto",prev,progress,next));
            var input=Multiline("Текст решения",edits[block]);
            input.MinHeight=130;input.MaxHeight=350;
            var status=Text("",13,Muted);
            var save=Click("Сохранить в индекс",()=>{},true);
            void Review(string? answer)
            {
                answers[block]=answer!;
                int remaining=answers.Count(x=>x==null);
                progress.Text=$"Блок {block+1} из {answers.Length}   ·   Осталось {remaining}";
                progress.Foreground=remaining==0?Accent:Warn;
                save.IsEnabled=answers.All(x=>x!=null);
                status.Text=answer==null?"Подтвердите решение блока":answer=="delete"?"Файл будет удалён":"Блок решён";
            }
            input.TextChanged+=(_,_)=>{
                if(currentBlock!=block||edits[block]==input.Text)return;
                edits[block]=input.Text??"";Review(null);
            };
            void Pick(string text,bool delete)
            {
                input.Text=text;edits[block]=text;Review(delete?"delete":"text:"+text);Draw();
            }
            Control Version(string label,string value,bool deleted)=>Stack(Text(label,13,Muted,true),Box(Code(deleted?"Файл удалён":value,Ink)),
                Mini(deleted?"Удалить файл":"Принять",()=>Pick(value,deleted)));
            var left=Version("Наша версия",part.Left,conflict.LeftDeleted);
            var right=Version("Входящая версия",part.Right,conflict.RightDeleted);
            var middle=Stack(Text("Результат",13,Accent,true),input,Mini("Готово вручную",()=>Pick(input.Text??"",false)));
            if(narrow){panel.Children.Add(left);panel.Children.Add(right);panel.Children.Add(middle);}
            else panel.Children.Add(Columns("*,*,*",left,middle,right));
            if(!conflict.LeftDeleted&&!conflict.RightDeleted)
                panel.Children.Add(Mini("Обе версии",()=>Pick(part.Left+(!part.Left.EndsWith('\n')&&part.Left!=""&&part.Right!=""?"\r\n":"")+part.Right,false)));
            Review(answers[block]);
            panel.Children.Add(status);
            save.Click+=(_,_)=>{
                var action=new GitAction("resolve",repo.Version,file.Path,file.Group,Hash:conflict.Token,Decisions:answers,Encoding:conflict.Encoding);
                ConfirmGit(answers.Contains("delete")?"Удалить файл":"Сохранить решение",action,"","Git отметит конфликт решённым.");
            };
            panel.Children.Add(save);
            var preview=new System.Text.StringBuilder(conflict.Result);
            for(int i=answers.Length-1;i>=0;i--)
                preview.Remove(conflict.Starts[i],conflict.Lengths[i]).Insert(conflict.Starts[i],edits[i]);
            panel.Children.Add(new Expander{Header="Результат целиком",Content=Code(preview.ToString(),Ink),HorizontalAlignment=HorizontalAlignment.Stretch});
        }
        Draw();Display("Слияние",panel);
    }
}
