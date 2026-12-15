using System.Diagnostics;
using System.Text;

namespace VibeCoder;

public partial class MainWindow
{
    readonly PageState git=new(){Id="git",Title="Изменения Git",Kind=Kind.Git};
    void ShowGit(object s,RoutedEventArgs e)=>Open(git);

    internal static async Task<string> GitRead(string folder,CancellationToken cancel,params string[] command)
    {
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
        var panel=new DockPanel{Background=Paint("Paper"),LastChildFill=true};
        var toolbar=new WrapPanel{Margin=new Thickness(10)};
        panel.Place(toolbar);
        var result=Box("",true);result.IsReadOnly=true;result.FontFamily=new FontFamily("Consolas");
        result.TextWrapping=TextWrapping.NoWrap;result.HorizontalScrollBarVisibility=ScrollBarVisibility.Auto;
        result.Padding=new Thickness(14);result.BorderThickness=new Thickness(0);
        panel.Children.Add(result);
        var generation=0;
        async void Refresh()
        {
            var id=++generation;
            result.Text="Чтение изменений…";
            try
            {
                var branch=await GitRead(folder,lifetime.Token,"status","--short","--branch");
                var diff=await GitRead(folder,lifetime.Token,"diff","--no-ext-diff","--no-textconv");
                var staged=await GitRead(folder,lifetime.Token,"diff","--cached","--no-ext-diff","--no-textconv");
                if(id==generation)result.Text=folder+"\n\n"+branch+"\nРабочая папка\n\n"+(diff==""?"Нет изменений в отслеживаемых файлах.":diff)+"\n\nИндекс\n\n"+(staged==""?"Нет подготовленных изменений.":staged);
            }
            catch(Exception ex){if(id==generation)result.Text=ex.Message;}
        }
        toolbar.Children.Add(Btn("↻   Обновить",Refresh,"Tile"));
        foreach(var agent in Agents)
            toolbar.Children.Add(Btn("В "+agent,()=>Chat(agent,result.SelectionLength>0?result.SelectedText:result.Text)));
        panel.Loaded+=(_,_)=>Refresh();
        return panel;
    }
}
