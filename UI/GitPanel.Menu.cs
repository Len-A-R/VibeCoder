using System.Diagnostics;
using System.Text;
using System.Windows.Automation;
using System.Windows.Input;
using Microsoft.Win32;
using static VibeCoder.MainWindow;

namespace VibeCoder;

// The context menu of a changed file or folder in "Local changes".
internal partial class GitPanel
{
    // Checked once per session in the background. The menu itself never waits for a process.
    static readonly Lazy<Task<bool>> lfs=new(()=>Task.Run(async ()=>{
        try{return (await GitRead(Path.GetTempPath(),CancellationToken.None,"lfs","version")).StartsWith("git-lfs/");}
        catch(Exception ex) when(ex is IOException or InvalidOperationException or System.ComponentModel.Win32Exception){return false;}
    }));

    // The self-check answers confirmations, inputs and file choices by dialog title. Nothing else sets it.
    internal Func<string,string?>? Answer;
    bool Confirm(string title,string question)=>Answer!=null?Answer(title)!=null:host.GitConfirm(title,question);

    static bool Untracked(GitChange f)=>f.Group==GitGroup.Untracked||f.Code=='?';
    static bool Committed(GitChange f)=>!Untracked(f)&&f.Code!='A'&&f.Group!=GitGroup.Conflict;
    string Full(string path)=>Path.GetFullPath(Path.Combine(root,path.TrimEnd('/').Replace('/',Path.DirectorySeparatorChar)));
    static List<string> Paths(IEnumerable<GitChange> files)=>files
        .SelectMany(f=>f.Code=='R'&&f.From!=null?new[]{f.From,f.Path}:new[]{f.Path}).Distinct(StringComparer.Ordinal).ToList();

    void ItemMenu(TreeViewItem node,List<GitChange> files,string path,bool dir)
    {
        _=lfs.Value;
        host.GitMenu(node,m=>{
            if(files.Count==0)return;
            bool ready=status!=null&&!busy&&loading==null;
            bool staged=files.All(f=>f.Group==GitGroup.Staged);
            bool conflict=files.Any(f=>f.Group==GitGroup.Conflict);
            var file=dir?null:files[0];
            string full=Full(path);
            bool exists=dir?Directory.Exists(full):File.Exists(full);
            if(file!=null)
            {
                m.Entry("Открыть",()=>host.OpenFile(full),exists&&Results.InDirectory(full,host.Pref.Folder),"Ctrl+Shift+O");
                m.Entry("Открыть в программе по умолчанию",()=>Process.Start(new ProcessStartInfo(full){UseShellExecute=true})?.Dispose(),exists);
            }
            m.Entry("Показать в Проводнике",()=>Reveal(full));
            if(file!=null)
            {
                m.Line();
                m.Entry("Авторство строк (Blame)…",()=>ShowBlame(file),Committed(file));
                m.Entry("История файла…",()=>ShowHistory(file),!Untracked(file));
            }
            m.Line();
            if(staged)m.Entry(dir?"Убрать папку из индекса":"Убрать из индекса",()=>ChangeIndex(files,true),ready,"Enter");
            else m.Entry(dir?"Добавить папку в индекс":"Добавить в индекс",()=>ChangeIndex(files,false),ready,"Enter");
            if(!staged)m.Entry("Отменить изменения…",()=>Discard(files),ready&&!conflict,"Delete");
            bool working=files.Any(f=>f.Group!=GitGroup.Staged);
            m.Entry(working?"Добавить всё в индекс":"Убрать всё из индекса",
                ()=>ChangeIndex(nodes.Keys.Where(f=>(f.Group==GitGroup.Staged)!=working).ToList(),!working),ready&&status!.Truncated==false);
            m.Line();
            if(files.All(Untracked))m.Submenu("Игнорировать",()=>{
                foreach(var (rule,caption) in IgnoreRules(path,dir))
                    m.Entry(caption,()=>Ignore(rule),ready);
            },ready);
            if(file!=null&&lfs.Value is {IsCompletedSuccessfully:true,Result:true})m.Submenu("LFS",()=>{
                string extension=Path.GetExtension(path);
                if(extension.Length>1)m.Entry("Отслеживать «*"+extension+"» через LFS",()=>TrackLfs("*"+extension),ready);
                m.Entry("Отслеживать «"+path+"» через LFS",()=>TrackLfs(path),ready);
            },ready);
            int count=files.Count;
            m.Entry(count==1?"Отложить файл…":"Отложить файлы ("+count+")…",()=>StashFiles(files),ready&&!conflict&&status!.Head!="");
            m.Entry("Сохранить как патч…",()=>SavePatch(files,path,dir),ready&&!conflict);
            m.Line();
            m.Entry("Копировать путь",()=>Clipboard.SetText(path.TrimEnd('/')),shortcut:"Ctrl+C");
            m.Entry("Копировать полный путь",()=>Clipboard.SetText(full),shortcut:"Ctrl+Shift+C");
            if(file!=null)
            {
                m.Line();
                host.ExternalToolsMenu(m,root,file);
            }
        });
    }

    static void Reveal(string full)
    {
        string explorer=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe");
        // A deleted file is shown through the nearest folder that still exists.
        string target=full;
        while(!Path.Exists(target)&&Path.GetDirectoryName(target) is {} parent&&parent!=target)target=parent;
        Process.Start(new ProcessStartInfo(explorer,target==full?"/select,\""+full+"\"":"\""+target+"\""){UseShellExecute=false})?.Dispose();
    }

    // Runs one change of the working copy with the panel locked, then rereads the status.
    async void Operate(string title,Func<CancellationToken,Task<string>> work)
    {
        if(busy||host.GitRunning||loading!=null||!IsCurrentRepository())return;
        busy=true;UpdateButtons();Warn("");
        try
        {
            string done=await work(lifetime);
            if(done!="")host.Info(title+" · "+done);
            Changed?.Invoke();
        }
        catch(OperationCanceledException){return;}
        catch(Exception ex){Warn(GitOperations.Error(ex).Trim());return;}
        finally{busy=false;UpdateButtons();}
        Reload();
    }

    void Discard(List<GitChange> files)
    {
        var tracked=files.Where(f=>!Untracked(f)).ToList();
        var fresh=files.Where(Untracked).ToList();
        var lines=new List<string>();
        if(tracked.Count>0)lines.Add("Изменения в "+Count(tracked.Count)+" будут заменены версией из индекса.");
        if(fresh.Count>0)lines.Add("Новые файлы ("+fresh.Count+") будут перемещены в корзину.");
        string sample=string.Join("\n",files.Take(8).Select(f=>f.Path))+(files.Count>8?"\n…":"");
        if(!Confirm("Отменить изменения",sample+"\n\n"+string.Join("\n",lines)+"\n\nЭто действие нельзя отменить в VibeCoder."))return;
        Operate("Отмена изменений",async cancel=>{
            if(tracked.Count>0)
                await GitRun(root,cancel,string.Join('\0',Paths(tracked))+"\0",false,"--literal-pathspecs","restore","--worktree",
                    "--pathspec-from-file=-","--pathspec-file-nul");
            foreach(var f in fresh)
            {
                string full=Full(f.Path);
                if(!Results.InDirectory(full,root))continue;
                if(Directory.Exists(full))Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(full,
                    Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                else if(File.Exists(full))Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(full,
                    Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
            }
            return Count(files.Count);
        });
    }
    static string Plural(int n,string one,string few,string many)=>
        n+" "+(n%10==1&&n%100!=11?one:n%10 is >=2 and <=4&&n%100 is <12 or >14?few:many);
    static string Count(int n)=>n+" "+(n%10==1&&n%100!=11?"файле":"файлах");

    // A file, its extension and every folder above it, the way Git matches them from the repository root.
    static IEnumerable<(string Rule,string Caption)> IgnoreRules(string path,bool dir)
    {
        static string Escape(string p)=>string.Concat(p.Select(c=>c is '*' or '?' or '[' or '!' or '#' or '\\'?"\\"+c:c.ToString()));
        string clean=path.TrimEnd('/');
        if(!dir)
        {
            yield return ("/"+Escape(clean),clean);
            string extension=Path.GetExtension(clean);
            if(extension.Length>1)yield return ("*"+Escape(extension),"Все файлы *"+extension);
        }
        var parts=clean.Split('/');
        for(int i=dir?parts.Length:parts.Length-1;i>0;i--)
        {
            string folder=string.Join('/',parts.Take(i));
            yield return ("/"+Escape(folder)+"/","Папку "+folder+"/");
        }
    }
    void Ignore(string rule)
    {
        Operate("Игнорирование",async cancel=>{
            string file=Path.Combine(root,".gitignore");
            string text=File.Exists(file)?await File.ReadAllTextAsync(file,cancel):"";
            if(text.Split('\n').Any(l=>l.TrimEnd('\r')==rule))return "правило уже есть";
            string eol=text.Contains("\r\n")?"\r\n":"\n";
            string prefix=text.Length>0&&!text.EndsWith('\n')?eol:"";
            await File.AppendAllTextAsync(file,prefix+rule+eol,new UTF8Encoding(false),cancel);
            return rule+" добавлено в .gitignore";
        });
    }
    void TrackLfs(string pattern)
    {
        if(!Confirm("Git LFS","Отслеживать «"+pattern+"» через Git LFS?\n\nПравило будет записано в .gitattributes. Уже добавленные в историю файлы не переносятся."))return;
        Operate("Git LFS",async cancel=>{
            await GitRun(root,cancel,null,false,"lfs","track","--",pattern);
            return pattern+" отслеживается через LFS";
        });
    }

    void StashFiles(List<GitChange> files)
    {
        var message=Answer!=null?Answer("Отложить"):host.GitInput("Отложить","Описание (необязательно)",
            note:"Git сохранит изменения "+Count(files.Count)+" и вернёт эти файлы к последнему коммиту. Остальные изменения останутся.");
        if(message==null)return;
        Operate("Отложить",async cancel=>{
            var args=new List<string>{"--literal-pathspecs","stash","push"};
            if(files.Any(Untracked))args.Add("--include-untracked");
            if(message!="")args.AddRange(["--message",message]);
            args.AddRange(["--pathspec-from-file=-","--pathspec-file-nul"]);
            await GitRun(root,cancel,string.Join('\0',Paths(files))+"\0",false,args.ToArray());
            return "изменения сохранены в разделе «Отложенные»";
        });
    }

    void SavePatch(List<GitChange> files,string path,bool dir)
    {
        string name=Path.GetFileName(path.TrimEnd('/'));
        var save=new SaveFileDialog{Title="Сохранить патч",FileName=(name==""?"changes":name)+".patch",DefaultExt=".patch",AddExtension=true,
            OverwritePrompt=true,Filter="Патч Git (*.patch)|*.patch|Все файлы (*.*)|*.*"};
        string? target=Answer!=null?Answer("Патч"):save.ShowDialog(host)==true?save.FileName:null;
        if(target==null)return;
        Operate("Патч",async cancel=>{
            string scratch=Directory.CreateTempSubdirectory("vc-patch-").FullName;
            try
            {
                int part=0;
                // Git writes each part itself, so binary data and file encodings stay intact.
                async Task Write(bool diffExit,params string[] args)
                {
                    string output=Path.Combine(scratch,(part++)+".patch");
                    await GitRun(root,cancel,null,diffExit,["--literal-pathspecs","diff","--binary","--no-color","--no-ext-diff","--no-textconv",
                        "--src-prefix=a/","--dst-prefix=b/","--output="+output,..args]);
                }
                string[] Spec(IEnumerable<GitChange> set)=>dir&&Filter.Text==""?[path.TrimEnd('/')]:Paths(set).ToArray();
                var staged=files.Where(f=>f.Group==GitGroup.Staged).ToList();
                var changed=files.Where(f=>f.Group!=GitGroup.Staged&&!Untracked(f)).ToList();
                if(staged.Count>0)await Write(false,["--cached","--",..Spec(staged)]);
                if(changed.Count>0)await Write(false,["--",..Spec(changed)]);
                foreach(var f in files.Where(Untracked))await Write(true,"--no-index","--","/dev/null",f.Path);
                await using(var output=File.Create(target))
                    foreach(var piece in Directory.GetFiles(scratch,"*.patch").OrderBy(p=>int.Parse(Path.GetFileNameWithoutExtension(p))))
                    {
                        await using var input=File.OpenRead(piece);
                        await input.CopyToAsync(output,cancel);
                    }
                if(new FileInfo(target).Length==0){File.Delete(target);throw new IOException("Нет изменений для патча.");}
                return Path.GetFileName(target)+" сохранён";
            }
            finally{try{Directory.Delete(scratch,true);}catch(IOException){}catch(UnauthorizedAccessException){}}
        });
    }

    // ---- History and blame of one file. Both only read the repository. ----

    void ShowHistory(GitChange file)
    {
        string repo=root;
        var (window,list,status)=Browser("История · "+file.Path,820);
        list.View=Columns(("Коммит",76,"Short"),("Дата",128,"When"),("Автор",150,"Author"),("Описание",420,"Subject"));
        list.MouseDoubleClick+=(_,_)=>{if(list.SelectedItem is Row row)host.OpenGraph(new(row.Short,row.Hash));};
        window.Show();
        _=Load();
        async Task Load()
        {
            try
            {
                string text=await GitRead(repo,lifetime,"log","--follow","-n","1000","--no-show-signature",
                    "--format=%H%x1f%h%x1f%at%x1f%an%x1f%s","--",file.Path);
                var rows=text.Split('\n',StringSplitOptions.RemoveEmptyEntries).Select(l=>l.Split('\u001f')).Where(p=>p.Length==5)
                    .Select(p=>new Row(p[1],p[0],DateTimeOffset.FromUnixTimeSeconds(long.Parse(p[2])).LocalDateTime.ToString("dd.MM.yyyy HH:mm"),p[3],p[4])).ToList();
                list.ItemsSource=rows;
                status.Text=rows.Count==0?"Файл ещё не входил в коммиты.":
                    Plural(rows.Count,"коммит","коммита","коммитов")+(rows.Count>=1000?" и более":"")+". Двойной щелчок открывает коммит на графе.";
            }
            catch(Exception ex) when(ex is IOException or InvalidOperationException){status.Text=ex.Message.Trim();}
            catch(OperationCanceledException){}
        }
    }

    void ShowBlame(GitChange file)
    {
        string repo=root;
        var (window,list,status)=Browser("Авторство строк · "+file.Path,1000);
        list.View=Columns(("Стр.",52,"Number"),("Коммит",76,"Short"),("Автор",130,"Author"),("Дата",100,"When"),("Строка",620,"Subject"));
        list.FontFamily=new FontFamily("Cascadia Mono, Consolas");
        list.MouseDoubleClick+=(_,_)=>{if(list.SelectedItem is Row {Hash.Length:>0} row&&!row.Hash.All(c=>c=='0'))host.OpenGraph(new(row.Short,row.Hash));};
        window.Show();
        _=Load();
        async Task Load()
        {
            try
            {
                // A deleted file is blamed as it was last committed.
                string[] revision=file.Code=='D'?["HEAD"]:[];
                string text=await GitRead(repo,lifetime,["blame","--porcelain",..revision,"--",file.Path]);
                var rows=new List<Row>();
                var authors=new Dictionary<string,(string Author,string At)>();
                string hash="";int number=0;
                foreach(string raw in text.Split('\n'))
                {
                    if(raw.StartsWith('\t'))
                    {
                        var known=authors.GetValueOrDefault(hash);
                        bool pending=hash.All(c=>c=='0');
                        rows.Add(new(pending?"—":hash[..7],hash,pending?"":known.At,pending?"Не в коммите":known.Author,raw[1..].TrimEnd('\r'),number));
                        continue;
                    }
                    var parts=raw.Split(' ');
                    if(parts.Length>=3&&parts[0].Length==40&&parts[0].All(Uri.IsHexDigit)){hash=parts[0];number=int.Parse(parts[2]);continue;}
                    if(raw.StartsWith("author "))authors[hash]=(raw[7..],authors.GetValueOrDefault(hash).At);
                    else if(raw.StartsWith("author-time ")&&long.TryParse(raw[12..],out long unix))
                        authors[hash]=(authors.GetValueOrDefault(hash).Author,DateTimeOffset.FromUnixTimeSeconds(unix).LocalDateTime.ToString("dd.MM.yyyy"));
                }
                list.ItemsSource=rows;
                status.Text=Plural(rows.Count,"строка","строки","строк")+(text.Length>=1_000_000?" (показано начало файла)":"")+". Двойной щелчок открывает коммит на графе.";
            }
            catch(Exception ex) when(ex is IOException or InvalidOperationException){status.Text=ex.Message.Trim();}
            catch(OperationCanceledException){}
        }
    }

    internal sealed record Row(string Short,string Hash,string When,string Author,string Subject,int Number=0);
    static GridView Columns(params (string Title,double Width,string Field)[] columns)
    {
        var view=new GridView();
        foreach(var (title,width,field) in columns)
            view.Columns.Add(new GridViewColumn{Header=title,Width=width,DisplayMemberBinding=new System.Windows.Data.Binding(field)});
        return view;
    }
    (Window Window,ListView List,TextBlock Status) Browser(string title,double width)
    {
        var window=Dialog(host,title,width,620);
        window.ResizeMode=ResizeMode.CanResize;window.ShowInTaskbar=false;
        var dock=new DockPanel{Margin=new Thickness(14,10,14,12)};
        var status=Text("Чтение истории Git…",12.5,"Muted");status.Margin=new Thickness(2,0,0,8);
        dock.Place(status,System.Windows.Controls.Dock.Top);
        var list=new ListView{BorderThickness=new Thickness(1)};
        VirtualizingPanel.SetIsVirtualizing(list,true);VirtualizingPanel.SetVirtualizationMode(list,VirtualizationMode.Recycling);
        AutomationProperties.SetName(list,title);
        dock.Children.Add(list);
        window.Content=dock;
        window.KeyDown+=(_,e)=>{if(e.Key==Key.Escape)window.Close();};
        return (window,list,status);
    }
}
