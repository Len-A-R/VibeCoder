using System.Text.Json.Nodes;
using System.Windows.Threading;

namespace VibeCoder;

internal static partial class SelfTest
{
    static async Task ModelChecks(MainWindow w,CancellationToken cancel)
    {
        string[] versions=["0.99.0","0.179.0-alpha.1","0.170.0","0.177.4",""];
        Check(CodexInstall.Select(versions,x=>x)=="0.179.0-alpha.1","newer Desktop CLI takes precedence over an outdated stable catalog");
        Check(CodexInstall.Select(["0.178.0-alpha.5","0.178.0-alpha.10"],x=>x)=="0.178.0-alpha.10","compare Desktop update numbers numerically");
        Check(CodexInstall.Select(["0.178.0-alpha.10","0.178.0"],x=>x)=="0.178.0","prefer stable for the same version");
        Check(CodexInstall.Select(["bundled","other"],_=>"")=="bundled","CLI fallback when version unavailable");
        var custom=new Preferences();
        custom.Paths["Codex"]=Path.Combine(App.DataDir,"custom","codex.exe");
        Check(AgentProcess.Resolve("Codex",custom)==custom.Paths["Codex"],"manual Codex path takes priority");
        int calls=0;
        var models=await Codex.ReadModels(cursor=>{
            calls++;
            return Task.FromResult(JsonNode.Parse(cursor==null?
                """{"data":[{"model":"alpha"},{"model":"skip","hidden":true}],"nextCursor":"page2"}""":
                """{"data":[{"model":"alpha"},{"model":"beta","isDefault":true,"supportedReasoningEfforts":[{"reasoningEffort":"high"}]}]}""")!);
        });
        Check(calls==2&&models.Count==2&&models[0].Id=="beta"&&models[0].Efforts.SequenceEqual(["high"])&&models[1].Name=="alpha",
            "model pages, default, unique visible models and reasoning levels");
        var chat=w.Chat("Codex");
        await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
        var picker=Descendants<ComboBox>(w).First(x=>x.DataContext==chat&&x.ToolTip as string=="Модель");
        for(int i=0;i<200&&!picker.IsEnabled;i++)await Task.Delay(100,cancel);
        var real=picker.Items.OfType<ModelInfo>().ToList();
        Check(real.Count>0&&chat.Model==real[0].Id,"new Codex tab loads the live default model");
        if(Environment.GetEnvironmentVariable("VIBECODER_TEST_MODEL") is {Length:>0} expected)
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
            "opening the picker refreshes the catalog in the same tab");
        Check(chat.Model==prior.Id&&chat.Effort==""&&effort.SelectedIndex==0,"refresh preserves model and automatic reasoning");
        picker.IsDropDownOpen=false;
        w.Arrange([chat],false);
        await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
        var reopened=Descendants<ComboBox>(w).First(x=>x.DataContext==chat&&x.ToolTip as string=="Модель");
        for(int i=0;i<200&&!reopened.IsEnabled;i++)await Task.Delay(100,cancel);
        Check(reopened.SelectedItem is ModelInfo preserved&&preserved.Id==prior.Id,"restore the model selected in an existing chat");
        var path=w.Pref.Paths.GetValueOrDefault("Codex");
        try
        {
            w.Pref.Paths["Codex"]=Path.Combine(App.DataDir,"missing","codex.exe");
            chat.Model="saved-model-outside-catalog";chat.Effort="high";
            w.Arrange([chat],false);
            await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
            var fallback=Descendants<ComboBox>(w).First(x=>x.DataContext==chat&&x.ToolTip as string=="Модель");
            for(int i=0;i<200&&!fallback.IsEnabled;i++)await Task.Delay(100,cancel);
            Check(fallback.Items.Count==real.Count+1&&fallback.SelectedItem is ModelInfo {Id:"saved-model-outside-catalog"}&&
                chat.Model=="saved-model-outside-catalog"&&chat.Effort=="high",
                "CLI failure retains the last catalog and the saved model outside it");
        }
        finally
        {
            if(path==null)w.Pref.Paths.Remove("Codex");else w.Pref.Paths["Codex"]=path;
            chat.Model=prior.Id;chat.Effort="";
        }
    }
}
