using System.Text;
using static VibeCoder.MainWindow;

namespace VibeCoder;

internal static partial class SelfTest
{
    static async Task MergeChecks(MainWindow w,CancellationToken cancel)
    {
        var utf=GitEncoding.All[0];
        static void Refuses(Action action,string description)
        {
            try{action();}catch(IOException){Check(true,description);return;}
            throw new InvalidOperationException(description);
        }
        var markers="<<<<<<< main\none\n||||||| common\nbase\n=======\ntwo\n>>>>>>> feature\n";
        var sample=new MergeDocument("one","two",markers,7,Encoding.UTF8,false);
        Check(sample.Pending==1&&sample.Result=="one"&&sample.Blocks[0].Theirs=="two","diff3 with no final newline");
        Refuses(()=>sample.Encode(),"cannot save a pending conflict");
        sample.Choose(0,MergeChoice.Both);
        Check(Encoding.UTF8.GetString(sample.Encode()!)=="one\ntwo","accept both inserts exactly one missing line break");
        sample.Edit(0,3,"edited",0);
        Check(sample.Pending==1,"editing a chosen conflict requires review");
        sample.Choose(0,MergeChoice.Manual);
        Check(Encoding.UTF8.GetString(sample.Encode()!)=="edited\ntwo","manual resolution retains typed text");
        sample.Edit(0,0,"<<<<<<< stale\r\n",0);
        sample.Choose(0,MergeChoice.Manual);
        Refuses(()=>sample.Encode(),"refuse unresolved markers even after manual confirmation");
        Refuses(()=>new MergeDocument("a","b","<<<<<<< main\na\n=======\nb",7,Encoding.UTF8,false),"reject malformed marker set");
        var custom=new MergeDocument("first\nlast\n","first\nnew\nlast\n",
            "first\r\n<<<<<<<<< main\r\n=========\r\nnew\r\n>>>>>>>>> other\r\nlast\n",9,Encoding.UTF8,true);
        custom.Choose(0,MergeChoice.Theirs);
        Check(Encoding.UTF8.GetString(custom.Encode()!)=="\uFEFFfirst\r\nnew\r\nlast\n","empty side, custom markers, mixed endings and BOM");
        var whole=new MergeDocument("a","b","manual",7,Encoding.UTF8,false);
        Check(whole.WholeFile&&whole.Result=="manual"&&whole.Pending==1,"previously edited file without markers is retained");
        var root=Directory.CreateDirectory(Path.Combine(App.DataDir,"Merge workspace")).FullName;
        Task<string> Git(params string[] args)=>GitRead(root,cancel,args);
        await Git("init","-q","-b","main");
        await Git("config","--local","user.name","Test Author");
        await Git("config","--local","user.email","test@example.test");
        await Git("config","--local","commit.gpgSign","false");
        await Git("config","--local","core.autocrlf","false");
        await Git("config","--local","core.hooksPath",Path.Combine(root,"no-hooks"));
        await Git("config","--local","merge.conflictStyle","diff3");
        const string name="src/Доставка [1].cs";
        Directory.CreateDirectory(Path.Combine(root,"src"));
        string PathOf(string file)=>Path.Combine(root,file);
        const string initial="""
            namespace Shop.Services;

            public static class Delivery
            {
                private const int StandardDays = 5;
                private const decimal FlatRate = 350m;

                public static decimal Cost(decimal amount)
                {
                    if (amount <= 0m)
                        return 0m;

                    return FlatRate;
                }

                public static string Describe()
                {
                    return "Обычная доставка";
                }
            }
            """;
        var windows=GitEncoding.All.Single(e=>e.CodePage==1251);
        void Write(string file,string text)=>File.WriteAllText(PathOf(file),text);
        void LongVersion(string value)=>Write("long.txt",string.Join("\n",Enumerable.Range(1,180)
            .Select(i=>i is 12 or 122?value+i:"Text "+i))+"\n");
        LongVersion("Base ");
        Write(name,initial);Write("gone.txt","base\n");
        File.WriteAllText(PathOf("legacy.txt"),"Сумма\r\n",windows.Charset);
        Write("binary.dat","A\0B");
        await Git("add","-A");await Git("commit","-qm","Base");
        await Git("switch","-c","feature");
        LongVersion("Server ");
        Write(name,initial.Replace("350m","250m").Replace("Обычная доставка","Быстрая доставка"));
        File.Delete(PathOf("gone.txt"));
        File.WriteAllText(PathOf("legacy.txt"),"Скидка\r\n",windows.Charset);
        Write("binary.dat","A\0X");
        await Git("add","-A");await Git("commit","-qm","Feature");
        await Git("switch","main");
        LongVersion("Local ");
        Write(name,initial.Replace("350m","300m").Replace("Обычная доставка","Доставка по городу"));
        Write("gone.txt","keep\n");
        File.WriteAllText(PathOf("legacy.txt"),"Цена\r\n",windows.Charset);
        Write("binary.dat","A\0Y");
        await Git("commit","-qam","Main");
        try{await Git("merge","--no-edit","feature");}catch(IOException){}
        var head=await Git("rev-parse","HEAD");
        var status=await ReadGitStatus(root,cancel);
        Check(status.Changes.Count(x=>x.Group==GitGroup.Conflict)==5,"real merge with five unmerged paths");
        Write("other.txt","staged\n");await Git("add","other.txt");
        Write(name,File.ReadAllText(PathOf(name)).Replace("StandardDays = 5","StandardDays = 4"));
        var merge=await GitMerge.Open(root,name,cancel);
        var doc=merge.Decode(utf);
        Check(doc.Pending==2&&doc.Left.Contains("300m")&&doc.Right.Contains("250m")&&doc.Result.Contains("StandardDays = 4"),
            "index sides and preexisting edits outside conflicts");
        doc.Choose(0,MergeChoice.Both);
        doc.Choose(1,MergeChoice.Theirs);
        Check(doc.Pending==0&&doc.Result.Contains("300m")&&doc.Result.Contains("250m")&&doc.Result.Contains("Быстрая доставка"),
            "resolve individual blocks after changing offset");
        string previous=File.ReadAllText(PathOf(name));
        Write(name,previous+"// external\n");
        bool stale=false;
        try{await merge.Save(doc,cancel);}catch(IOException ex){stale=ex.Message.Contains("диске");}
        Check(stale&&File.ReadAllText(PathOf(name)).EndsWith("// external\n"),"do not overwrite concurrent disk edits");
        Write(name,previous);
        bool refused=false;
        using(var blocker=new FileStream(PathOf(".git/index.lock"),FileMode.CreateNew,FileAccess.Write,FileShare.None,
            4096,FileOptions.DeleteOnClose))
        {
            try{await merge.Save(doc,cancel);}catch(IOException){refused=true;}
        }
        Check(refused&&File.ReadAllText(PathOf(name))==previous&&(await Git("ls-files","-u","--",":(literal)"+name))!="",
            "restore initial file and conflict stages when Git cannot lock the index");
        var legacy=await GitMerge.Open(root,"legacy.txt",cancel);
        var encoded=legacy.Decode(windows);encoded.Choose(0,MergeChoice.Theirs);
        await legacy.Save(encoded,cancel);
        Check(File.ReadAllBytes(PathOf("legacy.txt")).SequenceEqual(windows.Charset.GetBytes("Скидка\r\n")),
            "Windows-1251 and CRLF preserved");
        var deleted=await GitMerge.Open(root,"gone.txt",cancel);
        var removal=deleted.Decode(utf);removal.Choose(0,MergeChoice.Theirs);
        Check(removal.Delete&&deleted.TheirsDeleted,"explicit delete choice for modify/delete");
        await deleted.Save(removal,cancel);
        Check(!File.Exists(PathOf("gone.txt"))&&(await Git("ls-files","-u","--","gone.txt"))=="","stage chosen deletion");
        bool binary=false;
        try{await GitMerge.Open(root,"binary.dat",cancel);}catch(IOException ex){binary=ex.Message.Contains("Двоичные");}
        Check(binary,"binary conflict remains untouched");
        w.Switch(root);w.SelectCategory("git",false);
        w.Open(w.Lookup("git")!);
        var panel=(GitPanel)w.Dock.ActiveContent;
        var change=status.Changes.Single(x=>x.Path==name);
        panel.Select(change);
        await WaitForRepo(()=>panel.Diff.Resolve.IsVisible&&panel.Selection==change,"built-in resolver available without configured tools",cancel);
        var menu=TreeCommands((TreeViewItem)panel.Working.SelectedItem);
        Check(menu[0].Header.ToString()=="Разрешить конфликт…"&&menu.Any(m=>m.Header.ToString()!.Contains("Настроить слияние")),
            "built-in and external conflict actions coexist");
        static void Press(Button b)=>b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        GitMergeWindow? Dialog()=>w.OwnedWindows.OfType<GitMergeWindow>().FirstOrDefault(d=>d.IsVisible);
        async Task<GitMergeWindow> OpenWindow()
        {
            Press(panel.Diff.Resolve);
            await WaitForRepo(()=>Dialog()?.Document!=null,"native merge editor loaded",cancel);
            return Dialog()!;
        }
        var window=await OpenWindow();
        Check(!window.Save.IsEnabled&&window.Document?.Pending==2&&window.Editor.Text.Contains("300m")&&
            !window.Editor.Text.Contains("<<<<<<<"),"working draft has no raw markers and starts unresolved");
        Check(window.LeftLines.Items.Cast<DiffLine>().Any(x=>x.Tokens?.Count>0)&&window.RightLines.Items.Cast<DiffLine>().Any(x=>x.Kind=="incoming"),
            "syntax highlighting and incoming conflict band");
        await Capture(window,"git-merge");
        Check(window.Guides.VisibleMarks>0&&window.Guides.CurrentLine==5,"highlight active draft conflict and line numbers");
        Press(window.Cancel);
        await WaitForRepo(()=>Dialog()==null&&!w.GitRunning,"cancel merge dialog",cancel);
        Check(File.ReadAllText(PathOf(name))==previous&&(await Git("ls-files","-u","--",":(literal)"+name))!="",
            "cancel preserves disk contents and conflict stages");
        window=await OpenWindow();
        Press(window.Both);
        Check(window.Editor.Text.Contains("300m")&&window.Editor.Text.Contains("250m")&&window.Document?.Pending==1,"accept both in the first block");
        Press(window.Next);
        Check(window.Current==1,"navigate to next block");
        Press(window.Theirs);
        Check(window.Editor.Text.Contains("Быстрая доставка")&&window.Save.IsEnabled,"choose incoming lines");
        Press(window.Previous);Press(window.Ours);
        Check(window.Current==0&&!window.Editor.Text.Contains("250m"),"previous conflict can be revised");
        window.Editor.Select(window.Editor.Text.IndexOf("300m",StringComparison.Ordinal),4);
        window.Editor.SelectedText="280m";
        Check(window.Document?.Pending==1&&!window.Save.IsEnabled,"manual change reopens only touched conflict");
        Press(window.Manual);
        Check(window.Save.IsEnabled&&window.Editor.Text==window.Document!.Result,"mark manual resolution");
        await Capture(window,"git-merge-ready");
        Press(window.Save);
        await WaitForRepo(()=>Dialog()==null&&!w.GitRunning,"save and stage from the editor",cancel);
        var merged=File.ReadAllText(PathOf(name));
        Check(merged.Contains("280m")&&merged.Contains("Быстрая доставка")&&merged.Contains("StandardDays = 4")&&
            !merged.Contains("<<<<<<<")&&!merged.Contains(">>>>>>>"),"manual content, incoming lines and prior changes saved");
        await WaitForRepo(()=>panel.WorkingCount.Text.EndsWith("2"),"local changes refreshed after resolution",cancel);
        Check((await Git("ls-files","-u","--",":(literal)"+name))==""&&(await Git("ls-files","-u","--","binary.dat"))!=""&&
            (await Git("show",":other.txt")).Trim()=="staged"&&await Git("rev-parse","HEAD")==head,
            "stage only the selected conflict, preserve unrelated index and HEAD");
        stale=false;
        try{await merge.Save(doc,cancel);}catch(IOException ex){stale=ex.Message.Contains("Индекс");}
        Check(stale,"do not overwrite external index resolution");
        var oldTheme=w.Pref.Dark;
        w.Pref.Dark=true;w.ApplyTheme();
        panel.Select(status.Changes.Single(x=>x.Path=="long.txt"));
        await WaitForRepo(()=>panel.Selection?.Path=="long.txt"&&panel.Diff.Resolve.IsVisible,"select another conflict",cancel);
        window=await OpenWindow();
        window.Width=1120;window.Height=630;
        Press(window.Both);Press(window.Next);
        var left=GitDiffViewer.Scroller(window.LeftLines)!;
        var right=GitDiffViewer.Scroller(window.RightLines)!;
        await WaitForRepo(()=>window.Editor.VerticalOffset>1200&&left.VerticalOffset>1200&&right.VerticalOffset>1200&&
            window.Guides.CurrentLine==122&&window.Guides.VisibleMarks>0,"navigate within a long file after a multiline choice",cancel);
        await Capture(window,"git-merge-long");
        double LineTop(ListBox list)
        {
            if(list.ItemContainerGenerator.ContainerFromIndex(121) is not ListBoxItem item)return -500;
            return item.TranslatePoint(new Point(),list).Y;
        }
        bool Aligned()=>Math.Abs(LineTop(window.LeftLines)-(window.Guides.CurrentLine*window.Guides.LineHeight-window.Editor.VerticalOffset))<3&&
            Math.Abs(LineTop(window.RightLines)-LineTop(window.LeftLines))<3;
        Check(Aligned(),"all three panes align the selected block after scrolling and resizing");
        var expected=window.Editor.VerticalOffset;
        window.Editor.ScrollToVerticalOffset(expected-45);
        await WaitForRepo(()=>left.VerticalOffset<expected-35&&right.VerticalOffset<expected-35&&Aligned(),"three panes scroll together",cancel);
        Press(window.Theirs);
        Press(window.Save);
        await WaitForRepo(()=>Dialog()==null&&!w.GitRunning,"long comparison accepted",cancel);
        Check(File.ReadAllText(PathOf("long.txt")).Contains("Local 12\nServer 12\nText 13")&&
            File.ReadAllText(PathOf("long.txt")).Contains("Server 122\nText 123"),"retain all other lines and LF endings");
        await Git("checkout","--ours","--","binary.dat");
        await Git("add","--","binary.dat");
        await WaitForRepo(()=>panel.Idle&&panel.Commit.IsEnabled,"merge draft ready after resolving the final conflict",cancel);
        var template=File.ReadAllText(PathOf(".git/MERGE_MSG")).ReplaceLineEndings("\n").TrimEnd();
        Check(template.StartsWith(panel.Subject.Text+"\n")&&panel.Subject.Text.Contains("feature")&&
            panel.Description.Text.Contains("Conflicts:")&&panel.Description.Text.Contains(name)&&!panel.Amend.IsEnabled,
            "merge title and original conflict list populated from Git");
        var remote=await Runtime.Repository.Execute(root,new("git"),true,cancel);
        Check(remote.Repo?.MergeMessage==template,"linked Git client receives merge template");
        await Capture(w,"git-merge-draft");
        var subject=panel.Subject.Text;
        panel.Description.Text="Примечание к слиянию\r\n\r\n"+panel.Description.Text;
        panel.Reload();
        await WaitForRepo(()=>panel.Idle&&panel.Commit.IsEnabled,"refresh of resolved merge",cancel);
        Check(panel.Description.Text.StartsWith("Примечание"),"refresh preserves a manually edited merge message");
        await panel.CommitIndex(false);
        await WaitForRepo(()=>panel.Idle&&panel.Subject.Text==""&&panel.Description.Text=="","merge draft cleared on commit",cancel);
        var message=(await Git("log","-1","--format=%B")).TrimEnd().ReplaceLineEndings("\n");
        Check(message==subject+"\n\nПримечание к слиянию","Git omits generated conflict comments from the final commit");
        await Git("switch","-c","another");
        Write("new.txt","second");await Git("add","new.txt");await Git("commit","-qm","Next");
        await Git("switch","main");
        panel.Subject.Text="Свой заголовок";
        await Git("merge","--no-ff","--no-commit","another");
        File.WriteAllText(PathOf(".git/MERGE_MSG"),"Merge branch 'another'\n\nПодготовленное описание\n");
        panel.Reload();
        await WaitForRepo(()=>panel.Idle&&panel.Description.Text=="Подготовленное описание","fill only the empty field of a partial draft",cancel);
        Check(panel.Subject.Text=="Свой заголовок","merge preserves existing draft subject");
        await Git("merge","--abort");
        await WaitForRepo(()=>panel.Idle&&panel.Description.Text=="","abort removes automatic merge text on refresh",cancel);
        Check(panel.Subject.Text=="Свой заголовок","abort preserves a manual subject");
        w.Pref.Dark=oldTheme;w.ApplyTheme();
    }
}
