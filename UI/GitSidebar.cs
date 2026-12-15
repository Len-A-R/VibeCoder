using System.Windows.Automation;

namespace VibeCoder;

public partial class MainWindow
{
    string? gitFolder;
    CancellationTokenSource? gitLoad;
    GitStatus? gitStatus;
    string gitMessage="";

    void StopGitList()
    {
        gitLoad?.Cancel();gitLoad?.Dispose();gitLoad=null;
        gitFolder=null;gitStatus=null;
    }

    void RefreshGitList()
    {
        StopGitList();
        UpdateNav();
    }

    async Task LoadGitList(string folder)
    {
        StopGitList();
        gitFolder=folder;
        gitMessage="Чтение изменений…";
        gitLoad=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        var token=gitLoad.Token;
        try
        {
            var status=await Task.Run(()=>ReadGitStatus(folder,token),token);
            if(!token.IsCancellationRequested)gitStatus=status;
        }
        catch(OperationCanceledException){return;}
        catch(Exception ex)
        {
            if(token.IsCancellationRequested)return;
            gitMessage=ex is System.ComponentModel.Win32Exception {NativeErrorCode:2}
                ?"Git не найден. Установите Git и добавьте его в PATH.":ex.Message.Trim().Short();
        }
        if(!token.IsCancellationRequested)QueueNav();
    }

    static string GitGroupTitle(GitGroup group)=>group switch
    {
        GitGroup.Conflict=>"Конфликты",GitGroup.Staged=>"В индексе",
        GitGroup.Working=>"Рабочая папка",_=>"Новые файлы"
    };

    void ShowGitList(string term)
    {
        if(gitFolder!=Pref.Folder)_=LoadGitList(Pref.Folder);
        void Hint(string text)
        {
            var hint=Text(text,13,"Muted");hint.Margin=new Thickness(9,8,7,8);
            Navigation.Children.Add(hint);
        }
        if(gitStatus==null){Hint(gitMessage);return;}

        var branch=new DockPanel{Margin=new Thickness(8,3,7,6),ToolTip=gitStatus.Branch};
        branch.Place(new Image{Source=TabIcon("branch"),Width=16,Height=16,Margin=new Thickness(0,0,8,0)},System.Windows.Controls.Dock.Left);
        var name=Text(gitStatus.Branch,13.5,"Brand",true);
        name.TextWrapping=TextWrapping.NoWrap;name.TextTrimming=TextTrimming.CharacterEllipsis;
        branch.Children.Add(name);Navigation.Children.Add(branch);
        if(gitStatus.Truncated)Hint("Список изменений показан не полностью.");
        var matches=gitStatus.Changes.Where(f=>f.Path.Contains(term,StringComparison.OrdinalIgnoreCase)||
            f.From?.Contains(term,StringComparison.OrdinalIgnoreCase)==true).GroupBy(f=>f.Group).OrderBy(g=>g.Key).ToList();
        if(matches.Count==0)Hint(term==""?"Нет изменений.":"Совпадений нет.");
        foreach(var group in matches)
        {
            var title=Text(GitGroupTitle(group.Key)+"  ·  "+group.Count(),12,"Muted",true);
            title.Margin=new Thickness(8,10,5,4);
            Navigation.Children.Add(title);
            foreach(var file in group.Take(200))Navigation.Children.Add(GitRow(file));
            if(group.Count()>200)Hint("Показаны первые 200 файлов. Уточните фильтр.");
        }
    }

    Button GitRow(GitChange file)
    {
        var (status,color)=file.Code switch
        {
            'A'=>("Добавлен","Green"),'D'=>("Удалён","Error"),'R'=>("Переименован","Brand"),
            'C'=>("Скопирован","Brand"),'U'=>("Конфликт","Error"),'?'=>("Не отслеживается","Green"),
            'T'=>("Изменён тип","Warning"),_=>("Изменён","Warning")
        };
        var path=file.From==null?file.Path:file.From+" → "+file.Path;
        var tip=status+" · "+path;
        var mark=Text(file.Code.ToString(),13,color,true);
        mark.TextAlignment=TextAlignment.Center;
        var icon=new Border{Child=mark,CornerRadius=new CornerRadius(4),Background=Paint("Paper"),Height=21};
        var dir=Path.GetDirectoryName(file.Path);
        var caption=file.From!=null?"← "+file.From:string.IsNullOrEmpty(dir)?status:dir;
        var selected=Dock.ActiveContent is GitPanel panel&&panel.Selection==file;
        var row=Row(Path.GetFileName(file.Path),caption,icon,selected,()=>{
            if(file.Group==GitGroup.Untracked)OpenUntracked(file.Path);
            else OpenGit(file);
        },tip);
        row.Padding=new Thickness(7,4,6,4);
        AutomationProperties.SetName(row,tip);
        return row;
    }
}
