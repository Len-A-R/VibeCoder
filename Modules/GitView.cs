using System.Diagnostics;
using System.Text;

namespace VibeCoder;

public partial class MainWindow
{
    readonly PageState git=new(){Id="git",Title="Изменения Git",Kind=Kind.Git};
    void ShowGit(object s,RoutedEventArgs e)=>OpenGit(null);

    enum GitGroup { Conflict, Staged, Working, Untracked }
    record GitChange(GitGroup Group,char Code,string Path,string? From=null);
    record GitStatus(string Branch,List<GitChange> Changes,bool Truncated);

    sealed class GitPanel:DockPanel
    {
        public GitChange? Selection {get;private set;}
        public event Action? RefreshRequested;

        public void Select(GitChange? file)
        {
            Selection=file;
            if(IsLoaded)RefreshRequested?.Invoke();
        }
    }

    static async Task<GitStatus> ReadGitStatus(string folder,CancellationToken cancel)
    {
        var output=await GitRead(folder,cancel,"status","--porcelain=v2","--branch","-z","--untracked-files=all","--",".");
        var records=output.Split('\0');
        var branch="HEAD";
        var changes=new List<GitChange>();
        // Only consume complete NUL-terminated records. GitRead limits the size of its output.
        for(int i=0;i<records.Length-1;i++)
        {
            var line=records[i];
            if(line.StartsWith("# branch.head ")){branch=line[14..];continue;}
            if(line.StartsWith("? ")){changes.Add(new(GitGroup.Untracked,'?',line[2..]));continue;}
            // Porcelain v2 has a fixed number of fields before the unescaped path.
            int count=line[0] switch{'1'=>9,'2'=>10,'u'=>11,_=>0};
            if(count==0)continue;
            var parts=line.Split(' ',count);
            var path=parts[^1];
            var xy=parts[1];
            if(line[0]=='u'){changes.Add(new(GitGroup.Conflict,'U',path));continue;}
            string? from=null;
            if(line[0]=='2')
            {
                if(++i>=records.Length-1)break;
                from=records[i];
            }
            if(xy[0]!='.')changes.Add(new(GitGroup.Staged,xy[0],path,xy[0] is 'R' or 'C'?from:null));
            if(xy[1]!='.')changes.Add(new(GitGroup.Working,xy[1],path,xy[1] is 'R' or 'C'?from:null));
        }
        return new(branch=="(detached)"?"HEAD без ветки":branch,changes,records[^1].Length>0);
    }

    void OpenGit(GitChange? change)
    {
        Open(git);
        ((GitPanel)open[git.Id].Content).Select(change);
    }

    async void OpenUntracked(string path)
    {
        var folder=Pref.Folder;
        try
        {
            // Porcelain paths are repository-relative, even when a subfolder is open as a project.
            var root=await GitRead(folder,lifetime.Token,"rev-parse","--show-toplevel");
            if(!stopping&&folder==Pref.Folder)OpenFile(Path.GetFullPath(path,root.TrimEnd('\r','\n')));
        }
        catch(Exception ex){if(!stopping&&folder==Pref.Folder)Info(ex.Message);}
    }

    internal static async Task<string> GitRead(string folder,CancellationToken cancel,params string[] command)
    {
        cancel.ThrowIfCancellationRequested();
        var info=new ProcessStartInfo("git.exe")
        {
            WorkingDirectory=folder,CreateNoWindow=true,UseShellExecute=false,
            RedirectStandardOutput=true,RedirectStandardError=true,
            StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8
        };
        foreach(var arg in new[]{"--no-pager","--no-optional-locks","-c","core.quotepath=false","-c","color.ui=false"}.Concat(command))
            info.ArgumentList.Add(arg);
        using var process=Process.Start(info)!;
        using var registration=cancel.Register(()=>{try{if(!process.HasExited)process.Kill(true);}catch(InvalidOperationException){}});
        var stderr=process.StandardError.ReadToEndAsync(cancel);
        var output=new StringBuilder();var chunk=new char[4096];
        int n;
        while((n=await process.StandardOutput.ReadAsync(chunk.AsMemory(),cancel))!=0)
            if(output.Length<1_000_000)output.Append(chunk,0,n);
        await process.WaitForExitAsync(cancel);
        var error=await stderr;
        if(process.ExitCode!=0)throw new IOException(error.Contains("not a git repository")?"В выбранной папке нет репозитория Git.":error);
        if(output.Length>=1_000_000)output.AppendLine("\nПоказан первый миллион символов.");
        return output.ToString();
    }

    FrameworkElement GitView()
    {
        var folder=Pref.Folder;
        var panel=new GitPanel();
        panel.SetResourceReference(Panel.BackgroundProperty,"Paper");
        var toolbar=new WrapPanel{Margin=new Thickness(10)};
        panel.Place(toolbar);
        var result=Box("",true);result.IsReadOnly=true;result.FontFamily=new FontFamily("Consolas");
        result.TextWrapping=TextWrapping.NoWrap;result.HorizontalScrollBarVisibility=ScrollBarVisibility.Auto;
        result.Padding=new Thickness(14);result.BorderThickness=new Thickness(0);
        panel.Children.Add(result);
        var all=Btn("Все изменения",()=>OpenGit(null));
        var generation=0;
        async void Refresh()
        {
            var id=++generation;
            all.Visibility=panel.Selection==null?Visibility.Collapsed:Visibility.Visible;
            result.Text="Чтение изменений…";
            try
            {
                if(panel.Selection is {} file)
                {
                    var args=new List<string>{"diff","--no-ext-diff","--no-textconv"};
                    if(file.Group==GitGroup.Staged)args.Add("--cached");
                    args.Add("--");
                    if(file.From!=null)args.Add(":(top,literal)"+file.From);
                    args.Add(":(top,literal)"+file.Path);
                    var patch=await GitRead(folder,lifetime.Token,args.ToArray());
                    if(id==generation)result.Text=GitGroupTitle(file.Group)+"  ·  "+file.Path+"\n\n"+
                        (patch==""?"Нет изменений.":patch);
                    return;
                }
                var branch=await GitRead(folder,lifetime.Token,"status","--short","--branch");
                var diff=await GitRead(folder,lifetime.Token,"diff","--no-ext-diff","--no-textconv");
                var staged=await GitRead(folder,lifetime.Token,"diff","--cached","--no-ext-diff","--no-textconv");
                if(id==generation)result.Text=folder+"\n\n"+branch+"\nРабочая папка\n\n"+(diff==""?"Нет изменений в отслеживаемых файлах.":diff)+"\n\nИндекс\n\n"+(staged==""?"Нет подготовленных изменений.":staged);
            }
            catch(Exception ex){if(id==generation)result.Text=ex.Message;}
        }
        toolbar.Children.Add(Btn("↻   Обновить",()=>{
            Refresh();
            if(Pref.Category=="git"&&!Pref.RailHidden)RefreshGitList();
        },"Tile"));
        toolbar.Children.Add(all);
        panel.RefreshRequested+=Refresh;
        foreach(var agent in Agents)
            toolbar.Children.Add(Btn("В "+agent,()=>Chat(agent,result.SelectionLength>0?result.SelectedText:result.Text)));
        panel.Loaded+=(_,_)=>Refresh();
        return panel;
    }
}
