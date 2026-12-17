using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using VibeCoder.Runtime;

namespace VibeCoder.Client;

public sealed partial class WorkspaceView
{
    void RenderJira(StackPanel sidebar,Issue[] issues)
    {
        var search=Field("Ключ, название, описание");
        var rows=Stack();
        var filters=new WrapPanel();
        var count=Single("",13,Muted);
        string[] Versions(Issue item)=>[..(item.Meta?.Versions??[]),..(item.Meta?.FixVersions??[])];
        ComboBox Filter(string title,IEnumerable<string?> values)
        {
            var options=values.OfType<string>().Where(x=>x!="").Distinct().Order().ToArray();
            var select=Select([title,..options]);
            select.IsVisible=options.Length>0;select.MaxWidth=208;select.Margin=new Thickness(0,0,6,5);
            filters.Children.Add(select);
            return select;
        }
        var projectFilter=Filter("Все проекты",issues.Select(x=>x.Meta?.Project??x.Key.Split('-')[0]));
        var statusFilter=Filter("Все статусы",issues.Select(x=>x.Status));
        var priority=Filter("Приоритет",issues.Select(x=>x.Meta?.Priority));
        var versionFilter=Filter("Все версии",issues.SelectMany(Versions));
        void Open(Issue issue)
        {
            var meta=issue.Meta;
            var details=Stack(Text(issue.Title,20,Ink,true),Text(issue.Status,14,Accent,true));
            void Fact(string label,string? value)
            {
                if(!string.IsNullOrWhiteSpace(value))details.Children.Add(Columns("112,*",Text(label,13,Muted),Text(value,13,Ink,true)));
            }
            Fact("Проект",meta?.Project);Fact("Тип",meta?.Type);Fact("Приоритет",meta?.Priority);
            Fact("Исполнитель",meta?.Assignee);Fact("Версии",string.Join(", ",Versions(issue).Distinct()));
            Fact("Обновлено",meta?.Updated);
            var actions=new WrapPanel();
            actions.Children.Add(Mini("Копировать",()=>_=Run(async ()=>{
                if(TopLevel.GetTopLevel(this)?.Clipboard is {} clipboard)await clipboard.SetTextAsync(issue.Key+" "+issue.Title+"\n"+issue.Body);
            })));
            if(state?.Observer==false)
            {
                actions.Children.Add(Mini("В заметку",()=>host.NoteFrom(issue.Key+" "+issue.Title,issue.Body)));
                foreach(string agent in Protocol.Agents)
                    actions.Children.Add(Mini("В "+agent,()=>host.DraftFor(agent,issue.Key+" "+issue.Title+"\n\n"+issue.Body,issue.Key)));
            }
            details.Children.Add(actions);
            details.Children.Add(new Border{Height=1,Background=Divider});
            details.Children.Add(Formatted(issue.Body));Display(issue.Key,details);
        }
        bool Matches(ComboBox selection,string? value)=>selection.SelectedIndex<=0||selection.SelectedItem as string==value;
        void Draw()
        {
            rows.Children.Clear();sidebar.Children.Clear();
            var data=issues.Where(i=>Matches(projectFilter,i.Meta?.Project??i.Key.Split('-')[0])&&Matches(statusFilter,i.Status)&&
                Matches(priority,i.Meta?.Priority)&&(versionFilter.SelectedIndex<=0||Versions(i).Contains(versionFilter.SelectedItem as string))&&
                (i.Key+" "+i.Title+" "+i.Body).Contains(search.Text?.Trim()??"",StringComparison.OrdinalIgnoreCase)).ToArray();
            count.Text=data.Length+" из "+issues.Length;
            sidebar.Children.Add(ToolButton(Text("Все задачи",14,Accent,true),"К списку задач",BackToOverview));
            foreach(var group in data.GroupBy(x=>x.Status))
            {
                var heading=group.Key+"  ·  "+group.Count();
                rows.Children.Add(Text(heading,14,Accent,true));sidebar.Children.Add(Text(heading,13,Muted,true));
                foreach(var task in group)
                {
                    sidebar.Children.Add(Item(task.Key,task.Title,()=>Open(task)));
                    var button=Item(task.Key+"    "+task.Title,string.Join("  ·  ",new[]{task.Meta?.Priority,task.Meta?.Assignee,string.Join(", ",Versions(task).Distinct())}.Where(v=>!string.IsNullOrWhiteSpace(v))),()=>Open(task));
                    button.Background=BackgroundColor;rows.Children.Add(button);
                }
            }
            if(data.Length==0)rows.Children.Add(Text("Нет задач по выбранным условиям",14,Muted));
        }
        search.TextChanged+=(_,_)=>Draw();
        foreach(ComboBox filter in filters.Children)filter.SelectionChanged+=(_,_)=>Draw();
        overview=Rows("Auto,Auto,Auto,*",Columns("*,Auto",Text("Мои задачи Jira",18,Ink,true),count),search,filters,Scroll(rows));
        Draw();
        if(selected!=""&&issues.FirstOrDefault(x=>x.Id==selected) is {} linked)Open(linked);
        else if(repositoryView==null)RepositoryDetail();
    }
    void NoteFrom(string title,string body)
    {
        var note=NewTab(false,1,true);
        note.edits["note-new"]=(title.Short(130),body,"");note.DrawDetail();
    }
    void DraftFor(string provider,string text,string ticket="")
    {
        var view=NewTab(false,0,true,provider);
        view.draftTicket=ticket;view.drafts["new"]=text;view.DrawDetail();
    }
}
