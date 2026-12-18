using System.Text.Json.Nodes;
using System.Windows.Threading;

namespace VibeCoder;

internal static partial class SelfTest
{
    static async Task ModelChecks(MainWindow w,CancellationToken cancel)
    {
        string[] versions=["0.99.0","0.179.0-alpha.1","0.170.0","0.177.4",""];
        Check(AgentInstall.Select(versions,x=>x)=="0.179.0-alpha.1","newer Desktop CLI takes precedence over an outdated stable catalog");
        Check(AgentInstall.Select(["0.178.0-alpha.5","0.178.0-alpha.10"],x=>x)=="0.178.0-alpha.10","compare Desktop update numbers numerically");
        Check(AgentInstall.Select(["0.178.0-alpha.10","0.178.0"],x=>x)=="0.178.0","prefer stable for the same version");
        Check(AgentInstall.Select(["bundled","other"],_=>"")=="bundled","CLI fallback when version unavailable");
        var custom=new Preferences();
        foreach(var agent in MainWindow.Agents)
        {
            custom.Paths[agent]=Path.Combine(App.DataDir,"custom",agent+".exe");
            Check(AgentProcess.Resolve(agent,custom)==custom.Paths[agent],"manual "+agent+" path takes priority");
        }
        await KimiInstallChecks(cancel);
        var installs=Path.Combine(App.DataDir,"installed");
        foreach(var agent in new[]{"Claude","Kimi"})
        {
            string FileFor(string version)=>agent=="Claude"
                ?Path.Combine(installs,@".vscode\extensions","anthropic.claude-code-"+version+"-win32-x64",@"resources\native-binary\claude.exe")
                :Path.Combine(installs,@"VibeCoder\Tools\Kimi",version,@"package\dist\main.mjs");
            string Install(string version)
            {
                string path=FileFor(version);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path,"");return path;
            }
            var old=Install("2.9.9");
            Check(AgentInstall.FindWindows(agent,installs,installs,null)==old,agent+" detects the installed CLI");
            var newer=Install("2.10.1");
            File.SetLastWriteTimeUtc(newer,DateTime.UtcNow.AddDays(-1));
            Directory.CreateDirectory(Path.GetDirectoryName(FileFor("2.99.0"))!);
            Install("not-a-release");
            Check(AgentInstall.FindWindows(agent,installs,installs,null)==newer,agent+" discovers a complete newer CLI without restarting");
        }
        int calls=0;
        var models=await Codex.ReadModels(cursor=>{
            calls++;
            return Task.FromResult(JsonNode.Parse(cursor==null?
                """{"data":[{"model":"alpha"},{"model":"skip","hidden":true}],"nextCursor":"page2"}""":
                """{"data":[{"model":"alpha"},{"model":"beta","isDefault":true,"supportedReasoningEfforts":[{"reasoningEffort":"high"}]}]}""")!);
        });
        Check(calls==2&&models.Count==2&&models[0].Id=="beta"&&models[0].Efforts.SequenceEqual(["high"])&&models[1].Name=="alpha",
            "model pages, default, unique visible models and reasoning levels");
        foreach(var agent in MainWindow.Agents)
            if(agent=="Codex"||AgentProcess.Resolve(agent,w.Pref)!="")await CheckLiveCatalog(w,agent,cancel);
    }

    static async Task CheckLiveCatalog(MainWindow w,string agent,CancellationToken cancel)
    {
        var chat=w.Chat(agent);
        await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
        var picker=Descendants<ComboBox>(w).First(x=>x.DataContext==chat&&x.ToolTip as string=="Модель");
        for(int i=0;i<200&&!picker.IsEnabled;i++)await Task.Delay(100,cancel);
        var real=picker.Items.OfType<ModelInfo>().ToList();
        Check(real.Count>0&&chat.Model==real[0].Id&&real.Select(m=>m.Id).Distinct().Count()==real.Count,
            agent+" loads the live default and unique models: "+real.Count);
        var session=chat.Session;
        if(agent=="Codex"&&Environment.GetEnvironmentVariable("VIBECODER_TEST_MODEL") is {Length:>0} expected)
        {
            var selected=real.Single(x=>x.Id==expected);
            var levels=Descendants<ComboBox>(w).First(x=>x.DataContext==chat&&x.ToolTip as string=="Уровень рассуждения");
            picker.SelectedItem=selected;
            Check(chat.Model==expected&&levels.Items.OfType<string>().Skip(1).SequenceEqual(selected.Efforts),
                "model picker and live reasoning options for "+expected);
            await Capture(w,"codex-model");
        }
        var prior=real.Last();
        picker.SelectedItem=prior;
        var effort=Descendants<ComboBox>(w).First(x=>x.DataContext==chat&&x.ToolTip as string=="Уровень рассуждения");
        effort.SelectedIndex=0;
        var stale=new ModelInfo(prior.Id,"Old catalog",[],"");
        picker.ItemsSource=new[]{stale};picker.SelectedItem=stale;
        picker.IsDropDownOpen=true;
        for(int i=0;i<240&&picker.Items.Contains(stale);i++)await Task.Delay(100,cancel);
        Check(picker.Items.OfType<ModelInfo>().Select(m=>m.Id).SequenceEqual(real.Select(m=>m.Id))&&!picker.Items.Contains(stale),
            agent+" refreshes the catalog in the same tab");
        Check(chat.Model==prior.Id&&chat.Effort==""&&effort.SelectedIndex==0&&
            effort.Items.OfType<string>().Skip(1).SequenceEqual(prior.Efforts),agent+" preserves model and automatic reasoning");
        picker.IsDropDownOpen=false;
        if(agent!="Codex")await Capture(w,agent.ToLowerInvariant()+"-model");
        w.Arrange([chat],false);
        await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
        var reopened=Descendants<ComboBox>(w).First(x=>x.DataContext==chat&&x.ToolTip as string=="Модель");
        for(int i=0;i<200&&!reopened.IsEnabled;i++)await Task.Delay(100,cancel);
        Check(reopened.SelectedItem is ModelInfo preserved&&preserved.Id==prior.Id,agent+" restores the model in an existing chat");
        Check(chat.Session==session&&(agent!="Kimi"||session!=""),agent+" catalog refresh does not create another session");
        var path=w.Pref.Paths.GetValueOrDefault(agent);
        try
        {
            w.Pref.Paths[agent]=Path.Combine(App.DataDir,"missing",agent+".exe");
            chat.Model="saved-model-outside-catalog";chat.Effort="high";
            w.Arrange([chat],false);
            await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
            var fallback=Descendants<ComboBox>(w).First(x=>x.DataContext==chat&&x.ToolTip as string=="Модель");
            for(int i=0;i<200&&!fallback.IsEnabled;i++)await Task.Delay(100,cancel);
            Check(fallback.Items.Count==real.Count+1&&fallback.SelectedItem is ModelInfo {Id:"saved-model-outside-catalog"}&&
                chat.Model=="saved-model-outside-catalog"&&chat.Effort=="high",
                agent+" CLI failure retains the last catalog and the saved model outside it");
        }
        finally
        {
            if(path==null)w.Pref.Paths.Remove(agent);else w.Pref.Paths[agent]=path;
            chat.Model=prior.Id;chat.Effort="";
        }
    }

    // The Kimi Code CLI installer against a local registry: no network and no change to the real tools folder.
    static async Task KimiInstallChecks(CancellationToken cancel)
    {
        string root=Path.Combine(App.DataDir,"kimi-tools");
        var probe=new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback,0);
        probe.Start();int port=((System.Net.IPEndPoint)probe.LocalEndpoint).Port;probe.Stop();
        string registry=$"http://localhost:{port}/";
        byte[] Package(string version)
        {
            using var memory=new MemoryStream();
            using(var gzip=new System.IO.Compression.GZipStream(memory,System.IO.Compression.CompressionLevel.Fastest,true))
            using(var tar=new System.Formats.Tar.TarWriter(gzip))
            {
                var script=System.Text.Encoding.UTF8.GetBytes("console.log('"+version+"');\n");
                tar.WriteEntry(new System.Formats.Tar.PaxTarEntry(System.Formats.Tar.TarEntryType.RegularFile,"package/dist/main.mjs")
                    {DataStream=new MemoryStream(script)});
            }
            return memory.ToArray();
        }
        var tarball=Package("9.9.9");
        string integrity="sha512-"+Convert.ToBase64String(System.Security.Cryptography.SHA512.HashData(tarball));
        string served=integrity;
        using var listener=new System.Net.HttpListener();
        listener.Prefixes.Add(registry);
        listener.Start();
        var requests=new List<string>();
        _=Task.Run(async ()=>{
            while(listener.IsListening)
            {
                System.Net.HttpListenerContext context;
                try{context=await listener.GetContextAsync();}catch(Exception){return;}
                string url=context.Request.RawUrl??"";
                lock(requests)requests.Add(url);
                byte[] body=url.EndsWith("/latest")?System.Text.Encoding.UTF8.GetBytes(new JsonObject{["name"]="@moonshot-ai/kimi-code",["version"]="9.9.9",
                    ["dist"]=new JsonObject{["tarball"]=registry+"@moonshot-ai/kimi-code/-/kimi-code-9.9.9.tgz",["integrity"]=served}}.ToJsonString()):
                    url.EndsWith(".tgz")?tarball:[];
                context.Response.StatusCode=body.Length==0?404:200;
                await context.Response.OutputStream.WriteAsync(body);
                context.Response.Close();
            }
        });
        try
        {
            var node=await KimiInstall.NodeVersion(AgentProcess.NodePath(),cancel);
            var steps=new List<string>();
            var progress=new Progress<string>(steps.Add);
            if(node==null||node<KimiInstall.MinimumNode)
            {
                string message="";
                try{await KimiInstall.Install(progress,cancel,registry,root);}catch(InvalidOperationException ex){message=ex.Message;}
                Check(message.Contains("Node.js"),"Kimi installer explains the missing Node.js");
                return;
            }
            served="sha512-"+Convert.ToBase64String(new byte[64]);
            string refused="";
            try{await KimiInstall.Install(progress,cancel,registry,root);}catch(InvalidOperationException ex){refused=ex.Message;}
            Check(refused.Contains("Контрольная сумма")&&!Directory.Exists(Path.Combine(root,"9.9.9"))&&
                !Directory.EnumerateFileSystemEntries(root).Any(),"Kimi installer rejects a package with a wrong checksum and leaves nothing behind");
            served=integrity;
            var entry=await KimiInstall.Install(progress,cancel,registry,root);
            Check(entry==Path.Combine(root,"9.9.9","package","dist","main.mjs")&&File.Exists(entry),"Kimi installer unpacks the npm package into its version folder");
            Check(AgentInstall.FindWindows("Kimi",App.DataDir,Path.Combine(App.DataDir,"no-local"),null)==""&&
                Directory.GetDirectories(root).Select(Path.GetFileName).SequenceEqual(["9.9.9"]),"Kimi installer leaves no partial files");
            int downloads;lock(requests)downloads=requests.Count(r=>r.EndsWith(".tgz"));
            await KimiInstall.Install(progress,cancel,registry,root);
            int again;lock(requests)again=requests.Count(r=>r.EndsWith(".tgz"));
            Check(again==downloads,"an installed version is not downloaded again");
        }
        finally{listener.Stop();}
    }
}
