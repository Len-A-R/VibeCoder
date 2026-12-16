using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using static VibeCoder.MainWindow;

namespace VibeCoder;

internal static partial class SelfTest
{
    static async Task GitSetupChecks(MainWindow w,CancellationToken cancel)
    {
        var original=GitConfig.Current;
        var repo=Path.Combine(App.DataDir,"Git тест");
        var copy=Path.Combine(App.DataDir,"Копия");
        var account=new GitAccount("work","Рабочий","https://git.example.test","test-user",Tls:GitTls.Windows);
        var config=new GitConfig{Executable=original.Program,Default=new("Test User","test@example.test",account.Id),Accounts=[account]};
        static void Reject(Action run,string label)
        {
            try{run();}catch(IOException){Check(true,label);return;}
            throw new InvalidOperationException(label);
        }
        try
        {
            account.Validate();
            config.Save(w.Db);
            Check(GitConfig.Load(w.Db).Default==config.Default&&GitConfig.Load(w.Db).Accounts.Single()==account,"Git options and account round trip");
            Check((await config.Verify(cancel)).StartsWith("git version "),"verify selected Git instance");
            await GitSetup.Initialize(config,repo,"trunk",cancel);
            Task<string> Git(params string[] args)=>GitRead(repo,cancel,args);
            Check((await Git("branch","--show-current")).Trim()=="trunk","initialize repository at path with spaces");
            Reject(()=>GitSetup.Target(repo,false),"do not reinitialize an existing repository");
            Reject(()=>GitSetup.Target(repo,true),"reject cloning to nonempty folder");
            Reject(()=>GitSetup.Source("https://name:secret@example.test/a.git"),"reject credentials in clone URL");
            Reject(()=>GitSetup.Source("ext::command"),"reject external transport in clone URL");
            Check(GitSetup.Source("git@example.test:org/repo.git").StartsWith("git@")&&
                GitSetup.Source("ssh://git@example.test:29418/repo").Contains("29418"),"SSH and scp repository address syntax");
            Check((await Git("config","--get-urlmatch","credential.username","https://git.example.test/repo")).Trim()==account.Login&&
                (await Git("config","--get-urlmatch","http.sslVerify","https://git.example.test/repo")).Trim()=="true"&&
                (await Git("config","--get","http.sslBackend")).Trim()=="schannel","scoped username and verified Windows TLS");
            var ca=Path.Combine(App.DataDir,"test ca.pem");
            using var rsa=RSA.Create(2048);
            var request=new CertificateRequest("CN=Test",rsa,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
            var names=new SubjectAlternativeNameBuilder();names.AddIpAddress(System.Net.IPAddress.Loopback);
            request.CertificateExtensions.Add(names.Build());
            using var certificate=request.CreateSelfSigned(DateTimeOffset.Now.AddMinutes(-1),DateTimeOffset.Now.AddDays(1));
            File.WriteAllText(ca,certificate.ExportCertificatePem());
            var pem=account with {Tls=GitTls.Pem,Ca=ca};
            pem.Validate();
            var pemConfig=config with {Accounts=[pem]};
            Check((await GitWith(pemConfig,repo,cancel,"config","--get-urlmatch","http.sslCAInfo","https://git.example.test/repo")).Trim()==ca,
                "custom CA applies to selected HTTPS origin");
            await VerifyGitTls(pemConfig,certificate,cancel);
            var ssh=account with {Server="git.example.test",Ssh=true,Login="git"};
            ssh.Validate();
            GitConfig.Current=config with {Accounts=[ssh]};
            Check(GitStartInfo(repo,"status").Environment["GIT_SSH_COMMAND"]!.Contains("ssh -F"),"SSH account selects a host-specific config");
            GitConfig.Current=config;
            await Git("config","--local","commit.gpgSign","false");
            await Git("config","--local","core.hooksPath",Path.Combine(repo,"no-hooks"));
            var file=Path.Combine(repo,"мой [1].txt");
            File.WriteAllText(file,"one\n");await Git("add","-A");await Git("commit","-qm","One");
            Check((await Git("log","-1","--format=%an <%ae>")).Trim()=="Test User <test@example.test>","author applied to real commit");
            await GitSetup.TestConnection(config,repo,cancel);
            await GitSetup.Clone(config,repo,copy,"trunk",false,false,cancel);
            Check(File.Exists(Path.Combine(copy,Path.GetFileName(file)))&&(await GitRead(copy,cancel,"branch","--show-current")).Trim()=="trunk",
                "clone local repository and select branch");
            var scoped=config with {Repositories=new(){[GitConfig.RootKey(repo)]=new("Local Author","local@example.test","-")}};
            scoped.Save(w.Db);
            Check(await GitSetup.Author(scoped,repo,cancel)=="Local Author <local@example.test>","preview effective author before commit");
            var sub=Directory.CreateDirectory(Path.Combine(repo,"sub")).FullName;
            Check((await GitRead(sub,cancel,"config","--get","user.name")).Trim()=="Local Author"&&
                (await GitRead(copy,cancel,"config","--get","user.name")).Trim()=="Test User"&&
                !(await Git("config","--local","--list")).Contains("local@example.test"),"per-repository user isolated without writing git config");
            var project=Directory.CreateDirectory(Path.Combine(App.DataDir,"Git workspace")).FullName;
            w.Switch(project);w.SelectCategory("git",false);
            await WaitForRepo(()=>w.GitOptionsButton.IsVisible&&w.GitTree.Items.OfType<Button>().Count()==2,
                "repository actions visible in empty project",cancel);
            await Capture(w,"git-create-empty");
            Check(w.ProjectMenu().Items.OfType<MenuItem>().Any(item=>item.Header.ToString()!.Contains("Клонировать")),
                "clone is available in projects menu");
            async Task Create(bool clone,string target)
            {
                var dialog=new GitCreateWindow(w,clone){WindowStartupLocation=WindowStartupLocation.Manual,Left=-12000,Top=-12000};
                var timer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromSeconds(12)};
                timer.Tick+=(_,_)=>dialog.Close();
                var run=w.Dispatcher.InvokeAsync(async ()=>{
                    if(clone)
                    {
                        dialog.Source.Text=repo;
                        Check(dialog.Folder.Text==Path.Combine(project,Path.GetFileName(repo)),"clone suggests folder from source");
                        dialog.Account.SelectedIndex=2;
                    }
                    dialog.Folder.Text=target;
                    await Capture(dialog,clone?"git-clone":"git-init");
                    dialog.Submit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                },System.Windows.Threading.DispatcherPriority.ApplicationIdle).Task.Unwrap();
                timer.Start();
                try
                {
                    var completed=dialog.ShowDialog();
                    await run;
                    Check(completed==true&&dialog.Destination==target,"repository dialog completed: "+clone);
                }
                finally{timer.Stop();}
                await w.OpenCreatedRepository(target,false);
                await WaitForRepo(()=>w.CurrentRepository?.Root==target&&w.GitToolbar.IsEnabled&&w.Pref.Folder==project,
                    "new nested repository selected without changing project",cancel);
            }
            await Create(false,Path.Combine(project,"Empty"));
            await Create(true,Path.Combine(project,"Copy"));
            Check(w.Repositories.Count==2&&GitConfig.Current.Repositories[GitConfig.RootKey(w.GitScope)].Account==account.Id,
                "clone remembers profile for the new worktree");
            await w.OpenCreatedRepository(copy,true);
            await WaitForRepo(()=>w.Pref.Folder==copy&&w.CurrentRepository?.Root==copy&&w.Dock.ActiveContent is GitGraph,
                "open cloned repository as a separate project",cancel);
            if(Environment.GetEnvironmentVariable("VIBECODER_TEST_TOOL") is {} python)
            {
                var probe=Path.Combine(App.DataDir,"probe.py");
                File.WriteAllText(probe,"import sys,pathlib\np=pathlib.Path\nv=[p(x) for x in sys.argv[1:]]\n"+
                    "read=lambda x:x.read_text().strip() if x.is_file() else ''\n"+
                    "p(__file__).with_suffix('.out').write_text(read(v[0])+'|'+read(v[1]))\n"+
                    "if len(v)>2: v[-1].write_text('merged')\n");
                var output=Path.ChangeExtension(probe,".out");
                var diff=new GitTool(python,probe+" $LOCAL $REMOTE");
                var merge=new GitTool(python,probe+" $LOCAL $REMOTE $BASE $MERGED");
                Reject(()=>new GitTool(python,"$LOCAL $REMOTE $OTHER").Command(false),"reject unknown tool variable");
                File.WriteAllText(file,"working\n");
                var source=new DiffSource(repo,Path.GetFileName(file),"","",Local:new GitChange(GitGroup.Working,'M',Path.GetFileName(file)));
                await diff.Compare(source,cancel);
                Check(File.ReadAllText(output)=="one|working","external diff receives both file versions");
                var revision=(await Git("rev-parse","HEAD")).Trim();
                await diff.Compare(new(repo,source.Path,"","",Commit:revision),cancel);
                Check(File.ReadAllText(output)=="|one","external comparison of a root commit");
                File.WriteAllText(Path.Combine(repo,"fresh.txt"),"fresh\n");
                await diff.Compare(new(repo,"fresh.txt","","",Local:new GitChange(GitGroup.Untracked,'?',"fresh.txt")),cancel);
                Check(File.ReadAllText(output)=="|fresh","untracked file in external comparison");
                File.Delete(Path.Combine(repo,"fresh.txt"));
                GitConfig.Current=GitConfig.Current with {Diff=diff,Merge=merge};
                await w.OpenCreatedRepository(repo,true);
                w.Open(w.Lookup("git")!);
                var panel=(GitPanel)w.Dock.ActiveContent;
                await WaitForRepo(()=>panel.Diff.External.IsVisible&&panel.Comparison!=null,"external diff button in local changes",cancel);
                File.Delete(output);
                panel.Diff.External.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await WaitForRepo(()=>File.Exists(output)&&new FileInfo(output).Length>0,"external program launched by diff toolbar",cancel);
                Check(File.ReadAllText(output)=="one|working","diff toolbar passes the selected path");
                await Git("switch","-c","side");await Git("commit","-qam","Side");
                await Git("switch","trunk");File.WriteAllText(file,"trunk\n");await Git("commit","-qam","Trunk");
                try{await Git("merge","--no-edit","side");}catch(IOException){}
                panel.Reload();
                await WaitForRepo(()=>panel.Diff.Resolve.IsVisible&&panel.Selection?.Group==GitGroup.Conflict,
                    "merge action available on conflicted files",cancel);
                Check(TreeCommands((TreeViewItem)panel.Working.SelectedItem).Any(x=>x.Header.ToString()!.Contains("конфликт")),
                    "merge command in the file menu");
                await Capture(w,"git-external-tools");
                await merge.Resolve(repo,Path.GetFileName(file),cancel);
                Check(File.ReadAllText(file)=="merged"&&(await Git("ls-files","-u"))==""&&File.Exists(file+".orig"),
                    "external merge receives three stages and writes result with backup");
            }
        }
        finally{original.Save(w.Db);}
    }
}
